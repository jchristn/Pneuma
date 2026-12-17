namespace Test.Automated
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Sdk;
    using Pneuma.Sdk.Enums;
    using Pneuma.Sdk.Models;
    using Pneuma.Sdk.Requests;
    using Pneuma.Sdk.Responses;

    /// <summary>
    /// Automated smoke test that exercises the Pneuma C# SDK against a running server.
    /// Prints PASS/FAIL per step and exits non-zero on failure. If the server is unreachable,
    /// every live step is reported SKIPPED. Offline request-building steps always run against an in-memory handler.
    /// </summary>
    public static class Program
    {
        private const string BaseUrl = "http://127.0.0.1:8080";
        private const string AdminEmail = "admin@pneuma";
        private const string AdminPassword = "password";

        private static int _Passed = 0;
        private static int _Failed = 0;
        private static int _Skipped = 0;

        /// <summary>
        /// Entry point.
        /// </summary>
        /// <param name="args">Command-line arguments (unused).</param>
        /// <returns>Process exit code: 0 on success or when skipped, 1 on any failure.</returns>
        public static async Task<int> Main(string[] args)
        {
            Console.WriteLine();
            Console.WriteLine("Pneuma SDK Automated Tests");
            Console.WriteLine("Target: " + BaseUrl);
            Console.WriteLine(new string('-', 60));

            await RunOfflineStepsAsync().ConfigureAwait(false);

            using PneumaClient client = new PneumaClient(BaseUrl);

            if (!await IsServerReachableAsync(client).ConfigureAwait(false))
            {
                Console.WriteLine("Server is unreachable. Skipping live steps.");
                Skip("Health");
                Skip("Login");
                Skip("List tenants");
                Skip("List roles");
                Skip("List subjects");
                Skip("Create subject");
                Skip("Get subject by slug");
                Skip("Update subject");
                Skip("List history");
                Skip("List feedback");
                Skip("Submit link");
                Skip("Upload settings");
                Skip("Upload file");
                Skip("List jobs");
                Skip("Health live and ready");
                Skip("Graph curation");
                Skip("Provenance verify");
                Skip("Audit verify");
                Summarize();
                return _Failed == 0 ? 0 : 1;
            }

            await Step("Health", async () =>
            {
                HealthResponse health = await client.GetHealthAsync().ConfigureAwait(false);
                if (string.IsNullOrEmpty(health.Status)) throw new Exception("Empty health status.");
                Console.WriteLine("       status=" + health.Status + " version=" + health.Version);
            }).ConfigureAwait(false);

            await Step("Login", async () =>
            {
                TokenResponse tokenResponse = await client.LoginAsync(AdminEmail, AdminPassword).ConfigureAwait(false);
                if (string.IsNullOrEmpty(tokenResponse.Token)) throw new Exception("No token returned.");
                Console.WriteLine("       principal=" + tokenResponse.Email + " isAdmin=" + tokenResponse.IsAdmin);
            }).ConfigureAwait(false);

            await Step("List tenants", async () =>
            {
                EnumerationResult<Tenant> tenants = await client.ListTenantsAsync().ConfigureAwait(false);
                Console.WriteLine("       count=" + tenants.Objects.Count + " total=" + tenants.TotalRecords);
            }).ConfigureAwait(false);

            await Step("List roles", async () =>
            {
                EnumerationResult<UserRole> roles = await client.ListRolesAsync().ConfigureAwait(false);
                Console.WriteLine("       count=" + roles.Objects.Count + " total=" + roles.TotalRecords);
            }).ConfigureAwait(false);

            await Step("List subjects", async () =>
            {
                EnumerationResult<Subject> subjects = await client.ListSubjectsAsync().ConfigureAwait(false);
                Console.WriteLine("       count=" + subjects.Objects.Count + " total=" + subjects.TotalRecords);
            }).ConfigureAwait(false);

            string? createdSubjectId = null;
            string stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
            string createdSubjectSlug = "sdk-smoke-" + stamp;

            await Step("Create subject", async () =>
            {
                Subject subject = new Subject
                {
                    DisplayName = "SDK Smoke Test " + stamp,
                    Type = "Person",
                    Description = "Created by the Pneuma C# SDK automated test.",
                    UrlSlug = createdSubjectSlug,
                    ThinkingEnabled = true,
                    SystemPrompt = "Answer concisely.",
                    HistoryRetentionDays = 30
                };
                Subject created = await client.CreateSubjectAsync(subject).ConfigureAwait(false);
                if (string.IsNullOrEmpty(created.Id)) throw new Exception("Created subject has no id.");
                if (created.UrlSlug != createdSubjectSlug) throw new Exception("Created subject slug did not round-trip: " + created.UrlSlug);
                if (!created.ThinkingEnabled) throw new Exception("Created subject thinkingEnabled did not round-trip.");
                createdSubjectId = created.Id;
                Console.WriteLine("       id=" + created.Id + " slug=" + created.UrlSlug);
            }).ConfigureAwait(false);

            await Step("Get subject by slug", async () =>
            {
                Subject bySlug = await client.GetSubjectBySlugAsync(createdSubjectSlug).ConfigureAwait(false);
                if (bySlug.Id != createdSubjectId) throw new Exception("GetSubjectBySlug resolved the wrong subject.");
                Console.WriteLine("       resolved=" + bySlug.Id);
            }).ConfigureAwait(false);

            await Step("Update subject", async () =>
            {
                if (string.IsNullOrEmpty(createdSubjectId)) throw new Exception("No subject id from prior step.");
                Subject update = await client.GetSubjectAsync(createdSubjectId!).ConfigureAwait(false);
                update.SystemPrompt = "Answer concisely and cite sources.";
                update.ThinkingEnabled = false;
                Subject saved = await client.UpdateSubjectAsync(createdSubjectId!, update).ConfigureAwait(false);
                if (saved.SystemPrompt != "Answer concisely and cite sources.") throw new Exception("Updated systemPrompt did not persist.");
                if (saved.ThinkingEnabled) throw new Exception("Updated thinkingEnabled did not persist.");
                Console.WriteLine("       updated systemPrompt + thinkingEnabled");
            }).ConfigureAwait(false);

            await Step("Ontology lifecycle", async () =>
            {
                if (string.IsNullOrEmpty(createdSubjectId)) throw new Exception("No subject id from prior step.");
                OntologyDetail created = await client.CreateOntologyAsync(new OntologyCreateRequest { Name = "SDK Smoke Ontology " + stamp, Template = "Default" }).ConfigureAwait(false);
                OntologyVersion draft = created.Versions[0];
                if (draft.Status != OntologyVersionStatusEnum.Draft) throw new Exception("The first version should be a draft.");
                OntologyDefinitionResponse definition = await client.GetOntologyDefinitionAsync(draft.Id).ConfigureAwait(false);
                if (!definition.Definition.Contains("Node types:")) throw new Exception("The definition should list node types.");
                await client.ApproveOntologyVersionAsync(draft.Id, "Smoke approval").ConfigureAwait(false);
                SubjectOntologyView view = await client.SetSubjectOntologyAsync(createdSubjectId!, draft.Id).ConfigureAwait(false);
                if (view.Source != "Version") throw new Exception("The pinned version should be used.");
                await client.SetSubjectOntologyAsync(createdSubjectId!, null).ConfigureAwait(false);
                OntologyVersion retired = await client.RetireOntologyVersionAsync(draft.Id).ConfigureAwait(false);
                if (retired.Status != OntologyVersionStatusEnum.Retired) throw new Exception("The version should be retired.");
                await client.DeleteOntologyAsync(created.Ontology.Id).ConfigureAwait(false);
                Console.WriteLine("       ontology " + created.Ontology.Id + " approved, pinned, unpinned, retired, deleted");
            }).ConfigureAwait(false);

            await Step("List history", async () =>
            {
                EnumerationResult<ChatTurnRecord> history = await client.ListHistoryAsync().ConfigureAwait(false);
                Console.WriteLine("       count=" + history.Objects.Count + " total=" + history.TotalRecords);
            }).ConfigureAwait(false);

            await Step("List feedback", async () =>
            {
                EnumerationResult<ChatFeedbackDetail> feedback = await client.ListFeedbackAsync().ConfigureAwait(false);
                Console.WriteLine("       count=" + feedback.Objects.Count + " total=" + feedback.TotalRecords);
            }).ConfigureAwait(false);

            await Step("Submit link", async () =>
            {
                if (string.IsNullOrEmpty(createdSubjectId)) throw new Exception("No subject id from prior step.");
                SubmitLinkRequest request = new SubmitLinkRequest
                {
                    Url = "https://example.com/pneuma-sdk-smoke-test",
                    Title = "SDK smoke test link",
                    Labels = new List<string> { "sdk-smoke", "live" },
                    Tags = new Dictionary<string, string>
                    {
                        ["source"] = "sdk-test",
                        ["rights"] = "cleared"
                    }
                };
                SubjectLink link = await client.SubmitLinkAsync(createdSubjectId!, request).ConfigureAwait(false);
                if (string.IsNullOrEmpty(link.Id)) throw new Exception("Submitted link has no id.");
                if (!link.Labels.Contains("sdk-smoke") || !link.Labels.Contains("live")) throw new Exception("Submitted link labels did not round-trip: " + string.Join(",", link.Labels));
                if (!link.Tags.TryGetValue("source", out string? sourceTag) || sourceTag != "sdk-test") throw new Exception("Submitted link tag 'source' did not round-trip.");
                if (!link.Tags.TryGetValue("rights", out string? rightsTag) || rightsTag != "cleared") throw new Exception("Submitted link tag 'rights' did not round-trip.");
                Console.WriteLine("       linkId=" + link.Id + " status=" + link.Status + " labels=" + string.Join(",", link.Labels));
            }).ConfigureAwait(false);

            await Step("Upload settings", async () =>
            {
                UploadSettings settings = await client.GetUploadSettingsAsync().ConfigureAwait(false);
                if (settings.MaxUploadBytes <= 0) throw new Exception("No upload limit reported.");
                if (settings.SupportedTypes.Count == 0) throw new Exception("No supported types reported.");
                Console.WriteLine("       maxUploadBytes=" + settings.MaxUploadBytes + " types=" + settings.SupportedTypes.Count);
            }).ConfigureAwait(false);

            await Step("Upload file", async () =>
            {
                if (string.IsNullOrEmpty(createdSubjectId)) throw new Exception("No subject id from prior step.");
                byte[] file = Encoding.UTF8.GetBytes("# SDK upload\n\nUploaded by the Pneuma C# SDK automated test.");
                UploadFileOptions options = new UploadFileOptions
                {
                    ContentType = "text/markdown",
                    ExternalKey = "sdk-smoke-upload",
                    Labels = new List<string> { "sdk-smoke" },
                    Tags = new Dictionary<string, string> { ["source"] = "sdk-test" }
                };
                ContentSubmitResult uploaded = await client.UploadFileAsync(createdSubjectId!, file, "sdk smoke.md", options).ConfigureAwait(false);
                if (uploaded.Link == null || uploaded.Link.FileName != "sdk smoke.md") throw new Exception("The uploaded link should carry its file name.");
                if (string.IsNullOrEmpty(uploaded.JobId)) throw new Exception("No ingestion job was queued.");
                if (!uploaded.Link.Labels.Contains("sdk-smoke")) throw new Exception("Upload labels did not round-trip.");

                ContentSubmitResult replaced = await client.UploadFileAsync(createdSubjectId!, file, "sdk smoke v2.md", options).ConfigureAwait(false);
                if (!replaced.Replaced || replaced.Link?.Id != uploaded.Link.Id) throw new Exception("The same external key should replace the file.");

                LinkSourceFile source = await client.DownloadLinkSourceAsync(uploaded.Link.Id).ConfigureAwait(false);
                if (!source.Data.AsSpan().SequenceEqual(file)) throw new Exception("The downloaded source should equal the uploaded bytes.");
                if (source.FileName != "sdk smoke v2.md") throw new Exception("The download should be named after the file, got " + source.FileName);
                Console.WriteLine("       linkId=" + uploaded.Link.Id + " jobId=" + uploaded.JobId + " contentType=" + source.ContentType);
            }).ConfigureAwait(false);

            await Step("List jobs", async () =>
            {
                EnumerationResult<IngestionJob> jobs = await client.ListJobsAsync().ConfigureAwait(false);
                Console.WriteLine("       count=" + jobs.Objects.Count + " total=" + jobs.TotalRecords);
            }).ConfigureAwait(false);

            await Step("Health live and ready", async () =>
            {
                HealthStatusResponse live = await client.GetHealthLiveAsync().ConfigureAwait(false);
                if (live.Status != "live") throw new Exception("Unexpected live status " + live.Status);
                HealthStatusResponse ready = await client.GetHealthReadyAsync().ConfigureAwait(false);
                Console.WriteLine("       live=" + live.Status + " ready=" + ready.Status + " (" + ready.StatusCode + ")");
            }).ConfigureAwait(false);

            await Step("Graph curation", async () =>
            {
                if (string.IsNullOrEmpty(createdSubjectId)) throw new Exception("No subject id from prior step.");
                GraphNode node = await client.CreateGraphNodeAsync(new GraphNodeCreateRequest
                {
                    SubjectId = createdSubjectId!,
                    NodeType = "Person",
                    Name = "SDK Curated " + stamp,
                    Reason = "SDK smoke test"
                }).ConfigureAwait(false);
                EnumerationResult<GraphNode> found = await client.ListSubjectGraphNodesAsync(createdSubjectId!, q: "SDK Curated").ConfigureAwait(false);
                if (!found.Objects.Exists(n => n.Id == node.Id)) throw new Exception("The created node should be listed.");
                GraphNode updated = await client.UpdateGraphNodeAsync(node.Id, new GraphNodeUpdateRequest { Content = "Edited by the SDK.", Reason = "Add content" }).ConfigureAwait(false);
                if (updated.Content != "Edited by the SDK.") throw new Exception("The update did not persist.");
                EnumerationResult<GraphEdit> edits = await client.ListGraphEditsAsync(createdSubjectId!, node.Id).ConfigureAwait(false);
                if (edits.Objects.Count < 2) throw new Exception("Expected create and update edits.");
                GraphEdit revert = await client.RevertGraphEditAsync(edits.Objects[0].Id, "Undo").ConfigureAwait(false);
                if (revert.RevertsEditId != edits.Objects[0].Id) throw new Exception("The revert should reference the reverted edit.");
                GraphEdit deleted = await client.DeleteGraphNodeAsync(node.Id, true, "SDK cleanup").ConfigureAwait(false);
                if (deleted.Operation != GraphEditOperationEnum.Delete) throw new Exception("Expected a delete edit.");
                EnumerationResult<GraphSuppression> suppressions = await client.ListGraphSuppressionsAsync(createdSubjectId!).ConfigureAwait(false);
                GraphSuppression? suppression = suppressions.Objects.Find(x => x.EditId == deleted.Id);
                if (suppression == null) throw new Exception("The delete should have recorded a suppression.");
                await client.DeleteGraphSuppressionAsync(suppression.Id).ConfigureAwait(false);
                Console.WriteLine("       node=" + node.Id + " edits=" + edits.Objects.Count + " suppression lifted");
            }).ConfigureAwait(false);

            await Step("Provenance verify", async () =>
            {
                if (string.IsNullOrEmpty(createdSubjectId)) throw new Exception("No subject id from prior step.");
                ProvenanceVerifyResult result = await client.VerifySubjectProvenanceAsync(createdSubjectId!).ConfigureAwait(false);
                if (result.SubjectId != createdSubjectId) throw new Exception("Wrong subject verified.");
                Console.WriteLine("       checked=" + result.Checked + " matched=" + result.Matched + " mismatched=" + result.Mismatched);
            }).ConfigureAwait(false);

            await Step("Audit verify", async () =>
            {
                AuditVerifyResult result = await client.VerifyAuditChainAsync().ConfigureAwait(false);
                if (!result.Valid) throw new Exception("The audit chain is broken at " + result.BrokenAtSequence + ": " + result.Reason);
                Console.WriteLine("       checked=" + result.Checked + " unsealed=" + result.UnsealedCount);
            }).ConfigureAwait(false);

            Summarize();
            return _Failed == 0 ? 0 : 1;
        }

        private static async Task RunOfflineStepsAsync()
        {
            RecordingHandler handler = new RecordingHandler();
            using (HttpClient http = new HttpClient(handler))
            {
                using (PneumaClient client = new PneumaClient("http://localhost:8080", http, "tok"))
                {
                    await Step("Offline: list subject graph nodes builds the query", async () =>
                    {
                        handler.ResponseBody = "{\"success\":true,\"maxResults\":25,\"skip\":0,\"totalRecords\":1,\"recordsRemaining\":0,\"endOfResults\":true,\"objects\":[{\"id\":\"n1\",\"nodeType\":\"Person\",\"name\":\"Ada Lovelace\",\"labels\":[],\"tags\":{}}]}";
                        EnumerationResult<GraphNode> page = await client.ListSubjectGraphNodesAsync("sub 1", "Person", "ada", true, new EnumerationQuery { MaxResults = 25, Skip = 0 }).ConfigureAwait(false);
                        Expect(handler.Last.Method == "GET", "method");
                        Expect(handler.Last.PathAndQuery == "/v1.0/subjects/sub%201/graph/nodes?type=Person&q=ada&includeSystem=true&maxResults=25&skip=0", "path " + handler.Last.PathAndQuery);
                        Expect(page.Objects.Count == 1 && page.Objects[0].Name == "Ada Lovelace", "node deserialized");
                    }).ConfigureAwait(false);

                    await Step("Offline: crawl plan sends SharePoint settings", async () =>
                    {
                        handler.ResponseBody = "{\"id\":\"cpl_1\",\"type\":\"SharePoint\",\"sharePoint\":{\"tenantId\":\"t\",\"clientSecret\":null,\"sites\":[\"https://contoso.example/sites/hr\"]},\"secretsSet\":[\"clientSecret\"]}";
                        CrawlPlan plan = await client.CreateCrawlPlanAsync("sub_1", new CrawlPlanRequest
                        {
                            Name = "HR",
                            Type = CrawlPlanTypeEnum.SharePoint,
                            SharePoint = new SharePointCrawlSettings { TenantId = "t", ClientId = "c", ClientSecret = "s", Sites = new List<string> { "https://contoso.example/sites/hr" } }
                        }).ConfigureAwait(false);
                        Expect(handler.Last.Method == "POST" && handler.Last.PathAndQuery == "/v1.0/subjects/sub_1/crawl-plans", "path " + handler.Last.PathAndQuery);
                        Expect(handler.Last.Body!.Contains("\"type\":\"SharePoint\"") && handler.Last.Body.Contains("\"clientSecret\":\"s\""), "body " + handler.Last.Body);
                        Expect(plan.Type == CrawlPlanTypeEnum.SharePoint && plan.SharePoint!.Sites.Count == 1 && plan.SecretsSet.Contains("clientSecret"), "plan deserialized");
                    }).ConfigureAwait(false);

                    await Step("Offline: crawl plan sends a SQL graph mapping", async () =>
                    {
                        handler.ResponseBody = "{\"id\":\"cpl_2\",\"type\":\"Sql\",\"sql\":{\"provider\":\"MySql\",\"hostname\":\"db\",\"password\":null,\"mode\":\"Mapping\",\"mapping\":{\"nodeType\":\"Person\",\"nameColumn\":\"name\",\"properties\":[],\"edges\":[{\"edgeType\":\"WORKS_FOR\",\"targetNodeType\":\"Organization\",\"targetKeyColumn\":\"dept\",\"incoming\":false}],\"textColumns\":[]}},\"secretsSet\":[\"connectionString\"]}";
                        SqlGraphMapping mapping = new SqlGraphMapping { NodeType = "Person", NameColumn = "name" };
                        mapping.Edges.Add(new SqlEdgeMapping { EdgeType = "WORKS_FOR", TargetNodeType = "Organization", TargetKeyColumn = "dept" });
                        CrawlPlan plan = await client.CreateCrawlPlanAsync("sub_1", new CrawlPlanRequest
                        {
                            Name = "Staff",
                            Type = CrawlPlanTypeEnum.Sql,
                            Sql = new SqlCrawlSettings { Provider = "MySql", Hostname = "db", DatabaseName = "hr", Username = "reader", Password = "s", Query = "SELECT * FROM staff", KeyColumn = "id", Mode = "Mapping", Mapping = mapping }
                        }).ConfigureAwait(false);
                        Expect(handler.Last.Body!.Contains("\"hostname\":\"db\"") && handler.Last.Body.Contains("\"type\":\"Sql\"") && handler.Last.Body.Contains("\"targetKeyColumn\":\"dept\""), "body " + handler.Last.Body);
                        Expect(plan.Sql!.Mapping!.Edges[0].EdgeType == "WORKS_FOR" && plan.Sql.Hostname == "db" && plan.Sql.Password == null, "plan deserialized");
                    }).ConfigureAwait(false);

                    await Step("Offline: crawl plan sends Confluence, Jira, and ServiceNow settings", async () =>
                    {
                        handler.ResponseBody = "{\"id\":\"cpl_3\",\"type\":\"ServiceNow\",\"serviceNow\":{\"baseUrl\":\"https://desk.example\",\"password\":null,\"tables\":[\"kb_knowledge\"],\"pageSize\":100},\"secretsSet\":[\"password\"]}";
                        CrawlPlan plan = await client.CreateCrawlPlanAsync("sub_1", new CrawlPlanRequest
                        {
                            Name = "Desk",
                            Type = CrawlPlanTypeEnum.ServiceNow,
                            ServiceNow = new ServiceNowCrawlSettings { BaseUrl = "https://desk.example", Username = "reader", Password = "s" }
                        }).ConfigureAwait(false);
                        Expect(handler.Last.Body!.Contains("\"type\":\"ServiceNow\"") && handler.Last.Body.Contains("\"password\":\"s\""), "body " + handler.Last.Body);
                        Expect(plan.ServiceNow!.PageSize == 100 && plan.SecretsSet.Contains("password"), "plan deserialized");
                        await client.CreateCrawlPlanAsync("sub_1", new CrawlPlanRequest { Name = "Wiki", Type = CrawlPlanTypeEnum.Confluence, Confluence = new ConfluenceCrawlSettings { BaseUrl = "https://site.example", Email = "reader@site.example", ApiToken = "s", Spaces = new List<string> { "HR" } } }).ConfigureAwait(false);
                        Expect(handler.Last.Body!.Contains("\"type\":\"Confluence\"") && handler.Last.Body.Contains("\"spaces\":[\"HR\"]"), "body " + handler.Last.Body);
                        await client.CreateCrawlPlanAsync("sub_1", new CrawlPlanRequest { Name = "Issues", Type = CrawlPlanTypeEnum.Jira, Jira = new JiraCrawlSettings { BaseUrl = "https://site.example", Email = "reader@site.example", ApiToken = "s", Projects = new List<string> { "HR" } } }).ConfigureAwait(false);
                        Expect(handler.Last.Body!.Contains("\"type\":\"Jira\"") && handler.Last.Body.Contains("\"projects\":[\"HR\"]"), "body " + handler.Last.Body);
                    }).ConfigureAwait(false);

                    await Step("Offline: graph explorer reads", async () =>
                    {
                        handler.ResponseBody = "{\"subjectId\":\"sub_1\",\"nodeTypes\":[{\"type\":\"Person\",\"count\":3}],\"truncated\":false}";
                        SubjectGraphTypes types = await client.GetSubjectGraphTypesAsync("sub_1").ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/subjects/sub_1/graph/types", "types path");
                        Expect(types.NodeTypes[0].Count == 3, "types deserialized");

                        handler.ResponseBody = "{\"nodes\":[{\"id\":\"n1\"}],\"edges\":[{\"id\":\"e1\",\"fromNodeId\":\"n1\",\"toNodeId\":\"n2\",\"edgeType\":\"KNOWS\"}]}";
                        GraphSubgraph subgraph = await client.GetGraphSubgraphAsync("n1", 2, 50, 100).ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/graph/nodes/n1/subgraph?depth=2&maxNodes=50&maxEdges=100", "subgraph path " + handler.Last.PathAndQuery);
                        Expect(subgraph.Edges[0].EdgeType == "KNOWS", "subgraph deserialized");

                        handler.ResponseBody = "{\"found\":true,\"nodes\":[{\"id\":\"n1\"},{\"id\":\"n2\"}],\"edges\":[{\"id\":\"e1\"}],\"visited\":7}";
                        GraphPathResult path = await client.FindGraphPathAsync("n1", "n2").ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/graph/path?from=n1&to=n2&maxDepth=4", "path query " + handler.Last.PathAndQuery);
                        Expect(path.Found && path.Visited == 7 && path.Nodes.Count == 2, "path deserialized");

                        handler.ResponseBody = "{\"nodes\":[],\"edges\":[]}";
                        await client.GetGraphSubgraphAsync("n1", 1, 100, 300, "1925").ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/graph/nodes/n1/subgraph?depth=1&maxNodes=100&maxEdges=300&asOf=1925", "subgraph asOf " + handler.Last.PathAndQuery);
                        handler.ResponseBody = "{\"found\":false,\"nodes\":[],\"edges\":[],\"visited\":1}";
                        await client.FindGraphPathAsync("n1", "n2", 4, "1939-06").ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/graph/path?from=n1&to=n2&maxDepth=4&asOf=1939-06", "path asOf " + handler.Last.PathAndQuery);
                        handler.ResponseBody = "[{\"id\":\"e1\",\"edgeType\":\"HEADED_BY\",\"tags\":{\"validFrom\":\"1914\",\"validTo\":\"1939\"}}]";
                        List<GraphEdge> dated = await client.GetGraphEdgesAsync("n1", "1925").ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/graph/nodes/n1/edges?asOf=1925", "edges asOf " + handler.Last.PathAndQuery);
                        Expect(dated[0].Tags["validTo"] == "1939", "edge valid time deserialized");

                        handler.ResponseBody = "{\"nodeId\":\"n1\",\"curated\":true,\"sources\":[{\"nodeId\":\"s1\",\"name\":\"Bio\",\"url\":\"https://example.com\",\"linkId\":\"lnk_1\",\"jobId\":\"job_1\",\"sha256\":\"ab\"}],\"excerpts\":[{\"nodeId\":\"c1\",\"sourceNodeId\":\"s1\",\"text\":\"Ada wrote\"}]}";
                        GraphNodeProvenance provenance = await client.GetGraphNodeProvenanceAsync("n1").ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/graph/nodes/n1/provenance", "provenance path");
                        Expect(provenance.Curated && provenance.Sources[0].Sha256 == "ab" && provenance.Excerpts[0].Text == "Ada wrote", "provenance deserialized");
                    }).ConfigureAwait(false);

                    await Step("Offline: graph curation requests serialize camelCase and omit nulls", async () =>
                    {
                        handler.ResponseBody = "{\"id\":\"n1\",\"nodeType\":\"Person\",\"name\":\"Ada\"}";
                        await client.CreateGraphNodeAsync(new GraphNodeCreateRequest { SubjectId = "sub_1", NodeType = "Person", Name = "Ada", Reason = "missing" }).ConfigureAwait(false);
                        Expect(handler.Last.Method == "POST" && handler.Last.PathAndQuery == "/v1.0/graph/nodes", "create node route");
                        Expect(handler.Last.Body == "{\"subjectId\":\"sub_1\",\"nodeType\":\"Person\",\"name\":\"Ada\",\"reason\":\"missing\"}", "create node body " + handler.Last.Body);

                        await client.UpdateGraphNodeAsync("n1", new GraphNodeUpdateRequest { Name = "Ada Lovelace", Reason = "full name" }).ConfigureAwait(false);
                        Expect(handler.Last.Method == "PUT" && handler.Last.PathAndQuery == "/v1.0/graph/nodes/n1", "update node route");
                        Expect(handler.Last.Body == "{\"name\":\"Ada Lovelace\",\"reason\":\"full name\"}", "update node body " + handler.Last.Body);

                        handler.ResponseBody = "{\"id\":\"e1\",\"edgeType\":\"KNOWS\",\"fromNodeId\":\"n1\",\"toNodeId\":\"n2\"}";
                        GraphEdgeCreateRequest edgeRequest = new GraphEdgeCreateRequest { FromNodeId = "n1", ToNodeId = "n2", EdgeType = "KNOWS", Confidence = 1.5 };
                        Expect(edgeRequest.Confidence == 1.0, "confidence clamps to 1");
                        await client.CreateGraphEdgeAsync(edgeRequest).ConfigureAwait(false);
                        Expect(handler.Last.Body == "{\"fromNodeId\":\"n1\",\"toNodeId\":\"n2\",\"edgeType\":\"KNOWS\",\"confidence\":1}", "create edge body " + handler.Last.Body);

                        await client.UpdateGraphEdgeAsync("e1", new GraphEdgeUpdateRequest { EdgeType = "MENTORED" }).ConfigureAwait(false);
                        Expect(handler.Last.Method == "PUT" && handler.Last.PathAndQuery == "/v1.0/graph/edges/e1" && handler.Last.Body == "{\"edgeType\":\"MENTORED\"}", "update edge");

                        handler.ResponseBody = "{\"id\":\"gedit_1\",\"tenantId\":\"ten_1\",\"subjectId\":\"sub_1\",\"entityKind\":\"Node\",\"entityId\":\"n1\",\"operation\":\"Delete\",\"beforeJson\":\"{}\",\"afterJson\":null,\"reason\":\"dup\",\"createdUtc\":\"2026-12-01T00:00:00Z\"}";
                        GraphEdit deleted = await client.DeleteGraphNodeAsync("n1", true, "dup node").ConfigureAwait(false);
                        Expect(handler.Last.Method == "DELETE" && handler.Last.PathAndQuery == "/v1.0/graph/nodes/n1?suppress=true&reason=dup%20node", "delete node " + handler.Last.PathAndQuery);
                        Expect(deleted.Operation == GraphEditOperationEnum.Delete && deleted.EntityKind == GraphEntityKindEnum.Node, "edit enums deserialized");

                        await client.DeleteGraphEdgeAsync("e1").ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/graph/edges/e1?suppress=true", "delete edge " + handler.Last.PathAndQuery);
                    }).ConfigureAwait(false);

                    await Step("Offline: graph edits and suppressions", async () =>
                    {
                        handler.ResponseBody = "{\"objects\":[{\"id\":\"gedit_1\",\"entityKind\":\"Edge\",\"operation\":\"Update\"}]}";
                        EnumerationResult<GraphEdit> edits = await client.ListGraphEditsAsync("sub_1", "e1", new EnumerationQuery { MaxResults = 10 }).ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/subjects/sub_1/graph/edits?entityId=e1&maxResults=10", "edits path " + handler.Last.PathAndQuery);
                        Expect(edits.Objects[0].EntityKind == GraphEntityKindEnum.Edge, "edits deserialized");

                        handler.ResponseBody = "{\"id\":\"gedit_1\"}";
                        await client.GetGraphEditAsync("gedit_1").ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/graph/edits/gedit_1", "get edit path");

                        handler.ResponseBody = "{\"id\":\"gedit_2\",\"revertsEditId\":\"gedit_1\"}";
                        GraphEdit revert = await client.RevertGraphEditAsync("gedit_1", "mistake").ConfigureAwait(false);
                        Expect(handler.Last.Method == "POST" && handler.Last.PathAndQuery == "/v1.0/graph/edits/gedit_1/revert" && handler.Last.Body == "{\"reason\":\"mistake\"}", "revert request");
                        Expect(revert.RevertsEditId == "gedit_1", "revert deserialized");

                        handler.ResponseBody = "{\"objects\":[{\"id\":\"gsup_1\",\"entityKind\":\"Node\",\"nodeType\":\"Person\",\"canonicalName\":\"ada\"}]}";
                        EnumerationResult<GraphSuppression> suppressions = await client.ListGraphSuppressionsAsync("sub_1").ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/subjects/sub_1/graph/suppressions", "suppressions path");
                        Expect(suppressions.Objects[0].CanonicalName == "ada", "suppressions deserialized");

                        handler.ResponseStatus = HttpStatusCode.NoContent;
                        handler.ResponseBody = "";
                        await client.DeleteGraphSuppressionAsync("gsup_1").ConfigureAwait(false);
                        Expect(handler.Last.Method == "DELETE" && handler.Last.PathAndQuery == "/v1.0/graph/suppressions/gsup_1", "delete suppression");
                        handler.ResponseStatus = HttpStatusCode.OK;
                    }).ConfigureAwait(false);

                    await Step("Offline: node merge and entity resolution review queue", async () =>
                    {
                        handler.ResponseBody = "{\"id\":\"gedit_3\",\"entityKind\":\"Node\",\"entityId\":\"n2\",\"operation\":\"Merge\",\"reason\":\"same person\"}";
                        GraphEdit merge = await client.MergeGraphNodeAsync("n2", "n1", "same person").ConfigureAwait(false);
                        Expect(handler.Last.Method == "POST" && handler.Last.PathAndQuery == "/v1.0/graph/nodes/n2/merge", "merge node route " + handler.Last.PathAndQuery);
                        Expect(handler.Last.Body == "{\"intoNodeId\":\"n1\",\"reason\":\"same person\"}", "merge node body " + handler.Last.Body);
                        Expect(merge.Operation == GraphEditOperationEnum.Merge, "merge operation deserialized");

                        await client.MergeGraphNodeAsync("n2", "n1").ConfigureAwait(false);
                        Expect(handler.Last.Body == "{\"intoNodeId\":\"n1\"}", "merge node body omits null reason " + handler.Last.Body);

                        string resolution = "{\"id\":\"eres_1\",\"tenantId\":\"ten_1\",\"subjectId\":\"sub_1\",\"jobId\":\"job_1\",\"nodeType\":\"Person\",\"candidateName\":\"A. Lovelace\",\"normalizedName\":\"a lovelace\",\"createdNodeId\":\"n2\",\"matchedNodeId\":\"n1\",\"matchedNodeName\":\"Ada Lovelace\",\"score\":0.82,\"method\":\"Similarity\",\"decision\":\"Review\",\"reason\":null,\"editId\":null,\"decidedByUserId\":null,\"decidedUtc\":null,\"createdUtc\":\"2026-12-01T00:00:00Z\",\"lastUpdateUtc\":\"2026-12-01T00:00:00Z\"}";
                        handler.ResponseBody = "{\"success\":true,\"maxResults\":10,\"skip\":0,\"totalRecords\":1,\"recordsRemaining\":0,\"endOfResults\":true,\"objects\":[" + resolution + "]}";
                        EnumerationResult<EntityResolution> queue = await client.ListEntityResolutionsAsync("sub_1", EntityResolutionDecisionEnum.Review, new EnumerationQuery { MaxResults = 10, Skip = 0 }).ConfigureAwait(false);
                        Expect(handler.Last.Method == "GET" && handler.Last.PathAndQuery == "/v1.0/subjects/sub_1/entity-resolutions?maxResults=10&skip=0&decision=Review", "list resolutions path " + handler.Last.PathAndQuery);
                        EntityResolution queued = queue.Objects[0];
                        Expect(queued.Decision == EntityResolutionDecisionEnum.Review && queued.Method == EntityResolutionMethodEnum.Similarity, "resolution enums deserialized");
                        Expect(queued.Score == 0.82 && queued.MatchedNodeName == "Ada Lovelace" && queued.CreatedNodeId == "n2" && !queued.DecidedUtc.HasValue && queued.EditId == null, "resolution fields deserialized");

                        await client.ListEntityResolutionsAsync("sub_1").ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/subjects/sub_1/entity-resolutions", "list resolutions without filter " + handler.Last.PathAndQuery);

                        handler.ResponseBody = resolution;
                        await client.GetEntityResolutionAsync("eres_1").ConfigureAwait(false);
                        Expect(handler.Last.Method == "GET" && handler.Last.PathAndQuery == "/v1.0/entity-resolutions/eres_1", "get resolution path");

                        handler.ResponseBody = resolution.Replace("\"decision\":\"Review\"", "\"decision\":\"Merged\"").Replace("\"editId\":null", "\"editId\":\"gedit_4\"").Replace("\"decidedUtc\":null", "\"decidedUtc\":\"2026-12-02T00:00:00Z\"");
                        EntityResolution merged = await client.MergeEntityResolutionAsync("eres_1", "confirmed").ConfigureAwait(false);
                        Expect(handler.Last.Method == "POST" && handler.Last.PathAndQuery == "/v1.0/entity-resolutions/eres_1/merge" && handler.Last.Body == "{\"reason\":\"confirmed\"}", "merge resolution request " + handler.Last.Body);
                        Expect(merged.Decision == EntityResolutionDecisionEnum.Merged && merged.EditId == "gedit_4" && merged.DecidedUtc.HasValue, "merged resolution deserialized");

                        handler.ResponseBody = resolution.Replace("\"decision\":\"Review\"", "\"decision\":\"Distinct\"").Replace("\"method\":\"Similarity\"", "\"method\":\"Manual\"");
                        EntityResolution distinct = await client.MarkEntityResolutionDistinctAsync("eres_1").ConfigureAwait(false);
                        Expect(handler.Last.Method == "POST" && handler.Last.PathAndQuery == "/v1.0/entity-resolutions/eres_1/distinct" && handler.Last.Body == "{}", "distinct resolution request " + handler.Last.Body);
                        Expect(distinct.Decision == EntityResolutionDecisionEnum.Distinct && distinct.Method == EntityResolutionMethodEnum.Manual, "distinct resolution deserialized");

                        handler.ResponseBody = "{\"objects\":[{\"id\":\"job_1\",\"stage\":\"EntityResolution\"}]}";
                        EnumerationResult<IngestionJob> jobs = await client.ListJobsAsync().ConfigureAwait(false);
                        Expect(jobs.Objects[0].Stage == IngestionStageEnum.EntityResolution, "EntityResolution ingestion stage deserialized in job listing");
                        Expect((int)IngestionStageEnum.EntityResolution == (int)IngestionStageEnum.OntologyCanonicalization + 1 && (int)IngestionStageEnum.GraphMerge == (int)IngestionStageEnum.EntityResolution + 1, "EntityResolution stage ordered between OntologyCanonicalization and GraphMerge");
                    }).ConfigureAwait(false);

                    await Step("Offline: revert conflict surfaces as PneumaException 409", async () =>
                    {
                        handler.ResponseStatus = HttpStatusCode.Conflict;
                        handler.ResponseBody = "{\"error\":\"Conflict\",\"message\":\"The edit was already reverted.\"}";
                        try
                        {
                            await client.RevertGraphEditAsync("gedit_1").ConfigureAwait(false);
                            throw new Exception("A 409 should throw.");
                        }
                        catch (PneumaException ex)
                        {
                            Expect(ex.StatusCode == 409, "status 409");
                        }
                        finally
                        {
                            handler.ResponseStatus = HttpStatusCode.OK;
                        }
                    }).ConfigureAwait(false);

                    await Step("Offline: provenance and audit verification", async () =>
                    {
                        handler.ResponseBody = "{\"subjectId\":\"sub_1\",\"checked\":2,\"matched\":1,\"mismatched\":1,\"missing\":0,\"notRecorded\":0,\"skip\":0,\"maxResults\":20,\"endOfResults\":true,\"results\":[{\"jobId\":\"job_1\",\"status\":\"Match\"},{\"jobId\":\"job_2\",\"status\":\"MissingBlob\"}]}";
                        ProvenanceVerifyResult verify = await client.VerifySubjectProvenanceAsync("sub_1", 0, 20).ConfigureAwait(false);
                        Expect(handler.Last.Method == "POST" && handler.Last.PathAndQuery == "/v1.0/subjects/sub_1/provenance/verify?skip=0&maxResults=20", "verify path " + handler.Last.PathAndQuery);
                        Expect(verify.Results[1].Status == ProvenanceStatusEnum.MissingBlob && verify.Mismatched == 1, "verify deserialized");

                        handler.ResponseBody = "{\"valid\":false,\"checked\":42,\"firstSequence\":1,\"lastSequence\":42,\"anchorHash\":\"ff\",\"brokenAtSequence\":17,\"reason\":\"Hash mismatch.\",\"unsealedCount\":3}";
                        AuditVerifyResult audit = await client.VerifyAuditChainAsync(1, 500).ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/audit/verify?fromSequence=1&maxRecords=500", "audit path " + handler.Last.PathAndQuery);
                        Expect(!audit.Valid && audit.BrokenAtSequence == 17 && audit.UnsealedCount == 3, "audit deserialized");

                        handler.ResponseBody = "{\"objects\":[{\"id\":\"aud_1\",\"eventType\":\"AuthorizationDenied\",\"sequence\":5,\"previousHash\":\"aa\",\"hash\":\"bb\",\"sealedUtc\":\"2026-12-01T00:00:00Z\"}]}";
                        EnumerationResult<AuditRecord> records = await client.ListAuditAsync().ConfigureAwait(false);
                        Expect(records.Objects[0].Sequence == 5 && records.Objects[0].Hash == "bb" && records.Objects[0].SealedUtc.HasValue, "audit chain fields deserialized");
                    }).ConfigureAwait(false);

                    await Step("Offline: health live and ready", async () =>
                    {
                        handler.ResponseBody = "{\"status\":\"live\"}";
                        HealthStatusResponse live = await client.GetHealthLiveAsync().ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/api/health/live" && live.Status == "live", "live");

                        handler.ResponseStatus = HttpStatusCode.ServiceUnavailable;
                        handler.ResponseBody = "{\"status\":\"starting\",\"reason\":\"Migrations running.\"}";
                        HealthStatusResponse ready = await client.GetHealthReadyAsync().ConfigureAwait(false);
                        Expect(handler.Last.PathAndQuery == "/v1.0/api/health/ready", "ready path");
                        Expect(ready.StatusCode == 503 && ready.Status == "starting" && ready.Reason == "Migrations running.", "503 returned, not thrown");
                        handler.ResponseStatus = HttpStatusCode.OK;
                    }).ConfigureAwait(false);
                }
            }
        }

        private static void Expect(bool condition, string what)
        {
            if (!condition) throw new Exception("Expectation failed: " + what);
        }

        private static async Task<bool> IsServerReachableAsync(PneumaClient client)
        {
            try
            {
                using CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await client.GetHealthAsync(cts.Token).ConfigureAwait(false);
                return true;
            }
            catch (HttpRequestException)
            {
                return false;
            }
            catch (TaskCanceledException)
            {
                return false;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (PneumaException)
            {
                // The server responded (even if unhappily); it is reachable.
                return true;
            }
        }

        private static async Task Step(string name, Func<Task> action)
        {
            try
            {
                await action().ConfigureAwait(false);
                _Passed++;
                Console.WriteLine("PASS   " + name);
            }
            catch (Exception ex)
            {
                _Failed++;
                Console.WriteLine("FAIL   " + name + " -> " + ex.Message);
            }
        }

        private static void Skip(string name)
        {
            _Skipped++;
            Console.WriteLine("SKIPPED " + name);
        }

        private static void Summarize()
        {
            Console.WriteLine(new string('-', 60));
            Console.WriteLine(_Passed + " passed, " + _Failed + " failed, " + _Skipped + " skipped");
            Console.WriteLine();
        }
    }
}
