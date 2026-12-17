namespace Test.Shared.Suites
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling;
    using Pneuma.Core.Crawling.Crawlers;
    using Pneuma.Core.Crawling.Sql;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Ontologies;
    using Test.Shared.Support;
    using Touchstone.Core;

    /// <summary>The SQL crawler's Mapping mode: rows become nodes and relationships, checked against the subject's ontology.</summary>
    public static class SqlMappingSuite
    {
        #region Private-Members

        private const string _Suite = "SqlMapping";

        private const string _Staff =
            "CREATE TABLE staff (id TEXT PRIMARY KEY, name TEXT, title TEXT, dept TEXT, dept_name TEXT, started TEXT, ended TEXT, boss TEXT, bio TEXT, v INTEGER);" +
            "INSERT INTO staff VALUES ('e1', 'Ada Byron', 'Analyst', 'd1', 'Acme', '2020-03-01 00:00:00', NULL, 'e2', 'Ada writes programs for the engine.', 1)," +
            "('e2', 'Grace Hopper', 'Director', 'd1', 'Acme', '2018-01-15', '2024-06-30', NULL, NULL, 2);";

        private const string _Query = "SELECT * FROM staff";

        #endregion

        #region Public-Methods

        /// <summary>Build the suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: _Suite,
                displayName: "SQL crawler: Mapping mode",
                cases: new List<TestCaseDescriptor>
                {
                    Case("Rows_BecomeGraph", "Rows become nodes and dated relationships with provenance and no model call; text columns are indexed; a target named before its own row is filled in later", async (SqlFixture db, CrawlTestRig rig, StubModelServer model, CancellationToken ct) =>
                    {
                        CrawlPlan plan = await db.PlanAsync(rig, Settings(db), ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 2, 0, 0, 0, "first run");
                        CrawlAssert.Expect(model.ChatRequestCount == 0, "no model is called");

                        List<GraphNode> people = await NodesAsync(rig, "Person", ct).ConfigureAwait(false);
                        CrawlAssert.Expect(people.Count == 2, "two people, the manager merged with its own row: " + String.Join(", ", people.Select(p => p.Name)));
                        GraphNode ada = people.Single(p => p.Name == "Ada Byron");
                        GraphNode grace = people.Single(p => p.Name == "Grace Hopper");
                        GraphNode acme = (await NodesAsync(rig, "Organization", ct).ConfigureAwait(false)).Single();
                        CrawlAssert.Expect(ada.Tags[Ontology.PropertyTagPrefix + "jobTitle"] == "Analyst" && ada.Tags[Ontology.TagCrawlPlanId] == plan.Id && ada.Tags[Ontology.TagSourceObject] == _Query && ada.Tags[Ontology.TagSourceKey] == "e1", "properties and provenance on the node");
                        CrawlAssert.Expect(!grace.Tags.ContainsKey(Ontology.TagPlaceholder), "the placeholder became a named node");

                        GraphEdge works = (await EdgesAsync(rig, grace, "WORKS_FOR", ct).ConfigureAwait(false)).Single();
                        CrawlAssert.Expect(works.FromNodeId == grace.Id && works.ToNodeId == acme.Id && works.Tags[Ontology.TagValidFrom] == "2018-01-15" && works.Tags[Ontology.TagValidTo] == "2024-06-30", "a dated relationship: " + Tags(works));
                        CrawlAssert.Expect(works.Tags[Ontology.TagCrawlPlanId] == plan.Id && works.Tags[Ontology.TagSourceKey] == "e2" && works.Tags[Ontology.TagSourceObject] == _Query, "provenance on the relationship");
                        GraphEdge reports = (await EdgesAsync(rig, ada, "REPORTS_TO", ct).ConfigureAwait(false)).Single();
                        CrawlAssert.Expect(reports.FromNodeId == ada.Id && reports.ToNodeId == grace.Id, "a relationship between rows");
                        CrawlAssert.Expect(rig.H.Recall.AllDocumentTags().Count() == 1, "only the row with text is indexed: " + rig.H.Recall.AllDocumentTags().Count());
                    }),

                    Case("Changed_ReplacesWhatTheRowSaid", "A changed row replaces its properties and relationships, and a deleted row takes its contribution with it but not what others still support", async (SqlFixture db, CrawlTestRig rig, StubModelServer model, CancellationToken ct) =>
                    {
                        CrawlPlan plan = await db.PlanAsync(rig, Settings(db), ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        string adaId = (await NodesAsync(rig, "Person", ct).ConfigureAwait(false)).Single(p => p.Name == "Ada Byron").Id;

                        db.Execute("UPDATE staff SET name = 'Ada Lovelace', title = NULL, dept = 'd2', dept_name = 'Initech', started = '2025-01-01', v = 3 WHERE id = 'e1';");
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 1, 0, 1, "a changed row");
                        GraphNode ada = (await rig.H.Graph.ReadNodeAsync(adaId, ct).ConfigureAwait(false))!;
                        CrawlAssert.Expect(ada.Name == "Ada Lovelace" && !ada.Tags.ContainsKey(Ontology.PropertyTagPrefix + "jobTitle"), "the same node, renamed, without the cleared property: " + ada.Name);
                        List<GraphEdge> works = await EdgesAsync(rig, ada, "WORKS_FOR", ct).ConfigureAwait(false);
                        GraphNode initech = (await NodesAsync(rig, "Organization", ct).ConfigureAwait(false)).Single(o => o.Name == "Initech");
                        CrawlAssert.Expect(works.Count == 1 && works[0].ToNodeId == initech.Id && works[0].Tags[Ontology.TagValidFrom] == "2025-01-01", "the old employer's relationship is gone: " + String.Join(" / ", works.Select(Tags)));
                        CrawlAssert.Expect((await EdgesAsync(rig, ada, "REPORTS_TO", ct).ConfigureAwait(false)).Count == 1, "the unchanged relationship is there once");

                        db.Execute("DELETE FROM staff WHERE id = 'e1';");
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 1, 1, "a deleted row");
                        CrawlAssert.Expect(await rig.RunDeletionsAsync(plan.Id, ct).ConfigureAwait(false) == 1, "one link deleted");
                        CrawlAssert.Expect((await NodesAsync(rig, "Person", ct).ConfigureAwait(false)).Single().Name == "Grace Hopper", "only Grace is left");
                        CrawlAssert.Expect((await NodesAsync(rig, "Organization", ct).ConfigureAwait(false)).Single().Name == "Acme", "Initech went with its only row; Acme stays");
                    }),

                    Case("Deleted_TargetStillReferenced", "Deleting a row that another row points at keeps the node for the other row", async (SqlFixture db, CrawlTestRig rig, StubModelServer model, CancellationToken ct) =>
                    {
                        CrawlPlan plan = await db.PlanAsync(rig, Settings(db), ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        db.Execute("DELETE FROM staff WHERE id = 'e2';");
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 1, 1, "the manager's row is deleted");
                        await rig.RunDeletionsAsync(plan.Id, ct).ConfigureAwait(false);
                        GraphNode ada = (await NodesAsync(rig, "Person", ct).ConfigureAwait(false)).Single(p => p.Name == "Ada Byron");
                        GraphEdge reports = (await EdgesAsync(rig, ada, "REPORTS_TO", ct).ConfigureAwait(false)).Single();
                        GraphNode? boss = await rig.H.Graph.ReadNodeAsync(reports.ToNodeId, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(boss != null && !boss.Tags.Keys.Any(k => k.StartsWith(Ontology.PropertyTagPrefix, StringComparison.Ordinal)), "the manager stays, without the deleted row's properties");
                        CrawlAssert.Expect((await EdgesAsync(rig, boss!, "WORKS_FOR", ct).ConfigureAwait(false)).Count == 0, "the deleted row's own relationship is gone");
                    }),

                    Case("Resolution_MergesWithDocuments", "A mapped entity joins the one a document mentioned, a later document's variant joins the mapped one, and deleting the rows keeps what the documents said", async (SqlFixture db, CrawlTestRig rig, StubModelServer model, CancellationToken ct) =>
                    {
                        model.ChatText = "{\"nodes\":[{\"ref\":\"p\",\"nodeType\":\"Person\",\"name\":\"Dr. Grace Hopper\",\"content\":\"A pioneer.\",\"confidence\":0.9},{\"ref\":\"o\",\"nodeType\":\"Organization\",\"name\":\"Acme, Inc.\",\"confidence\":0.9}],\"edges\":[]}";
                        await rig.H.IngestAsync(new FakeContentFetcher("Dr. Grace Hopper spoke at Acme, Inc."), new FakeSemanticProcessor(), ct).ConfigureAwait(false);
                        string grace = (await NodesAsync(rig, "Person", ct).ConfigureAwait(false)).Single().Id;

                        CrawlPlan plan = await db.PlanAsync(rig, Settings(db), ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        List<GraphNode> people = await NodesAsync(rig, "Person", ct).ConfigureAwait(false);
                        GraphNode merged = people.Single(p => p.Id == grace);
                        CrawlAssert.Expect(people.Count == 2 && merged.Tags[Ontology.PropertyTagPrefix + "jobTitle"] == "Director" && merged.Content == "A pioneer.", "the row's properties joined the document's node: " + String.Join(", ", people.Select(p => p.Name)));
                        CrawlAssert.Expect((await NodesAsync(rig, "Organization", ct).ConfigureAwait(false)).Count == 1, "one Acme");

                        model.ChatText = "{\"nodes\":[{\"ref\":\"p\",\"nodeType\":\"Person\",\"name\":\"A. Byron\",\"confidence\":0.9}],\"edges\":[]}";
                        rig.H.EntityJudge = new FakeEntityJudge().Answer("A. Byron", EntityJudgeAnswerEnum.Yes, 0.95);
                        await rig.H.IngestOtherLinkAsync(new FakeContentFetcher("A. Byron wrote notes."), ct).ConfigureAwait(false);
                        CrawlAssert.Expect((await NodesAsync(rig, "Person", ct).ConfigureAwait(false)).Count == 2, "a document's variant joins the mapped node");

                        db.Execute("DELETE FROM staff;");
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        await rig.RunDeletionsAsync(plan.Id, ct).ConfigureAwait(false);
                        people = await NodesAsync(rig, "Person", ct).ConfigureAwait(false);
                        CrawlAssert.Expect(people.Count == 2 && people.All(p => !p.Tags.ContainsKey(Ontology.TagCrawlPlanId)), "both people stay for the documents, without the rows' provenance: " + String.Join(", ", people.Select(p => p.Name)));
                        CrawlAssert.Expect((await EdgesAsync(rig, people.Single(p => p.Id == grace), "WORKS_FOR", ct).ConfigureAwait(false)).Count == 0, "the rows' relationships are gone");
                    }),

                    Case("SameName_DifferentKeys", "Two rows with one name stay two nodes", async (SqlFixture db, CrawlTestRig rig, StubModelServer model, CancellationToken ct) =>
                    {
                        db.Execute("INSERT INTO staff VALUES ('e3', 'Ada Byron', 'Pilot', 'd1', 'Acme', NULL, NULL, NULL, NULL, 3);");
                        CrawlPlan plan = await db.PlanAsync(rig, Settings(db), ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 3, 0, 0, 0, "three rows");
                        CrawlAssert.Expect((await NodesAsync(rig, "Person", ct).ConfigureAwait(false)).Count(p => p.Name == "Ada Byron") == 2, "two people called Ada Byron");
                    }),

                    Case("Ontology_CheckedOnSave", "A mapping naming a type, relationship, or direction outside the ontology is refused, and so is a subject without an approved ontology", async (SqlFixture db, CrawlTestRig rig, StubModelServer model, CancellationToken ct) =>
                    {
                        SqlGraphMapping wrongNode = Mapping();
                        wrongNode.NodeType = "Planet";
                        await RefusedAsync(db, rig, wrongNode, "'Planet'", ct).ConfigureAwait(false);
                        SqlGraphMapping wrongEdge = Mapping();
                        wrongEdge.Edges[0].EdgeType = "ORBITS";
                        await RefusedAsync(db, rig, wrongEdge, "'ORBITS'", ct).ConfigureAwait(false);
                        SqlGraphMapping backwards = Mapping();
                        backwards.Edges[0].Incoming = true;
                        await RefusedAsync(db, rig, backwards, "from Organization to Person", ct).ConfigureAwait(false);
                        SqlGraphMapping reserved = Mapping();
                        reserved.Edges[0].EdgeType = Ontology.EdgeDerivedFromSource;
                        await RefusedAsync(db, rig, reserved, "reserved", ct).ConfigureAwait(false);
                        SqlGraphMapping incomplete = Mapping();
                        incomplete.NameColumn = String.Empty;
                        incomplete.Edges[0].TargetKeyColumn = null;
                        incomplete.Edges[0].TargetNameColumn = null;
                        await RefusedAsync(db, rig, incomplete, "nameColumn is required", ct).ConfigureAwait(false);
                        await RefusedAsync(db, rig, null, "mapping is required", ct).ConfigureAwait(false);

                        Pneuma.Core.Models.Subject subject = (await rig.H.Db.Subjects.ReadAsync(rig.H.TenantId, rig.H.SubjectId, ct).ConfigureAwait(false))!;
                        subject.OntologyVersionId = null;
                        await rig.H.Db.Subjects.UpdateAsync(subject, ct).ConfigureAwait(false);
                        await RefusedAsync(db, rig, Mapping(), "approved ontology", ct).ConfigureAwait(false);
                    }),

                    Case("Ontology_ChangedLater", "A run fails before reading or deleting anything when the subject's ontology no longer has the mapped types, and the connectivity test names the mapping", async (SqlFixture db, CrawlTestRig rig, StubModelServer model, CancellationToken ct) =>
                    {
                        CrawlPlan plan = await db.PlanAsync(rig, Settings(db), ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlPlan full = (await rig.Plans.ReadWithSecretsAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false))!;
                        ConnectivityResult good = await db.Crawler(rig).TestAsync(full, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(good.Success && good.Layers.Last().Name == "mapping", "the mapping is tested: " + CrawlAssert.Describe(good));

                        OntologyVersion narrower = OntologyTestData.Governed();
                        await rig.PinAsync(narrower, ct).ConfigureAwait(false);
                        db.Execute("DELETE FROM staff WHERE id = 'e1';");
                        CrawlOperation run = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(run.Status == CrawlOperationStatusEnum.Failed && run.Deleted == 0 && run.Error!.Contains("'REPORTS_TO'", StringComparison.Ordinal), "the run names the missing type: " + run.Status + " " + run.Error);
                        ConnectivityResult test = await db.Crawler(rig).TestAsync(full, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(!test.Success && test.Layers.Single(l => !l.Success).Name == "mapping", "the mapping layer fails: " + CrawlAssert.Describe(test));
                    })
                });
        }

        #endregion

        #region Private-Methods

        private static TestCaseDescriptor Case(string name, string description, Func<SqlFixture, CrawlTestRig, StubModelServer, CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(_Suite, name, description, executeAsync: async ct =>
            {
                using (SqlFixture db = new SqlFixture(_Staff))
                using (StubModelServer model = new StubModelServer())
                await using (CrawlTestRig rig = await CrawlTestRig.CreateAsync(model.BaseUrl, ct).ConfigureAwait(false))
                {
                    OntologyVersion version = OntologyTestData.Governed();
                    version.EdgeTypes.Add(new OntologyEdgeType { Name = "REPORTS_TO", Description = "Management." });
                    await rig.PinAsync(version, ct).ConfigureAwait(false);
                    await body(db, rig, model, ct).ConfigureAwait(false);
                }
            });
        }

        private static SqlGraphMapping Mapping()
        {
            SqlGraphMapping mapping = new SqlGraphMapping { NodeType = "Person", NameColumn = "name" };
            mapping.Properties.Add(new SqlPropertyMapping { Column = "title", Name = "jobTitle" });
            mapping.Edges.Add(new SqlEdgeMapping { EdgeType = "WORKS_FOR", TargetNodeType = "Organization", TargetKeyColumn = "dept", TargetNameColumn = "dept_name", ValidFromColumn = "started", ValidToColumn = "ended" });
            mapping.Edges.Add(new SqlEdgeMapping { EdgeType = "REPORTS_TO", TargetNodeType = "Person", TargetKeyColumn = "boss" });
            mapping.TextColumns.Add("bio");
            return mapping;
        }

        private static SqlCrawlSettings Settings(SqlFixture db)
        {
            SqlCrawlSettings settings = db.Settings(_Query, "v");
            settings.Mode = "Mapping";
            settings.Mapping = Mapping();
            return settings;
        }

        private static async Task RefusedAsync(SqlFixture db, CrawlTestRig rig, SqlGraphMapping? mapping, string reason, CancellationToken ct)
        {
            SqlCrawlSettings settings = Settings(db);
            settings.Mapping = mapping;
            string problem = String.Empty;
            try { await db.PlanAsync(rig, settings, ct).ConfigureAwait(false); }
            catch (InvalidOperationException e) { problem = e.Message; }
            CrawlAssert.Expect(problem.Contains(reason, StringComparison.Ordinal), "refused for " + reason + ": " + problem);
        }

        private static async Task<List<GraphNode>> NodesAsync(CrawlTestRig rig, string type, CancellationToken ct)
        {
            List<GraphNode> nodes = await rig.H.Graph.SearchNodesByTagsAsync(new Dictionary<string, string> { { Ontology.TagSubjectId, rig.H.SubjectId } }, 1000, ct).ConfigureAwait(false);
            return nodes.Where(n => n.NodeType == type).ToList();
        }

        private static async Task<List<GraphEdge>> EdgesAsync(CrawlTestRig rig, GraphNode from, string type, CancellationToken ct)
        {
            return (await rig.H.Graph.GetEdgesAsync(from.Id, ct).ConfigureAwait(false)).Where(e => e.EdgeType == type && e.FromNodeId == from.Id).ToList();
        }

        private static string Tags(GraphEdge edge)
        {
            return String.Join(", ", edge.Tags.Select(t => t.Key + "=" + t.Value));
        }

        #endregion
    }
}
