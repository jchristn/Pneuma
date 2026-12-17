namespace Pneuma.Core.Ingestion.Graph
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Graph.Resolution;
    using Pneuma.Core.Integrations.Abstractions;
    using Pneuma.Core.Ontologies;

    /// <summary>
    /// Merges a model-produced candidate subgraph into the live LiteGraph, performing best-effort
    /// entity resolution by (node type, canonical name) within a subject, attaching provenance to a
    /// Source node, and tagging rights, authority, and confidence.
    /// </summary>
    public class SubgraphMerger
    {
        #region Public-Members

        /// <summary>
        /// Facts a curator deleted for the subject being merged. Matching candidate nodes and edges are skipped. Null merges
        /// everything.
        /// </summary>
        public GraphSuppressionSet? Suppressions { get; set; } = null;

        /// <summary>
        /// Ontology rules in force for the merge. <see cref="OntologyRuleTypeEnum.OneAtATime"/> rules make a newer dated
        /// relationship close the older one it replaces. Null or empty closes nothing.
        /// </summary>
        public List<OntologyRule>? Rules { get; set; } = null;

        /// <summary>
        /// When true, a candidate with no exact canonical match is also looked up by alias (inside the find-or-create lock)
        /// before a node is created. The ingestion pipeline sets it when entity resolution is enabled. Default false.
        /// </summary>
        public bool UseAliases { get; set; } = false;

        /// <summary>The clock used for observed times. Defaults to the system clock; tests may replace it.</summary>
        public Func<DateTime> UtcNow
        {
            get { return _UtcNow; }
            set { _UtcNow = value ?? throw new ArgumentNullException(nameof(UtcNow)); }
        }

        #endregion

        #region Private-Members

        private readonly IGraphRepository _Graph;
        private Func<DateTime> _UtcNow = () => DateTime.UtcNow;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the merger.</summary>
        /// <param name="graph">LiteGraph client.</param>
        public SubgraphMerger(IGraphRepository graph)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            _Graph = graph;
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Canonicalize the candidate subgraph's node and edge types in place — coercing each to a built-in
        /// ontology type when recognized, otherwise normalizing casing/spelling — so variance does not fragment
        /// the ontology into near-duplicate labels. Pure (no graph I/O); run as its own pipeline step before the
        /// node merge.
        /// </summary>
        /// <param name="subgraph">Candidate subgraph to normalize in place.</param>
        /// <returns>The number of node and edge types normalized.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="subgraph"/> is null.</exception>
        public static int Canonicalize(CandidateSubgraph subgraph)
        {
            if (subgraph == null) throw new ArgumentNullException(nameof(subgraph));

            int normalized = 0;
            foreach (CandidateNode candidate in subgraph.Nodes)
            {
                if (String.IsNullOrWhiteSpace(candidate.NodeType) || String.IsNullOrWhiteSpace(candidate.Name)) continue;
                candidate.NodeType = Ontology.CanonicalNodeType(candidate.NodeType);
                normalized++;
            }
            foreach (CandidateEdge candidate in subgraph.Edges)
            {
                NormalizeBounds(candidate);
                if (String.IsNullOrWhiteSpace(candidate.EdgeType)) continue;
                candidate.EdgeType = Ontology.CanonicalEdgeType(candidate.EdgeType);
                normalized++;
            }
            return normalized;
        }

        /// <summary>
        /// Merge the candidate subgraph's nodes into the live graph, resolving each by (canonical type, canonical
        /// name) within the subject and attaching provenance. Node types are assumed already canonicalized (see
        /// <see cref="Canonicalize"/>).
        /// </summary>
        /// <param name="subgraph">Candidate subgraph.</param>
        /// <param name="tenantId">Owning tenant identifier.</param>
        /// <param name="subjectId">Owning subject identifier.</param>
        /// <param name="sourceNodeId">Provenance Source node identifier, if one was created.</param>
        /// <param name="jobId">Ingestion job identifier that asserted the elements.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The created/resolved node identifiers and the ref→id map for relationship consolidation.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="subgraph"/> is null.</exception>
        public async Task<NodeMergeResult> MergeNodesAsync(
            CandidateSubgraph subgraph,
            string tenantId,
            string subjectId,
            string? sourceNodeId,
            string jobId,
            CancellationToken token = default)
        {
            if (subgraph == null) throw new ArgumentNullException(nameof(subgraph));

            NodeMergeResult result = new NodeMergeResult();
            StructuredNodeMerger structured = new StructuredNodeMerger(_Graph, this, tenantId, subjectId, jobId);

            foreach (CandidateNode candidate in subgraph.Nodes)
            {
                if (String.IsNullOrWhiteSpace(candidate.NodeType) || String.IsNullOrWhiteSpace(candidate.Name)) continue;

                string canonical = String.IsNullOrWhiteSpace(candidate.CanonicalName)
                    ? candidate.Name
                    : candidate.CanonicalName!;

                if (Suppressions != null && Suppressions.IsNodeSuppressed(candidate.NodeType, canonical))
                {
                    result.SuppressedCount++;
                    continue;
                }

                // Nodes from structured data are matched by key and carry properties.
                if (candidate.IsStructured)
                {
                    string structuredId = await structured.MergeAsync(candidate, canonical, sourceNodeId, token).ConfigureAwait(false);
                    if (!String.IsNullOrEmpty(candidate.Ref)) result.RefToId[candidate.Ref] = structuredId;
                    if (!result.NodeIds.Contains(structuredId)) result.NodeIds.Add(structuredId);
                    continue;
                }

                // Entity resolution's decision comes first; a node that has since gone (or belongs elsewhere) is ignored.
                GraphNode? existing = null;
                if (!String.IsNullOrEmpty(candidate.ResolvedNodeId))
                {
                    GraphNode? resolved = await _Graph.ReadNodeAsync(candidate.ResolvedNodeId!, token).ConfigureAwait(false);
                    if (resolved != null && !String.IsNullOrEmpty(resolved.Id) && String.Equals(TagOf(resolved, Ontology.TagSubjectId), subjectId, StringComparison.Ordinal))
                    {
                        existing = resolved;
                    }
                }

                string nodeId;
                if (existing == null)
                {
                    // Find-or-create under a per-entity lock, so concurrent jobs in this server that share an entity create one node.
                    string normalized = EntityNameNormalizer.Normalize(canonical);
                    if (normalized.Length == 0) normalized = canonical.Trim().ToLowerInvariant();
                    using (await EntityResolutionLocks.AcquireAsync(EntityResolutionLocks.EntityKey(tenantId, subjectId, candidate.NodeType, normalized), token).ConfigureAwait(false))
                    {
                        existing = await _Graph.FindNodeByCanonicalAsync(candidate.NodeType, canonical, subjectId, token).ConfigureAwait(false);
                        if ((existing == null || String.IsNullOrEmpty(existing.Id)) && UseAliases)
                        {
                            existing = await FindByAliasAsync(candidate.NodeType, subjectId, normalized, EntityNameNormalizer.Normalize(candidate.Name), token).ConfigureAwait(false);
                        }

                        if (existing == null || String.IsNullOrEmpty(existing.Id))
                        {
                            existing = null;
                            GraphNode node = BuildNode(candidate, canonical, tenantId, subjectId, jobId, sourceNodeId);
                            EntityAliases.Add(node, new string?[] { candidate.Name, canonical });
                            GraphNode created = await _Graph.CreateNodeAsync(node, token).ConfigureAwait(false);
                            nodeId = created.Id;
                            result.CreatedCount++;

                            if (!String.IsNullOrEmpty(sourceNodeId))
                            {
                                await CreateProvenanceEdgeAsync(nodeId, sourceNodeId!, jobId, token).ConfigureAwait(false);
                            }
                        }
                        else
                        {
                            nodeId = existing.Id;
                        }
                    }
                }
                else
                {
                    nodeId = existing.Id;
                }

                // A crawled object's node is deleted with the object unless something else supports it, so this document says so.
                if (existing != null && existing.Tags != null && existing.Tags.ContainsKey(Ontology.TagStructured)) await structured.SupportAsync(nodeId, sourceNodeId, token).ConfigureAwait(false);
                if (existing != null) await AddAliasesAsync(existing, tenantId, new string?[] { candidate.Name, canonical }, token).ConfigureAwait(false);

                if (!String.IsNullOrEmpty(candidate.Ref) && !result.RefToId.ContainsKey(candidate.Ref))
                {
                    result.RefToId[candidate.Ref] = nodeId;
                }
                if (!result.NodeIds.Contains(nodeId)) result.NodeIds.Add(nodeId);
            }

            return result;
        }

        /// <summary>
        /// Consolidate the candidate subgraph's relationships into the live graph: a re-asserted edge (same
        /// from/to/type) accumulates weight (noisy-OR) and corroboration count in place rather than duplicating,
        /// otherwise a new edge is created. A re-assertion matches an existing edge only when their valid periods overlap,
        /// so the same relationship over two separate periods stays two edges; the existing edge's missing bounds are
        /// filled from the new assertion. Under a one-at-a-time rule, a dated open relationship closes the older open
        /// relationship it replaces. Edge types are assumed already canonicalized (see <see cref="Canonicalize"/>).
        /// </summary>
        /// <param name="subgraph">Candidate subgraph.</param>
        /// <param name="refToId">Map from candidate node reference to resolved graph node id (from the node merge).</param>
        /// <param name="sourceNodeId">Provenance Source node identifier, if one was created.</param>
        /// <param name="jobId">Ingestion job identifier that asserted the elements.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The created/updated edge identifiers plus created and consolidated counts.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="subgraph"/> or <paramref name="refToId"/> is null.</exception>
        public async Task<EdgeConsolidationResult> ConsolidateEdgesAsync(
            CandidateSubgraph subgraph,
            Dictionary<string, string> refToId,
            string? sourceNodeId,
            string jobId,
            CancellationToken token = default)
        {
            if (subgraph == null) throw new ArgumentNullException(nameof(subgraph));
            if (refToId == null) throw new ArgumentNullException(nameof(refToId));

            EdgeConsolidationResult result = new EdgeConsolidationResult();
            StructuredEdgeMerger structured = new StructuredEdgeMerger(_Graph, this, jobId);
            Dictionary<string, string> typeByRef = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (CandidateNode node in subgraph.Nodes)
            {
                if (!String.IsNullOrEmpty(node.Ref) && !typeByRef.ContainsKey(node.Ref)) typeByRef[node.Ref] = node.NodeType;
            }

            foreach (CandidateEdge candidate in subgraph.Edges)
            {
                if (String.IsNullOrWhiteSpace(candidate.EdgeType)) continue;
                if (!refToId.TryGetValue(candidate.FromRef, out string? fromId)) continue;
                if (!refToId.TryGetValue(candidate.ToRef, out string? toId)) continue;
                NormalizeBounds(candidate);
                TemporalPeriod period = TemporalPeriod.FromBounds(candidate.ValidFrom, candidate.ValidTo);
                string? fromType;
                typeByRef.TryGetValue(candidate.FromRef, out fromType);
                bool oneAtATime = IsOneAtATime(candidate.EdgeType, fromType);

                double confidence = Math.Clamp(candidate.Confidence, 0.0, 1.0);

                // A curator deleted this relationship with suppression; ingestion must not assert it again.
                if (Suppressions != null && Suppressions.IsEdgeSuppressed(fromId, toId, candidate.EdgeType))
                {
                    result.SuppressedCount++;
                    continue;
                }

                // A relationship from structured data is tied to the row or object that states it: its own edge, updated in place.
                if (!String.IsNullOrEmpty(candidate.AssertionKey))
                {
                    await structured.AssertAsync(candidate, fromId, toId, sourceNodeId, oneAtATime, result, token).ConfigureAwait(false);
                    continue;
                }

                // Cross-source consolidation: if this relationship (same from/to/type) already exists — from an
                // earlier source, or earlier in this same merge — accumulate its weight and corroboration count
                // in place rather than creating a duplicate edge. Weight uses a noisy-OR so more corroborating
                // sources push it toward 1.0 without ever exceeding it.
                GraphEdge? existing = await FindExistingEdgeAsync(fromId, toId, candidate.EdgeType, period, token).ConfigureAwait(false);
                if (existing != null && !String.IsNullOrEmpty(existing.Id) && IsCurated(existing))
                {
                    // A curator set this relationship's confidence; another source still counts as corroboration but does not
                    // move the confidence or weight.
                    existing.Tags[Ontology.TagCorroborationCount] = (ReadTagInt(existing, Ontology.TagCorroborationCount, 1) + 1).ToString(CultureInfo.InvariantCulture);
                    await _Graph.UpdateEdgeAsync(existing, token).ConfigureAwait(false);
                    if (!result.EdgeIds.Contains(existing.Id)) result.EdgeIds.Add(existing.Id);
                    result.ConsolidatedCount++;
                    continue;
                }

                if (existing != null && !String.IsNullOrEmpty(existing.Id))
                {
                    double oldWeight = ReadTagDouble(existing, Ontology.TagWeight, ReadTagDouble(existing, Ontology.TagConfidence, 0.0));
                    int oldCount = ReadTagInt(existing, Ontology.TagCorroborationCount, 1);
                    double newWeight = oldWeight + ((1.0 - oldWeight) * confidence);
                    double bestConfidence = Math.Max(ReadTagDouble(existing, Ontology.TagConfidence, 0.0), confidence);

                    existing.Tags[Ontology.TagWeight] = newWeight.ToString("F4", CultureInfo.InvariantCulture);
                    existing.Tags[Ontology.TagCorroborationCount] = (oldCount + 1).ToString(CultureInfo.InvariantCulture);
                    existing.Tags[Ontology.TagConfidence] = bestConfidence.ToString("F3", CultureInfo.InvariantCulture);
                    FillBounds(existing, candidate);

                    await _Graph.UpdateEdgeAsync(existing, token).ConfigureAwait(false);
                    if (!result.EdgeIds.Contains(existing.Id)) result.EdgeIds.Add(existing.Id);
                    result.ConsolidatedCount++;
                    if (oneAtATime) result.SupersededCount += await SupersedeAsync(existing, token).ConfigureAwait(false);
                    continue;
                }

                GraphEdge edge = new GraphEdge
                {
                    EdgeType = candidate.EdgeType,
                    FromNodeId = fromId,
                    ToNodeId = toId,
                    Tags = new Dictionary<string, string>
                    {
                        { Ontology.TagConfidence, confidence.ToString("F3", CultureInfo.InvariantCulture) },
                        { Ontology.TagWeight, confidence.ToString("F4", CultureInfo.InvariantCulture) },
                        { Ontology.TagCorroborationCount, "1" },
                        { Ontology.TagAssertedByJob, jobId },
                        { Ontology.TagObservedUtc, UtcNow().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) }
                    }
                };
                if (!String.IsNullOrEmpty(sourceNodeId)) edge.Tags[Ontology.TagSourceId] = sourceNodeId!;
                if (!String.IsNullOrEmpty(candidate.ValidFrom)) edge.Tags[Ontology.TagValidFrom] = candidate.ValidFrom!;
                if (!String.IsNullOrEmpty(candidate.ValidTo)) edge.Tags[Ontology.TagValidTo] = candidate.ValidTo!;

                GraphEdge created = await _Graph.CreateEdgeAsync(edge, token).ConfigureAwait(false);
                if (!String.IsNullOrEmpty(created.Id))
                {
                    result.EdgeIds.Add(created.Id);
                    result.CreatedCount++;
                    if (oneAtATime) result.SupersededCount += await SupersedeAsync(created, token).ConfigureAwait(false);
                }
            }

            return result;
        }

        /// <summary>
        /// Convenience wrapper that runs the full merge in one call — canonicalize, merge nodes, then consolidate
        /// relationships — returning the combined node and edge identifiers. The ingestion pipeline invokes the
        /// three steps separately (so each is measured independently); this is for callers that want the whole
        /// merge as a single operation.
        /// </summary>
        /// <param name="subgraph">Candidate subgraph.</param>
        /// <param name="tenantId">Owning tenant identifier.</param>
        /// <param name="subjectId">Owning subject identifier.</param>
        /// <param name="sourceNodeId">Provenance Source node identifier, if one was created.</param>
        /// <param name="jobId">Ingestion job identifier that asserted the elements.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The created/resolved node and edge identifiers.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="subgraph"/> is null.</exception>
        public async Task<MergeResult> MergeAsync(
            CandidateSubgraph subgraph,
            string tenantId,
            string subjectId,
            string? sourceNodeId,
            string jobId,
            CancellationToken token = default)
        {
            if (subgraph == null) throw new ArgumentNullException(nameof(subgraph));

            Canonicalize(subgraph);
            NodeMergeResult nodes = await MergeNodesAsync(subgraph, tenantId, subjectId, sourceNodeId, jobId, token).ConfigureAwait(false);
            EdgeConsolidationResult edges = await ConsolidateEdgesAsync(subgraph, nodes.RefToId, sourceNodeId, jobId, token).ConfigureAwait(false);

            return new MergeResult
            {
                NodeIds = nodes.NodeIds,
                EdgeIds = edges.EdgeIds,
                RefToId = nodes.RefToId,
                SourceNodeId = sourceNodeId
            };
        }

        #endregion

        #region Private-Methods

        /// <summary>
        /// Find an existing edge of the given type between two nodes (in that direction) whose valid period overlaps
        /// <paramref name="period"/>, or null. Used to consolidate a re-asserted relationship rather than creating a
        /// duplicate.
        /// </summary>
        private async Task<GraphEdge?> FindExistingEdgeAsync(string fromId, string toId, string edgeType, TemporalPeriod period, CancellationToken token)
        {
            List<GraphEdge> edges = await _Graph.GetEdgesAsync(fromId, token).ConfigureAwait(false);
            foreach (GraphEdge edge in edges)
            {
                if (String.Equals(edge.FromNodeId, fromId, StringComparison.Ordinal)
                    && String.Equals(edge.ToNodeId, toId, StringComparison.Ordinal)
                    && String.Equals(edge.EdgeType, edgeType, StringComparison.Ordinal)
                    && !edge.Tags.ContainsKey(Ontology.TagAssertionKey)
                    && TemporalPeriod.FromTags(edge.Tags).Overlaps(period))
                {
                    return edge;
                }
            }
            return null;
        }

        /// <summary>
        /// Close the relationships a dated, open relationship replaces under a one-at-a-time rule: every other open edge of
        /// the same type from the same node that started earlier (or has no start) ends where <paramref name="edge"/>
        /// starts. When another open edge starts later instead, <paramref name="edge"/> is the historical one and ends where
        /// the earliest of those starts. Curated edges are never changed.
        /// </summary>
        /// <returns>The number of edges closed.</returns>
        internal async Task<int> SupersedeAsync(GraphEdge edge, CancellationToken token)
        {
            string? validFrom = TagValue(edge, Ontology.TagValidFrom);
            DateTime? start = TemporalPeriod.StartOf(validFrom);
            if (!start.HasValue || TemporalPeriod.EndOf(TagValue(edge, Ontology.TagValidTo)).HasValue) return 0;

            List<GraphEdge> siblings = await _Graph.GetEdgesAsync(edge.FromNodeId, token).ConfigureAwait(false);
            int closed = 0;
            GraphEdge? successor = null;
            DateTime? successorStart = null;
            foreach (GraphEdge sibling in siblings)
            {
                if (String.Equals(sibling.Id, edge.Id, StringComparison.Ordinal)) continue;
                if (!String.Equals(sibling.FromNodeId, edge.FromNodeId, StringComparison.Ordinal)) continue;
                if (String.Equals(sibling.ToNodeId, edge.ToNodeId, StringComparison.Ordinal)) continue;
                if (!String.Equals(sibling.EdgeType, edge.EdgeType, StringComparison.Ordinal)) continue;
                if (TemporalPeriod.EndOf(TagValue(sibling, Ontology.TagValidTo)).HasValue) continue;

                DateTime? siblingStart = TemporalPeriod.StartOf(TagValue(sibling, Ontology.TagValidFrom));
                if (!siblingStart.HasValue || siblingStart.Value < start.Value)
                {
                    if (IsCurated(sibling)) continue;
                    sibling.Tags[Ontology.TagValidTo] = validFrom!;
                    sibling.Tags[Ontology.TagSupersededBy] = edge.Id;
                    await _Graph.UpdateEdgeAsync(sibling, token).ConfigureAwait(false);
                    closed++;
                }
                else if (siblingStart.Value > start.Value && (!successorStart.HasValue || siblingStart.Value < successorStart.Value))
                {
                    successor = sibling;
                    successorStart = siblingStart;
                }
            }

            if (successor != null && !IsCurated(edge))
            {
                edge.Tags[Ontology.TagValidTo] = TagValue(successor, Ontology.TagValidFrom)!;
                edge.Tags[Ontology.TagSupersededBy] = successor.Id;
                await _Graph.UpdateEdgeAsync(edge, token).ConfigureAwait(false);
                closed++;
            }
            return closed;
        }

        private bool IsOneAtATime(string edgeType, string? fromNodeType)
        {
            if (Rules == null || Rules.Count == 0) return false;
            return Rules.Any(r => r.RuleType == OntologyRuleTypeEnum.OneAtATime
                && OntologyTypeResolver.Same(r.EdgeType, edgeType)
                && (String.IsNullOrWhiteSpace(r.NodeType) || (fromNodeType != null && OntologyTypeResolver.Same(r.NodeType, fromNodeType))));
        }

        /// <summary>Normalize a candidate's valid-time bounds, dropping any that do not parse and both when they are reversed.</summary>
        private static void NormalizeBounds(CandidateEdge candidate)
        {
            candidate.ValidFrom = TemporalPeriod.Normalize(candidate.ValidFrom);
            candidate.ValidTo = TemporalPeriod.Normalize(candidate.ValidTo);
            DateTime? start = TemporalPeriod.StartOf(candidate.ValidFrom);
            DateTime? end = TemporalPeriod.EndOf(candidate.ValidTo);
            if (start.HasValue && end.HasValue && start.Value > end.Value)
            {
                candidate.ValidFrom = null;
                candidate.ValidTo = null;
            }
        }

        /// <summary>Copy the candidate's bounds onto an existing edge that has none, without reversing the period.</summary>
        private static void FillBounds(GraphEdge existing, CandidateEdge candidate)
        {
            string? from = TagValue(existing, Ontology.TagValidFrom);
            string? to = TagValue(existing, Ontology.TagValidTo);
            string? newFrom = String.IsNullOrEmpty(from) ? candidate.ValidFrom : from;
            string? newTo = String.IsNullOrEmpty(to) ? candidate.ValidTo : to;
            DateTime? start = TemporalPeriod.StartOf(newFrom);
            DateTime? end = TemporalPeriod.EndOf(newTo);
            if (start.HasValue && end.HasValue && start.Value > end.Value) return;
            if (!String.IsNullOrEmpty(newFrom)) existing.Tags[Ontology.TagValidFrom] = newFrom!;
            if (!String.IsNullOrEmpty(newTo)) existing.Tags[Ontology.TagValidTo] = newTo!;
        }

        private static string? TagValue(GraphEdge edge, string key)
        {
            if (edge.Tags != null && edge.Tags.TryGetValue(key, out string? value) && !String.IsNullOrEmpty(value)) return value;
            return null;
        }

        internal static bool IsCurated(GraphEdge edge)
        {
            return edge.Tags != null && edge.Tags.TryGetValue(Ontology.TagCurated, out string? value) && String.Equals(value, Ontology.CuratedTrue, StringComparison.OrdinalIgnoreCase);
        }

        private static double ReadTagDouble(GraphEdge edge, string key, double fallback)
        {
            if (edge.Tags != null && edge.Tags.TryGetValue(key, out string? raw) && Double.TryParse(raw, System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return value;
            return fallback;
        }

        private static int ReadTagInt(GraphEdge edge, string key, int fallback)
        {
            if (edge.Tags != null && edge.Tags.TryGetValue(key, out string? raw) && Int32.TryParse(raw, System.Globalization.NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) return value;
            return fallback;
        }

        internal async Task<GraphNode?> FindByAliasAsync(string nodeType, string subjectId, string normalizedCanonical, string normalizedName, CancellationToken token)
        {
            List<string> forms = new List<string> { normalizedCanonical };
            if (!String.IsNullOrEmpty(normalizedName) && !String.Equals(normalizedName, normalizedCanonical, StringComparison.Ordinal)) forms.Add(normalizedName);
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

        /// <summary>
        /// Record names as aliases of an existing node. Skipped when the node already knows them; otherwise the node is re-read
        /// under its lock so concurrent jobs do not overwrite each other's aliases.
        /// </summary>
        private async Task AddAliasesAsync(GraphNode existing, string tenantId, string?[] names, CancellationToken token)
        {
            GraphNode probe = new GraphNode
            {
                Id = existing.Id,
                Name = existing.Name,
                CanonicalName = existing.CanonicalName,
                Tags = new Dictionary<string, string>(existing.Tags ?? new Dictionary<string, string>(), StringComparer.Ordinal)
            };
            if (!EntityAliases.Add(probe, names)) return;

            using (await EntityResolutionLocks.AcquireAsync(EntityResolutionLocks.NodeKey(tenantId, existing.Id), token).ConfigureAwait(false))
            {
                GraphNode? fresh = await _Graph.ReadNodeAsync(existing.Id, token).ConfigureAwait(false);
                if (fresh == null) return;
                if (fresh.Tags == null) fresh.Tags = new Dictionary<string, string>();
                if (EntityAliases.Add(fresh, names)) await _Graph.UpdateNodeAsync(fresh, token).ConfigureAwait(false);
            }
        }

        internal static string? TagOf(GraphNode node, string key)
        {
            if (node.Tags != null && node.Tags.TryGetValue(key, out string? value) && !String.IsNullOrEmpty(value)) return value;
            return null;
        }

        internal static GraphNode BuildNode(CandidateNode candidate, string canonical, string tenantId, string subjectId, string jobId, string? sourceNodeId)
        {
            GraphNode node = new GraphNode
            {
                NodeType = candidate.NodeType,
                Name = candidate.Name,
                CanonicalName = canonical,
                Content = candidate.Content,
                Labels = new List<string> { candidate.NodeType }
            };

            node.Tags[Ontology.TagTenantId] = tenantId;
            node.Tags[Ontology.TagSubjectId] = subjectId;
            node.Tags[Ontology.TagNodeType] = candidate.NodeType;
            node.Tags[Ontology.TagCanonicalName] = canonical;
            node.Tags[Ontology.TagConfidence] = candidate.Confidence.ToString("F3", CultureInfo.InvariantCulture);
            node.Tags[Ontology.TagAssertedByJob] = jobId;
            if (!String.IsNullOrEmpty(candidate.Rights)) node.Tags[Ontology.TagRights] = candidate.Rights!;
            if (!String.IsNullOrEmpty(candidate.Authority)) node.Tags[Ontology.TagAuthority] = candidate.Authority!;
            if (!String.IsNullOrEmpty(sourceNodeId)) node.Tags[Ontology.TagSourceId] = sourceNodeId!;

            return node;
        }

        internal async Task CreateProvenanceEdgeAsync(string nodeId, string sourceNodeId, string jobId, CancellationToken token)
        {
            GraphEdge provenance = new GraphEdge
            {
                EdgeType = Ontology.EdgeDerivedFromSource,
                FromNodeId = nodeId,
                ToNodeId = sourceNodeId,
                Tags = new Dictionary<string, string> { { Ontology.TagAssertedByJob, jobId } }
            };
            await _Graph.CreateEdgeAsync(provenance, token).ConfigureAwait(false);
        }

        #endregion
    }
}
