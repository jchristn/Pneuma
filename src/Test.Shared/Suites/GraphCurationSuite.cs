namespace Test.Shared.Suites
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net.Http;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Ingestion.Deletion;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Models;
    using Pneuma.Core.Storage;
    using Test.Shared.Support;
    using Touchstone.Core;

    /// <summary>
    /// The graph explorer and editor over REST and MCP: list and count nodes, explore neighborhoods and paths, create,
    /// change, delete, and revert nodes and edges, suppressions that keep ingestion from re-asserting deleted facts, curated
    /// elements that survive job deletion, system elements that cannot be edited, subject-scoped roles, and health probes.
    /// </summary>
    public static class GraphCurationSuite
    {
        /// <summary>Build the suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: "GraphCuration",
                displayName: "Graph explorer and editor",
                cases: new List<TestCaseDescriptor>
                {
                    new TestCaseDescriptor("GraphCuration", "Explore_ListTypesSubgraphPath", "Nodes list and filter (system nodes hidden), types count, a subgraph stays in its subject, and a path is found",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string token = await AdminAsync(server, ct);
                                string url = server.BaseUrl + "/v1.0";
                                string subjectId = await ApiClientHelper.CreateConfiguredSubjectAsync(server.BaseUrl, token, ct);
                                string tenantId = await TenantOfAsync(server, subjectId, ct);
                                GraphNode ada = await SeedNodeAsync(server, tenantId, subjectId, "Person", "Ada Lovelace", "job_a");
                                GraphNode engine = await SeedNodeAsync(server, tenantId, subjectId, "Machine", "Analytical Engine", "job_a");
                                GraphNode babbage = await SeedNodeAsync(server, tenantId, subjectId, "Person", "Charles Babbage", "job_a");
                                await SeedNodeAsync(server, tenantId, subjectId, "Source", "notes.txt", "job_a");
                                await SeedEdgeAsync(server, ada.Id, engine.Id, "WROTE_ABOUT", "job_a");
                                await SeedEdgeAsync(server, babbage.Id, engine.Id, "DESIGNED", "job_a");
                                GraphNode stranger = await SeedNodeAsync(server, tenantId, "sub_other", "Person", "Someone Else", "job_b");
                                await SeedEdgeAsync(server, ada.Id, stranger.Id, "KNOWS", "job_b");

                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/nodes", token, null, ct), 200, "\"totalRecords\":3");
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/nodes?includeSystem=true", token, null, ct), 200, "\"totalRecords\":4");
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/nodes?type=Person&q=ada", token, null, ct), 200, "\"totalRecords\":1");
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/types", token, null, ct), 200, "\"Person\"");
                                ApiResult sub = Expect(await Call(HttpMethod.Get, url + "/graph/nodes/" + ada.Id + "/subgraph?depth=2", token, null, ct), 200, engine.Id);
                                Check(!sub.Body.Contains(stranger.Id, StringComparison.Ordinal), "the subgraph leaves out another subject's node");
                                Expect(await Call(HttpMethod.Get, url + "/graph/path?from=" + ada.Id + "&to=" + babbage.Id, token, null, ct), 200, babbage.Id);
                                Expect(await Call(HttpMethod.Get, url + "/graph/path", token, null, ct), 400, null);
                                Expect(await Call(HttpMethod.Get, url + "/graph/nodes/node_missing/subgraph", token, null, ct), 404, null);
                                Expect(await Call(HttpMethod.Get, url + "/graph/nodes/" + ada.Id + "/provenance", token, null, ct), 200, null);
                                Expect(await Call(HttpMethod.Get, url + "/subjects/sub_missing/graph/nodes", token, null, ct), 404, null);
                            }
                        }),

                    new TestCaseDescriptor("GraphCuration", "Node_CreateUpdateDeleteRevert", "A node is created curated, changed, deleted with suppression, and restored by revert; each step is recorded and audited",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string token = await AdminAsync(server, ct);
                                string url = server.BaseUrl + "/v1.0";
                                string subjectId = await ApiClientHelper.CreateConfiguredSubjectAsync(server.BaseUrl, token, ct);

                                ApiResult created = Expect(await Call(HttpMethod.Post, url + "/graph/nodes", token,
                                    "{\"subjectId\":\"" + subjectId + "\",\"nodeType\":\"Person\",\"name\":\"Grace Hopper\",\"content\":\"Admiral\",\"tags\":{\"team\":\"navy\"},\"reason\":\"missing\"}", ct), 201, "\"curated\":\"true\"");
                                string nodeId = Str(created.Body, "id");
                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes", token, "{\"subjectId\":\"" + subjectId + "\",\"nodeType\":\"Person\",\"name\":\"Grace Hopper\"}", ct), 409, "Duplicate");
                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes", token, "{\"subjectId\":\"" + subjectId + "\",\"nodeType\":\"Source\",\"name\":\"x\"}", ct), 400, null);
                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes", token, "{\"subjectId\":\"" + subjectId + "\",\"nodeType\":\"Person\",\"name\":\"Y\",\"tags\":{\"assertedByJob\":\"job_x\"}}", ct), 400, "ReservedTag");

                                Expect(await Call(HttpMethod.Put, url + "/graph/nodes/" + nodeId, token, "{\"content\":\"Rear admiral\",\"reason\":\"rank\"}", ct), 200, "Rear admiral");
                                ApiResult edits = Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/edits?entityId=" + nodeId, token, null, ct), 200, "\"totalRecords\":2");
                                string updateEditId = Json(edits.Body).GetProperty("objects")[0].GetProperty("id").GetString()!;
                                Expect(await Call(HttpMethod.Post, url + "/graph/edits/" + updateEditId + "/revert", token, "{\"reason\":\"undo\"}", ct), 200, null);
                                Expect(await Call(HttpMethod.Get, url + "/graph/nodes/" + nodeId + "/subgraph", token, null, ct), 200, "\"content\":\"Admiral\"");
                                Expect(await Call(HttpMethod.Post, url + "/graph/edits/" + updateEditId + "/revert", token, null, ct), 409, "AlreadyReverted");

                                ApiResult deleted = Expect(await Call(HttpMethod.Delete, url + "/graph/nodes/" + nodeId + "?reason=wrong", token, null, ct), 200, "\"operation\":\"Delete\"");
                                string deleteEditId = Str(deleted.Body, "id");
                                Check(await server.Graph.ReadNodeAsync(nodeId) == null, "the node is gone");
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/suppressions", token, null, ct), 200, "\"totalRecords\":1");

                                Expect(await Call(HttpMethod.Post, url + "/graph/edits/" + deleteEditId + "/revert", token, null, ct), 200, "\"operation\":\"Create\"");
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/nodes?q=grace", token, null, ct), 200, "\"totalRecords\":1");
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/suppressions", token, null, ct), 200, "\"totalRecords\":0");
                                Expect(await Call(HttpMethod.Get, url + "/graph/edits/" + deleteEditId, token, null, ct), 200, "\"revertedByEditId\":\"gedit_");
                                Expect(await Call(HttpMethod.Get, url + "/graph/edits/gedit_missing", token, null, ct), 404, null);

                                List<AuditRecord> audit = await server.Database.Audit.EnumerateAsync(null, 500, ct);
                                Check(audit.Count(a => a.EventType == AuditEventTypeEnum.GraphEdit) >= 5, "every edit is audited");
                            }
                        }),

                    new TestCaseDescriptor("GraphCuration", "Edge_CreateUpdateDeleteAndSystem", "An edge is created, re-weighted, and deleted; cross-subject and structural edges and system nodes are refused",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string token = await AdminAsync(server, ct);
                                string url = server.BaseUrl + "/v1.0";
                                string subjectId = await ApiClientHelper.CreateConfiguredSubjectAsync(server.BaseUrl, token, ct);
                                string tenantId = await TenantOfAsync(server, subjectId, ct);
                                GraphNode a = await SeedNodeAsync(server, tenantId, subjectId, "Person", "Alan Turing", "job_a");
                                GraphNode b = await SeedNodeAsync(server, tenantId, subjectId, "Machine", "Bombe", "job_a");
                                GraphNode source = await SeedNodeAsync(server, tenantId, subjectId, "Source", "doc.pdf", "job_a");
                                GraphNode other = await SeedNodeAsync(server, tenantId, "sub_other", "Person", "Other", "job_b");
                                GraphEdge structural = await SeedEdgeAsync(server, a.Id, source.Id, "DERIVED_FROM_SOURCE", "job_a");

                                ApiResult edge = Expect(await Call(HttpMethod.Post, url + "/graph/edges", token,
                                    "{\"fromNodeId\":\"" + a.Id + "\",\"toNodeId\":\"" + b.Id + "\",\"edgeType\":\"BUILT\",\"confidence\":0.8}", ct), 201, "\"curated\":\"true\"");
                                string edgeId = Str(edge.Body, "id");
                                Expect(await Call(HttpMethod.Post, url + "/graph/edges", token, "{\"fromNodeId\":\"" + a.Id + "\",\"toNodeId\":\"" + b.Id + "\",\"edgeType\":\"BUILT\"}", ct), 409, "Duplicate");
                                Expect(await Call(HttpMethod.Post, url + "/graph/edges", token, "{\"fromNodeId\":\"" + a.Id + "\",\"toNodeId\":\"" + other.Id + "\",\"edgeType\":\"KNOWS\"}", ct), 400, "CrossSubject");
                                Expect(await Call(HttpMethod.Post, url + "/graph/edges", token, "{\"fromNodeId\":\"" + a.Id + "\",\"toNodeId\":\"" + b.Id + "\",\"edgeType\":\"HAS_CHUNK\"}", ct), 400, null);
                                Expect(await Call(HttpMethod.Put, url + "/graph/edges/" + edgeId, token, "{\"confidence\":0.4}", ct), 200, "0.4");
                                Expect(await Call(HttpMethod.Put, url + "/graph/edges/" + structural.Id, token, "{\"confidence\":0.4}", ct), 409, null);
                                Expect(await Call(HttpMethod.Put, url + "/graph/nodes/" + source.Id, token, "{\"name\":\"renamed\"}", ct), 409, "SystemNode");
                                Expect(await Call(HttpMethod.Delete, url + "/graph/nodes/" + source.Id, token, null, ct), 409, "SystemNode");
                                Expect(await Call(HttpMethod.Delete, url + "/graph/edges/" + edgeId + "?suppress=false", token, null, ct), 200, null);
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/suppressions", token, null, ct), 200, "\"totalRecords\":0");
                                Expect(await Call(HttpMethod.Delete, url + "/graph/edges/" + edgeId, token, null, ct), 404, null);
                            }
                        }),

                    new TestCaseDescriptor("GraphCuration", "Suppression_IngestionSkipsAndLift", "A suppressed node and edge are skipped by the merger; lifting a suppression lets ingestion assert the fact again",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string token = await AdminAsync(server, ct);
                                string url = server.BaseUrl + "/v1.0";
                                string subjectId = await ApiClientHelper.CreateConfiguredSubjectAsync(server.BaseUrl, token, ct);
                                string tenantId = await TenantOfAsync(server, subjectId, ct);
                                GraphNode wrong = await SeedNodeAsync(server, tenantId, subjectId, "Person", "Typo Name", "job_a");
                                GraphNode a = await SeedNodeAsync(server, tenantId, subjectId, "Person", "Linus", "job_a");
                                GraphNode b = await SeedNodeAsync(server, tenantId, subjectId, "Project", "Linux", "job_a");
                                GraphEdge bad = await SeedEdgeAsync(server, a.Id, b.Id, "OPPOSED", "job_a");
                                Expect(await Call(HttpMethod.Delete, url + "/graph/nodes/" + wrong.Id, token, null, ct), 200, null);
                                Expect(await Call(HttpMethod.Delete, url + "/graph/edges/" + bad.Id, token, null, ct), 200, null);

                                CandidateSubgraph candidates = new CandidateSubgraph
                                {
                                    Nodes = new List<CandidateNode>
                                    {
                                        new CandidateNode { Ref = "n1", NodeType = "person", Name = "typo name", Confidence = 0.9 },
                                        new CandidateNode { Ref = "n2", NodeType = "Person", Name = "Linus", Confidence = 0.9 },
                                        new CandidateNode { Ref = "n3", NodeType = "Project", Name = "Linux", Confidence = 0.9 }
                                    },
                                    Edges = new List<CandidateEdge> { new CandidateEdge { FromRef = "n2", ToRef = "n3", EdgeType = "OPPOSED", Confidence = 0.9 } }
                                };
                                SubgraphMerger merger = new SubgraphMerger(server.Graph);
                                merger.Suppressions = await GraphSuppressionSet.LoadAsync(server.Database, tenantId, subjectId, ct);
                                NodeMergeResult nodes = await merger.MergeNodesAsync(candidates, tenantId, subjectId, null, "job_c", ct);
                                EdgeConsolidationResult edges = await merger.ConsolidateEdgesAsync(candidates, nodes.RefToId, null, "job_c", ct);
                                Check(nodes.SuppressedCount == 1 && nodes.NodeIds.Count == 2, "the suppressed node is skipped (suppressed " + nodes.SuppressedCount + ")");
                                Check(edges.SuppressedCount == 1 && edges.CreatedCount == 0, "the suppressed edge is skipped");

                                ApiResult list = Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/suppressions", token, null, ct), 200, "\"totalRecords\":2");
                                foreach (JsonElement item in Json(list.Body).GetProperty("objects").EnumerateArray())
                                {
                                    Expect(await Call(HttpMethod.Delete, url + "/graph/suppressions/" + item.GetProperty("id").GetString(), token, null, ct), 204, null);
                                }
                                merger.Suppressions = await GraphSuppressionSet.LoadAsync(server.Database, tenantId, subjectId, ct);
                                NodeMergeResult again = await merger.MergeNodesAsync(candidates, tenantId, subjectId, null, "job_d", ct);
                                Check(again.SuppressedCount == 0 && again.NodeIds.Count == 3, "after lifting, the node is asserted again");
                                Expect(await Call(HttpMethod.Delete, url + "/graph/suppressions/gsup_missing", token, null, ct), 404, null);
                            }
                        }),

                    new TestCaseDescriptor("GraphCuration", "Curated_SurvivesJobDeleteAndKeepsConfidence", "Deleting the job that asserted a node keeps it once curated; a curated edge keeps its confidence when re-asserted",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string token = await AdminAsync(server, ct);
                                string url = server.BaseUrl + "/v1.0";
                                string subjectId = await ApiClientHelper.CreateConfiguredSubjectAsync(server.BaseUrl, token, ct);
                                string tenantId = await TenantOfAsync(server, subjectId, ct);
                                GraphNode kept = await SeedNodeAsync(server, tenantId, subjectId, "Person", "Keeper", "job_a");
                                GraphNode dropped = await SeedNodeAsync(server, tenantId, subjectId, "Person", "Dropped", "job_a");
                                GraphEdge edge = await SeedEdgeAsync(server, kept.Id, dropped.Id, "KNOWS", "job_a");
                                Expect(await Call(HttpMethod.Put, url + "/graph/nodes/" + kept.Id, token, "{\"content\":\"checked by hand\"}", ct), 200, null);
                                Expect(await Call(HttpMethod.Put, url + "/graph/edges/" + edge.Id, token, "{\"confidence\":0.25}", ct), 200, null);

                                CandidateSubgraph again = new CandidateSubgraph
                                {
                                    Nodes = new List<CandidateNode>
                                    {
                                        new CandidateNode { Ref = "k", NodeType = "Person", Name = "Keeper", Confidence = 1 },
                                        new CandidateNode { Ref = "d", NodeType = "Person", Name = "Dropped", Confidence = 1 }
                                    },
                                    Edges = new List<CandidateEdge> { new CandidateEdge { FromRef = "k", ToRef = "d", EdgeType = "KNOWS", Confidence = 0.99 } }
                                };
                                SubgraphMerger merger = new SubgraphMerger(server.Graph);
                                NodeMergeResult nodes = await merger.MergeNodesAsync(again, tenantId, subjectId, null, "job_b", ct);
                                await merger.ConsolidateEdgesAsync(again, nodes.RefToId, null, "job_b", ct);
                                GraphEdge? after = await server.Graph.ReadEdgeAsync(edge.Id);
                                Check(after != null && after.Tags[Ontology.TagConfidence] == "0.250", "the curated confidence is kept: " + (after == null ? "gone" : after.Tags[Ontology.TagConfidence]));
                                Check(after!.Tags[Ontology.TagCorroborationCount] == "2", "the re-assertion still counts as corroboration");

                                await server.Graph.DeleteByJobAsync("job_a");
                                Check(await server.Graph.ReadNodeAsync(kept.Id) != null, "the curated node survives job deletion");
                                Check(await server.Graph.ReadNodeAsync(dropped.Id) == null, "the uncurated node goes with its job");
                            }
                        }),

                    new TestCaseDescriptor("GraphCuration", "Rbac_ViewerEditorAndNoRole", "A viewer reads but cannot edit or delete, an editor (Write covers delete) edits and deletes, and a user without a role is refused",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string admin = await AdminAsync(server, ct);
                                string url = server.BaseUrl + "/v1.0";
                                string subjectId = await ApiClientHelper.CreateConfiguredSubjectAsync(server.BaseUrl, admin, ct);
                                string tenantId = await TenantOfAsync(server, subjectId, ct);
                                GraphNode node = await SeedNodeAsync(server, tenantId, subjectId, "Person", "Read Me", "job_a");
                                string viewer = await UserWithRoleAsync(server, admin, "viewer@pneuma", "Viewer", ct);
                                string editor = await UserWithRoleAsync(server, admin, "editor@pneuma", "Editor", ct);
                                string plain = await UserWithRoleAsync(server, admin, "plain@pneuma", null, ct);
                                string create = "{\"subjectId\":\"" + subjectId + "\",\"nodeType\":\"Person\",\"name\":\"New\"}";

                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/nodes", viewer, null, ct), 200, null);
                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes", viewer, create, ct), 403, null);
                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes", editor, create, ct), 201, null);
                                Expect(await Call(HttpMethod.Delete, url + "/graph/nodes/" + node.Id, viewer, null, ct), 403, null);
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/edits", viewer, null, ct), 200, null);
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/nodes", plain, null, ct), 403, null);
                                Expect(await Call(HttpMethod.Post, url + "/graph/nodes", plain, create.Replace("New", "Other"), ct), 403, null);
                                Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/nodes", null, null, ct), 401, null);
                                Expect(await Call(HttpMethod.Delete, url + "/graph/nodes/" + node.Id, editor, null, ct), 200, null);
                            }
                        }),

                    new TestCaseDescriptor("GraphCuration", "Mcp_EditAndExploreTools", "The MCP graph tools list, create, change, explain, delete, and revert, and report errors as JSON-RPC errors",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string token = await AdminAsync(server, ct);
                                string mcp = server.BaseUrl + "/mcp";
                                string subjectId = await ApiClientHelper.CreateConfiguredSubjectAsync(server.BaseUrl, token, ct);
                                Expect(await Call(HttpMethod.Post, mcp, token, Rpc("tools/list", "{}"), ct), 200, "pneuma_graph_revert_edit");

                                ApiResult created = Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_graph_create_node", "{\"subjectId\":\"" + subjectId + "\",\"nodeType\":\"Person\",\"name\":\"Mcp Person\"}"), ct), 200, "curated");
                                Check(!created.Body.Contains("\"error\"", StringComparison.Ordinal), "create succeeded: " + created.Body);
                                Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_graph_search_nodes", "{\"subjectId\":\"" + subjectId + "\",\"q\":\"mcp\"}"), ct), 200, "Mcp Person");
                                string nodeId = (await server.Graph.SearchNodesByTagsAsync(new Dictionary<string, string> { { Ontology.TagSubjectId, subjectId } }, 10)).First(n => n.Name == "Mcp Person").Id;
                                Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_graph_update_node", "{\"nodeId\":\"" + nodeId + "\",\"content\":\"edited\"}"), ct), 200, "edited");
                                Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_graph_node_provenance", "{\"nodeId\":\"" + nodeId + "\"}"), ct), 200, null);
                                Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_graph_delete_node", "{\"nodeId\":\"" + nodeId + "\"}"), ct), 200, "Delete");
                                ApiResult edits = Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_graph_list_edits", "{\"subjectId\":\"" + subjectId + "\"}"), ct), 200, "gedit_");
                                List<GraphEdit> stored = await server.Database.GraphEdits.EnumerateBySubjectAsync(await TenantOfAsync(server, subjectId, ct), subjectId, null, 0, 10, ct);
                                Check(stored.Count == 3, "three edits were stored, got " + stored.Count);
                                Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_graph_revert_edit", "{\"editId\":\"" + stored[0].Id + "\"}"), ct), 200, "Create");
                                Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_graph_revert_edit", "{\"editId\":\"" + stored[0].Id + "\"}"), ct), 200, "-32009");
                                Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_graph_update_node", "{\"nodeId\":\"node_missing\"}"), ct), 200, "-32004");
                                Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_verify_sources", "{\"subjectId\":\"" + subjectId + "\"}"), ct), 200, "checked");
                                Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_verify_audit_chain", "{}"), ct), 200, "valid");
                            }
                        }),

                    new TestCaseDescriptor("GraphCuration", "Health_LiveAndReady", "Liveness answers anonymously; readiness answers 503 until startup completes, then 200",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string url = server.BaseUrl + "/v1.0/api/health";
                                Expect(await Call(HttpMethod.Get, url + "/live", null, null, ct), 200, "\"status\":\"live\"");
                                Expect(await Call(HttpMethod.Get, url + "/ready", null, null, ct), 200, "\"status\":\"ready\"");
                                server.Server.StartupComplete = false;
                                Expect(await Call(HttpMethod.Get, url + "/ready", null, null, ct), 503, "\"status\":\"starting\"");
                                server.Server.StartupComplete = true;
                                Expect(await Call(HttpMethod.Get, url, null, null, ct), 200, "0.2.0");
                            }
                        }),

                    new TestCaseDescriptor("GraphCuration", "SubjectDelete_RemovesEditsAndSuppressions", "Deleting a subject removes its graph edits and suppressions",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string token = await AdminAsync(server, ct);
                                string url = server.BaseUrl + "/v1.0";
                                string subjectId = await ApiClientHelper.CreateConfiguredSubjectAsync(server.BaseUrl, token, ct);
                                string tenantId = await TenantOfAsync(server, subjectId, ct);
                                GraphNode node = await SeedNodeAsync(server, tenantId, subjectId, "Person", "Gone Soon", "job_a");
                                Expect(await Call(HttpMethod.Delete, url + "/graph/nodes/" + node.Id, token, null, ct), 200, null);
                                Check(await server.Database.GraphSuppressions.CountBySubjectAsync(tenantId, subjectId, ct) == 1, "one suppression before");
                                CascadeDeletionService cascade = new CascadeDeletionService(server.Database, new NullArtifactStore(), server.Recall, new FakeGraphRepositoryFactory(server.Graph), server.Blobs, server.Recall, new FakeLiteGraphTenantAdmin());
                                Check(await cascade.DeleteSubjectCascadeAsync(tenantId, subjectId, ct), "the subject cascade ran");
                                Check(await server.Database.GraphEdits.CountBySubjectAsync(tenantId, subjectId, null, ct) == 0, "edits removed");
                                Check(await server.Database.GraphSuppressions.CountBySubjectAsync(tenantId, subjectId, ct) == 0, "suppressions removed");
                            }
                        })
                });
        }

        private static async Task<GraphNode> SeedNodeAsync(TestServer server, string tenantId, string subjectId, string nodeType, string name, string jobId)
        {
            GraphNode node = new GraphNode { NodeType = nodeType, Name = name, CanonicalName = name };
            node.Tags[Ontology.TagTenantId] = tenantId;
            node.Tags[Ontology.TagSubjectId] = subjectId;
            node.Tags[Ontology.TagNodeType] = nodeType;
            node.Tags[Ontology.TagCanonicalName] = name;
            node.Tags[Ontology.TagAssertedByJob] = jobId;
            return await server.Graph.CreateNodeAsync(node);
        }

        private static async Task<GraphEdge> SeedEdgeAsync(TestServer server, string fromId, string toId, string edgeType, string jobId)
        {
            GraphEdge edge = new GraphEdge { FromNodeId = fromId, ToNodeId = toId, EdgeType = edgeType };
            edge.Tags[Ontology.TagConfidence] = "0.700";
            edge.Tags[Ontology.TagCorroborationCount] = "1";
            edge.Tags[Ontology.TagAssertedByJob] = jobId;
            return await server.Graph.CreateEdgeAsync(edge);
        }

        private static async Task<string> TenantOfAsync(TestServer server, string subjectId, CancellationToken ct)
        {
            foreach (Tenant tenant in await server.Database.Tenants.EnumerateAsync(ct))
            {
                if (await server.Database.Subjects.ReadAsync(tenant.Id, subjectId, ct) != null) return tenant.Id;
            }
            throw new Exception("subject " + subjectId + " has no tenant");
        }

        private static async Task<string> UserWithRoleAsync(TestServer server, string adminToken, string email, string? roleName, CancellationToken ct)
        {
            Expect(await Call(HttpMethod.Post, server.BaseUrl + "/v1.0/users", adminToken, "{\"email\":\"" + email + "\",\"password\":\"pw\",\"firstName\":\"Test\",\"lastName\":\"User\"}", ct), 201, null);
            if (roleName != null)
            {
                List<Tenant> tenants = await server.Database.Tenants.EnumerateAsync(ct);
                string tenantId = (tenants.FirstOrDefault(t => t.Name == "System") ?? tenants.First()).Id;
                User user = await server.Database.Users.ReadByEmailAsync(tenantId, email, ct) ?? throw new Exception("user missing");
                UserRole role = await server.Database.Roles.ReadByNameAsync(null, roleName, ct) ?? throw new Exception(roleName + " role missing");
                await server.Database.UserRoleAssignments.CreateAsync(new UserRoleAssignment { TenantId = tenantId, UserId = user.Id, RoleId = role.Id, RoleName = role.Name }, ct);
            }
            return await ApiClientHelper.LoginAsync(server.BaseUrl, email, "pw", ct);
        }

        private static Task<string> AdminAsync(TestServer server, CancellationToken ct)
        {
            return ApiClientHelper.LoginAsync(server.BaseUrl, "admin@pneuma", "password", ct);
        }

        private static Task<ApiResult> Call(HttpMethod method, string url, string? token, string? body, CancellationToken ct)
        {
            return ApiClientHelper.CallAsync(method, url, token, body, ct);
        }

        private static string Rpc(string method, string parameters)
        {
            return "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + parameters + "}";
        }

        private static string Tool(string name, string arguments)
        {
            return Rpc("tools/call", "{\"name\":\"" + name + "\",\"arguments\":" + arguments + "}");
        }

        private static string Str(string body, string property)
        {
            return Json(body).GetProperty(property).GetString() ?? String.Empty;
        }

        private static JsonElement Json(string body)
        {
            using (JsonDocument doc = JsonDocument.Parse(body))
            {
                return doc.RootElement.Clone();
            }
        }

        private static ApiResult Expect(ApiResult result, int status, string? contains)
        {
            if (result.StatusCode != status) throw new Exception("expected " + status + ", got " + result.StatusCode + " " + result.Body);
            if (contains != null && !result.Body.Contains(contains, StringComparison.Ordinal)) throw new Exception("expected the body to contain " + contains + ": " + result.Body);
            return result;
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
