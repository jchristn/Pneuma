namespace Pneuma.Server.Mcp
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Graph.Curation;
    using Pneuma.Core.Graph.Resolution;
    using Pneuma.Core.Models;
    using Pneuma.Core.Provenance;
    using Pneuma.Core.Security;
    using Pneuma.Server.Routes;
    using Pneuma.Server.Services;
    using WatsonWebserver.Core;

    /// <summary>
    /// Graph explorer, graph editor, and provenance tools for agents. Each tool authorizes against the subject the element
    /// belongs to (GraphNode Read, Write, or Delete with the subject as the resource id), exactly like the REST routes, so a
    /// role assigned for one subject covers that subject's graph only.
    /// </summary>
    public class McpCurationTools
    {
        #region Private-Members

        private readonly DatabaseDriverBase _Db;
        private readonly AuthorizationService _Authz;
        private readonly GraphCurationService _Curation;
        private readonly GraphExplorerService _Explorer;
        private readonly SourceVerifier _Sources;
        private readonly AuditChainVerifier _Chain;
        private readonly EntityResolutionReviewService _Review;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the tools.</summary>
        /// <param name="db">Database driver.</param>
        /// <param name="authz">Authorization service.</param>
        /// <param name="curation">Graph curation service.</param>
        /// <param name="explorer">Graph explorer service.</param>
        /// <param name="sources">Source verifier.</param>
        /// <param name="chain">Audit chain verifier.</param>
        /// <param name="review">Entity resolution review service.</param>
        /// <exception cref="ArgumentNullException">Thrown when a dependency is null.</exception>
        public McpCurationTools(DatabaseDriverBase db, AuthorizationService authz, GraphCurationService curation, GraphExplorerService explorer, SourceVerifier sources, AuditChainVerifier chain, EntityResolutionReviewService review)
        {
            _Review = review ?? throw new ArgumentNullException(nameof(review));
            _Db = db ?? throw new ArgumentNullException(nameof(db));
            _Authz = authz ?? throw new ArgumentNullException(nameof(authz));
            _Curation = curation ?? throw new ArgumentNullException(nameof(curation));
            _Explorer = explorer ?? throw new ArgumentNullException(nameof(explorer));
            _Sources = sources ?? throw new ArgumentNullException(nameof(sources));
            _Chain = chain ?? throw new ArgumentNullException(nameof(chain));
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Run a curation tool by name.
        /// </summary>
        /// <param name="ctx">HTTP context (for error responses).</param>
        /// <param name="rc">Request context.</param>
        /// <param name="id">JSON-RPC request id.</param>
        /// <param name="toolName">Tool name.</param>
        /// <param name="arguments">Tool arguments.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The tool result, or null when an error response was sent.</returns>
        public async Task<object?> InvokeAsync(HttpContextBase ctx, RequestContext rc, object? id, string toolName, JsonElement arguments, CancellationToken token)
        {
            if (String.IsNullOrEmpty(rc.TenantId))
            {
                await McpJsonRpc.SendErrorAsync(ctx, id, -32602, "A tenant context is required.").ConfigureAwait(false);
                return null;
            }
            try
            {
                switch (toolName)
                {
                    case "pneuma_graph_search_nodes": return await SearchNodesAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_graph_subgraph": return await SubgraphAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_graph_path": return await PathAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_graph_node_provenance": return await ProvenanceAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_graph_create_node": return await CreateNodeAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_graph_update_node": return await UpdateNodeAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_graph_delete_node": return await DeleteNodeAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_graph_create_edge": return await CreateEdgeAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_graph_update_edge": return await UpdateEdgeAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_graph_delete_edge": return await DeleteEdgeAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_graph_merge_nodes": return await MergeNodesAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_entity_resolutions_list": return await ListResolutionsAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_entity_resolution_decide": return await DecideResolutionAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_graph_list_edits": return await ListEditsAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_graph_revert_edit": return await RevertAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_verify_sources": return await VerifySourcesAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    case "pneuma_verify_audit_chain": return await VerifyChainAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
                    default:
                        await McpJsonRpc.SendErrorAsync(ctx, id, -32601, "Unknown tool: " + toolName).ConfigureAwait(false);
                        return null;
                }
            }
            catch (GraphCurationException e)
            {
                int code = e.StatusCode == 404 ? -32004 : (e.StatusCode == 409 ? -32009 : (e.StatusCode == 400 ? -32602 : -32000));
                await McpJsonRpc.SendErrorAsync(ctx, id, code, e.Error + ": " + e.Message).ConfigureAwait(false);
                return null;
            }
        }

        /// <summary>True when the tool name belongs to this group.</summary>
        /// <param name="toolName">Tool name.</param>
        /// <returns>True for a curation, explorer, or provenance tool.</returns>
        public static bool Handles(string toolName)
        {
            switch (toolName)
            {
                case "pneuma_graph_search_nodes":
                case "pneuma_graph_subgraph":
                case "pneuma_graph_path":
                case "pneuma_graph_node_provenance":
                case "pneuma_graph_create_node":
                case "pneuma_graph_update_node":
                case "pneuma_graph_delete_node":
                case "pneuma_graph_create_edge":
                case "pneuma_graph_update_edge":
                case "pneuma_graph_delete_edge":
                case "pneuma_graph_merge_nodes":
                case "pneuma_entity_resolutions_list":
                case "pneuma_entity_resolution_decide":
                case "pneuma_graph_list_edits":
                case "pneuma_graph_revert_edit":
                case "pneuma_verify_sources":
                case "pneuma_verify_audit_chain":
                    return true;
                default:
                    return false;
            }
        }

        #endregion

        #region Private-Methods

        private async Task<bool> GateAsync(HttpContextBase ctx, RequestContext rc, object? id, ResourceTypeEnum resource, OperationTypeEnum op, string subjectId, CancellationToken token)
        {
            if (await _Authz.AuthorizeAsync(rc, resource, op, subjectId, token).ConfigureAwait(false)) return true;
            await McpJsonRpc.SendErrorAsync(ctx, id, -32000, "Not permitted.").ConfigureAwait(false);
            return false;
        }

        private async Task<string?> RequiredAsync(HttpContextBase ctx, object? id, JsonElement arguments, string name)
        {
            string value = McpJsonRpc.GetStringArgument(arguments, name);
            if (!String.IsNullOrWhiteSpace(value)) return value;
            await McpJsonRpc.SendErrorAsync(ctx, id, -32602, "Invalid params: '" + name + "' is required.").ConfigureAwait(false);
            return null;
        }

        private async Task<string?> SubjectAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? subjectId = await RequiredAsync(ctx, id, arguments, "subjectId").ConfigureAwait(false);
            if (subjectId == null) return null;
            Subject? subject = await _Db.Subjects.ReadAsync(rc.TenantId!, subjectId, token).ConfigureAwait(false);
            if (subject == null)
            {
                await McpJsonRpc.SendErrorAsync(ctx, id, -32004, "Subject not found.").ConfigureAwait(false);
                return null;
            }
            return subject.Id;
        }

        private async Task<string?> NodeSubjectAsync(HttpContextBase ctx, RequestContext rc, object? id, string nodeId, CancellationToken token)
        {
            string? subjectId = await _Curation.SubjectOfNodeAsync(rc.TenantId!, nodeId, token).ConfigureAwait(false);
            if (subjectId == null) await McpJsonRpc.SendErrorAsync(ctx, id, -32004, "Node not found.").ConfigureAwait(false);
            return subjectId;
        }

        private async Task<string?> EdgeSubjectAsync(HttpContextBase ctx, RequestContext rc, object? id, string edgeId, CancellationToken token)
        {
            string? subjectId = await _Curation.SubjectOfEdgeAsync(rc.TenantId!, edgeId, token).ConfigureAwait(false);
            if (subjectId == null) await McpJsonRpc.SendErrorAsync(ctx, id, -32004, "Relationship not found.").ConfigureAwait(false);
            return subjectId;
        }

        private static GraphCurationActor Actor(HttpContextBase ctx, RequestContext rc)
        {
            return new GraphCurationActor
            {
                TenantId = rc.TenantId!,
                UserId = rc.UserId,
                HttpMethod = "MCP",
                UrlPath = ctx.Request.Url.RawWithoutQuery,
                SourceIp = ctx.Request.Source?.IpAddress
            };
        }

        private static string? Optional(JsonElement arguments, string name)
        {
            string value = McpJsonRpc.GetStringArgument(arguments, name);
            return String.IsNullOrWhiteSpace(value) ? null : value;
        }

        private static string? Present(JsonElement arguments, string name)
        {
            if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out JsonElement value)) return null;
            if (value.ValueKind == JsonValueKind.String) return value.GetString() ?? String.Empty;
            if (value.ValueKind == JsonValueKind.Number) return value.GetRawText();
            return String.Empty;
        }

        private static bool Bool(JsonElement arguments, string name, bool fallback)
        {
            if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out JsonElement value)) return fallback;
            if (value.ValueKind == JsonValueKind.True) return true;
            if (value.ValueKind == JsonValueKind.False) return false;
            return fallback;
        }

        private static double? Double(JsonElement arguments, string name)
        {
            if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out JsonElement value)) return null;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number)) return number;
            return null;
        }

        private static List<string>? Strings(JsonElement arguments, string name)
        {
            if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Array) return null;
            List<string> list = new List<string>();
            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !String.IsNullOrWhiteSpace(item.GetString())) list.Add(item.GetString()!);
            }
            return list;
        }

        private static Dictionary<string, string>? Map(JsonElement arguments, string name)
        {
            if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Object) return null;
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (JsonProperty property in value.EnumerateObject())
            {
                map[property.Name] = property.Value.ValueKind == JsonValueKind.String ? (property.Value.GetString() ?? String.Empty) : property.Value.GetRawText();
            }
            return map;
        }

        private async Task<object?> SearchNodesAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? subjectId = await SubjectAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Read, subjectId, token).ConfigureAwait(false)) return null;
            return await _Explorer.EnumerateNodesAsync(rc.TenantId!, subjectId, Optional(arguments, "type"), Optional(arguments, "q"), Bool(arguments, "includeSystem", false),
                McpJsonRpc.GetIntArgument(arguments, "skip", 0), McpJsonRpc.GetIntArgument(arguments, "maxResults", 25), token).ConfigureAwait(false);
        }

        private async Task<object?> SubgraphAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? nodeId = await RequiredAsync(ctx, id, arguments, "nodeId").ConfigureAwait(false);
            if (nodeId == null) return null;
            string? subjectId = await NodeSubjectAsync(ctx, rc, id, nodeId, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Read, subjectId, token).ConfigureAwait(false)) return null;
            TemporalPeriod? asOf = null;
            string asOfRaw = McpJsonRpc.GetTextArgument(arguments, "asOf");
            if (!String.IsNullOrWhiteSpace(asOfRaw) && !TemporalPeriod.TryParsePoint(asOfRaw, out asOf))
            {
                await McpJsonRpc.SendErrorAsync(ctx, id, -32602, "Invalid params: " + RouteHelper.AsOfError).ConfigureAwait(false);
                return null;
            }
            return await _Explorer.GetSubgraphAsync(rc.TenantId!, nodeId, McpJsonRpc.GetIntArgument(arguments, "depth", 1),
                McpJsonRpc.GetIntArgument(arguments, "maxNodes", 50), McpJsonRpc.GetIntArgument(arguments, "maxEdges", 150), token, asOf).ConfigureAwait(false);
        }

        private async Task<object?> PathAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? from = await RequiredAsync(ctx, id, arguments, "fromNodeId").ConfigureAwait(false);
            if (from == null) return null;
            string? to = await RequiredAsync(ctx, id, arguments, "toNodeId").ConfigureAwait(false);
            if (to == null) return null;
            string? subjectId = await NodeSubjectAsync(ctx, rc, id, from, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Read, subjectId, token).ConfigureAwait(false)) return null;
            TemporalPeriod? asOf = null;
            string asOfRaw = McpJsonRpc.GetTextArgument(arguments, "asOf");
            if (!String.IsNullOrWhiteSpace(asOfRaw) && !TemporalPeriod.TryParsePoint(asOfRaw, out asOf))
            {
                await McpJsonRpc.SendErrorAsync(ctx, id, -32602, "Invalid params: " + RouteHelper.AsOfError).ConfigureAwait(false);
                return null;
            }
            return await _Explorer.FindPathAsync(rc.TenantId!, from, to, McpJsonRpc.GetIntArgument(arguments, "maxDepth", 4), token, asOf).ConfigureAwait(false);
        }

        private async Task<object?> ProvenanceAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? nodeId = await RequiredAsync(ctx, id, arguments, "nodeId").ConfigureAwait(false);
            if (nodeId == null) return null;
            string? subjectId = await NodeSubjectAsync(ctx, rc, id, nodeId, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Read, subjectId, token).ConfigureAwait(false)) return null;
            GraphNodeProvenance? provenance = await _Explorer.GetProvenanceAsync(rc.TenantId!, nodeId, token).ConfigureAwait(false);
            if (provenance == null) await McpJsonRpc.SendErrorAsync(ctx, id, -32004, "Node not found.").ConfigureAwait(false);
            return provenance;
        }

        private async Task<object?> CreateNodeAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? subjectId = await SubjectAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Write, subjectId, token).ConfigureAwait(false)) return null;
            GraphNodeCreateRequest request = new GraphNodeCreateRequest
            {
                SubjectId = subjectId,
                NodeType = McpJsonRpc.GetStringArgument(arguments, "nodeType"),
                Name = McpJsonRpc.GetStringArgument(arguments, "name"),
                CanonicalName = Optional(arguments, "canonicalName"),
                Content = Optional(arguments, "content"),
                Labels = Strings(arguments, "labels"),
                Tags = Map(arguments, "tags"),
                Reason = Optional(arguments, "reason")
            };
            return await _Curation.CreateNodeAsync(Actor(ctx, rc), request, token).ConfigureAwait(false);
        }

        private async Task<object?> UpdateNodeAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? nodeId = await RequiredAsync(ctx, id, arguments, "nodeId").ConfigureAwait(false);
            if (nodeId == null) return null;
            string? subjectId = await NodeSubjectAsync(ctx, rc, id, nodeId, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Write, subjectId, token).ConfigureAwait(false)) return null;
            GraphNodeUpdateRequest request = new GraphNodeUpdateRequest
            {
                NodeType = Optional(arguments, "nodeType"),
                Name = Optional(arguments, "name"),
                CanonicalName = Optional(arguments, "canonicalName"),
                Content = Optional(arguments, "content"),
                Labels = Strings(arguments, "labels"),
                Tags = Map(arguments, "tags"),
                Reason = Optional(arguments, "reason")
            };
            return await _Curation.UpdateNodeAsync(Actor(ctx, rc), nodeId, request, token).ConfigureAwait(false);
        }

        private async Task<object?> DeleteNodeAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? nodeId = await RequiredAsync(ctx, id, arguments, "nodeId").ConfigureAwait(false);
            if (nodeId == null) return null;
            string? subjectId = await NodeSubjectAsync(ctx, rc, id, nodeId, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Delete, subjectId, token).ConfigureAwait(false)) return null;
            return await _Curation.DeleteNodeAsync(Actor(ctx, rc), nodeId, Bool(arguments, "suppress", true), Optional(arguments, "reason"), token).ConfigureAwait(false);
        }

        private async Task<object?> CreateEdgeAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? from = await RequiredAsync(ctx, id, arguments, "fromNodeId").ConfigureAwait(false);
            if (from == null) return null;
            string? subjectId = await NodeSubjectAsync(ctx, rc, id, from, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Write, subjectId, token).ConfigureAwait(false)) return null;
            GraphEdgeCreateRequest request = new GraphEdgeCreateRequest
            {
                FromNodeId = from,
                ToNodeId = McpJsonRpc.GetStringArgument(arguments, "toNodeId"),
                EdgeType = McpJsonRpc.GetStringArgument(arguments, "edgeType"),
                Confidence = Double(arguments, "confidence"),
                ValidFrom = Present(arguments, "validFrom"),
                ValidTo = Present(arguments, "validTo"),
                Tags = Map(arguments, "tags"),
                Reason = Optional(arguments, "reason")
            };
            return await _Curation.CreateEdgeAsync(Actor(ctx, rc), request, token).ConfigureAwait(false);
        }

        private async Task<object?> UpdateEdgeAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? edgeId = await RequiredAsync(ctx, id, arguments, "edgeId").ConfigureAwait(false);
            if (edgeId == null) return null;
            string? subjectId = await EdgeSubjectAsync(ctx, rc, id, edgeId, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Write, subjectId, token).ConfigureAwait(false)) return null;
            GraphEdgeUpdateRequest request = new GraphEdgeUpdateRequest
            {
                EdgeType = Optional(arguments, "edgeType"),
                Confidence = Double(arguments, "confidence"),
                ValidFrom = Present(arguments, "validFrom"),
                ValidTo = Present(arguments, "validTo"),
                Tags = Map(arguments, "tags"),
                Reason = Optional(arguments, "reason")
            };
            return await _Curation.UpdateEdgeAsync(Actor(ctx, rc), edgeId, request, token).ConfigureAwait(false);
        }

        private async Task<object?> DeleteEdgeAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? edgeId = await RequiredAsync(ctx, id, arguments, "edgeId").ConfigureAwait(false);
            if (edgeId == null) return null;
            string? subjectId = await EdgeSubjectAsync(ctx, rc, id, edgeId, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Delete, subjectId, token).ConfigureAwait(false)) return null;
            return await _Curation.DeleteEdgeAsync(Actor(ctx, rc), edgeId, Bool(arguments, "suppress", true), Optional(arguments, "reason"), token).ConfigureAwait(false);
        }

        private async Task<object?> MergeNodesAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? nodeId = await RequiredAsync(ctx, id, arguments, "nodeId").ConfigureAwait(false);
            if (nodeId == null) return null;
            string? intoNodeId = await RequiredAsync(ctx, id, arguments, "intoNodeId").ConfigureAwait(false);
            if (intoNodeId == null) return null;
            string? subjectId = await NodeSubjectAsync(ctx, rc, id, nodeId, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Delete, subjectId, token).ConfigureAwait(false)) return null;
            return await _Curation.MergeNodesAsync(Actor(ctx, rc), nodeId, new GraphNodeMergeRequest { IntoNodeId = intoNodeId, Reason = Optional(arguments, "reason") }, token).ConfigureAwait(false);
        }

        private async Task<object?> ListResolutionsAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? subjectId = await SubjectAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Read, subjectId, token).ConfigureAwait(false)) return null;
            EntityResolutionDecisionEnum? decision = EntityResolutionDecisionEnum.Review;
            string? raw = Optional(arguments, "decision");
            if (raw != null)
            {
                if (String.Equals(raw, "all", StringComparison.OrdinalIgnoreCase)) decision = null;
                else if (Enum.TryParse<EntityResolutionDecisionEnum>(raw, true, out EntityResolutionDecisionEnum parsed) && Enum.IsDefined(typeof(EntityResolutionDecisionEnum), parsed)) decision = parsed;
                else
                {
                    await McpJsonRpc.SendErrorAsync(ctx, id, -32602, "Invalid params: decision must be Review, Merged, Distinct, or all.").ConfigureAwait(false);
                    return null;
                }
            }
            int skip = Math.Max(0, McpJsonRpc.GetIntArgument(arguments, "skip", 0));
            int max = Math.Clamp(McpJsonRpc.GetIntArgument(arguments, "maxResults", 25), 1, 1000);
            List<EntityResolution> items = await _Db.EntityResolutions.EnumerateBySubjectAsync(rc.TenantId!, subjectId, decision, skip, max, token).ConfigureAwait(false);
            long total = await _Db.EntityResolutions.CountBySubjectAsync(rc.TenantId!, subjectId, decision, token).ConfigureAwait(false);
            long remaining = Math.Max(0, total - skip - items.Count);
            return McpJsonRpc.BuildPage(max, skip, total, remaining, remaining == 0, items.Cast<object>().ToList());
        }

        private async Task<object?> DecideResolutionAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? resolutionId = await RequiredAsync(ctx, id, arguments, "resolutionId").ConfigureAwait(false);
            if (resolutionId == null) return null;
            string? decision = await RequiredAsync(ctx, id, arguments, "decision").ConfigureAwait(false);
            if (decision == null) return null;
            bool merge = String.Equals(decision, "merge", StringComparison.OrdinalIgnoreCase);
            if (!merge && !String.Equals(decision, "distinct", StringComparison.OrdinalIgnoreCase))
            {
                await McpJsonRpc.SendErrorAsync(ctx, id, -32602, "Invalid params: decision must be merge or distinct.").ConfigureAwait(false);
                return null;
            }
            EntityResolution? record = await _Db.EntityResolutions.ReadAsync(rc.TenantId!, resolutionId, token).ConfigureAwait(false);
            if (record == null)
            {
                await McpJsonRpc.SendErrorAsync(ctx, id, -32004, "Entity resolution not found.").ConfigureAwait(false);
                return null;
            }
            OperationTypeEnum op = merge ? OperationTypeEnum.Delete : OperationTypeEnum.Write;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, op, record.SubjectId, token).ConfigureAwait(false)) return null;
            string? reason = Optional(arguments, "reason");
            return merge
                ? await _Review.MergeAsync(Actor(ctx, rc), record.Id, reason, token).ConfigureAwait(false)
                : await _Review.DistinctAsync(Actor(ctx, rc), record.Id, reason, token).ConfigureAwait(false);
        }

        private async Task<object?> ListEditsAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? subjectId = await SubjectAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Read, subjectId, token).ConfigureAwait(false)) return null;
            int skip = Math.Max(0, McpJsonRpc.GetIntArgument(arguments, "skip", 0));
            int max = Math.Clamp(McpJsonRpc.GetIntArgument(arguments, "maxResults", 25), 1, 1000);
            string? entityId = Optional(arguments, "entityId");
            List<GraphEdit> items = await _Db.GraphEdits.EnumerateBySubjectAsync(rc.TenantId!, subjectId, entityId, skip, max, token).ConfigureAwait(false);
            long total = await _Db.GraphEdits.CountBySubjectAsync(rc.TenantId!, subjectId, entityId, token).ConfigureAwait(false);
            long remaining = Math.Max(0, total - skip - items.Count);
            return McpJsonRpc.BuildPage(max, skip, total, remaining, remaining == 0, items.Cast<object>().ToList());
        }

        private async Task<object?> RevertAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? editId = await RequiredAsync(ctx, id, arguments, "editId").ConfigureAwait(false);
            if (editId == null) return null;
            GraphEdit? edit = await _Db.GraphEdits.ReadAsync(rc.TenantId!, editId, token).ConfigureAwait(false);
            if (edit == null)
            {
                await McpJsonRpc.SendErrorAsync(ctx, id, -32004, "Edit not found.").ConfigureAwait(false);
                return null;
            }
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.GraphNode, OperationTypeEnum.Write, edit.SubjectId, token).ConfigureAwait(false)) return null;
            return await _Curation.RevertAsync(Actor(ctx, rc), editId, Optional(arguments, "reason"), token).ConfigureAwait(false);
        }

        private async Task<object?> VerifySourcesAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            string? subjectId = await SubjectAsync(ctx, rc, id, arguments, token).ConfigureAwait(false);
            if (subjectId == null) return null;
            if (!await GateAsync(ctx, rc, id, ResourceTypeEnum.Subject, OperationTypeEnum.Read, subjectId, token).ConfigureAwait(false)) return null;
            return await _Sources.VerifySubjectAsync(rc.TenantId!, subjectId, McpJsonRpc.GetIntArgument(arguments, "skip", 0), McpJsonRpc.GetIntArgument(arguments, "maxResults", 50), token).ConfigureAwait(false);
        }

        private async Task<object?> VerifyChainAsync(HttpContextBase ctx, RequestContext rc, object? id, JsonElement arguments, CancellationToken token)
        {
            if (!rc.IsAdmin)
            {
                await McpJsonRpc.SendErrorAsync(ctx, id, -32000, "Only system administrators can verify the audit chain.").ConfigureAwait(false);
                return null;
            }
            int from = McpJsonRpc.GetIntArgument(arguments, "fromSequence", -1);
            return await _Chain.VerifyAsync(from < 0 ? (long?)null : from, McpJsonRpc.GetIntArgument(arguments, "maxRecords", 10000), token).ConfigureAwait(false);
        }

        #endregion
    }
}
