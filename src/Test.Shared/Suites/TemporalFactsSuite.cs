namespace Test.Shared.Suites
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net.Http;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Integrations;
    using Pneuma.Core.Models;
    using Pneuma.Core.Ontologies;
    using Pneuma.Core.Serialization;
    using Test.Shared.Support;
    using Touchstone.Core;

    /// <summary>
    /// Valid time on relationships: partial-date periods, bounds from the classifier, time-aware consolidation, one-at-a-time
    /// supersession, time-aware cardinality, <c>asOf</c> on graph reads over REST and MCP, valid time in the graph editor,
    /// and the healed classifier output prompt.
    /// </summary>
    public static class TemporalFactsSuite
    {
        /// <summary>Build the suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: "TemporalFacts",
                displayName: "Temporal facts",
                cases: new List<TestCaseDescriptor>
                {
                    new TestCaseDescriptor("TemporalFacts", "Period_ParseAndOverlap", "Partial dates normalize, denote their whole period, and overlap with open bounds",
                        executeAsync: ct =>
                        {
                            Check(TemporalPeriod.Normalize("1914") == "1914", "a year");
                            Check(TemporalPeriod.Normalize(" 1914-02 ") == "1914-02", "a month, trimmed");
                            Check(TemporalPeriod.Normalize("1939-01-24T10:00:00Z") == "1939-01-24", "a date-time is cut to its date");
                            Check(TemporalPeriod.Normalize("1914-02-30") == null, "an impossible day");
                            Check(TemporalPeriod.Normalize("1914-13") == null, "an impossible month");
                            Check(TemporalPeriod.Normalize("c. 1914") == null && TemporalPeriod.Normalize("1914-1920") == null && TemporalPeriod.Normalize("14") == null, "free text and ranges");
                            Check(TemporalPeriod.Normalize("<optional start date>") == null && TemporalPeriod.Normalize("") == null, "placeholders and empty");

                            Check(TemporalPeriod.StartOf("1914") == new DateTime(1914, 1, 1, 0, 0, 0, DateTimeKind.Utc), "a year starts on 1 January");
                            Check(TemporalPeriod.EndOf("1939")!.Value.Date == new DateTime(1939, 12, 31), "a year ends on 31 December");
                            Check(TemporalPeriod.EndOf("2024-02")!.Value.Day == 29, "a month ends on its last day");

                            TemporalPeriod tenure = TemporalPeriod.FromBounds("1914", "1939");
                            Check(tenure.Overlaps(Point("1925")) && tenure.Overlaps(Point("1939-12-31")), "inside and on the inclusive end");
                            Check(!tenure.Overlaps(Point("1940")) && !tenure.Overlaps(Point("1913-12")), "outside on either side");
                            Check(TemporalPeriod.FromBounds(null, "1920").Overlaps(Point("1800")), "no start is open to the past");
                            Check(TemporalPeriod.FromBounds("1931", null).Overlaps(Point("2025")), "no end is open to the future");
                            Check(TemporalPeriod.Always.Overlaps(Point("0001")) && !TemporalPeriod.Always.IsBounded, "undated overlaps everything");
                            Check(TemporalPeriod.FromBounds("garbage", null).Equals(TemporalPeriod.Always) || !TemporalPeriod.FromBounds("garbage", null).IsBounded, "a bad bound is open");
                            TemporalPeriod? none;
                            Check(!TemporalPeriod.TryParsePoint("soon", out none) && none == null, "a bad asOf does not parse");

                            List<GraphEdge> edges = new List<GraphEdge> { Dated("e1", "1914", "1939"), Dated("e2", "1940", null), Dated("e3", null, null) };
                            List<string> kept = TemporalPeriod.Filter(edges, Point("1925")).Select(e => e.Id).ToList();
                            Check(kept.SequenceEqual(new[] { "e1", "e3" }), "asOf keeps valid and undated edges: " + String.Join(",", kept));
                            Check(TemporalPeriod.Filter(edges, null).Count == 3, "no asOf keeps everything");
                            return Task.CompletedTask;
                        }),

                    new TestCaseDescriptor("TemporalFacts", "Classifier_ReadsBoundsLeniently", "Bounds parse as strings, numbers, or absent, and an odd value never fails the document",
                        executeAsync: ct =>
                        {
                            string reply = "{\"nodes\":[],\"edges\":[" +
                                "{\"fromRef\":\"a\",\"toRef\":\"b\",\"edgeType\":\"HEADED_BY\",\"validFrom\":1914,\"validTo\":\"1939-01\"}," +
                                "{\"fromRef\":\"a\",\"toRef\":\"c\",\"edgeType\":\"HEADED_BY\",\"validFrom\":{\"year\":1940},\"validTo\":null}," +
                                "{\"fromRef\":\"a\",\"toRef\":\"d\",\"edgeType\":\"HEADED_BY\"}]}";
                            CandidateSubgraph subgraph = Json.Deserialize<CandidateSubgraph>(reply) ?? throw new Exception("reply");
                            Check(subgraph.Edges[0].ValidFrom == "1914" && subgraph.Edges[0].ValidTo == "1939-01", "a numeric year reads as text");
                            Check(subgraph.Edges[1].ValidFrom == null && subgraph.Edges[1].ValidTo == null, "an object and null read as absent");
                            Check(subgraph.Edges[2].ValidFrom == null, "absent stays absent");
                            Check(PolyPromptClassifier.DefaultOutputContract.Contains("validFrom", StringComparison.Ordinal) && PolyPromptClassifier.DefaultOutputContract.Contains("Never guess a date", StringComparison.Ordinal), "the output contract asks for stated bounds only");
                            return Task.CompletedTask;
                        }),

                    new TestCaseDescriptor("TemporalFacts", "Merge_ConsolidatesByPeriod", "A re-assertion joins an overlapping edge and fills its bounds; a separate period becomes its own edge",
                        executeAsync: async ct =>
                        {
                            FakeLiteGraphClient graph = new FakeLiteGraphClient();
                            DateTime clock = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
                            SubgraphMerger merger = new SubgraphMerger(graph) { UtcNow = () => clock };

                            MergeResult first = await merger.MergeAsync(Affiliation(null, null), "ten_1", "sub_1", null, "job_1", ct);
                            GraphEdge edge = (await graph.GetEdgesAsync(first.RefToId["p"], ct)).Single(e => e.EdgeType == "AFFILIATED_WITH");
                            Check(edge.Tags[Ontology.TagObservedUtc] == "2026-12-16T12:00:00.000Z", "observed time is recorded: " + edge.Tags[Ontology.TagObservedUtc]);
                            Check(!edge.Tags.ContainsKey(Ontology.TagValidFrom), "an undated assertion stays open");

                            await merger.MergeAsync(Affiliation("1914", "1920"), "ten_1", "sub_1", null, "job_2", ct);
                            List<GraphEdge> edges = (await graph.GetEdgesAsync(first.RefToId["p"], ct)).Where(e => e.EdgeType == "AFFILIATED_WITH").ToList();
                            Check(edges.Count == 1, "a dated re-assertion of an undated edge consolidates, got " + edges.Count);
                            Check(edges[0].Tags[Ontology.TagValidFrom] == "1914" && edges[0].Tags[Ontology.TagValidTo] == "1920", "the missing bounds are filled");
                            Check(edges[0].Tags[Ontology.TagCorroborationCount] == "2", "it counts as corroboration");

                            await merger.MergeAsync(Affiliation("1931", null), "ten_1", "sub_1", null, "job_3", ct);
                            edges = (await graph.GetEdgesAsync(first.RefToId["p"], ct)).Where(e => e.EdgeType == "AFFILIATED_WITH").ToList();
                            Check(edges.Count == 2, "a separate later period is its own edge, got " + edges.Count);
                            Check(edges.Any(e => e.Tags.TryGetValue(Ontology.TagValidFrom, out string? v) && v == "1931" && !e.Tags.ContainsKey(Ontology.TagValidTo)), "the second period is open");

                            await merger.MergeAsync(Affiliation("1915", "1916"), "ten_1", "sub_1", null, "job_4", ct);
                            edges = (await graph.GetEdgesAsync(first.RefToId["p"], ct)).Where(e => e.EdgeType == "AFFILIATED_WITH").ToList();
                            Check(edges.Count == 2, "an overlapping period consolidates, got " + edges.Count);
                            Check(edges.Single(e => e.Tags[Ontology.TagValidFrom] == "1914").Tags[Ontology.TagValidTo] == "1920", "existing bounds are not overwritten");

                            await merger.MergeAsync(Affiliation("1950", "1940"), "ten_1", "sub_1", null, "job_5", ct);
                            edges = (await graph.GetEdgesAsync(first.RefToId["p"], ct)).Where(e => e.EdgeType == "AFFILIATED_WITH").ToList();
                            Check(edges.Count == 2, "reversed bounds are dropped, so the assertion joins an existing edge, got " + edges.Count);
                        }),

                    new TestCaseDescriptor("TemporalFacts", "Merge_OneAtATimeSupersedes", "Under a one-at-a-time rule a dated newer head closes the older one, an older head arriving late is closed, and undated or curated edges are left alone",
                        executeAsync: async ct =>
                        {
                            FakeLiteGraphClient graph = new FakeLiteGraphClient();
                            List<OntologyRule> rules = new List<OntologyRule> { new OntologyRule { RuleType = OntologyRuleTypeEnum.OneAtATime, NodeType = "Organization", EdgeType = "HEADED_BY" } };
                            SubgraphMerger merger = new SubgraphMerger(graph) { Rules = rules };

                            MergeResult a = await merger.MergeAsync(Head("Ada", "1914"), "ten_1", "sub_1", null, "job_1", ct);
                            string institute = a.RefToId["org"];
                            await merger.MergeAsync(Head("Babbage", "1939"), "ten_1", "sub_1", null, "job_2", ct);
                            GraphEdge ada = HeadEdge(await graph.GetEdgesAsync(institute, ct), graph, "Ada");
                            GraphEdge babbage = HeadEdge(await graph.GetEdgesAsync(institute, ct), graph, "Babbage");
                            Check(ada.Tags[Ontology.TagValidTo] == "1939" && ada.Tags[Ontology.TagSupersededBy] == babbage.Id, "the older head is closed where the newer starts");
                            Check(!babbage.Tags.ContainsKey(Ontology.TagValidTo), "the newer head stays open");

                            await merger.MergeAsync(Head("Curie", "1925"), "ten_1", "sub_1", null, "job_3", ct);
                            GraphEdge curie = HeadEdge(await graph.GetEdgesAsync(institute, ct), graph, "Curie");
                            Check(curie.Tags[Ontology.TagValidTo] == "1939" && curie.Tags[Ontology.TagSupersededBy] == babbage.Id, "a head arriving late is closed where the next one starts");
                            Check(HeadEdge(await graph.GetEdgesAsync(institute, ct), graph, "Ada").Tags[Ontology.TagValidTo] == "1939", "an already closed edge is not reopened or moved");

                            await merger.MergeAsync(Head("Darwin", null), "ten_1", "sub_1", null, "job_4", ct);
                            Check(!HeadEdge(await graph.GetEdgesAsync(institute, ct), graph, "Babbage").Tags.ContainsKey(Ontology.TagValidTo), "an undated head closes nothing");

                            GraphEdge current = HeadEdge(await graph.GetEdgesAsync(institute, ct), graph, "Babbage");
                            current.Tags[Ontology.TagCurated] = Ontology.CuratedTrue;
                            await graph.UpdateEdgeAsync(current, ct);
                            EdgeConsolidationResult result = await merger.ConsolidateEdgesAsync(Head("Euler", "1960"), (await merger.MergeNodesAsync(Head("Euler", "1960"), "ten_1", "sub_1", null, "job_5", ct)).RefToId, null, "job_5", ct);
                            Check(!HeadEdge(await graph.GetEdgesAsync(institute, ct), graph, "Babbage").Tags.ContainsKey(Ontology.TagValidTo), "a curated head is never closed by ingestion");
                            Check(result.SupersededCount == 1, "only the undated uncurated head is closed, got " + result.SupersededCount);

                            FakeLiteGraphClient plain = new FakeLiteGraphClient();
                            SubgraphMerger unruled = new SubgraphMerger(plain);
                            MergeResult b = await unruled.MergeAsync(Head("Ada", "1914"), "ten_1", "sub_1", null, "job_1", ct);
                            await unruled.MergeAsync(Head("Babbage", "1939"), "ten_1", "sub_1", null, "job_2", ct);
                            Check(!HeadEdge(await plain.GetEdgesAsync(b.RefToId["org"], ct), plain, "Ada").Tags.ContainsKey(Ontology.TagValidTo), "without a rule nothing is closed");
                        }),

                    new TestCaseDescriptor("TemporalFacts", "Rules_MaxOutgoingCountsConcurrent", "MaxOutgoing allows a succession of relationships over time but not two at once, and OneAtATime validates and renders",
                        executeAsync: ct =>
                        {
                            OntologyVersion version = OntologyTestData.Governed();
                            CandidateSubgraph succession = new CandidateSubgraph
                            {
                                Nodes = new List<CandidateNode>
                                {
                                    new CandidateNode { Ref = "w", NodeType = "Work", Name = "Atlas" },
                                    new CandidateNode { Ref = "p1", NodeType = "Person", Name = "Ada", Content = "x" },
                                    new CandidateNode { Ref = "p2", NodeType = "Person", Name = "Grace", Content = "x" }
                                },
                                Edges = new List<CandidateEdge>
                                {
                                    new CandidateEdge { FromRef = "w", ToRef = "p1", EdgeType = "CREATED_BY", Confidence = 0.9, ValidFrom = "1914", ValidTo = "1920" },
                                    new CandidateEdge { FromRef = "w", ToRef = "p2", EdgeType = "CREATED_BY", Confidence = 0.8, ValidFrom = "1921" }
                                }
                            };
                            OntologyRuleOutcome outcome = new OntologyRuleEngine(version).ApplyToCandidate(succession);
                            Check(!outcome.Violations.Any(v => v.RuleType == OntologyRuleTypeEnum.MaxOutgoing) && succession.Edges.Count == 2, "a succession is not a cardinality violation");

                            succession.Edges[1].ValidFrom = "1919";
                            outcome = new OntologyRuleEngine(version).ApplyToCandidate(succession);
                            Check(outcome.Violations.Count(v => v.RuleType == OntologyRuleTypeEnum.MaxOutgoing) == 1 && succession.Edges.Count == 1, "overlapping periods still break the rule");

                            List<GraphNode> nodes = new List<GraphNode> { Node("n1", "Work", "Book"), Node("n2", "Person", "Ada"), Node("n3", "Person", "Grace") };
                            List<GraphEdge> stored = new List<GraphEdge> { Dated("e1", "1914", "1920"), Dated("e2", "1921", null) };
                            foreach (GraphEdge e in stored)
                            {
                                e.EdgeType = "CREATED_BY";
                                e.FromNodeId = "n1";
                            }
                            stored[0].ToNodeId = "n2";
                            stored[1].ToNodeId = "n3";
                            Check(!new OntologyRuleEngine(version).ValidateGraph(nodes, stored).Any(v => v.RuleType == OntologyRuleTypeEnum.MaxOutgoing), "a stored succession is valid");
                            stored[1].Tags.Remove(Ontology.TagValidFrom);
                            Check(new OntologyRuleEngine(version).ValidateGraph(nodes, stored).Count(v => v.RuleType == OntologyRuleTypeEnum.MaxOutgoing) == 1, "an undated second creator overlaps");

                            OntologyVersion withRule = OntologyTestData.Governed();
                            withRule.Rules.Add(new OntologyRule { RuleType = OntologyRuleTypeEnum.OneAtATime, NodeType = "Person", EdgeType = "WORKS_FOR" });
                            Check(OntologyVersionValidator.Problems(withRule).Count == 0, "a valid one-at-a-time rule passes: " + String.Join(" | ", OntologyVersionValidator.Problems(withRule)));
                            withRule.Rules.Add(new OntologyRule { RuleType = OntologyRuleTypeEnum.OneAtATime, EdgeType = "NOT_DECLARED" });
                            Check(OntologyVersionValidator.Problems(withRule).Any(p => p.Contains("OneAtATime", StringComparison.Ordinal)), "an undeclared edge type is refused");
                            withRule.Rules.RemoveAt(withRule.Rules.Count - 1);
                            string rendered = OntologyDefinitionRenderer.Render(withRule);
                            Check(rendered.Contains("A Person has one WORKS_FOR relationship at a time", StringComparison.Ordinal), "the classifier is told: " + rendered);
                            Check(OntologyDiffer.Describe(withRule.Rules.Last()) == "Person has one WORKS_FOR at a time", "the diff describes it");
                            return Task.CompletedTask;
                        }),

                    new TestCaseDescriptor("TemporalFacts", "Routes_AsOf", "asOf narrows subgraph, path, edges, and neighbors over REST and MCP, and a bad asOf is 400",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string token = await ApiClientHelper.LoginAsync(server.BaseUrl, "admin@pneuma", "password", ct);
                                string url = server.BaseUrl + "/v1.0";
                                string subjectId = await ApiClientHelper.CreateConfiguredSubjectAsync(server.BaseUrl, token, ct);
                                string tenantId = await TenantOfAsync(server, subjectId, ct);
                                GraphNode institute = await SeedNodeAsync(server, tenantId, subjectId, "Organization", "Meridian Institute");
                                GraphNode ada = await SeedNodeAsync(server, tenantId, subjectId, "Person", "Ada");
                                GraphNode grace = await SeedNodeAsync(server, tenantId, subjectId, "Person", "Grace");
                                GraphNode city = await SeedNodeAsync(server, tenantId, subjectId, "Place", "Port Calder");
                                await SeedEdgeAsync(server, institute.Id, ada.Id, "HEADED_BY", "1914", "1939");
                                await SeedEdgeAsync(server, institute.Id, grace.Id, "HEADED_BY", "1939", null);
                                await SeedEdgeAsync(server, institute.Id, city.Id, "LOCATED_AT", null, null);

                                ApiResult all = Expect(await Call(HttpMethod.Get, url + "/graph/nodes/" + institute.Id + "/subgraph", token, null, ct), 200, grace.Id);
                                Check(all.Body.Contains(ada.Id, StringComparison.Ordinal), "without asOf every relationship is returned");
                                ApiResult early = Expect(await Call(HttpMethod.Get, url + "/graph/nodes/" + institute.Id + "/subgraph?asOf=1925", token, null, ct), 200, ada.Id);
                                Check(!early.Body.Contains(grace.Id, StringComparison.Ordinal), "1925 leaves out the later head");
                                Check(early.Body.Contains(city.Id, StringComparison.Ordinal), "an undated relationship always counts");
                                ApiResult late = Expect(await Call(HttpMethod.Get, url + "/graph/nodes/" + institute.Id + "/subgraph?asOf=1950-06", token, null, ct), 200, grace.Id);
                                Check(!late.Body.Contains(ada.Id, StringComparison.Ordinal), "1950 leaves out the earlier head");

                                Expect(await Call(HttpMethod.Get, url + "/graph/path?from=" + ada.Id + "&to=" + grace.Id + "&asOf=1939", token, null, ct), 200, "\"found\":true");
                                Expect(await Call(HttpMethod.Get, url + "/graph/path?from=" + ada.Id + "&to=" + grace.Id + "&asOf=1925", token, null, ct), 200, "\"found\":false");

                                ApiResult edges = Expect(await Call(HttpMethod.Get, url + "/graph/nodes/" + institute.Id + "/edges?asOf=1925", token, null, ct), 200, ada.Id);
                                Check(!edges.Body.Contains(grace.Id, StringComparison.Ordinal), "edges asOf filters");
                                ApiResult neighbors = Expect(await Call(HttpMethod.Get, url + "/graph/nodes/" + institute.Id + "/neighbors?asOf=1950", token, null, ct), 200, grace.Id);
                                Check(!neighbors.Body.Contains(ada.Id, StringComparison.Ordinal), "neighbors asOf filters");

                                Expect(await Call(HttpMethod.Get, url + "/graph/nodes/" + institute.Id + "/subgraph?asOf=last-year", token, null, ct), 400, "asOf");
                                Expect(await Call(HttpMethod.Get, url + "/graph/nodes/" + institute.Id + "/edges?asOf=1914-13", token, null, ct), 400, "asOf");

                                string mcp = server.BaseUrl + "/mcp";
                                ApiResult mcpEarly = Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_graph_subgraph", "{\"nodeId\":\"" + institute.Id + "\",\"asOf\":1925}"), ct), 200, ada.Id);
                                Check(!mcpEarly.Body.Contains(grace.Id, StringComparison.Ordinal), "the MCP subgraph honors a numeric asOf");
                                ApiResult mcpNeighbors = Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_get_neighbors", "{\"id\":\"" + institute.Id + "\",\"asOf\":\"1950\"}"), ct), 200, grace.Id);
                                Check(!mcpNeighbors.Body.Contains(ada.Id, StringComparison.Ordinal), "the MCP neighbors tool honors asOf");
                                Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_graph_path", "{\"fromNodeId\":\"" + ada.Id + "\",\"toNodeId\":\"" + grace.Id + "\",\"asOf\":\"never\"}"), ct), 200, "asOf must be a date");
                            }
                        }),

                    new TestCaseDescriptor("TemporalFacts", "Editor_ValidTime", "The editor sets, validates, clears, and reverts valid time, and allows one relationship twice over separate periods",
                        executeAsync: async ct =>
                        {
                            await using (TestServer server = await TestServer.CreateAsync(ct))
                            {
                                string token = await ApiClientHelper.LoginAsync(server.BaseUrl, "admin@pneuma", "password", ct);
                                string url = server.BaseUrl + "/v1.0";
                                string subjectId = await ApiClientHelper.CreateConfiguredSubjectAsync(server.BaseUrl, token, ct);
                                string tenantId = await TenantOfAsync(server, subjectId, ct);
                                GraphNode ada = await SeedNodeAsync(server, tenantId, subjectId, "Person", "Ada");
                                GraphNode institute = await SeedNodeAsync(server, tenantId, subjectId, "Organization", "Meridian Institute");
                                string edgeBody = "{\"fromNodeId\":\"" + ada.Id + "\",\"toNodeId\":\"" + institute.Id + "\",\"edgeType\":\"AFFILIATED_WITH\"";

                                ApiResult created = Expect(await Call(HttpMethod.Post, url + "/graph/edges", token, edgeBody + ",\"validFrom\":\"1914\",\"validTo\":\"1920-06-30\"}", ct), 201, "\"validFrom\":\"1914\"");
                                string edgeId = Str(created.Body, "id");
                                Check(created.Body.Contains("\"validTo\":\"1920-06-30\"", StringComparison.Ordinal) && created.Body.Contains("observedUtc", StringComparison.Ordinal), "bounds and observed time are stored");

                                Expect(await Call(HttpMethod.Post, url + "/graph/edges", token, edgeBody + ",\"validFrom\":\"1919\"}", ct), 409, "overlapping");
                                ApiResult second = Expect(await Call(HttpMethod.Post, url + "/graph/edges", token, edgeBody + ",\"validFrom\":\"1931\"}", ct), 201, "1931");
                                Expect(await Call(HttpMethod.Post, url + "/graph/edges", token, edgeBody + ",\"validFrom\":\"around 1914\"}", ct), 400, "validFrom must be a date");
                                Expect(await Call(HttpMethod.Post, url + "/graph/edges", token, edgeBody + ",\"validFrom\":\"1950\",\"validTo\":\"1940\"}", ct), 400, "must not be after");
                                Expect(await Call(HttpMethod.Post, url + "/graph/edges", token, edgeBody + ",\"tags\":{\"validFrom\":\"1914\"}}", ct), 400, "ReservedTag");

                                Expect(await Call(HttpMethod.Put, url + "/graph/edges/" + Str(second.Body, "id"), token, "{\"validFrom\":\"1920\"}", ct), 409, "overlapping");
                                ApiResult cleared = Expect(await Call(HttpMethod.Put, url + "/graph/edges/" + edgeId, token, "{\"validTo\":\"\"}", ct), 409, null);
                                Check(cleared.Body.Contains("overlapping", StringComparison.Ordinal), "reopening the first period would overlap the second");
                                ApiResult moved = Expect(await Call(HttpMethod.Put, url + "/graph/edges/" + edgeId, token, "{\"validTo\":\"1921\"}", ct), 200, "\"validTo\":\"1921\"");
                                Check(moved.Body.Contains("\"validFrom\":\"1914\"", StringComparison.Ordinal), "an omitted bound is kept");

                                ApiResult edits = Expect(await Call(HttpMethod.Get, url + "/subjects/" + subjectId + "/graph/edits?entityId=" + edgeId, token, null, ct), 200, null);
                                string updateEditId = ParseJson(edits.Body).GetProperty("objects")[0].GetProperty("id").GetString() ?? String.Empty;
                                Expect(await Call(HttpMethod.Post, url + "/graph/edits/" + updateEditId + "/revert", token, "{\"reason\":\"undo\"}", ct), 200, null);
                                ApiResult reverted = Expect(await Call(HttpMethod.Get, url + "/graph/nodes/" + ada.Id + "/edges", token, null, ct), 200, "1920-06-30");
                                Check(reverted.Body.Contains("1920-06-30", StringComparison.Ordinal), "revert restores the earlier bound");

                                Expect(await Call(HttpMethod.Delete, url + "/graph/edges/" + Str(second.Body, "id") + "?suppress=false", token, null, ct), 200, null);
                                ApiResult reopened = Expect(await Call(HttpMethod.Put, url + "/graph/edges/" + edgeId, token, "{\"validTo\":\"\"}", ct), 200, null);
                                Check(!reopened.Body.Contains("\"validTo\"", StringComparison.Ordinal), "an empty string clears a bound");

                                string mcp = server.BaseUrl + "/mcp";
                                ApiResult viaMcp = Expect(await Call(HttpMethod.Post, mcp, token, Tool("pneuma_graph_create_edge", "{\"fromNodeId\":\"" + institute.Id + "\",\"toNodeId\":\"" + ada.Id + "\",\"edgeType\":\"HEADED_BY\",\"validFrom\":1914,\"validTo\":\"1939\"}"), ct), 200, "1914");
                                Check(viaMcp.Body.Contains("1939", StringComparison.Ordinal) && !viaMcp.Body.Contains("\"error\"", StringComparison.Ordinal), "the MCP tool sets valid time: " + viaMcp.Body);
                            }
                        }),

                    new TestCaseDescriptor("TemporalFacts", "Prompt_HealsUneditedOutputFormat", "The stored classifier output format is upgraded when it is the previous default and left alone when edited",
                        executeAsync: async ct =>
                        {
                            await using DatabaseDriverBase db = await TestDatabase.CreateAsync(ct);
                            Prompt prompt = await db.Prompts.ReadByKeyAsync(null, "ontology.classify.format", ct) ?? throw new Exception("format prompt missing");
                            Check(prompt.Content == PolyPromptClassifier.DefaultOutputContract, "a new deployment seeds the current format");

                            prompt.Content = PolyPromptClassifier.PreviousOutputContract;
                            await db.Prompts.UpdateAsync(prompt, ct);
                            await FirstBootSeeder.SeedAsync(db, new SeedOptions { OllamaBaseUrl = "http://127.0.0.1:9" }, new Pneuma.Core.Security.Aes256Cipher("pneuma-test-signing-key-0001"), ct);
                            Prompt healed = await db.Prompts.ReadByKeyAsync(null, "ontology.classify.format", ct) ?? throw new Exception("format prompt missing");
                            Check(healed.Content == PolyPromptClassifier.DefaultOutputContract, "the previous default is upgraded");

                            healed.Content = PolyPromptClassifier.PreviousOutputContract + " Always answer in French.";
                            await db.Prompts.UpdateAsync(healed, ct);
                            await FirstBootSeeder.SeedAsync(db, new SeedOptions { OllamaBaseUrl = "http://127.0.0.1:9" }, new Pneuma.Core.Security.Aes256Cipher("pneuma-test-signing-key-0001"), ct);
                            Prompt kept = await db.Prompts.ReadByKeyAsync(null, "ontology.classify.format", ct) ?? throw new Exception("format prompt missing");
                            Check(kept.Content!.EndsWith("Always answer in French.", StringComparison.Ordinal), "an edited copy is left alone");
                        })
                });
        }

        private static TemporalPeriod Point(string value)
        {
            TemporalPeriod? period;
            if (!TemporalPeriod.TryParsePoint(value, out period) || period == null) throw new Exception("bad test date " + value);
            return period;
        }

        private static GraphEdge Dated(string id, string? validFrom, string? validTo)
        {
            GraphEdge edge = new GraphEdge { Id = id, EdgeType = "HEADED_BY", FromNodeId = "a", ToNodeId = id };
            if (validFrom != null) edge.Tags[Ontology.TagValidFrom] = validFrom;
            if (validTo != null) edge.Tags[Ontology.TagValidTo] = validTo;
            return edge;
        }

        private static GraphNode Node(string id, string type, string name)
        {
            return new GraphNode { Id = id, NodeType = type, Name = name, CanonicalName = name, Content = "x" };
        }

        private static CandidateSubgraph Affiliation(string? validFrom, string? validTo)
        {
            return new CandidateSubgraph
            {
                Nodes = new List<CandidateNode>
                {
                    new CandidateNode { Ref = "p", NodeType = "Person", Name = "Lucan Threlkeld", CanonicalName = "Lucan Threlkeld" },
                    new CandidateNode { Ref = "o", NodeType = "Organization", Name = "Meridian Institute", CanonicalName = "Meridian Institute" }
                },
                Edges = new List<CandidateEdge> { new CandidateEdge { FromRef = "p", ToRef = "o", EdgeType = "AFFILIATED_WITH", Confidence = 0.8, ValidFrom = validFrom, ValidTo = validTo } }
            };
        }

        private static CandidateSubgraph Head(string person, string? validFrom)
        {
            return new CandidateSubgraph
            {
                Nodes = new List<CandidateNode>
                {
                    new CandidateNode { Ref = "org", NodeType = "Organization", Name = "Meridian Institute", CanonicalName = "Meridian Institute" },
                    new CandidateNode { Ref = "head", NodeType = "Person", Name = person, CanonicalName = person }
                },
                Edges = new List<CandidateEdge> { new CandidateEdge { FromRef = "org", ToRef = "head", EdgeType = "HEADED_BY", Confidence = 0.8, ValidFrom = validFrom } }
            };
        }

        private static GraphEdge HeadEdge(List<GraphEdge> edges, FakeLiteGraphClient graph, string person)
        {
            foreach (GraphEdge edge in edges)
            {
                if (edge.EdgeType != "HEADED_BY") continue;
                GraphNode? target = graph.ReadNodeAsync(edge.ToNodeId).GetAwaiter().GetResult();
                if (target != null && target.Name == person) return edge;
            }
            throw new Exception("no HEADED_BY edge to " + person);
        }

        private static async Task<GraphNode> SeedNodeAsync(TestServer server, string tenantId, string subjectId, string nodeType, string name)
        {
            GraphNode node = new GraphNode { NodeType = nodeType, Name = name, CanonicalName = name };
            node.Tags[Ontology.TagTenantId] = tenantId;
            node.Tags[Ontology.TagSubjectId] = subjectId;
            node.Tags[Ontology.TagNodeType] = nodeType;
            node.Tags[Ontology.TagCanonicalName] = name;
            node.Tags[Ontology.TagAssertedByJob] = "job_seed";
            return await server.Graph.CreateNodeAsync(node);
        }

        private static async Task<GraphEdge> SeedEdgeAsync(TestServer server, string fromId, string toId, string edgeType, string? validFrom, string? validTo)
        {
            GraphEdge edge = new GraphEdge { FromNodeId = fromId, ToNodeId = toId, EdgeType = edgeType };
            edge.Tags[Ontology.TagConfidence] = "0.700";
            edge.Tags[Ontology.TagAssertedByJob] = "job_seed";
            if (validFrom != null) edge.Tags[Ontology.TagValidFrom] = validFrom;
            if (validTo != null) edge.Tags[Ontology.TagValidTo] = validTo;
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

        private static Task<ApiResult> Call(HttpMethod method, string url, string? token, string? body, CancellationToken ct)
        {
            return ApiClientHelper.CallAsync(method, url, token, body, ct);
        }

        private static string Tool(string name, string arguments)
        {
            return "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + name + "\",\"arguments\":" + arguments + "}}";
        }

        private static string Str(string body, string property)
        {
            return ParseJson(body).GetProperty(property).GetString() ?? String.Empty;
        }

        private static System.Text.Json.JsonElement ParseJson(string body)
        {
            using (System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(body))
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
