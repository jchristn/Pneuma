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
    /// Takes back what a job asserted from structured data. Several rows and documents may share a node (a department every
    /// employee row refers to), so a node is deleted only when nothing else in the graph still relies on it; otherwise it
    /// passes to a job that does, without the properties this job gave it.
    /// </summary>
    public class StructuredFactReleaser
    {
        #region Private-Members

        private const int _MaxElements = 10000;

        private static readonly string[] _ProvenanceTags = { Ontology.TagStructuredJob, Ontology.TagCrawlPlanId, Ontology.TagSourceObject, Ontology.TagSourceKey };

        private readonly IGraphRepository _Graph;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="graph">The tenant's graph repository.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="graph"/> is null.</exception>
        public StructuredFactReleaser(IGraphRepository graph)
        {
            _Graph = graph ?? throw new ArgumentNullException(nameof(graph));
        }

        #endregion

        #region Public-Methods

        /// <summary>Remove or hand over everything a job asserted from structured data.</summary>
        /// <param name="jobId">The job.</param>
        /// <param name="replacementJobId">
        /// The job that re-ingested the same object, or null when the object is gone. Relationships a newer one closed are
        /// history and pass to the replacement; without one they are removed.
        /// </param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The number of nodes and relationships removed.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="jobId"/> is null or empty.</exception>
        public async Task<int> ReleaseAsync(string jobId, string? replacementJobId, CancellationToken token)
        {
            if (String.IsNullOrEmpty(jobId)) throw new ArgumentNullException(nameof(jobId));
            int removed = 0;

            List<GraphEdge> edges = await _Graph.SearchEdgesByTagsAsync(new Dictionary<string, string>
            {
                { Ontology.TagAssertedByJob, jobId },
                { Ontology.TagAssertedBy, Ontology.AssertedByCrawler }
            }, _MaxElements, token).ConfigureAwait(false);
            foreach (GraphEdge edge in edges)
            {
                if (SubgraphMerger.IsCurated(edge) || edge.Tags.ContainsKey(Ontology.TagAssertionShared)) continue;
                if (replacementJobId != null && edge.Tags.ContainsKey(Ontology.TagSupersededBy))
                {
                    edge.Tags[Ontology.TagAssertedByJob] = replacementJobId;
                    await _Graph.UpdateEdgeAsync(edge, token).ConfigureAwait(false);
                    continue;
                }
                await _Graph.DeleteEdgeAsync(edge.Id, token).ConfigureAwait(false);
                removed++;
            }

            removed += await ReleaseSharedAsync(edges.Where(e => !SubgraphMerger.IsCurated(e) && e.Tags.ContainsKey(Ontology.TagAssertionShared)).ToList(), jobId, token).ConfigureAwait(false);

            Dictionary<string, GraphNode> nodes = new Dictionary<string, GraphNode>(StringComparer.Ordinal);
            foreach (GraphNode node in await _Graph.SearchNodesByTagsAsync(new Dictionary<string, string>
            {
                { Ontology.TagStructured, "true" },
                { Ontology.TagAssertedByJob, jobId }
            }, _MaxElements, token).ConfigureAwait(false)) nodes[node.Id] = node;
            foreach (GraphNode node in await _Graph.SearchNodesByTagsAsync(new Dictionary<string, string>
            {
                { Ontology.TagStructuredJob, jobId }
            }, _MaxElements, token).ConfigureAwait(false)) nodes[node.Id] = node;
            foreach (GraphNode node in nodes.Values)
            {
                if (await ReleaseNodeAsync(node, jobId, token).ConfigureAwait(false)) removed++;
            }
            return removed;
        }

        #endregion

        #region Private-Methods

        /// <summary>
        /// A shared relationship passes to another job that still uses the node it points at, and goes when there is none.
        /// Passing one on can keep the one above it, so this repeats until nothing more is passed on.
        /// </summary>
        private async Task<int> ReleaseSharedAsync(List<GraphEdge> shared, string jobId, CancellationToken token)
        {
            bool passedOn = true;
            while (passedOn && shared.Count > 0)
            {
                passedOn = false;
                foreach (GraphEdge edge in shared.ToList())
                {
                    GraphEdge? user = (await _Graph.GetEdgesAsync(edge.ToNodeId, token).ConfigureAwait(false)).FirstOrDefault(e =>
                        String.Equals(e.FromNodeId, edge.ToNodeId, StringComparison.Ordinal) && e.Tags.ContainsKey(Ontology.TagAssertionKey)
                        && e.Tags.TryGetValue(Ontology.TagAssertedByJob, out string? by) && !String.Equals(by, jobId, StringComparison.Ordinal));
                    if (user == null) continue;
                    edge.Tags[Ontology.TagAssertedByJob] = user.Tags[Ontology.TagAssertedByJob];
                    await _Graph.UpdateEdgeAsync(edge, token).ConfigureAwait(false);
                    shared.Remove(edge);
                    passedOn = true;
                }
            }
            foreach (GraphEdge edge in shared) await _Graph.DeleteEdgeAsync(edge.Id, token).ConfigureAwait(false);
            return shared.Count;
        }

        /// <summary>Release one node.</summary>
        /// <returns>True when the node was deleted.</returns>
        private async Task<bool> ReleaseNodeAsync(GraphNode node, string jobId, CancellationToken token)
        {
            List<GraphEdge> support = (await _Graph.GetEdgesAsync(node.Id, token).ConfigureAwait(false))
                .Where(e => e.Tags.TryGetValue(Ontology.TagAssertedByJob, out string? by) && !String.IsNullOrEmpty(by) && !String.Equals(by, jobId, StringComparison.Ordinal))
                .OrderByDescending(e => String.Equals(e.EdgeType, Ontology.EdgeDerivedFromSource, StringComparison.Ordinal))
                .ToList();
            string? structuredJob = SubgraphMerger.TagOf(node, Ontology.TagStructuredJob);

            if (String.Equals(SubgraphMerger.TagOf(node, Ontology.TagAssertedByJob), jobId, StringComparison.Ordinal))
            {
                if (structuredJob != null && !String.Equals(structuredJob, jobId, StringComparison.Ordinal))
                {
                    node.Tags[Ontology.TagAssertedByJob] = structuredJob;
                }
                else if (support.Count > 0)
                {
                    node.Tags[Ontology.TagAssertedByJob] = support[0].Tags[Ontology.TagAssertedByJob];
                    if (support[0].Tags.TryGetValue(Ontology.TagSourceId, out string? source)) node.Tags[Ontology.TagSourceId] = source;
                    else if (String.Equals(support[0].EdgeType, Ontology.EdgeDerivedFromSource, StringComparison.Ordinal)) node.Tags[Ontology.TagSourceId] = support[0].ToNodeId;
                }
                else if (!node.Tags.ContainsKey(Ontology.TagCurated))
                {
                    await _Graph.DeleteNodeAsync(node.Id, token).ConfigureAwait(false);
                    return true;
                }
            }

            if (String.Equals(structuredJob, jobId, StringComparison.Ordinal))
            {
                foreach (string key in node.Tags.Keys.Where(k => k.StartsWith(Ontology.PropertyTagPrefix, StringComparison.Ordinal) || _ProvenanceTags.Contains(k)).ToList()) node.Tags.Remove(key);
                // Its key stays while other rows still refer to it by that key.
                if (!support.Any(e => e.Tags.ContainsKey(Ontology.TagAssertionKey)))
                {
                    foreach (string key in node.Tags.Keys.Where(k => ExternalIdentity.IsIdentityTag(k)).ToList()) node.Tags.Remove(key);
                }
            }
            await _Graph.UpdateNodeAsync(node, token).ConfigureAwait(false);
            return false;
        }

        #endregion
    }
}
