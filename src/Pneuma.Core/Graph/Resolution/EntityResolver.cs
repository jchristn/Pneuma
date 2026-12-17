namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph.Curation;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Integrations.Abstractions;
    using Pneuma.Core.Integrations.Models;
    using Pneuma.Core.Models;

    /// <summary>
    /// Resolves one job's extracted entities to the subject's existing nodes: by alias, then by name similarity, then (for
    /// names in the review band, collected in a first pass) by asking the judge in batches which of each name's best matches
    /// it is, if any; and folding together candidates of the same job that name one entity. Writes the
    /// decision onto each candidate (<see cref="CandidateNode.ResolvedNodeId"/>, or its canonical name for a within-job fold)
    /// and returns the outcomes to record. One instance serves one job: it caches the subject's nodes per type and the
    /// remembered Distinct pairs.
    /// </summary>
    public class EntityResolver
    {
        #region Public-Members

        /// <summary>The most remembered Distinct decisions loaded for one job.</summary>
        public const int MaxDistinctLoaded = 10000;

        #endregion

        #region Private-Members

        private readonly IGraphRepository _Graph;
        private readonly DatabaseDriverBase _Db;
        private readonly EntityResolutionSettings _Settings;
        private readonly IEntityJudge? _Judge;
        private readonly Dictionary<string, List<GraphNode>> _NodesByType = new Dictionary<string, List<GraphNode>>(StringComparer.OrdinalIgnoreCase);
        private HashSet<string>? _Distinct = null;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate a resolver for one job.</summary>
        /// <param name="graph">The tenant's graph repository.</param>
        /// <param name="db">Database driver (remembered decisions).</param>
        /// <param name="settings">Entity resolution settings.</param>
        /// <param name="judge">The judge for the review band, or null to queue those names for review without asking.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
        public EntityResolver(IGraphRepository graph, DatabaseDriverBase db, EntityResolutionSettings settings, IEntityJudge? judge)
        {
            _Graph = graph ?? throw new ArgumentNullException(nameof(graph));
            _Db = db ?? throw new ArgumentNullException(nameof(db));
            _Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _Judge = judge;
        }

        #endregion

        #region Public-Methods

        /// <summary>Resolve the candidate subgraph's nodes in place.</summary>
        /// <param name="subgraph">The canonicalized candidate subgraph.</param>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="jobId">Ingestion job identifier.</param>
        /// <param name="cells">The job's extracted cells (source passages for the judge), or null.</param>
        /// <param name="suppressions">The subject's suppressions (suppressed candidates are skipped), or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The counts and the outcomes to record.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="subgraph"/> is null.</exception>
        public async Task<EntityResolutionOutcome> ResolveAsync(
            CandidateSubgraph subgraph,
            string tenantId,
            string subjectId,
            string jobId,
            List<ExtractedCell>? cells,
            GraphSuppressionSet? suppressions,
            CancellationToken token = default)
        {
            if (subgraph == null) throw new ArgumentNullException(nameof(subgraph));
            EntityResolutionOutcome outcome = new EntityResolutionOutcome();
            List<CandidateNode> unresolved = new List<CandidateNode>();
            List<EntityReviewMention> reviewBand = new List<EntityReviewMention>();
            Dictionary<string, EntityReviewMention> reviewByKey = new Dictionary<string, EntityReviewMention>(StringComparer.Ordinal);
            double auto = _Settings.AutoMergeThreshold;
            double review = _Settings.ReviewThresholdInEffect();
            await EnsureDistinctAsync(tenantId, subjectId, token).ConfigureAwait(false);

            foreach (CandidateNode candidate in subgraph.Nodes)
            {
                token.ThrowIfCancellationRequested();
                if (String.IsNullOrWhiteSpace(candidate.NodeType) || String.IsNullOrWhiteSpace(candidate.Name)) continue;
                if (GraphCurationService.SystemNodeTypes.Contains(candidate.NodeType)) continue;
                candidate.ResolvedNodeId = null;
                if (!candidate.IsNameKnown) continue;
                string canonical = String.IsNullOrWhiteSpace(candidate.CanonicalName) ? candidate.Name : candidate.CanonicalName!;
                if (suppressions != null && suppressions.IsNodeSuppressed(candidate.NodeType, canonical)) continue;

                // A key a node already has settles it, whatever the names are now.
                if (ExternalIdentity.IsIdentified(candidate))
                {
                    GraphNode? keyed = await ExternalIdentity.FindAsync(_Graph, subjectId, candidate, token).ConfigureAwait(false);
                    if (keyed != null && !ExternalIdentity.IsPlaceholder(keyed))
                    {
                        outcome.Exact++;
                        continue;
                    }
                }

                GraphNode? exact = await _Graph.FindNodeByCanonicalAsync(candidate.NodeType, canonical, subjectId, token).ConfigureAwait(false);
                if (exact != null && !String.IsNullOrEmpty(exact.Id))
                {
                    // Same name, different key: the graph merge keeps them apart.
                    if (ExternalIdentity.Conflicts(exact, candidate))
                    {
                        outcome.New++;
                        continue;
                    }
                    outcome.Exact++;
                    continue;
                }

                List<string> tokens = EntityNameNormalizer.Tokens(candidate.Name);
                List<string> canonicalTokens = EntityNameNormalizer.Tokens(canonical);
                string normalized = String.Join(" ", tokens);
                if (normalized.Length == 0)
                {
                    outcome.New++;
                    continue;
                }

                // 1. Alias: an exact tag match on a normalized form.
                GraphNode? aliased = await FindByAliasAsync(subjectId, candidate.NodeType, normalized, String.Join(" ", canonicalTokens), token).ConfigureAwait(false);
                if (aliased != null && !ExternalIdentity.Conflicts(aliased, candidate))
                {
                    candidate.ResolvedNodeId = aliased.Id;
                    outcome.Alias++;
                    if (!EntityAliases.IsKnownName(aliased, candidate.Name))
                    {
                        outcome.Pending.Add(Pending(candidate, tenantId, subjectId, jobId, normalized, aliased, 1.0, EntityResolutionMethodEnum.Alias, EntityResolutionDecisionEnum.Merged, "Matched an alias of the existing node.", false));
                    }
                    continue;
                }

                // 2. Similarity against the subject's nodes of the same type, minus remembered Distinct pairs.
                List<EntityCandidateMatch> matches = await RankAsync(tenantId, subjectId, candidate.NodeType, normalized, tokens, canonicalTokens, token).ConfigureAwait(false);
                int before = matches.Count;
                matches = matches.Where(m => !IsDistinct(candidate.NodeType, normalized, m.Node.Id) && !ExternalIdentity.Conflicts(m.Node, candidate)).ToList();
                outcome.DistinctSkipped += before - matches.Count;
                matches = matches.Where(m => m.Score >= review).ToList();
                if (matches.Count == 0)
                {
                    unresolved.Add(candidate);
                    continue;
                }

                EntityCandidateMatch best = matches[0];
                if (best.Score >= auto)
                {
                    candidate.ResolvedNodeId = best.Node.Id;
                    outcome.Similarity++;
                    outcome.Pending.Add(Pending(candidate, tenantId, subjectId, jobId, normalized, best.Node, best.Score, EntityResolutionMethodEnum.Similarity, EntityResolutionDecisionEnum.Merged,
                        "Name similarity " + best.Score.ToString("F2", CultureInfo.InvariantCulture) + " is at or above the auto-merge threshold.", false));
                    continue;
                }

                // 3. The review band: collect the name with its best matches; the model is asked in batches below.
                string reviewKey = (candidate.NodeType ?? String.Empty).ToLowerInvariant() + "|" + normalized + "|" + String.Join(" ", canonicalTokens);
                if (!reviewByKey.TryGetValue(reviewKey, out EntityReviewMention? mention))
                {
                    mention = new EntityReviewMention
                    {
                        NodeType = candidate.NodeType!,
                        Normalized = normalized,
                        Matches = matches.Take(_Settings.MaxOptionsPerMention).ToList()
                    };
                    reviewByKey[reviewKey] = mention;
                    reviewBand.Add(mention);
                }
                mention.Candidates.Add(candidate);
                unresolved.Add(candidate);
            }

            // 3b. Ask the judge about the review band, at most MaxMentionsPerCall mentions per call and MaxModelCallsPerJob calls.
            await JudgeReviewBandAsync(reviewBand, outcome, tenantId, subjectId, jobId, cells, token).ConfigureAwait(false);
            unresolved = unresolved.Where(c => String.IsNullOrEmpty(c.ResolvedNodeId)).ToList();

            // 4. Within the job: a new entity that another new entity of the same job names again maps to one node.
            List<CandidateNode> kept = new List<CandidateNode>();
            foreach (CandidateNode candidate in unresolved)
            {
                List<string> tokens = EntityNameNormalizer.Tokens(candidate.Name);
                CandidateNode? earlier = null;
                foreach (CandidateNode other in kept)
                {
                    if (!String.Equals(other.NodeType, candidate.NodeType, StringComparison.OrdinalIgnoreCase)) continue;
                    if (ExternalIdentity.Conflicts(other, candidate)) continue;
                    if (EntityNameSimilarity.ScoreTokens(tokens, EntityNameNormalizer.Tokens(other.Name)) >= auto)
                    {
                        earlier = other;
                        break;
                    }
                }
                if (earlier != null)
                {
                    candidate.CanonicalName = String.IsNullOrWhiteSpace(earlier.CanonicalName) ? earlier.Name : earlier.CanonicalName;
                    outcome.WithinJob++;
                    continue;
                }
                kept.Add(candidate);
            }
            outcome.New += kept.Count;
            return outcome;
        }

        #endregion

        #region Private-Methods

        private async Task<GraphNode?> FindByAliasAsync(string subjectId, string nodeType, string normalized, string normalizedCanonical, CancellationToken token)
        {
            List<string> forms = new List<string> { normalized };
            if (!String.IsNullOrEmpty(normalizedCanonical) && !String.Equals(normalizedCanonical, normalized, StringComparison.Ordinal)) forms.Add(normalizedCanonical);
            foreach (string form in forms)
            {
                string? key = EntityNameNormalizer.AliasKeyForNormalized(form);
                if (key == null) continue;
                Dictionary<string, string> tags = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { Ontology.TagSubjectId, subjectId },
                    { Ontology.TagNodeType, nodeType },
                    { key, EntityAliases.AliasKeyValue }
                };
                List<GraphNode> hits = await _Graph.SearchNodesByTagsAsync(tags, 1, token).ConfigureAwait(false);
                GraphNode? hit = hits.FirstOrDefault(n => n != null && !String.IsNullOrEmpty(n.Id));
                if (hit != null) return hit;
            }
            return null;
        }

        private async Task<List<EntityCandidateMatch>> RankAsync(string tenantId, string subjectId, string nodeType, string normalized, List<string> tokens, List<string> canonicalTokens, CancellationToken token)
        {
            List<GraphNode> nodes = await NodesOfTypeAsync(subjectId, nodeType, token).ConfigureAwait(false);
            List<EntityCandidateMatch> matches = new List<EntityCandidateMatch>();
            foreach (GraphNode node in nodes)
            {
                double best = 0.0;
                foreach (string name in NamesOf(node))
                {
                    List<string> other = EntityNameNormalizer.Tokens(name);
                    best = Math.Max(best, EntityNameSimilarity.ScoreTokens(tokens, other));
                    if (canonicalTokens.Count > 0) best = Math.Max(best, EntityNameSimilarity.ScoreTokens(canonicalTokens, other));
                    if (best >= 1.0) break;
                }
                if (best > 0.0) matches.Add(new EntityCandidateMatch { Node = node, Score = best });
            }
            return matches
                .OrderByDescending(m => m.Score)
                .ThenBy(m => m.Node.Id, StringComparer.Ordinal)
                .Take(_Settings.MaxCandidates)
                .ToList();
        }

        private async Task<List<GraphNode>> NodesOfTypeAsync(string subjectId, string nodeType, CancellationToken token)
        {
            if (_NodesByType.TryGetValue(nodeType, out List<GraphNode>? cached)) return cached;
            Dictionary<string, string> tags = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { Ontology.TagSubjectId, subjectId },
                { Ontology.TagNodeType, nodeType }
            };
            List<GraphNode> nodes = await _Graph.SearchNodesByTagsAsync(tags, _Settings.MaxComparisonNodes, token).ConfigureAwait(false);
            nodes = nodes.Where(n => n != null && !String.IsNullOrEmpty(n.Id) && !ExternalIdentity.IsPlaceholder(n)).ToList();
            _NodesByType[nodeType] = nodes;
            return nodes;
        }

        private static IEnumerable<string> NamesOf(GraphNode node)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!String.IsNullOrWhiteSpace(node.Name) && seen.Add(node.Name)) yield return node.Name;
            if (!String.IsNullOrWhiteSpace(node.CanonicalName) && seen.Add(node.CanonicalName!)) yield return node.CanonicalName!;
            foreach (string alias in EntityAliases.DisplayAliases(node))
            {
                if (seen.Add(alias)) yield return alias;
            }
        }

        private bool IsDistinct(string nodeType, string normalized, string nodeId)
        {
            if (_Distinct == null) return false;
            return _Distinct.Contains(DistinctKey(nodeType, normalized, nodeId));
        }

        private void Remember(string nodeType, string normalized, string nodeId)
        {
            if (_Distinct == null) _Distinct = new HashSet<string>(StringComparer.Ordinal);
            _Distinct.Add(DistinctKey(nodeType, normalized, nodeId));
        }

        private static string DistinctKey(string nodeType, string normalized, string nodeId)
        {
            return (nodeType ?? String.Empty).ToLowerInvariant() + "|" + normalized + "|" + nodeId;
        }

        private async Task EnsureDistinctAsync(string tenantId, string subjectId, CancellationToken token)
        {
            if (_Distinct != null) return;
            HashSet<string> set = new HashSet<string>(StringComparer.Ordinal);
            List<EntityResolution> rows = await _Db.EntityResolutions.EnumerateBySubjectAsync(tenantId, subjectId, EntityResolutionDecisionEnum.Distinct, 0, MaxDistinctLoaded, token).ConfigureAwait(false);
            foreach (EntityResolution row in rows)
            {
                if (String.IsNullOrEmpty(row.MatchedNodeId)) continue;
                set.Add(DistinctKey(row.NodeType, row.NormalizedName, row.MatchedNodeId!));
            }
            _Distinct = set;
        }

        private async Task JudgeReviewBandAsync(
            List<EntityReviewMention> reviewBand,
            EntityResolutionOutcome outcome,
            string tenantId,
            string subjectId,
            string jobId,
            List<ExtractedCell>? cells,
            CancellationToken token)
        {
            bool modelUsable = _Judge != null && _Settings.UseModel;
            int index = 0;
            while (index < reviewBand.Count)
            {
                token.ThrowIfCancellationRequested();
                if (!modelUsable || outcome.ModelCalls >= _Settings.MaxModelCallsPerJob)
                {
                    // Without the model, or once its calls are used up, the rest of the band is queued by similarity alone.
                    for (int i = index; i < reviewBand.Count; i++)
                    {
                        EntityReviewMention mention = reviewBand[i];
                        EntityCandidateMatch best = mention.Matches[0];
                        string reason = "Name similarity " + best.Score.ToString("F2", CultureInfo.InvariantCulture) + " is in the review band; " +
                            (modelUsable ? "the job's model calls are used up." : "the model is not used.");
                        QueueForReview(mention, best, outcome, tenantId, subjectId, jobId, EntityResolutionMethodEnum.Similarity, reason);
                    }
                    return;
                }

                int count = Math.Min(_Settings.MaxMentionsPerCall, reviewBand.Count - index);
                List<EntityReviewMention> batch = reviewBand.GetRange(index, count);
                index += count;
                EntityJudgeBatchRequest request = await BuildBatchRequestAsync(batch, cells, token).ConfigureAwait(false);
                outcome.ModelCalls++;
                List<EntityJudgeVerdict>? verdicts = null;
                string? failure = null;
                try
                {
                    verdicts = await _Judge!.JudgeBatchAsync(request, token).ConfigureAwait(false);
                }
                catch (Exception e) when (!(e is OperationCanceledException))
                {
                    failure = "The model call failed: " + e.Message;
                }

                for (int i = 0; i < batch.Count; i++)
                {
                    EntityJudgeVerdict? verdict = verdicts != null && i < verdicts.Count ? verdicts[i] : null;
                    if (verdict == null) verdict = EntityJudgeVerdict.Unsure(failure ?? "The model gave no answer for this mention.");
                    ApplyVerdict(batch[i], request.Mentions[i], verdict, outcome, tenantId, subjectId, jobId);
                }
            }
        }

        private void ApplyVerdict(
            EntityReviewMention mention,
            EntityJudgeMention asked,
            EntityJudgeVerdict verdict,
            EntityResolutionOutcome outcome,
            string tenantId,
            string subjectId,
            string jobId)
        {
            bool confident = verdict.Confidence >= _Settings.ModelConfirmThreshold;
            EntityCandidateMatch? chosen = null;
            if (verdict.Answer == EntityJudgeAnswerEnum.Yes && confident)
            {
                EntityJudgeOption? option = asked.Option(verdict.Option);
                int position = option == null ? -1 : asked.Options.IndexOf(option);
                if (position >= 0 && position < mention.Matches.Count) chosen = mention.Matches[position];
            }

            if (chosen != null)
            {
                foreach (CandidateNode candidate in mention.Candidates)
                {
                    candidate.ResolvedNodeId = chosen.Node.Id;
                    outcome.Model++;
                    outcome.Pending.Add(Pending(candidate, tenantId, subjectId, jobId, mention.Normalized, chosen.Node, chosen.Score, EntityResolutionMethodEnum.Model, EntityResolutionDecisionEnum.Merged,
                        ModelReason("same", verdict), false));
                }
                return;
            }

            if (verdict.Answer == EntityJudgeAnswerEnum.No && confident)
            {
                // None of the options: every option shown is remembered as Distinct, recorded once (later candidates with the
                // same name would have skipped the remembered pairs, as they do across jobs).
                CandidateNode first = mention.Candidates[0];
                foreach (EntityCandidateMatch match in mention.Matches)
                {
                    outcome.Distinct++;
                    Remember(mention.NodeType, mention.Normalized, match.Node.Id);
                    outcome.Pending.Add(Pending(first, tenantId, subjectId, jobId, mention.Normalized, match.Node, match.Score, EntityResolutionMethodEnum.Model, EntityResolutionDecisionEnum.Distinct,
                        ModelReason("different", verdict), true));
                }
                outcome.DistinctSkipped += (mention.Candidates.Count - 1) * mention.Matches.Count;
                return;
            }

            QueueForReview(mention, mention.Matches[0], outcome, tenantId, subjectId, jobId, EntityResolutionMethodEnum.Model, ModelReason("unsure", verdict));
        }

        private static void QueueForReview(
            EntityReviewMention mention,
            EntityCandidateMatch match,
            EntityResolutionOutcome outcome,
            string tenantId,
            string subjectId,
            string jobId,
            EntityResolutionMethodEnum method,
            string reason)
        {
            foreach (CandidateNode candidate in mention.Candidates)
            {
                outcome.Review++;
                outcome.Pending.Add(Pending(candidate, tenantId, subjectId, jobId, mention.Normalized, match.Node, match.Score, method, EntityResolutionDecisionEnum.Review, reason, true));
            }
        }

        private async Task<EntityJudgeBatchRequest> BuildBatchRequestAsync(List<EntityReviewMention> batch, List<ExtractedCell>? cells, CancellationToken token)
        {
            EntityJudgeBatchRequest request = new EntityJudgeBatchRequest();
            for (int i = 0; i < batch.Count; i++)
            {
                EntityReviewMention mention = batch[i];
                CandidateNode candidate = mention.Candidates[0];
                StringBuilder candidateContext = new StringBuilder();
                if (!String.IsNullOrWhiteSpace(candidate.Content)) candidateContext.Append(candidate.Content!.Trim()).Append(' ');
                string? passage = Passage(candidate.Name, cells);
                if (passage != null) candidateContext.Append("Passage: \"").Append(passage).Append('"');

                EntityJudgeMention asked = new EntityJudgeMention
                {
                    Number = i + 1,
                    CandidateName = candidate.Name,
                    CandidateType = candidate.NodeType,
                    CandidateContext = candidateContext.ToString().Trim()
                };
                for (int j = 0; j < mention.Matches.Count; j++)
                {
                    EntityCandidateMatch match = mention.Matches[j];
                    asked.Options.Add(new EntityJudgeOption
                    {
                        Label = EntityJudgeBatchRequest.LabelAt(j),
                        Name = match.Node.Name,
                        Type = match.Node.NodeType,
                        Context = await OptionContextAsync(match.Node, token).ConfigureAwait(false),
                        Score = match.Score
                    });
                }
                request.Mentions.Add(asked);
            }
            return request;
        }

        private async Task<string> OptionContextAsync(GraphNode node, CancellationToken token)
        {
            StringBuilder context = new StringBuilder();
            List<string> aliases = EntityAliases.DisplayAliases(node);
            if (aliases.Count > 0) context.Append("Also known as: ").Append(String.Join("; ", aliases.Take(5))).Append(". ");
            if (!String.IsNullOrWhiteSpace(node.Content))
            {
                string content = node.Content!.Trim();
                context.Append(content.Length > 160 ? content.Substring(0, 160) + "…" : content).Append(' ');
            }
            try
            {
                List<GraphNode> neighbors = await _Graph.GetNeighborsAsync(node.Id, token).ConfigureAwait(false);
                List<string> related = neighbors
                    .Where(n => n != null && !GraphCurationService.SystemNodeTypes.Contains(n.NodeType ?? String.Empty) && !String.IsNullOrWhiteSpace(n.Name))
                    .Select(n => n.Name + " (" + n.NodeType + ")")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(5)
                    .ToList();
                if (related.Count > 0) context.Append("Related to: ").Append(String.Join(", ", related)).Append('.');
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                // Neighbors are optional context.
            }
            return context.ToString().Trim();
        }

        /// <summary>The part of the first cell that mentions the name (or its last word), about 300 characters around it.</summary>
        private static string? Passage(string name, List<ExtractedCell>? cells)
        {
            if (cells == null || cells.Count == 0 || String.IsNullOrWhiteSpace(name)) return null;
            List<string> needles = new List<string> { name.Trim() };
            string[] words = name.Trim().Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 1 && words[words.Length - 1].Length > 3) needles.Add(words[words.Length - 1]);
            foreach (string needle in needles)
            {
                foreach (ExtractedCell cell in cells)
                {
                    if (String.IsNullOrWhiteSpace(cell.Text)) continue;
                    int at = cell.Text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
                    if (at < 0) continue;
                    int start = Math.Max(0, at - 150);
                    int length = Math.Min(cell.Text.Length - start, 300 + needle.Length);
                    return cell.Text.Substring(start, length).Replace('\n', ' ').Replace('\r', ' ').Trim();
                }
            }
            return null;
        }

        private static string ModelReason(string answer, EntityJudgeVerdict verdict)
        {
            string text = "Model: " + answer + " (confidence " + verdict.Confidence.ToString("F2", CultureInfo.InvariantCulture) + ")";
            if (!String.IsNullOrWhiteSpace(verdict.Reason)) text += ": " + verdict.Reason;
            return text.Length > 1000 ? text.Substring(0, 1000) : text;
        }

        private static PendingEntityResolution Pending(
            CandidateNode candidate,
            string tenantId,
            string subjectId,
            string jobId,
            string normalized,
            GraphNode matched,
            double score,
            EntityResolutionMethodEnum method,
            EntityResolutionDecisionEnum decision,
            string? reason,
            bool needsCreatedNode)
        {
            return new PendingEntityResolution
            {
                CandidateRef = candidate.Ref ?? String.Empty,
                NeedsCreatedNode = needsCreatedNode,
                Record = new EntityResolution
                {
                    TenantId = tenantId,
                    SubjectId = subjectId,
                    JobId = jobId,
                    NodeType = candidate.NodeType,
                    CandidateName = candidate.Name,
                    NormalizedName = normalized,
                    MatchedNodeId = matched.Id,
                    MatchedNodeName = matched.Name,
                    Score = score,
                    Method = method,
                    Decision = decision,
                    Reason = reason
                }
            };
        }

        #endregion
    }
}
