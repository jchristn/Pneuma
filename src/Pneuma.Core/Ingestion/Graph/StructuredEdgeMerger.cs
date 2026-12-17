namespace Pneuma.Core.Ingestion.Graph
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Graph.Resolution;
    using Pneuma.Core.Integrations.Abstractions;

    /// <summary>
    /// Writes relationships that come from structured data. Each belongs to one assertion (a row and a mapped relationship),
    /// so re-ingesting the row updates its edge, dates included, instead of counting as another source agreeing.
    /// </summary>
    internal class StructuredEdgeMerger
    {
        #region Private-Members

        private readonly IGraphRepository _Graph;
        private readonly SubgraphMerger _Merger;
        private readonly string _JobId;

        #endregion

        #region Constructors-and-Factories

        internal StructuredEdgeMerger(IGraphRepository graph, SubgraphMerger merger, string jobId)
        {
            _Graph = graph;
            _Merger = merger;
            _JobId = jobId;
        }

        #endregion

        #region Public-Methods

        /// <summary>Create or refresh the edge of one assertion.</summary>
        /// <param name="candidate">The relationship, with its dates normalized.</param>
        /// <param name="fromId">Source node.</param>
        /// <param name="toId">Target node.</param>
        /// <param name="sourceNodeId">The job's Source node, or null.</param>
        /// <param name="oneAtATime">True when a newer relationship of this type closes the older one.</param>
        /// <param name="result">The counts to add to.</param>
        /// <param name="token">Cancellation token.</param>
        internal async Task AssertAsync(CandidateEdge candidate, string fromId, string toId, string? sourceNodeId, bool oneAtATime, EdgeConsolidationResult result, CancellationToken token)
        {
            if (String.Equals(fromId, toId, StringComparison.Ordinal)) return;
            if (!candidate.IsShared)
            {
                await ApplyAsync(candidate, fromId, toId, sourceNodeId, oneAtATime, result, token).ConfigureAwait(false);
                return;
            }
            // Objects ingested at the same time assert the same relationship; one of them creates it.
            using (await EntityResolutionLocks.AcquireAsync("assertion|" + candidate.AssertionKey, token).ConfigureAwait(false))
            {
                foreach (GraphEdge other in await _Graph.GetEdgesAsync(toId, token).ConfigureAwait(false))
                {
                    // The node was moved: it has one place at a time.
                    if (String.Equals(other.ToNodeId, toId, StringComparison.Ordinal) && !String.Equals(other.FromNodeId, fromId, StringComparison.Ordinal)
                        && other.Tags.TryGetValue(Ontology.TagAssertionKey, out string? key) && String.Equals(key, candidate.AssertionKey, StringComparison.Ordinal)
                        && !SubgraphMerger.IsCurated(other))
                        await _Graph.DeleteEdgeAsync(other.Id, token).ConfigureAwait(false);
                }
                await ApplyAsync(candidate, fromId, toId, sourceNodeId, oneAtATime, result, token).ConfigureAwait(false);
            }
        }

        #endregion

        #region Private-Methods

        private async Task ApplyAsync(CandidateEdge candidate, string fromId, string toId, string? sourceNodeId, bool oneAtATime, EdgeConsolidationResult result, CancellationToken token)
        {
            List<GraphEdge> edges = await _Graph.GetEdgesAsync(fromId, token).ConfigureAwait(false);
            GraphEdge? edge = edges.FirstOrDefault(e => String.Equals(e.ToNodeId, toId, StringComparison.Ordinal)
                && String.Equals(e.FromNodeId, fromId, StringComparison.Ordinal)
                && String.Equals(e.EdgeType, candidate.EdgeType, StringComparison.Ordinal)
                && e.Tags.TryGetValue(Ontology.TagAssertionKey, out string? key) && String.Equals(key, candidate.AssertionKey, StringComparison.Ordinal));
            bool isNew = edge == null;
            if (edge == null)
            {
                edge = new GraphEdge { EdgeType = candidate.EdgeType, FromNodeId = fromId, ToNodeId = toId };
                edge.Tags[Ontology.TagObservedUtc] = _Merger.UtcNow().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
                edge.Tags[Ontology.TagCorroborationCount] = "1";
            }

            foreach (KeyValuePair<string, string> tag in candidate.Tags) edge.Tags[tag.Key] = tag.Value;
            edge.Tags[Ontology.TagAssertionKey] = candidate.AssertionKey!;
            if (candidate.IsShared) edge.Tags[Ontology.TagAssertionShared] = "true";
            edge.Tags[Ontology.TagAssertedBy] = Ontology.AssertedByCrawler;
            edge.Tags[Ontology.TagAssertedByJob] = _JobId;
            if (!String.IsNullOrEmpty(sourceNodeId)) edge.Tags[Ontology.TagSourceId] = sourceNodeId!;
            if (isNew || !SubgraphMerger.IsCurated(edge))
            {
                double confidence = Math.Clamp(candidate.Confidence, 0.0, 1.0);
                edge.Tags[Ontology.TagConfidence] = confidence.ToString("F3", CultureInfo.InvariantCulture);
                edge.Tags[Ontology.TagWeight] = confidence.ToString("F4", CultureInfo.InvariantCulture);
                // The row is the authority on the period; a period closed by a newer relationship is worked out again below.
                SetOrRemove(edge, Ontology.TagValidFrom, candidate.ValidFrom);
                SetOrRemove(edge, Ontology.TagValidTo, candidate.ValidTo);
                edge.Tags.Remove(Ontology.TagSupersededBy);
            }

            if (isNew)
            {
                edge = await _Graph.CreateEdgeAsync(edge, token).ConfigureAwait(false);
                if (String.IsNullOrEmpty(edge.Id)) return;
                result.CreatedCount++;
            }
            else
            {
                await _Graph.UpdateEdgeAsync(edge, token).ConfigureAwait(false);
                result.ConsolidatedCount++;
            }
            if (!result.EdgeIds.Contains(edge.Id)) result.EdgeIds.Add(edge.Id);
            if (oneAtATime) result.SupersededCount += await _Merger.SupersedeAsync(edge, token).ConfigureAwait(false);
        }

        private static void SetOrRemove(GraphEdge edge, string key, string? value)
        {
            if (String.IsNullOrEmpty(value)) edge.Tags.Remove(key);
            else edge.Tags[key] = value!;
        }

        #endregion
    }
}
