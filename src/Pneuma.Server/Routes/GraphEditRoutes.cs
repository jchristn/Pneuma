namespace Pneuma.Server.Routes
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Graph.Curation;
    using Pneuma.Core.Graph.Resolution;
    using Pneuma.Core.Models;
    using Pneuma.Core.Responses;
    using Pneuma.Core.Security;
    using Pneuma.Server.Services;
    using WatsonWebserver;
    using WatsonWebserver.Core;
    using WatsonWebserver.Core.OpenApi;

    /// <summary>
    /// Graph explorer and editor routes: list, count, and explore a subject's graph; create, change, and delete nodes and
    /// edges; merge nodes; list and revert edits; list and lift suppressions; list and decide entity resolution outcomes. Authorization uses the GraphNode resource with the subject
    /// as the resource id, so a role assigned for one subject covers that subject's graph only.
    /// </summary>
    public class GraphEditRoutes
    {
        #region Private-Members

        private const string _Tag = "Graph";
        private const string _ResolutionTag = "Entity resolution";
        private readonly DatabaseDriverBase _Db;
        private readonly AuthorizationService _Authz;
        private readonly GraphCurationService _Curation;
        private readonly GraphExplorerService _Explorer;
        private readonly EntityResolutionReviewService _Review;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the routes.</summary>
        /// <param name="db">Database driver.</param>
        /// <param name="authz">Authorization service.</param>
        /// <param name="curation">Graph curation service.</param>
        /// <param name="explorer">Graph explorer service.</param>
        /// <param name="review">Entity resolution review service.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public GraphEditRoutes(DatabaseDriverBase db, AuthorizationService authz, GraphCurationService curation, GraphExplorerService explorer, EntityResolutionReviewService review)
        {
            _Review = review ?? throw new ArgumentNullException(nameof(review));
            _Db = db ?? throw new ArgumentNullException(nameof(db));
            _Authz = authz ?? throw new ArgumentNullException(nameof(authz));
            _Curation = curation ?? throw new ArgumentNullException(nameof(curation));
            _Explorer = explorer ?? throw new ArgumentNullException(nameof(explorer));
        }

        #endregion

        #region Public-Methods

        /// <summary>Register routes.</summary>
        /// <param name="server">Watson server.</param>
        /// <exception cref="ArgumentNullException">Thrown when server is null.</exception>
        public void Register(Webserver server)
        {
            if (server == null) throw new ArgumentNullException(nameof(server));

            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.GET, "/v1.0/subjects/{id}/graph/nodes", EnumerateNodesAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("List a subject's graph nodes (type, q, includeSystem, skip, maxResults)", _Tag));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.GET, "/v1.0/subjects/{id}/graph/types", TypesAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Count a subject's graph nodes by type", _Tag));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.GET, "/v1.0/graph/nodes/{id}/subgraph", SubgraphAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Load the neighborhood around a node (depth, maxNodes, maxEdges, asOf)", _Tag));
            server.Routes.PostAuthentication.Static.Add(HttpMethod.GET, "/v1.0/graph/path", PathAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Find the shortest path between two nodes (from, to, maxDepth, asOf)", _Tag));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.GET, "/v1.0/graph/nodes/{id}/provenance", ProvenanceAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Where a node came from: its sources and passages that mention it", _Tag));

            server.Routes.PostAuthentication.Static.Add(HttpMethod.POST, "/v1.0/graph/nodes", CreateNodeAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Add a node to a subject's graph by hand", _Tag).WithRequestBody(OpenApiBodies.Json<GraphNodeCreateRequest>("The node")));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.PUT, "/v1.0/graph/nodes/{id}", UpdateNodeAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Change a node (omitted fields keep their value)", _Tag).WithRequestBody(OpenApiBodies.Json<GraphNodeUpdateRequest>("The changes")));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.DELETE, "/v1.0/graph/nodes/{id}", DeleteNodeAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Delete a node and its edges (suppress=true keeps ingestion from re-creating it)", _Tag));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.POST, "/v1.0/graph/nodes/{id}/merge", MergeNodeAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Merge a node into another node of the same subject (relationships move, names become aliases, the node is deleted)", _Tag)
                    .WithRequestBody(OpenApiBodies.Json<GraphNodeMergeRequest>("The node to merge into, and why")));
            server.Routes.PostAuthentication.Static.Add(HttpMethod.POST, "/v1.0/graph/edges", CreateEdgeAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Add a relationship between two nodes of the same subject", _Tag).WithRequestBody(OpenApiBodies.Json<GraphEdgeCreateRequest>("The relationship")));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.PUT, "/v1.0/graph/edges/{id}", UpdateEdgeAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Change a relationship (omitted fields keep their value)", _Tag).WithRequestBody(OpenApiBodies.Json<GraphEdgeUpdateRequest>("The changes")));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.DELETE, "/v1.0/graph/edges/{id}", DeleteEdgeAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Delete a relationship (suppress=true keeps ingestion from re-creating it)", _Tag));

            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.GET, "/v1.0/subjects/{id}/graph/edits", EnumerateEditsAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("List a subject's graph edits, newest first (entityId, skip, maxResults)", _Tag));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.GET, "/v1.0/graph/edits/{id}", ReadEditAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Read a graph edit", _Tag));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.POST, "/v1.0/graph/edits/{id}/revert", RevertAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Revert a graph edit (only the latest edit of an element)", _Tag).WithRequestBody(OpenApiBodies.Json<GraphEditRevertRequest>("Why")));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.GET, "/v1.0/subjects/{id}/graph/suppressions", EnumerateSuppressionsAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("List a subject's suppressed facts (skip, maxResults)", _Tag));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.DELETE, "/v1.0/graph/suppressions/{id}", DeleteSuppressionAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Lift a suppression so ingestion may assert the fact again", _Tag));

            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.GET, "/v1.0/subjects/{id}/entity-resolutions", EnumerateResolutionsAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("List a subject's entity resolution outcomes, newest first (decision=Review|Merged|Distinct, skip, maxResults)", _ResolutionTag));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.GET, "/v1.0/entity-resolutions/{id}", ReadResolutionAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Read an entity resolution outcome", _ResolutionTag));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.POST, "/v1.0/entity-resolutions/{id}/merge", MergeResolutionAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Decide a queued pair is the same entity: merge the new node into the existing one", _ResolutionTag)
                    .WithRequestBody(OpenApiBodies.Json<EntityResolutionDecisionRequest>("Why (optional)")));
            server.Routes.PostAuthentication.Parameter.Add(HttpMethod.POST, "/v1.0/entity-resolutions/{id}/distinct", DistinctResolutionAsync, RouteHelper.ExceptionAsync,
                openApiMetadata: OpenApiRouteMetadata.Create("Decide a queued pair are different entities; the pair is never suggested again", _ResolutionTag)
                    .WithRequestBody(OpenApiBodies.Json<EntityResolutionDecisionRequest>("Why (optional)")));
        }

        #endregion

        #region Private-Methods

        private async Task<bool> GateAsync(HttpContextBase ctx, RequestContext rc, OperationTypeEnum op, string? subjectId)
        {
            if (String.IsNullOrEmpty(rc.TenantId))
            {
                await RouteHelper.SendErrorAsync(ctx, 400, "BadRequest", "A tenant context is required.").ConfigureAwait(false);
                return false;
            }
            if (await _Authz.AuthorizeAsync(rc, ResourceTypeEnum.GraphNode, op, subjectId, ctx.Token).ConfigureAwait(false)) return true;
            await RouteHelper.SendErrorAsync(ctx, 403, "Forbidden", "Not permitted.").ConfigureAwait(false);
            return false;
        }

        private async Task<string?> RequireSubjectAsync(HttpContextBase ctx, RequestContext rc)
        {
            string subjectId = RouteHelper.Param(ctx, "id");
            Subject? subject = String.IsNullOrEmpty(rc.TenantId) ? null : await _Db.Subjects.ReadAsync(rc.TenantId!, subjectId, ctx.Token).ConfigureAwait(false);
            if (subject == null)
            {
                await RouteHelper.SendErrorAsync(ctx, 404, "NotFound", "Subject not found.").ConfigureAwait(false);
                return null;
            }
            return subject.Id;
        }

        private async Task<string?> NodeSubjectOr404Async(HttpContextBase ctx, RequestContext rc, string nodeId)
        {
            string? subjectId = String.IsNullOrEmpty(rc.TenantId) ? null : await _Curation.SubjectOfNodeAsync(rc.TenantId!, nodeId, ctx.Token).ConfigureAwait(false);
            if (subjectId == null) await RouteHelper.SendErrorAsync(ctx, 404, "NotFound", "Node not found.").ConfigureAwait(false);
            return subjectId;
        }

        private static GraphCurationActor Actor(HttpContextBase ctx, RequestContext rc)
        {
            return new GraphCurationActor
            {
                TenantId = rc.TenantId!,
                UserId = rc.UserId,
                HttpMethod = ctx.Request.Method.ToString(),
                UrlPath = ctx.Request.Url.RawWithoutQuery,
                SourceIp = ctx.Request.Source?.IpAddress
            };
        }

        private static int IntQuery(HttpContextBase ctx, string name, int fallback)
        {
            string? raw = RouteHelper.Query(ctx, name);
            return Int32.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;
        }

        private static bool BoolQuery(HttpContextBase ctx, string name, bool fallback)
        {
            string? raw = RouteHelper.Query(ctx, name);
            return Boolean.TryParse(raw, out bool value) ? value : fallback;
        }

        private async Task EnumerateNodesAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string? subjectId = await RequireSubjectAsync(ctx, rc).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Read, subjectId).ConfigureAwait(false)) return;
            EnumerationResult<GraphNode> page = await _Explorer.EnumerateNodesAsync(
                rc.TenantId!, subjectId, RouteHelper.Query(ctx, "type"), RouteHelper.Query(ctx, "q"), BoolQuery(ctx, "includeSystem", false),
                IntQuery(ctx, "skip", 0), IntQuery(ctx, "maxResults", 100), ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, page).ConfigureAwait(false);
        }

        private async Task TypesAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string? subjectId = await RequireSubjectAsync(ctx, rc).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Read, subjectId).ConfigureAwait(false)) return;
            GraphTypeSummary summary = await _Explorer.GetTypesAsync(rc.TenantId!, subjectId, ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, summary).ConfigureAwait(false);
        }

        private async Task SubgraphAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string nodeId = RouteHelper.Param(ctx, "id");
            string? subjectId = await NodeSubjectOr404Async(ctx, rc, nodeId).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Read, subjectId).ConfigureAwait(false)) return;
            TemporalPeriod? asOf;
            if (!RouteHelper.TryAsOf(ctx, out asOf))
            {
                await RouteHelper.SendErrorAsync(ctx, 400, "BadRequest", RouteHelper.AsOfError).ConfigureAwait(false);
                return;
            }
            GraphSubgraph subgraph = await _Explorer.GetSubgraphAsync(rc.TenantId!, nodeId, IntQuery(ctx, "depth", 1), IntQuery(ctx, "maxNodes", 100), IntQuery(ctx, "maxEdges", 300), ctx.Token, asOf).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, subgraph).ConfigureAwait(false);
        }

        private async Task PathAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string? from = RouteHelper.Query(ctx, "from");
            string? to = RouteHelper.Query(ctx, "to");
            if (String.IsNullOrWhiteSpace(from) || String.IsNullOrWhiteSpace(to))
            {
                await RouteHelper.SendErrorAsync(ctx, 400, "BadRequest", "from and to are required.").ConfigureAwait(false);
                return;
            }
            TemporalPeriod? asOf;
            if (!RouteHelper.TryAsOf(ctx, out asOf))
            {
                await RouteHelper.SendErrorAsync(ctx, 400, "BadRequest", RouteHelper.AsOfError).ConfigureAwait(false);
                return;
            }
            string? subjectId = await NodeSubjectOr404Async(ctx, rc, from!).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Read, subjectId).ConfigureAwait(false)) return;
            GraphPathResult path = await _Explorer.FindPathAsync(rc.TenantId!, from!, to!, IntQuery(ctx, "maxDepth", 4), ctx.Token, asOf).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, path).ConfigureAwait(false);
        }

        private async Task ProvenanceAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string nodeId = RouteHelper.Param(ctx, "id");
            string? subjectId = await NodeSubjectOr404Async(ctx, rc, nodeId).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Read, subjectId).ConfigureAwait(false)) return;
            GraphNodeProvenance? provenance = await _Explorer.GetProvenanceAsync(rc.TenantId!, nodeId, ctx.Token).ConfigureAwait(false);
            if (provenance == null)
            {
                await RouteHelper.SendErrorAsync(ctx, 404, "NotFound", "Node not found.").ConfigureAwait(false);
                return;
            }
            await RouteHelper.SendJsonAsync(ctx, 200, provenance).ConfigureAwait(false);
        }

        private async Task CreateNodeAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            GraphNodeCreateRequest? request = RouteHelper.ReadBody<GraphNodeCreateRequest>(ctx);
            if (request == null || String.IsNullOrWhiteSpace(request.SubjectId))
            {
                await RouteHelper.SendErrorAsync(ctx, 400, "BadRequest", "A node body with subjectId is required.").ConfigureAwait(false);
                return;
            }
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Write, request.SubjectId).ConfigureAwait(false)) return;
            GraphNode node = await _Curation.CreateNodeAsync(Actor(ctx, rc), request, ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 201, node).ConfigureAwait(false);
        }

        private async Task UpdateNodeAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string nodeId = RouteHelper.Param(ctx, "id");
            GraphNodeUpdateRequest? request = RouteHelper.ReadBody<GraphNodeUpdateRequest>(ctx);
            if (request == null)
            {
                await RouteHelper.SendErrorAsync(ctx, 400, "BadRequest", "A body with the changes is required.").ConfigureAwait(false);
                return;
            }
            string? subjectId = await NodeSubjectOr404Async(ctx, rc, nodeId).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Write, subjectId).ConfigureAwait(false)) return;
            GraphNode node = await _Curation.UpdateNodeAsync(Actor(ctx, rc), nodeId, request, ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, node).ConfigureAwait(false);
        }

        private async Task DeleteNodeAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string nodeId = RouteHelper.Param(ctx, "id");
            string? subjectId = await NodeSubjectOr404Async(ctx, rc, nodeId).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Delete, subjectId).ConfigureAwait(false)) return;
            GraphEdit edit = await _Curation.DeleteNodeAsync(Actor(ctx, rc), nodeId, BoolQuery(ctx, "suppress", true), RouteHelper.Query(ctx, "reason"), ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, edit).ConfigureAwait(false);
        }

        private async Task MergeNodeAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string nodeId = RouteHelper.Param(ctx, "id");
            GraphNodeMergeRequest? request = RouteHelper.ReadBody<GraphNodeMergeRequest>(ctx);
            if (request == null || String.IsNullOrWhiteSpace(request.IntoNodeId))
            {
                await RouteHelper.SendErrorAsync(ctx, 400, "BadRequest", "A body with intoNodeId is required.").ConfigureAwait(false);
                return;
            }
            string? subjectId = await NodeSubjectOr404Async(ctx, rc, nodeId).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Delete, subjectId).ConfigureAwait(false)) return;
            GraphEdit edit = await _Curation.MergeNodesAsync(Actor(ctx, rc), nodeId, request, ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, edit).ConfigureAwait(false);
        }

        private async Task CreateEdgeAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            GraphEdgeCreateRequest? request = RouteHelper.ReadBody<GraphEdgeCreateRequest>(ctx);
            if (request == null || String.IsNullOrWhiteSpace(request.FromNodeId))
            {
                await RouteHelper.SendErrorAsync(ctx, 400, "BadRequest", "A relationship body with fromNodeId, toNodeId, and edgeType is required.").ConfigureAwait(false);
                return;
            }
            string? subjectId = await NodeSubjectOr404Async(ctx, rc, request.FromNodeId).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Write, subjectId).ConfigureAwait(false)) return;
            GraphEdge edge = await _Curation.CreateEdgeAsync(Actor(ctx, rc), request, ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 201, edge).ConfigureAwait(false);
        }

        private async Task UpdateEdgeAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string edgeId = RouteHelper.Param(ctx, "id");
            GraphEdgeUpdateRequest? request = RouteHelper.ReadBody<GraphEdgeUpdateRequest>(ctx);
            if (request == null)
            {
                await RouteHelper.SendErrorAsync(ctx, 400, "BadRequest", "A body with the changes is required.").ConfigureAwait(false);
                return;
            }
            string? subjectId = await EdgeSubjectOr404Async(ctx, rc, edgeId).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Write, subjectId).ConfigureAwait(false)) return;
            GraphEdge edge = await _Curation.UpdateEdgeAsync(Actor(ctx, rc), edgeId, request, ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, edge).ConfigureAwait(false);
        }

        private async Task DeleteEdgeAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string edgeId = RouteHelper.Param(ctx, "id");
            string? subjectId = await EdgeSubjectOr404Async(ctx, rc, edgeId).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Delete, subjectId).ConfigureAwait(false)) return;
            GraphEdit edit = await _Curation.DeleteEdgeAsync(Actor(ctx, rc), edgeId, BoolQuery(ctx, "suppress", true), RouteHelper.Query(ctx, "reason"), ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, edit).ConfigureAwait(false);
        }

        private async Task<string?> EdgeSubjectOr404Async(HttpContextBase ctx, RequestContext rc, string edgeId)
        {
            string? subjectId = String.IsNullOrEmpty(rc.TenantId) ? null : await _Curation.SubjectOfEdgeAsync(rc.TenantId!, edgeId, ctx.Token).ConfigureAwait(false);
            if (subjectId == null) await RouteHelper.SendErrorAsync(ctx, 404, "NotFound", "Relationship not found.").ConfigureAwait(false);
            return subjectId;
        }

        private async Task EnumerateEditsAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string? subjectId = await RequireSubjectAsync(ctx, rc).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Read, subjectId).ConfigureAwait(false)) return;
            int skip = Math.Max(0, IntQuery(ctx, "skip", 0));
            int max = Math.Clamp(IntQuery(ctx, "maxResults", 100), 1, 1000);
            string? entityId = RouteHelper.Query(ctx, "entityId");
            List<GraphEdit> items = await _Db.GraphEdits.EnumerateBySubjectAsync(rc.TenantId!, subjectId, entityId, skip, max, ctx.Token).ConfigureAwait(false);
            long total = await _Db.GraphEdits.CountBySubjectAsync(rc.TenantId!, subjectId, entityId, ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, Page(items, skip, max, total)).ConfigureAwait(false);
        }

        private async Task ReadEditAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            GraphEdit? edit = await EditOr404Async(ctx, rc).ConfigureAwait(false);
            if (edit == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Read, edit.SubjectId).ConfigureAwait(false)) return;
            await RouteHelper.SendJsonAsync(ctx, 200, edit).ConfigureAwait(false);
        }

        private async Task RevertAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            GraphEdit? edit = await EditOr404Async(ctx, rc).ConfigureAwait(false);
            if (edit == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Write, edit.SubjectId).ConfigureAwait(false)) return;
            GraphEditRevertRequest request = RouteHelper.ReadBody<GraphEditRevertRequest>(ctx) ?? new GraphEditRevertRequest();
            GraphEdit revert = await _Curation.RevertAsync(Actor(ctx, rc), edit.Id, request.Reason, ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, revert).ConfigureAwait(false);
        }

        private async Task<GraphEdit?> EditOr404Async(HttpContextBase ctx, RequestContext rc)
        {
            string id = RouteHelper.Param(ctx, "id");
            GraphEdit? edit = String.IsNullOrEmpty(rc.TenantId) ? null : await _Db.GraphEdits.ReadAsync(rc.TenantId!, id, ctx.Token).ConfigureAwait(false);
            if (edit == null) await RouteHelper.SendErrorAsync(ctx, 404, "NotFound", "Edit not found.").ConfigureAwait(false);
            return edit;
        }

        private async Task EnumerateSuppressionsAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string? subjectId = await RequireSubjectAsync(ctx, rc).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Read, subjectId).ConfigureAwait(false)) return;
            int skip = Math.Max(0, IntQuery(ctx, "skip", 0));
            int max = Math.Clamp(IntQuery(ctx, "maxResults", 100), 1, 1000);
            List<GraphSuppression> items = await _Db.GraphSuppressions.EnumerateBySubjectAsync(rc.TenantId!, subjectId, skip, max, ctx.Token).ConfigureAwait(false);
            long total = await _Db.GraphSuppressions.CountBySubjectAsync(rc.TenantId!, subjectId, ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, Page(items, skip, max, total)).ConfigureAwait(false);
        }

        private async Task DeleteSuppressionAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string id = RouteHelper.Param(ctx, "id");
            GraphSuppression? suppression = String.IsNullOrEmpty(rc.TenantId) ? null : await _Db.GraphSuppressions.ReadAsync(rc.TenantId!, id, ctx.Token).ConfigureAwait(false);
            if (suppression == null)
            {
                await RouteHelper.SendErrorAsync(ctx, 404, "NotFound", "Suppression not found.").ConfigureAwait(false);
                return;
            }
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Write, suppression.SubjectId).ConfigureAwait(false)) return;
            await _Db.GraphSuppressions.DeleteAsync(rc.TenantId!, id, ctx.Token).ConfigureAwait(false);
            ctx.Response.StatusCode = 204;
            await ctx.Response.Send().ConfigureAwait(false);
        }

        private async Task EnumerateResolutionsAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            string? subjectId = await RequireSubjectAsync(ctx, rc).ConfigureAwait(false);
            if (subjectId == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Read, subjectId).ConfigureAwait(false)) return;
            EntityResolutionDecisionEnum? decision = null;
            string? raw = RouteHelper.Query(ctx, "decision");
            if (!String.IsNullOrWhiteSpace(raw))
            {
                if (!Enum.TryParse<EntityResolutionDecisionEnum>(raw, true, out EntityResolutionDecisionEnum parsed) || !Enum.IsDefined(typeof(EntityResolutionDecisionEnum), parsed))
                {
                    await RouteHelper.SendErrorAsync(ctx, 400, "BadRequest", "decision must be Review, Merged, or Distinct.").ConfigureAwait(false);
                    return;
                }
                decision = parsed;
            }
            int skip = Math.Max(0, IntQuery(ctx, "skip", 0));
            int max = Math.Clamp(IntQuery(ctx, "maxResults", 100), 1, 1000);
            List<EntityResolution> items = await _Db.EntityResolutions.EnumerateBySubjectAsync(rc.TenantId!, subjectId, decision, skip, max, ctx.Token).ConfigureAwait(false);
            long total = await _Db.EntityResolutions.CountBySubjectAsync(rc.TenantId!, subjectId, decision, ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, Page(items, skip, max, total)).ConfigureAwait(false);
        }

        private async Task ReadResolutionAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            EntityResolution? record = await ResolutionOr404Async(ctx, rc).ConfigureAwait(false);
            if (record == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Read, record.SubjectId).ConfigureAwait(false)) return;
            await RouteHelper.SendJsonAsync(ctx, 200, record).ConfigureAwait(false);
        }

        private async Task MergeResolutionAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            EntityResolution? record = await ResolutionOr404Async(ctx, rc).ConfigureAwait(false);
            if (record == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Delete, record.SubjectId).ConfigureAwait(false)) return;
            EntityResolutionDecisionRequest request = RouteHelper.ReadBody<EntityResolutionDecisionRequest>(ctx) ?? new EntityResolutionDecisionRequest();
            EntityResolution updated = await _Review.MergeAsync(Actor(ctx, rc), record.Id, request.Reason, ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, updated).ConfigureAwait(false);
        }

        private async Task DistinctResolutionAsync(HttpContextBase ctx)
        {
            RequestContext rc = RouteHelper.Context(ctx);
            EntityResolution? record = await ResolutionOr404Async(ctx, rc).ConfigureAwait(false);
            if (record == null) return;
            if (!await GateAsync(ctx, rc, OperationTypeEnum.Write, record.SubjectId).ConfigureAwait(false)) return;
            EntityResolutionDecisionRequest request = RouteHelper.ReadBody<EntityResolutionDecisionRequest>(ctx) ?? new EntityResolutionDecisionRequest();
            EntityResolution updated = await _Review.DistinctAsync(Actor(ctx, rc), record.Id, request.Reason, ctx.Token).ConfigureAwait(false);
            await RouteHelper.SendJsonAsync(ctx, 200, updated).ConfigureAwait(false);
        }

        private async Task<EntityResolution?> ResolutionOr404Async(HttpContextBase ctx, RequestContext rc)
        {
            string id = RouteHelper.Param(ctx, "id");
            EntityResolution? record = String.IsNullOrEmpty(rc.TenantId) ? null : await _Db.EntityResolutions.ReadAsync(rc.TenantId!, id, ctx.Token).ConfigureAwait(false);
            if (record == null) await RouteHelper.SendErrorAsync(ctx, 404, "NotFound", "Entity resolution not found.").ConfigureAwait(false);
            return record;
        }

        private static EnumerationResult<T> Page<T>(List<T> items, int skip, int max, long total)
        {
            long remaining = Math.Max(0, total - skip - items.Count);
            return new EnumerationResult<T>
            {
                Success = true,
                MaxResults = max,
                Skip = skip,
                TotalRecords = total,
                RecordsRemaining = remaining,
                EndOfResults = remaining == 0,
                Objects = items
            };
        }

        #endregion
    }
}
