namespace Pneuma.Core.Graph
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Graph.Curation;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Ingestion.Models;
    using Pneuma.Core.Integrations.Abstractions;
    using Pneuma.Core.Responses;

    /// <summary>
    /// Read side of the graph explorer: lists and counts a subject's nodes, loads the neighborhood of a node, finds the
    /// shortest path between two nodes, and shows where a node came from. Every read is bounded.
    /// </summary>
    public class GraphExplorerService
    {
        #region Public-Members

        /// <summary>Deepest neighborhood the explorer loads.</summary>
        public const int MaxDepth = 3;

        /// <summary>Most nodes in a loaded neighborhood.</summary>
        public const int MaxSubgraphNodes = 300;

        /// <summary>Most edges in a loaded neighborhood.</summary>
        public const int MaxSubgraphEdges = 1000;

        /// <summary>Longest path searched for.</summary>
        public const int MaxPathDepth = 6;

        #endregion

        #region Private-Members

        private const int _MaxSources = 10;
        private const int _MaxExcerpts = 5;
        private const int _ExcerptRadius = 280;
        private readonly DatabaseDriverBase _Db;
        private readonly IGraphRepositoryFactory _GraphFactory;
        private readonly GraphSettings _Settings;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the service.</summary>
        /// <param name="db">Database driver.</param>
        /// <param name="graphFactory">Per-tenant graph repository factory.</param>
        /// <param name="settings">Explorer limits.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public GraphExplorerService(DatabaseDriverBase db, IGraphRepositoryFactory graphFactory, GraphSettings settings)
        {
            _Db = db ?? throw new ArgumentNullException(nameof(db));
            _GraphFactory = graphFactory ?? throw new ArgumentNullException(nameof(graphFactory));
            _Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        #endregion

        #region Public-Methods

        /// <summary>List a page of a subject's nodes, sorted by name.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="nodeType">Optional node type filter.</param>
        /// <param name="search">Optional case-insensitive text matched against the name and canonical name.</param>
        /// <param name="includeSystem">Whether to include Source, Cell, Chunk, and CommunitySummary nodes.</param>
        /// <param name="skip">Nodes to skip.</param>
        /// <param name="maxResults">Page size (1 to 1000).</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The page.</returns>
        public async Task<EnumerationResult<GraphNode>> EnumerateNodesAsync(
            string tenantId,
            string subjectId,
            string? nodeType,
            string? search,
            bool includeSystem,
            int skip,
            int maxResults,
            CancellationToken token = default)
        {
            int page = Math.Clamp(maxResults, 1, 1000);
            int offset = Math.Max(0, skip);
            List<GraphNode> nodes = await ReadSubjectNodesAsync(tenantId, subjectId, nodeType, token).ConfigureAwait(false);

            IEnumerable<GraphNode> filtered = nodes;
            if (!includeSystem) filtered = filtered.Where(n => !GraphCurationService.SystemNodeTypes.Contains(n.NodeType ?? String.Empty));
            if (!String.IsNullOrWhiteSpace(search))
            {
                string needle = search!.Trim();
                filtered = filtered.Where(n => (n.Name ?? String.Empty).IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0
                    || (n.CanonicalName ?? String.Empty).IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            List<GraphNode> ordered = filtered
                .OrderBy(n => n.Name ?? String.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(n => n.Id, StringComparer.Ordinal)
                .ToList();
            List<GraphNode> items = ordered.Skip(offset).Take(page).ToList();
            long remaining = Math.Max(0, ordered.Count - offset - items.Count);

            return new EnumerationResult<GraphNode>
            {
                Success = true,
                MaxResults = page,
                Skip = offset,
                TotalRecords = ordered.Count,
                RecordsRemaining = remaining,
                EndOfResults = remaining == 0,
                Objects = items
            };
        }

        /// <summary>Count a subject's nodes by type.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The type summary.</returns>
        public async Task<GraphTypeSummary> GetTypesAsync(string tenantId, string subjectId, CancellationToken token = default)
        {
            List<GraphNode> nodes = await ReadSubjectNodesAsync(tenantId, subjectId, null, token).ConfigureAwait(false);
            GraphTypeSummary summary = new GraphTypeSummary
            {
                SubjectId = subjectId,
                Truncated = nodes.Count >= _Settings.MaxEnumerateNodes
            };
            summary.NodeTypes = nodes
                .GroupBy(n => String.IsNullOrEmpty(n.NodeType) ? "(none)" : n.NodeType, StringComparer.Ordinal)
                .Select(g => new GraphTypeCount { Type = g.Key, Count = g.Count() })
                .OrderByDescending(t => t.Count)
                .ThenBy(t => t.Type, StringComparer.Ordinal)
                .ToList();
            return summary;
        }

        /// <summary>Read one node.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="nodeId">Node identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The node, or null when not found.</returns>
        public async Task<GraphNode?> ReadNodeAsync(string tenantId, string nodeId, CancellationToken token = default)
        {
            if (String.IsNullOrWhiteSpace(nodeId)) return null;
            IGraphRepository graph = await _GraphFactory.ForTenantAsync(tenantId, token).ConfigureAwait(false);
            return await graph.ReadNodeAsync(nodeId, token).ConfigureAwait(false);
        }

        /// <summary>
        /// Read a node's adjacent nodes. With <paramref name="asOf"/>, only neighbors joined by a relationship valid at some
        /// point during that period are returned.
        /// </summary>
        /// <param name="graph">The tenant's graph.</param>
        /// <param name="nodeId">Node identifier.</param>
        /// <param name="asOf">The period, or null for every neighbor.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The neighbors.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="graph"/> is null.</exception>
        public static async Task<List<GraphNode>> ReadNeighborsAsync(IGraphRepository graph, string nodeId, TemporalPeriod? asOf, CancellationToken token = default)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            List<GraphNode> neighbors = await graph.GetNeighborsAsync(nodeId, token).ConfigureAwait(false);
            if (asOf == null) return neighbors;

            List<GraphEdge> valid = TemporalPeriod.Filter(await graph.GetEdgesAsync(nodeId, token).ConfigureAwait(false), asOf);
            HashSet<string> joined = new HashSet<string>(StringComparer.Ordinal);
            foreach (GraphEdge edge in valid)
            {
                joined.Add(String.Equals(edge.FromNodeId, nodeId, StringComparison.Ordinal) ? edge.ToNodeId : edge.FromNodeId);
            }
            return neighbors.Where(n => joined.Contains(n.Id)).ToList();
        }

        /// <summary>Load the neighborhood around a node.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="nodeId">Node identifier.</param>
        /// <param name="depth">Hops to follow (1 to 3).</param>
        /// <param name="maxNodes">Most nodes (1 to 300).</param>
        /// <param name="maxEdges">Most edges (1 to 1000).</param>
        /// <param name="token">Cancellation token.</param>
        /// <param name="asOf">
        /// When set, only relationships valid at some point during this period are kept, and nodes the start can no longer
        /// reach through them are dropped.
        /// </param>
        /// <returns>The nodes and edges.</returns>
        public async Task<GraphSubgraph> GetSubgraphAsync(string tenantId, string nodeId, int depth, int maxNodes, int maxEdges, CancellationToken token = default, TemporalPeriod? asOf = null)
        {
            IGraphRepository graph = await _GraphFactory.ForTenantAsync(tenantId, token).ConfigureAwait(false);
            GraphSubgraph subgraph = await graph.GetSubgraphAsync(
                nodeId,
                Math.Clamp(depth, 1, MaxDepth),
                Math.Clamp(maxNodes, 1, MaxSubgraphNodes),
                Math.Clamp(maxEdges, 1, MaxSubgraphEdges),
                token).ConfigureAwait(false);

            // Keep the neighborhood within the subject of the starting node.
            GraphNode? origin = subgraph.Nodes.FirstOrDefault(n => String.Equals(n.Id, nodeId, StringComparison.Ordinal));
            string? subjectId = origin != null ? SubjectOf(origin) : null;
            if (subjectId != null)
            {
                subgraph.Nodes = subgraph.Nodes.Where(n => SubjectOf(n) == null || String.Equals(SubjectOf(n), subjectId, StringComparison.Ordinal)).ToList();
                HashSet<string> kept = new HashSet<string>(subgraph.Nodes.Select(n => n.Id), StringComparer.Ordinal);
                subgraph.Edges = subgraph.Edges.Where(e => kept.Contains(e.FromNodeId) && kept.Contains(e.ToNodeId)).ToList();
            }

            if (asOf != null)
            {
                subgraph.Edges = TemporalPeriod.Filter(subgraph.Edges, asOf);
                HashSet<string> reached = Reachable(nodeId, subgraph.Edges);
                subgraph.Nodes = subgraph.Nodes.Where(n => reached.Contains(n.Id)).ToList();
                subgraph.Edges = subgraph.Edges.Where(e => reached.Contains(e.FromNodeId) && reached.Contains(e.ToNodeId)).ToList();
            }
            return subgraph;
        }

        /// <summary>Find the shortest path between two nodes, ignoring edge direction.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="fromNodeId">Start node.</param>
        /// <param name="toNodeId">End node.</param>
        /// <param name="maxDepth">Longest path to look for (1 to 6).</param>
        /// <param name="token">Cancellation token.</param>
        /// <param name="asOf">When set, only relationships valid at some point during this period are followed.</param>
        /// <returns>The path, or Found=false.</returns>
        public async Task<GraphPathResult> FindPathAsync(string tenantId, string fromNodeId, string toNodeId, int maxDepth, CancellationToken token = default, TemporalPeriod? asOf = null)
        {
            IGraphRepository graph = await _GraphFactory.ForTenantAsync(tenantId, token).ConfigureAwait(false);
            GraphPathResult result = new GraphPathResult();
            GraphNode? start = await graph.ReadNodeAsync(fromNodeId, token).ConfigureAwait(false);
            GraphNode? end = await graph.ReadNodeAsync(toNodeId, token).ConfigureAwait(false);
            if (start == null || end == null) return result;

            int depthLimit = Math.Clamp(maxDepth, 1, MaxPathDepth);
            Dictionary<string, GraphEdge?> viaEdge = new Dictionary<string, GraphEdge?>(StringComparer.Ordinal) { { start.Id, null } };
            Dictionary<string, string> parent = new Dictionary<string, string>(StringComparer.Ordinal);
            Queue<KeyValuePair<string, int>> queue = new Queue<KeyValuePair<string, int>>();
            queue.Enqueue(new KeyValuePair<string, int>(start.Id, 0));
            bool found = String.Equals(start.Id, end.Id, StringComparison.Ordinal);

            while (!found && queue.Count > 0 && result.Visited < _Settings.MaxPathVisited)
            {
                token.ThrowIfCancellationRequested();
                KeyValuePair<string, int> current = queue.Dequeue();
                result.Visited++;
                if (current.Value >= depthLimit) continue;

                List<GraphEdge> edges = TemporalPeriod.Filter(await graph.GetEdgesAsync(current.Key, token).ConfigureAwait(false), asOf);
                foreach (GraphEdge edge in edges)
                {
                    string other = String.Equals(edge.FromNodeId, current.Key, StringComparison.Ordinal) ? edge.ToNodeId : edge.FromNodeId;
                    if (String.IsNullOrEmpty(other) || viaEdge.ContainsKey(other)) continue;
                    viaEdge[other] = edge;
                    parent[other] = current.Key;
                    if (String.Equals(other, end.Id, StringComparison.Ordinal))
                    {
                        found = true;
                        break;
                    }
                    queue.Enqueue(new KeyValuePair<string, int>(other, current.Value + 1));
                }
            }

            if (!found) return result;

            List<string> ids = new List<string>();
            string cursor = end.Id;
            ids.Add(cursor);
            while (parent.TryGetValue(cursor, out string? previous))
            {
                GraphEdge? edge = viaEdge[cursor];
                if (edge != null) result.Edges.Insert(0, edge);
                cursor = previous;
                ids.Insert(0, cursor);
            }

            foreach (string id in ids)
            {
                GraphNode? node = String.Equals(id, start.Id, StringComparison.Ordinal) ? start
                    : String.Equals(id, end.Id, StringComparison.Ordinal) ? end
                    : await graph.ReadNodeAsync(id, token).ConfigureAwait(false);
                if (node != null) result.Nodes.Add(node);
            }
            result.Found = true;
            return result;
        }

        /// <summary>Where a node came from: its sources, and passages of those sources that mention it.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="nodeId">Node identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The provenance, or null when the node is not found.</returns>
        public async Task<GraphNodeProvenance?> GetProvenanceAsync(string tenantId, string nodeId, CancellationToken token = default)
        {
            IGraphRepository graph = await _GraphFactory.ForTenantAsync(tenantId, token).ConfigureAwait(false);
            GraphNode? node = await graph.ReadNodeAsync(nodeId, token).ConfigureAwait(false);
            if (node == null) return null;

            GraphNodeProvenance provenance = new GraphNodeProvenance
            {
                NodeId = node.Id,
                Curated = node.Tags != null && node.Tags.TryGetValue(Ontology.TagCurated, out string? curated) && String.Equals(curated, Ontology.CuratedTrue, StringComparison.OrdinalIgnoreCase)
            };

            List<string> sourceIds = new List<string>();
            if (String.Equals(node.NodeType, Ontology.NodeSource, StringComparison.Ordinal))
            {
                sourceIds.Add(node.Id);
            }
            else
            {
                if (node.Tags != null && node.Tags.TryGetValue(Ontology.TagSourceId, out string? tagged) && !String.IsNullOrEmpty(tagged)) sourceIds.Add(tagged);
                List<GraphEdge> edges = await graph.GetEdgesAsync(node.Id, token).ConfigureAwait(false);
                foreach (GraphEdge edge in edges.Where(e => String.Equals(e.EdgeType, Ontology.EdgeDerivedFromSource, StringComparison.Ordinal)))
                {
                    string other = String.Equals(edge.FromNodeId, node.Id, StringComparison.Ordinal) ? edge.ToNodeId : edge.FromNodeId;
                    if (!sourceIds.Contains(other, StringComparer.Ordinal)) sourceIds.Add(other);
                }
            }

            foreach (string sourceId in sourceIds.Take(_MaxSources))
            {
                GraphNode? source = String.Equals(sourceId, node.Id, StringComparison.Ordinal) ? node : await graph.ReadNodeAsync(sourceId, token).ConfigureAwait(false);
                if (source == null) continue;
                GraphProvenanceSource entry = new GraphProvenanceSource
                {
                    NodeId = source.Id,
                    Name = source.Name ?? String.Empty,
                    Url = source.CanonicalName ?? source.Name
                };
                if (source.Tags != null)
                {
                    if (source.Tags.TryGetValue(Ontology.TagSha256, out string? sha)) entry.Sha256 = sha;
                    if (source.Tags.TryGetValue(Ontology.TagAssertedByJob, out string? jobId) && !String.IsNullOrEmpty(jobId))
                    {
                        entry.JobId = jobId;
                        IngestionJob? job = await _Db.IngestionJobs.ReadAsync(tenantId, jobId, token).ConfigureAwait(false);
                        if (job != null)
                        {
                            entry.LinkId = job.LinkId;
                            entry.Url = job.SourceUrl;
                        }
                    }
                }
                provenance.Sources.Add(entry);
            }

            if (!String.Equals(node.NodeType, Ontology.NodeSource, StringComparison.Ordinal) && !String.IsNullOrWhiteSpace(node.Name))
            {
                foreach (GraphProvenanceSource source in provenance.Sources.Take(3))
                {
                    if (provenance.Excerpts.Count >= _MaxExcerpts) break;
                    List<GraphNode> neighbors = await graph.GetNeighborsAsync(source.NodeId, token).ConfigureAwait(false);
                    foreach (GraphNode cell in neighbors.Where(n => String.Equals(n.NodeType, Ontology.NodeCell, StringComparison.Ordinal)))
                    {
                        if (provenance.Excerpts.Count >= _MaxExcerpts) break;
                        string? text = Excerpt(cell.Content, node.Name);
                        if (text == null) continue;
                        provenance.Excerpts.Add(new GraphProvenanceExcerpt { NodeId = cell.Id, SourceNodeId = source.NodeId, Text = text });
                    }
                }
            }

            return provenance;
        }

        #endregion

        #region Private-Methods

        private async Task<List<GraphNode>> ReadSubjectNodesAsync(string tenantId, string subjectId, string? nodeType, CancellationToken token)
        {
            IGraphRepository graph = await _GraphFactory.ForTenantAsync(tenantId, token).ConfigureAwait(false);
            Dictionary<string, string> tags = new Dictionary<string, string> { { Ontology.TagSubjectId, subjectId } };
            if (!String.IsNullOrWhiteSpace(nodeType)) tags[Ontology.TagNodeType] = nodeType!.Trim();
            return await graph.SearchNodesByTagsAsync(tags, _Settings.MaxEnumerateNodes, token).ConfigureAwait(false);
        }

        private static HashSet<string> Reachable(string startId, List<GraphEdge> edges)
        {
            Dictionary<string, List<string>> adjacent = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (GraphEdge edge in edges)
            {
                Link(adjacent, edge.FromNodeId, edge.ToNodeId);
                Link(adjacent, edge.ToNodeId, edge.FromNodeId);
            }
            HashSet<string> reached = new HashSet<string>(StringComparer.Ordinal) { startId };
            Queue<string> queue = new Queue<string>();
            queue.Enqueue(startId);
            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                List<string>? next;
                if (!adjacent.TryGetValue(current, out next)) continue;
                foreach (string id in next)
                {
                    if (reached.Add(id)) queue.Enqueue(id);
                }
            }
            return reached;
        }

        private static void Link(Dictionary<string, List<string>> adjacent, string from, string to)
        {
            List<string>? list;
            if (!adjacent.TryGetValue(from, out list))
            {
                list = new List<string>();
                adjacent[from] = list;
            }
            list.Add(to);
        }

        private static string? SubjectOf(GraphNode node)
        {
            if (node.Tags == null) return null;
            return node.Tags.TryGetValue(Ontology.TagSubjectId, out string? subject) && !String.IsNullOrEmpty(subject) ? subject : null;
        }

        private static string? Excerpt(string? content, string name)
        {
            if (String.IsNullOrWhiteSpace(content)) return null;
            int at = content!.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return null;
            int start = Math.Max(0, at - _ExcerptRadius);
            int end = Math.Min(content.Length, at + name.Length + _ExcerptRadius);
            string text = content.Substring(start, end - start).Trim();
            if (start > 0) text = "…" + text;
            if (end < content.Length) text += "…";
            return text;
        }

        #endregion
    }
}
