namespace Pneuma.Core.Integrations.Implementations
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Integrations.Abstractions;
    using Pneuma.Core.Integrations.Interfaces;
    using Pneuma.Core.Observability;
    using Pneuma.Core.Serialization;

    /// <summary>
    /// HTTP client for the LiteGraph knowledge-graph store. Paths embed the tenant and graph GUIDs;
    /// node and edge JSON fields are PascalCase. Read/search operations used for entity resolution
    /// are best-effort and swallow errors.
    /// </summary>
    public class LiteGraphClient : IntegrationClientBase, ILiteGraphClient, IServiceProbe
    {
        #region Private-Members

        // LiteGraph deserializes request bodies case-sensitively and expects PascalCase (Name, Labels,
        // Tags, Data, From, To). Serialize WITHOUT the global camelCase policy, otherwise LiteGraph
        // ignores the fields and stores blank graphs/nodes/edges.
        private static readonly JsonSerializerOptions _RequestJson = new JsonSerializerOptions
        {
            PropertyNamingPolicy = null,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        // Bounded concurrency for bulk node/edge deletion during cascade cleanup.
        private const int _MaxDeleteConcurrency = 8;

        // LiteGraph excludes a node's Data (and, in practice, Labels/Tags) from reads unless these include
        // flags are set. Appended to node GET/neighbor reads so nodes round-trip their full structure.
        private const string _NodeReadQuery = "?incldata=true&inclsub=true";

        // LiteGraph's Postgres/SQLite schema length-limits several columns we write. Node/edge Name is
        // varchar(128); a label and a tag key are varchar(256). Data and tag VALUES are TEXT (unbounded), so
        // full content and the canonical-name tag (used for entity resolution) are never truncated. We clamp
        // on our side so an over-long LLM-produced entity name or relationship type can't fail a create.
        private const int _MaxNameLength = 128;
        private const int _MaxLabelLength = 256;
        private const int _MaxTagKeyLength = 256;

        private readonly string _BaseUrl;
        private readonly string? _BearerToken;
        private readonly string _TenantGuid;
        private readonly SemaphoreSlim _GraphLock = new SemaphoreSlim(1, 1);

        private string _GraphGuid;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Initialize a new LiteGraph client.</summary>
        /// <param name="baseUrl">Base URL of the LiteGraph service.</param>
        /// <param name="bearerToken">Optional bearer token; authentication is applied only when non-empty.</param>
        /// <param name="tenantGuid">Tenant GUID embedded in all paths.</param>
        /// <param name="graphGuid">Optional graph GUID; resolved via <see cref="EnsureGraphAsync"/> when null/empty.</param>
        /// <param name="timeoutMilliseconds">Per-attempt timeout in ms.</param>
        /// <param name="maxConcurrentRequests">Max concurrent requests to this service.</param>
        /// <param name="retryCount">Retry count for transient failures on reads.</param>
        /// <param name="retryDelayMilliseconds">Delay between retries in ms.</param>
        /// <param name="handler">Optional message handler for tests.</param>
        public LiteGraphClient(
            string baseUrl,
            string? bearerToken,
            string tenantGuid,
            string? graphGuid,
            int timeoutMilliseconds = 100000,
            int maxConcurrentRequests = 8,
            int retryCount = 2,
            int retryDelayMilliseconds = 500,
            HttpMessageHandler? handler = null)
            : base("litegraph", timeoutMilliseconds, maxConcurrentRequests, retryCount, retryDelayMilliseconds, handler)
        {
            if (String.IsNullOrWhiteSpace(baseUrl)) throw new ArgumentNullException(nameof(baseUrl));
            _BaseUrl = baseUrl.TrimEnd('/');
            _BearerToken = bearerToken;
            // tenantGuid may be empty when LiteGraph is not yet configured; graph operations will
            // surface the misconfiguration at call time rather than preventing server startup.
            _TenantGuid = tenantGuid ?? String.Empty;
            _GraphGuid = String.IsNullOrWhiteSpace(graphGuid) ? String.Empty : graphGuid!;
        }

        #endregion

        #region Public-Methods

        /// <inheritdoc />
        public Task<IntegrationHealthResult> ProbeAsync(CancellationToken token = default)
        {
            return ProbeResilientAsync("probe", () => new HttpRequestMessage(HttpMethod.Get, _BaseUrl + "/"), token);
        }

        /// <inheritdoc />
        public async Task<string> EnsureGraphAsync(CancellationToken token = default)
        {
            if (!String.IsNullOrEmpty(_GraphGuid)) return _GraphGuid;

            await _GraphLock.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (!String.IsNullOrEmpty(_GraphGuid)) return _GraphGuid;

                // Reuse an existing "Pneuma" graph if one is already present, so the server does not create a
                // fresh (empty) graph on every restart.
                string listBody = await SendAsync(HttpMethod.Get, _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs", null, token).ConfigureAwait(false);
                using (JsonDocument listDoc = JsonDocument.Parse(String.IsNullOrWhiteSpace(listBody) ? "[]" : listBody))
                {
                    JsonElement array = FindArrayOfObjects(listDoc.RootElement, new[] { "Objects", "Graphs", "Data", "Results" });
                    if (array.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement item in array.EnumerateArray())
                        {
                            if (item.ValueKind != JsonValueKind.Object) continue;
                            string? name = GetStringProperty(item, "Name", "name");
                            if (name != null && String.Equals(name, "Pneuma", StringComparison.Ordinal))
                            {
                                string? existing = GetStringProperty(item, "GUID", "Guid", "guid");
                                if (!String.IsNullOrEmpty(existing)) { _GraphGuid = existing!; return _GraphGuid; }
                            }
                        }
                    }
                }

                string body = await SendAsync(HttpMethod.Put, _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs",
                    JsonSerializer.Serialize(new { Name = "Pneuma" }, _RequestJson), token, isWrite: true).ConfigureAwait(false);

                using (JsonDocument doc = JsonDocument.Parse(String.IsNullOrWhiteSpace(body) ? "{}" : body))
                {
                    string? guid = GetStringProperty(doc.RootElement, "GUID", "Guid", "guid");
                    if (String.IsNullOrEmpty(guid))
                    {
                        throw new HttpRequestException("LiteGraph graph creation did not return a GUID.");
                    }
                    _GraphGuid = guid!;
                    return _GraphGuid;
                }
            }
            finally
            {
                _GraphLock.Release();
            }
        }

        /// <inheritdoc />
        public async Task<GraphNode> CreateNodeAsync(GraphNode node, CancellationToken token = default)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            string graph = await EnsureGraphAsync(token).ConfigureAwait(false);

            object requestBody = new
            {
                Name = ClampField(node.Name, _MaxNameLength),
                Labels = ClampLabels(node.Labels),
                Tags = ClampTagKeys(node.Tags),
                Data = new { content = node.Content, nodeType = node.NodeType }
            };

            string body = await SendAsync(HttpMethod.Put,
                _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/nodes",
                JsonSerializer.Serialize(requestBody, _RequestJson), token, isWrite: true).ConfigureAwait(false);

            using (JsonDocument doc = JsonDocument.Parse(String.IsNullOrWhiteSpace(body) ? "{}" : body))
            {
                string? guid = GetStringProperty(doc.RootElement, "GUID", "Guid", "guid");
                if (!String.IsNullOrEmpty(guid)) node.Id = guid!;
            }

            return node;
        }

        /// <inheritdoc />
        public async Task<GraphEdge> CreateEdgeAsync(GraphEdge edge, CancellationToken token = default)
        {
            if (edge == null) throw new ArgumentNullException(nameof(edge));
            string graph = await EnsureGraphAsync(token).ConfigureAwait(false);

            object requestBody = new
            {
                From = edge.FromNodeId,
                To = edge.ToNodeId,
                Name = ClampField(edge.EdgeType, _MaxNameLength),
                Cost = 1,
                Labels = new List<string> { ClampField(edge.EdgeType, _MaxLabelLength) ?? String.Empty },
                Tags = ClampTagKeys(edge.Tags)
            };

            string body = await SendAsync(HttpMethod.Put,
                _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/edges",
                JsonSerializer.Serialize(requestBody, _RequestJson), token, isWrite: true).ConfigureAwait(false);

            using (JsonDocument doc = JsonDocument.Parse(String.IsNullOrWhiteSpace(body) ? "{}" : body))
            {
                string? guid = GetStringProperty(doc.RootElement, "GUID", "Guid", "guid");
                if (!String.IsNullOrEmpty(guid)) edge.Id = guid!;
            }

            return edge;
        }

        /// <inheritdoc />
        public async Task<GraphEdge> UpdateEdgeAsync(GraphEdge edge, CancellationToken token = default)
        {
            if (edge == null) throw new ArgumentNullException(nameof(edge));
            if (String.IsNullOrWhiteSpace(edge.Id)) throw new ArgumentException("Edge id is required for an update.", nameof(edge));
            string graph = await EnsureGraphAsync(token).ConfigureAwait(false);

            object requestBody = new
            {
                GUID = edge.Id,
                From = edge.FromNodeId,
                To = edge.ToNodeId,
                Name = ClampField(edge.EdgeType, _MaxNameLength),
                Cost = 1,
                Labels = new List<string> { ClampField(edge.EdgeType, _MaxLabelLength) ?? String.Empty },
                Tags = ClampTagKeys(edge.Tags)
            };

            await SendAsync(HttpMethod.Put,
                _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/edges/" + edge.Id,
                JsonSerializer.Serialize(requestBody, _RequestJson), token, isWrite: true).ConfigureAwait(false);

            return edge;
        }

        /// <inheritdoc />
        public async Task<GraphNode> UpdateNodeAsync(GraphNode node, CancellationToken token = default)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            if (String.IsNullOrWhiteSpace(node.Id)) throw new ArgumentException("Node id is required for an update.", nameof(node));
            string graph = await EnsureGraphAsync(token).ConfigureAwait(false);

            object requestBody = new
            {
                GUID = node.Id,
                Name = ClampField(node.Name, _MaxNameLength),
                Labels = ClampLabels(node.Labels),
                Tags = ClampTagKeys(node.Tags),
                Data = new { content = node.Content, nodeType = node.NodeType }
            };

            await SendAsync(HttpMethod.Put,
                _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/nodes/" + node.Id,
                JsonSerializer.Serialize(requestBody, _RequestJson), token, isWrite: true).ConfigureAwait(false);

            return node;
        }

        /// <inheritdoc />
        public async Task<GraphEdge?> ReadEdgeAsync(string edgeId, CancellationToken token = default)
        {
            if (String.IsNullOrWhiteSpace(edgeId)) throw new ArgumentNullException(nameof(edgeId));
            string graph = await EnsureGraphAsync(token).ConfigureAwait(false);
            string url = _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/edges/" + edgeId + "?incldata=true&inclsub=true";

            IntegrationResponse response = await SendRawResilientAsync(
                RouteNormalizer.NormalizeUrl(url),
                () => BuildRequest(HttpMethod.Get, url, null),
                isWrite: false,
                token).ConfigureAwait(false);

            if (response.StatusCode == (int)HttpStatusCode.NotFound) return null;
            if (!response.IsSuccess)
            {
                throw new IntegrationClientException("litegraph", RouteNormalizer.NormalizeUrl(url), response.StatusCode, Truncate(response.Body, 512));
            }

            using (JsonDocument doc = JsonDocument.Parse(String.IsNullOrWhiteSpace(response.Body) ? "{}" : response.Body))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
                return MapEdge(doc.RootElement);
            }
        }

        /// <inheritdoc />
        public async Task<GraphNode?> ReadNodeAsync(string nodeId, CancellationToken token = default)
        {
            if (String.IsNullOrWhiteSpace(nodeId)) throw new ArgumentNullException(nameof(nodeId));
            string graph = await EnsureGraphAsync(token).ConfigureAwait(false);

            // LiteGraph omits the node's Data (and, in practice, Labels/Tags) unless these include flags are
            // set, so the node comes back as bare identity without them. Always request the full node.
            string url = _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/nodes/" + nodeId + _NodeReadQuery;

            IntegrationResponse response = await SendRawResilientAsync(
                RouteNormalizer.NormalizeUrl(url),
                () => BuildRequest(HttpMethod.Get, url, null),
                isWrite: false,
                token).ConfigureAwait(false);

            if (response.StatusCode == (int)HttpStatusCode.NotFound) return null;
            if (!response.IsSuccess)
            {
                throw new IntegrationClientException("litegraph", RouteNormalizer.NormalizeUrl(url), response.StatusCode, Truncate(response.Body, 512));
            }

            using (JsonDocument doc = JsonDocument.Parse(String.IsNullOrWhiteSpace(response.Body) ? "{}" : response.Body))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
                return MapNode(doc.RootElement);
            }
        }

        /// <inheritdoc />
        public async Task<GraphNode?> FindNodeByCanonicalAsync(string nodeType, string canonicalName, string subjectId, CancellationToken token = default)
        {
            try
            {
                string graph = await EnsureGraphAsync(token).ConfigureAwait(false);
                object requestBody = new
                {
                    IncludeData = true,
                    IncludeSubordinates = true,
                    Tags = new Dictionary<string, string>
                    {
                        { "nodeType", nodeType },
                        { "canonicalName", canonicalName },
                        { "subjectId", subjectId }
                    }
                };

                string body = await SendAsync(HttpMethod.Post,
                    _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/nodes/search",
                    JsonSerializer.Serialize(requestBody, _RequestJson), token).ConfigureAwait(false);

                using (JsonDocument doc = JsonDocument.Parse(String.IsNullOrWhiteSpace(body) ? "{}" : body))
                {
                    JsonElement array = FindNodeArray(doc.RootElement);
                    if (array.ValueKind != JsonValueKind.Array) return null;
                    foreach (JsonElement item in array.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Object) return MapNode(item);
                    }
                    return null;
                }
            }
            catch
            {
                return null;
            }
        }

        /// <inheritdoc />
        public async Task<List<GraphNode>> SearchNodesByTagsAsync(Dictionary<string, string> tags, int maxResults, CancellationToken token = default)
        {
            List<GraphNode> nodes = new List<GraphNode>();
            try
            {
                string graph = await EnsureGraphAsync(token).ConfigureAwait(false);
                string body = await SendAsync(HttpMethod.Post,
                    _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/nodes/search",
                    JsonSerializer.Serialize(new { IncludeData = true, IncludeSubordinates = true, Tags = tags ?? new Dictionary<string, string>() }, _RequestJson), token).ConfigureAwait(false);

                using (JsonDocument doc = JsonDocument.Parse(String.IsNullOrWhiteSpace(body) ? "{}" : body))
                {
                    JsonElement array = FindNodeArray(doc.RootElement);
                    if (array.ValueKind != JsonValueKind.Array) return nodes;
                    foreach (JsonElement item in array.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object) continue;
                        nodes.Add(MapNode(item));
                        if (nodes.Count >= maxResults) break;
                    }
                }
            }
            catch
            {
                return new List<GraphNode>();
            }

            return nodes;
        }

        /// <inheritdoc />
        public async Task<List<GraphNode>> GetNeighborsAsync(string nodeId, CancellationToken token = default)
        {
            List<GraphNode> nodes = new List<GraphNode>();
            try
            {
                string graph = await EnsureGraphAsync(token).ConfigureAwait(false);
                string body = await SendAsync(HttpMethod.Get,
                    _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/nodes/" + nodeId + "/neighbors" + _NodeReadQuery,
                    null, token).ConfigureAwait(false);

                using (JsonDocument doc = JsonDocument.Parse(String.IsNullOrWhiteSpace(body) ? "{}" : body))
                {
                    JsonElement array = FindNodeArray(doc.RootElement);
                    if (array.ValueKind != JsonValueKind.Array) return nodes;
                    foreach (JsonElement item in array.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Object) nodes.Add(MapNode(item));
                    }
                }
            }
            catch
            {
                return new List<GraphNode>();
            }

            return nodes;
        }

        /// <inheritdoc />
        public async Task<List<GraphEdge>> GetEdgesAsync(string nodeId, CancellationToken token = default)
        {
            List<GraphEdge> edges = new List<GraphEdge>();
            try
            {
                string graph = await EnsureGraphAsync(token).ConfigureAwait(false);
                string body = await SendAsync(HttpMethod.Get,
                    _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/nodes/" + nodeId + "/edges?inclsub=true",
                    null, token).ConfigureAwait(false);

                using (JsonDocument doc = JsonDocument.Parse(String.IsNullOrWhiteSpace(body) ? "{}" : body))
                {
                    JsonElement array = FindEdgeArray(doc.RootElement);
                    if (array.ValueKind != JsonValueKind.Array) return edges;
                    foreach (JsonElement item in array.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Object) edges.Add(MapEdge(item));
                    }
                }
            }
            catch
            {
                return new List<GraphEdge>();
            }

            return edges;
        }

        /// <inheritdoc />
        public async Task<GraphSubgraph> GetSubgraphAsync(string nodeId, int maxDepth, int maxNodes, int maxEdges, CancellationToken token = default)
        {
            GraphSubgraph subgraph = new GraphSubgraph();
            if (String.IsNullOrWhiteSpace(nodeId)) return subgraph;
            try
            {
                string graph = await EnsureGraphAsync(token).ConfigureAwait(false);
                string url = _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/nodes/" + nodeId + "/subgraph"
                    + "?maxDepth=" + maxDepth.ToString() + "&maxNodes=" + maxNodes.ToString() + "&maxEdges=" + maxEdges.ToString() + "&incldata=true&inclsub=true";
                string body = await SendAsync(HttpMethod.Get, url, null, token).ConfigureAwait(false);

                using (JsonDocument doc = JsonDocument.Parse(String.IsNullOrWhiteSpace(body) ? "{}" : body))
                {
                    JsonElement nodeArray = FindNodeArray(doc.RootElement);
                    if (nodeArray.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement item in nodeArray.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.Object) subgraph.Nodes.Add(MapNode(item));
                        }
                    }
                    JsonElement edgeArray = FindEdgeArray(doc.RootElement);
                    if (edgeArray.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement item in edgeArray.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.Object) subgraph.Edges.Add(MapEdge(item));
                        }
                    }
                }
            }
            catch
            {
                return new GraphSubgraph();
            }
            return subgraph;
        }

        /// <inheritdoc />
        public async Task<CommunityDetectionResult> DetectCommunitiesAsync(bool writeBack, int maxIterations, CancellationToken token = default)
        {
            CommunityDetectionResult result = new CommunityDetectionResult();
            try
            {
                string graph = await EnsureGraphAsync(token).ConfigureAwait(false);
                object requestBody = new
                {
                    AlgorithmType = "Louvain",
                    WriteBack = writeBack,
                    MaxIterations = maxIterations < 1 ? 100 : maxIterations
                };
                string body = await SendAsync(HttpMethod.Post,
                    _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/algorithms",
                    JsonSerializer.Serialize(requestBody, _RequestJson), token, isWrite: writeBack).ConfigureAwait(false);

                using (JsonDocument doc = JsonDocument.Parse(String.IsNullOrWhiteSpace(body) ? "{}" : body))
                {
                    JsonElement root = doc.RootElement;
                    result.CommunityCount = GetIntProperty(root, "CommunityCount", "communityCount") ?? 0;
                    if (TryGetProperty(root, out JsonElement nodes, "Nodes", "nodes") && nodes.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement item in nodes.EnumerateArray())
                        {
                            if (item.ValueKind != JsonValueKind.Object) continue;
                            string? id = GetStringProperty(item, "NodeGUID", "NodeGuid", "nodeGuid", "GUID", "guid");
                            if (String.IsNullOrEmpty(id)) continue;
                            long? community = GetLongProperty(item, "Community", "community");
                            if (community == null) continue;
                            result.Nodes.Add(new NodeCommunity
                            {
                                NodeId = id!,
                                Name = GetStringProperty(item, "Name", "name") ?? String.Empty,
                                Community = community.Value
                            });
                        }
                    }
                }
            }
            catch
            {
                return new CommunityDetectionResult();
            }
            return result;
        }

        /// <inheritdoc />
        public Task DeleteNodeAsync(string nodeId, CancellationToken token = default)
        {
            if (String.IsNullOrWhiteSpace(nodeId)) return Task.CompletedTask;
            return DeleteResourceAsync("nodes", nodeId, token);
        }

        /// <inheritdoc />
        public Task DeleteEdgeAsync(string edgeId, CancellationToken token = default)
        {
            if (String.IsNullOrWhiteSpace(edgeId)) return Task.CompletedTask;
            return DeleteResourceAsync("edges", edgeId, token);
        }

        /// <inheritdoc />
        public async Task<List<GraphEdge>> SearchEdgesByTagsAsync(Dictionary<string, string> tags, int maxResults, CancellationToken token = default)
        {
            List<GraphEdge> edges = new List<GraphEdge>();
            try
            {
                string graph = await EnsureGraphAsync(token).ConfigureAwait(false);
                string body = await SendAsync(HttpMethod.Post,
                    _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/edges/search",
                    JsonSerializer.Serialize(new { IncludeData = true, IncludeSubordinates = true, Tags = tags ?? new Dictionary<string, string>() }, _RequestJson), token).ConfigureAwait(false);

                using (JsonDocument doc = JsonDocument.Parse(String.IsNullOrWhiteSpace(body) ? "{}" : body))
                {
                    JsonElement array = FindEdgeArray(doc.RootElement);
                    if (array.ValueKind != JsonValueKind.Array) return edges;
                    foreach (JsonElement item in array.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object) continue;
                        edges.Add(MapEdge(item));
                        if (edges.Count >= maxResults) break;
                    }
                }
            }
            catch
            {
                return new List<GraphEdge>();
            }

            return edges;
        }

        /// <inheritdoc />
        public async Task DeleteByJobAsync(string jobId, CancellationToken token = default)
        {
            if (String.IsNullOrWhiteSpace(jobId)) throw new ArgumentNullException(nameof(jobId));

            Dictionary<string, string> jobTag = new Dictionary<string, string> { { Ontology.TagAssertedByJob, jobId } };

            // Delete nodes this job asserted (source + newly-created entity nodes). Deleting a node
            // cascades its attached edges; nodes reused from earlier jobs are not tagged here and survive.
            // Curated elements (created or changed by a person) are kept: a correction outlives the job that first
            // asserted the fact.
            List<GraphNode> nodes = await SearchNodesByTagsAsync(jobTag, 10000, token).ConfigureAwait(false);
            nodes.RemoveAll(IsCurated);
            await DeleteResourcesAsync("nodes", NodeIds(nodes), token).ConfigureAwait(false);

            // Delete any remaining edges asserted by this job (e.g. relationships between two reused
            // shared nodes, which the node deletions above would not have removed).
            List<GraphEdge> edges = await SearchEdgesByTagsAsync(jobTag, 10000, token).ConfigureAwait(false);
            edges.RemoveAll(IsCurated);
            await DeleteResourcesAsync("edges", EdgeIds(edges), token).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task DeleteBySubjectAsync(string subjectId, CancellationToken token = default)
        {
            if (String.IsNullOrWhiteSpace(subjectId)) throw new ArgumentNullException(nameof(subjectId));

            Dictionary<string, string> subjectTag = new Dictionary<string, string> { { Ontology.TagSubjectId, subjectId } };

            // All of a subject's nodes (source nodes and per-subject entity nodes) carry the subjectId tag.
            // Deleting each node cascades its attached edges, removing the subject's entire subgraph.
            List<GraphNode> nodes = await SearchNodesByTagsAsync(subjectTag, 100000, token).ConfigureAwait(false);
            await DeleteResourcesAsync("nodes", NodeIds(nodes), token).ConfigureAwait(false);
        }

        #endregion

        #region Private-Methods

        private async Task DeleteResourceAsync(string resource, string id, CancellationToken token)
        {
            // Best-effort: a resource already removed (e.g. an edge cascaded by a node delete) must not
            // abort the wider cascade, so 404s and other failures are swallowed.
            try
            {
                string graph = await EnsureGraphAsync(token).ConfigureAwait(false);
                string url = _BaseUrl + "/v1.0/tenants/" + _TenantGuid + "/graphs/" + graph + "/" + resource + "/" + id;

                await SendRawResilientAsync(
                    "DELETE " + resource,
                    () => BuildRequest(HttpMethod.Delete, url, null),
                    isWrite: true,
                    token).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort: a resource already removed (e.g. an edge cascaded by a node delete)
                // must not abort the wider cascade. The base already recorded the failure metric.
            }
        }

        private async Task DeleteResourcesAsync(string resource, List<string> ids, CancellationToken token)
        {
            if (ids.Count == 0) return;

            // Delete concurrently rather than one-at-a-time: a subject/job can have many nodes and edges, and
            // sequential round-trips make cascade deletion very slow. Each delete is already best-effort, and
            // the client's per-service concurrency bulkhead caps the real parallelism against LiteGraph.
            ParallelOptions options = new ParallelOptions { MaxDegreeOfParallelism = _MaxDeleteConcurrency, CancellationToken = token };
            await Parallel.ForEachAsync(ids, options, async (id, ct) =>
                await DeleteResourceAsync(resource, id, ct).ConfigureAwait(false)).ConfigureAwait(false);
        }

        private static bool IsCurated(GraphNode node)
        {
            return node.Tags != null && node.Tags.TryGetValue(Ontology.TagCurated, out string? value) && String.Equals(value, Ontology.CuratedTrue, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsCurated(GraphEdge edge)
        {
            return edge.Tags != null && edge.Tags.TryGetValue(Ontology.TagCurated, out string? value) && String.Equals(value, Ontology.CuratedTrue, StringComparison.OrdinalIgnoreCase);
        }

        private static List<string> NodeIds(List<GraphNode> nodes)
        {
            List<string> ids = new List<string>();
            foreach (GraphNode node in nodes)
            {
                if (!String.IsNullOrEmpty(node.Id)) ids.Add(node.Id);
            }
            return ids;
        }

        private static List<string> EdgeIds(List<GraphEdge> edges)
        {
            List<string> ids = new List<string>();
            foreach (GraphEdge edge in edges)
            {
                if (!String.IsNullOrEmpty(edge.Id)) ids.Add(edge.Id);
            }
            return ids;
        }

        private HttpRequestMessage BuildRequest(HttpMethod method, string url, string? json)
        {
            HttpRequestMessage request = new HttpRequestMessage(method, url);
            if (json != null)
            {
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }
            if (!String.IsNullOrEmpty(_BearerToken))
            {
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _BearerToken);
            }
            return request;
        }

        private async Task<string> SendAsync(HttpMethod method, string url, string? json, CancellationToken token, bool isWrite = false)
        {
            return await SendResilientAsync(
                RouteNormalizer.NormalizeUrl(url),
                () => BuildRequest(method, url, json),
                isWrite,
                token).ConfigureAwait(false);
        }

        /// <summary>Clamp a value to a LiteGraph column length; returns null unchanged and never adds a suffix.</summary>
        private static string? ClampField(string? value, int maxLength)
        {
            if (String.IsNullOrEmpty(value) || value!.Length <= maxLength) return value;
            return value.Substring(0, maxLength);
        }

        /// <summary>Clamp each label to the labels column length, preserving order and dropping nulls.</summary>
        private static List<string> ClampLabels(List<string>? labels)
        {
            List<string> result = new List<string>();
            if (labels == null) return result;
            foreach (string label in labels)
            {
                if (label == null) continue;
                result.Add(ClampField(label, _MaxLabelLength) ?? String.Empty);
            }
            return result;
        }

        /// <summary>
        /// Clamp tag keys to the tags column length; values are left intact (LiteGraph stores tag values as
        /// TEXT), so canonical-name and other long metadata used for entity resolution are never truncated.
        /// </summary>
        private static Dictionary<string, string> ClampTagKeys(Dictionary<string, string>? tags)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (tags == null) return result;
            foreach (KeyValuePair<string, string> tag in tags)
            {
                string key = ClampField(tag.Key, _MaxTagKeyLength) ?? String.Empty;
                if (String.IsNullOrEmpty(key)) continue;
                result[key] = tag.Value;
            }
            return result;
        }

        private static GraphNode MapNode(JsonElement element)
        {
            GraphNode node = new GraphNode
            {
                Id = GetStringProperty(element, "GUID", "Guid", "guid") ?? String.Empty,
                Name = GetStringProperty(element, "Name", "name") ?? String.Empty
            };

            List<string> labels = GetStringList(element, "Labels", "labels");
            node.Labels = labels;

            Dictionary<string, string> tags = GetStringMap(element, "Tags", "tags");
            node.Tags = tags;

            string? nodeType = null;
            string? content = null;
            if (TryGetProperty(element, out JsonElement data, "Data", "data") && data.ValueKind == JsonValueKind.Object)
            {
                nodeType = GetStringProperty(data, "nodeType", "NodeType");
                content = GetStringProperty(data, "content", "Content");
            }

            if (String.IsNullOrEmpty(nodeType) && labels.Count > 0) nodeType = labels[0];
            node.NodeType = nodeType ?? String.Empty;
            node.Content = content;

            return node;
        }

        private static GraphEdge MapEdge(JsonElement element)
        {
            GraphEdge edge = new GraphEdge
            {
                Id = GetStringProperty(element, "GUID", "Guid", "guid") ?? String.Empty,
                FromNodeId = GetStringProperty(element, "From", "from") ?? String.Empty,
                ToNodeId = GetStringProperty(element, "To", "to") ?? String.Empty,
                Tags = GetStringMap(element, "Tags", "tags")
            };

            string? edgeType = GetStringProperty(element, "Name", "name");
            if (String.IsNullOrEmpty(edgeType))
            {
                List<string> labels = GetStringList(element, "Labels", "labels");
                if (labels.Count > 0) edgeType = labels[0];
            }
            edge.EdgeType = edgeType ?? String.Empty;

            return edge;
        }

        private static JsonElement FindNodeArray(JsonElement root)
        {
            return FindArrayOfObjects(root, new[] { "Objects", "Nodes", "Data", "Results" });
        }

        private static JsonElement FindEdgeArray(JsonElement root)
        {
            return FindArrayOfObjects(root, new[] { "Objects", "Edges", "Data", "Results" });
        }

        private static JsonElement FindArrayOfObjects(JsonElement root, string[] preferredNames)
        {
            if (root.ValueKind == JsonValueKind.Array) return root;

            if (root.ValueKind == JsonValueKind.Object)
            {
                foreach (string name in preferredNames)
                {
                    if (TryGetProperty(root, out JsonElement named, name) && named.ValueKind == JsonValueKind.Array)
                    {
                        return named;
                    }
                }
                foreach (JsonProperty prop in root.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Array) return prop.Value;
                }
            }

            return default;
        }

        private static bool TryGetProperty(JsonElement element, out JsonElement value, params string[] names)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (string name in names)
                {
                    if (element.TryGetProperty(name, out value)) return true;
                }
            }
            value = default;
            return false;
        }

        private static string? GetStringProperty(JsonElement element, params string[] names)
        {
            if (TryGetProperty(element, out JsonElement value, names) && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
            return null;
        }

        private static int? GetIntProperty(JsonElement element, params string[] names)
        {
            if (TryGetProperty(element, out JsonElement value, names) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int parsed))
            {
                return parsed;
            }
            return null;
        }

        private static long? GetLongProperty(JsonElement element, params string[] names)
        {
            if (TryGetProperty(element, out JsonElement value, names) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long parsed))
            {
                return parsed;
            }
            return null;
        }

        private static List<string> GetStringList(JsonElement element, params string[] names)
        {
            List<string> result = new List<string>();
            if (TryGetProperty(element, out JsonElement value, names) && value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        string? s = item.GetString();
                        if (s != null) result.Add(s);
                    }
                }
            }
            return result;
        }

        private static Dictionary<string, string> GetStringMap(JsonElement element, params string[] names)
        {
            Dictionary<string, string> result = new Dictionary<string, string>();
            if (TryGetProperty(element, out JsonElement map, names) && map.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty prop in map.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.String)
                    {
                        result[prop.Name] = prop.Value.GetString() ?? String.Empty;
                    }
                    else if (prop.Value.ValueKind != JsonValueKind.Null && prop.Value.ValueKind != JsonValueKind.Undefined)
                    {
                        result[prop.Name] = prop.Value.GetRawText();
                    }
                }
            }
            return result;
        }

        #endregion
    }
}
