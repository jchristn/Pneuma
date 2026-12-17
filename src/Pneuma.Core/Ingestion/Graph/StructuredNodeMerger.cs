namespace Pneuma.Core.Ingestion.Graph
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Graph.Resolution;
    using Pneuma.Core.Integrations.Abstractions;

    /// <summary>
    /// Merges nodes that come from structured data. A node is matched by its key first, then by what entity resolution decided,
    /// then by name. A node known only by its key becomes a placeholder, which the real object later fills in; when the real
    /// object turns out to be an entity the graph already has, the placeholder's relationships move there.
    /// </summary>
    internal class StructuredNodeMerger
    {
        #region Private-Members

        private readonly IGraphRepository _Graph;
        private readonly SubgraphMerger _Merger;
        private readonly string _TenantId;
        private readonly string _SubjectId;
        private readonly string _JobId;

        #endregion

        #region Constructors-and-Factories

        internal StructuredNodeMerger(IGraphRepository graph, SubgraphMerger merger, string tenantId, string subjectId, string jobId)
        {
            _Graph = graph;
            _Merger = merger;
            _TenantId = tenantId;
            _SubjectId = subjectId;
            _JobId = jobId;
        }

        #endregion

        #region Public-Methods

        /// <summary>Merge one structured candidate.</summary>
        /// <param name="candidate">The candidate.</param>
        /// <param name="canonical">Its canonical name.</param>
        /// <param name="sourceNodeId">The job's Source node, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The node's identifier.</returns>
        internal async Task<string> MergeAsync(CandidateNode candidate, string canonical, string? sourceNodeId, CancellationToken token)
        {
            string nodeId;
            if (ExternalIdentity.IsIdentified(candidate))
            {
                // Jobs that meet the same key at the same time must agree on one node.
                string key = "identity|" + _TenantId + "|" + _SubjectId + "|" + candidate.NodeType.ToLowerInvariant() + "|" + ExternalIdentity.TagFor(candidate.KeySpace!, candidate.ExternalId!);
                using (await EntityResolutionLocks.AcquireAsync(key, token).ConfigureAwait(false))
                {
                    GraphNode? keyed = await ExternalIdentity.FindAsync(_Graph, _SubjectId, candidate, token).ConfigureAwait(false);
                    nodeId = await MergeKeyedAsync(candidate, canonical, keyed, sourceNodeId, token).ConfigureAwait(false);
                }
            }
            else
            {
                nodeId = await MergeNamedAsync(candidate, canonical, null, sourceNodeId, token).ConfigureAwait(false);
            }

            // Every ingest of an object records that its node came from this version of its source.
            if (candidate.IsPrimary) await SupportAsync(nodeId, sourceNodeId, token).ConfigureAwait(false);
            return nodeId;
        }

        /// <summary>Record that a node derives from a source, unless the graph already says so.</summary>
        /// <param name="nodeId">The node.</param>
        /// <param name="sourceNodeId">The source node, or null.</param>
        /// <param name="token">Cancellation token.</param>
        internal async Task SupportAsync(string nodeId, string? sourceNodeId, CancellationToken token)
        {
            if (String.IsNullOrEmpty(sourceNodeId) || await IsDerivedFromAsync(nodeId, sourceNodeId!, token).ConfigureAwait(false)) return;
            await _Merger.CreateProvenanceEdgeAsync(nodeId, sourceNodeId!, _JobId, token).ConfigureAwait(false);
        }

        #endregion

        #region Private-Methods

        private async Task<string> MergeKeyedAsync(CandidateNode candidate, string canonical, GraphNode? keyed, string? sourceNodeId, CancellationToken token)
        {
            if (keyed == null && !candidate.IsNameKnown) return await CreateAsync(candidate, canonical, sourceNodeId, token).ConfigureAwait(false);
            if (keyed != null && (!candidate.IsNameKnown || !ExternalIdentity.IsPlaceholder(keyed)))
            {
                await ApplyAsync(keyed.Id, candidate, canonical, sourceNodeId, token).ConfigureAwait(false);
                return keyed.Id;
            }
            return await MergeNamedAsync(candidate, canonical, keyed, sourceNodeId, token).ConfigureAwait(false);
        }

        /// <summary>Match by name, or fill in the placeholder, or create.</summary>
        private async Task<string> MergeNamedAsync(CandidateNode candidate, string canonical, GraphNode? placeholder, string? sourceNodeId, CancellationToken token)
        {
            string normalized = EntityNameNormalizer.Normalize(canonical);
            if (normalized.Length == 0) normalized = canonical.Trim().ToLowerInvariant();
            using (await EntityResolutionLocks.AcquireAsync(EntityResolutionLocks.EntityKey(_TenantId, _SubjectId, candidate.NodeType, normalized), token).ConfigureAwait(false))
            {
                GraphNode? named = await FindNamedAsync(candidate, canonical, normalized, token).ConfigureAwait(false);
                if (named == null && placeholder == null) return await CreateAsync(candidate, canonical, sourceNodeId, token).ConfigureAwait(false);
                if (named == null) named = placeholder!;
                else if (placeholder != null && !String.Equals(named.Id, placeholder.Id, StringComparison.Ordinal)) await AbsorbAsync(placeholder, named, token).ConfigureAwait(false);
                await ApplyAsync(named.Id, candidate, canonical, sourceNodeId, token).ConfigureAwait(false);
                return named.Id;
            }
        }

        private async Task<GraphNode?> FindNamedAsync(CandidateNode candidate, string canonical, string normalized, CancellationToken token)
        {
            if (!String.IsNullOrEmpty(candidate.ResolvedNodeId))
            {
                GraphNode? resolved = await _Graph.ReadNodeAsync(candidate.ResolvedNodeId!, token).ConfigureAwait(false);
                if (IsUsable(resolved, candidate) && String.Equals(SubgraphMerger.TagOf(resolved!, Ontology.TagSubjectId), _SubjectId, StringComparison.Ordinal)) return resolved;
            }
            GraphNode? exact = await _Graph.FindNodeByCanonicalAsync(candidate.NodeType, canonical, _SubjectId, token).ConfigureAwait(false);
            if (IsUsable(exact, candidate)) return exact;
            if (!_Merger.UseAliases) return null;
            GraphNode? aliased = await _Merger.FindByAliasAsync(candidate.NodeType, _SubjectId, normalized, EntityNameNormalizer.Normalize(candidate.Name), token).ConfigureAwait(false);
            return IsUsable(aliased, candidate) ? aliased : null;
        }

        private static bool IsUsable(GraphNode? node, CandidateNode candidate)
        {
            return node != null && !String.IsNullOrEmpty(node.Id) && !ExternalIdentity.IsPlaceholder(node) && !ExternalIdentity.Conflicts(node, candidate);
        }

        private async Task<string> CreateAsync(CandidateNode candidate, string canonical, string? sourceNodeId, CancellationToken token)
        {
            GraphNode node = SubgraphMerger.BuildNode(candidate, canonical, _TenantId, _SubjectId, _JobId, sourceNodeId);
            node.Tags[Ontology.TagAssertedBy] = Ontology.AssertedByCrawler;
            node.Tags[Ontology.TagStructured] = "true";
            foreach (KeyValuePair<string, string> tag in candidate.Tags) node.Tags[tag.Key] = tag.Value;
            if (ExternalIdentity.IsIdentified(candidate)) node.Tags[ExternalIdentity.TagFor(candidate.KeySpace!, candidate.ExternalId!)] = ExternalIdentity.TagValue;
            if (candidate.IsPrimary) node.Tags[Ontology.TagStructuredJob] = _JobId;
            if (!candidate.IsNameKnown) node.Tags[Ontology.TagPlaceholder] = "true";
            else EntityAliases.Add(node, new string?[] { candidate.Name, canonical });
            GraphNode created = await _Graph.CreateNodeAsync(node, token).ConfigureAwait(false);
            if (!candidate.IsPrimary && !String.IsNullOrEmpty(sourceNodeId)) await _Merger.CreateProvenanceEdgeAsync(created.Id, sourceNodeId!, _JobId, token).ConfigureAwait(false);
            return created.Id;
        }

        /// <summary>Record what the candidate says on an existing node. Only an object's own data changes the name and properties.</summary>
        private async Task ApplyAsync(string nodeId, CandidateNode candidate, string canonical, string? sourceNodeId, CancellationToken token)
        {
            using (await EntityResolutionLocks.AcquireAsync(EntityResolutionLocks.NodeKey(_TenantId, nodeId), token).ConfigureAwait(false))
            {
                GraphNode? node = await _Graph.ReadNodeAsync(nodeId, token).ConfigureAwait(false);
                if (node == null) return;
                Dictionary<string, string> before = new Dictionary<string, string>(node.Tags ?? new Dictionary<string, string>(), StringComparer.Ordinal);
                node.Tags = new Dictionary<string, string>(before, StringComparer.Ordinal);
                string nameBefore = node.Name;
                string? contentBefore = node.Content;

                bool isCurated = node.Tags.ContainsKey(Ontology.TagCurated);
                bool isOwn = String.Equals(SubgraphMerger.TagOf(node, Ontology.TagAssertedBy), Ontology.AssertedByCrawler, StringComparison.Ordinal);
                bool wasPlaceholder = ExternalIdentity.IsPlaceholder(node);
                node.Tags[Ontology.TagStructured] = "true";
                if (ExternalIdentity.IsIdentified(candidate)) node.Tags[ExternalIdentity.TagFor(candidate.KeySpace!, candidate.ExternalId!)] = ExternalIdentity.TagValue;

                if (candidate.IsPrimary)
                {
                    // Properties this object set before and no longer has go away; another object's stay.
                    if (String.Equals(SubgraphMerger.TagOf(node, Ontology.TagSourceKey), Value(candidate, Ontology.TagSourceKey), StringComparison.Ordinal)
                        && String.Equals(SubgraphMerger.TagOf(node, Ontology.TagCrawlPlanId), Value(candidate, Ontology.TagCrawlPlanId), StringComparison.Ordinal))
                    {
                        foreach (string stale in node.Tags.Keys.Where(k => k.StartsWith(Ontology.PropertyTagPrefix, StringComparison.Ordinal)).ToList()) node.Tags.Remove(stale);
                    }
                    foreach (KeyValuePair<string, string> tag in candidate.Tags) node.Tags[tag.Key] = tag.Value;
                    node.Tags[Ontology.TagStructuredJob] = _JobId;
                    if (isOwn)
                    {
                        node.Tags[Ontology.TagAssertedByJob] = _JobId;
                        if (!String.IsNullOrEmpty(sourceNodeId)) node.Tags[Ontology.TagSourceId] = sourceNodeId!;
                        if (!isCurated && candidate.Content != null) node.Content = candidate.Content;
                    }
                }
                if (candidate.IsNameKnown)
                {
                    if (isOwn && !isCurated && (wasPlaceholder || candidate.IsPrimary) && !String.Equals(node.Name, candidate.Name, StringComparison.Ordinal))
                    {
                        string oldName = node.Name;
                        node.Name = candidate.Name;
                        node.CanonicalName = canonical;
                        node.Tags[Ontology.TagCanonicalName] = canonical;
                        if (!wasPlaceholder) EntityAliases.Add(node, new string?[] { oldName });
                    }
                    node.Tags.Remove(Ontology.TagPlaceholder);
                    EntityAliases.Add(node, new string?[] { candidate.Name, canonical });
                }

                bool isChanged = !String.Equals(nameBefore, node.Name, StringComparison.Ordinal) || !String.Equals(contentBefore, node.Content, StringComparison.Ordinal)
                    || before.Count != node.Tags.Count
                    || node.Tags.Any(t => !before.TryGetValue(t.Key, out string? old) || !String.Equals(old, t.Value, StringComparison.Ordinal));
                if (isChanged) await _Graph.UpdateNodeAsync(node, token).ConfigureAwait(false);
            }
        }

        /// <summary>Move a placeholder's relationships and keys to the node it turned out to be, and remove it.</summary>
        private async Task AbsorbAsync(GraphNode placeholder, GraphNode target, CancellationToken token)
        {
            using (await EntityResolutionLocks.AcquireAsync(EntityResolutionLocks.NodeKey(_TenantId, target.Id), token).ConfigureAwait(false))
            {
                GraphNode? fresh = await _Graph.ReadNodeAsync(target.Id, token).ConfigureAwait(false);
                if (fresh == null) return;
                ExternalIdentity.Inherit(fresh, placeholder);
                await _Graph.UpdateNodeAsync(fresh, token).ConfigureAwait(false);
            }
            foreach (GraphEdge edge in await _Graph.GetEdgesAsync(placeholder.Id, token).ConfigureAwait(false))
            {
                GraphEdge moved = new GraphEdge
                {
                    EdgeType = edge.EdgeType,
                    FromNodeId = String.Equals(edge.FromNodeId, placeholder.Id, StringComparison.Ordinal) ? target.Id : edge.FromNodeId,
                    ToNodeId = String.Equals(edge.ToNodeId, placeholder.Id, StringComparison.Ordinal) ? target.Id : edge.ToNodeId,
                    Tags = new Dictionary<string, string>(edge.Tags ?? new Dictionary<string, string>(), StringComparer.Ordinal)
                };
                if (String.Equals(moved.FromNodeId, moved.ToNodeId, StringComparison.Ordinal)) continue;
                await _Graph.CreateEdgeAsync(moved, token).ConfigureAwait(false);
            }
            await _Graph.DeleteNodeAsync(placeholder.Id, token).ConfigureAwait(false);
        }

        private async Task<bool> IsDerivedFromAsync(string nodeId, string sourceNodeId, CancellationToken token)
        {
            List<GraphEdge> edges = await _Graph.GetEdgesAsync(sourceNodeId, token).ConfigureAwait(false);
            return edges.Any(e => String.Equals(e.FromNodeId, nodeId, StringComparison.Ordinal) && String.Equals(e.EdgeType, Ontology.EdgeDerivedFromSource, StringComparison.Ordinal));
        }

        private static string? Value(CandidateNode candidate, string key)
        {
            return candidate.Tags.TryGetValue(key, out string? value) ? value : null;
        }

        #endregion
    }
}
