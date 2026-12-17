namespace Test.Shared.Suites
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling;
    using Pneuma.Core.Crawling.Crawlers;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Ingestion.Graph;
    using Pneuma.Core.Ingestion.Models;
    using Test.Shared.Support;
    using Touchstone.Core;

    /// <summary>The Confluence crawler against a loopback stand-in for its API.</summary>
    public static class ConfluenceCrawlerSuite
    {
        #region Private-Members

        private const string _Suite = "ConfluenceCrawler";

        #endregion

        #region Public-Methods

        /// <summary>Build the suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: _Suite,
                displayName: "Confluence crawler",
                cases: new List<TestCaseDescriptor>
                {
                    Case("Incremental_OnlyChangesAreRead", "The first run ingests every page; a later run stops at the first page it already knows, and re-ingests only a changed page", async (StubConfluence stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 4, 0, 0, 0, "first run");
                        CrawlAssert.Expect(await CrawlAssert.TitlesAsync(rig, plan.Id, ct).ConfigureAwait(false) == "Handbook,Leave,Sick leave,Travel", "titles: " + await CrawlAssert.TitlesAsync(rig, plan.Id, ct).ConfigureAwait(false));
                        List<Pneuma.Core.Models.SubjectLink> links = await rig.H.Db.SubjectLinks.EnumerateByCrawlPlanAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(links.Any(l => l.Url == "https://example.atlassian.example/wiki/spaces/HR/pages/1"), "links open the page: " + links[0].Url);

                        stub.PageSize = 1;
                        stub.Api.Reset();
                        stub.Change("2", r => r.Body = "<p>New policy</p>");
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 1, 0, 3, "one change");
                        CrawlAssert.Expect(stub.Api.Requests("/spaces/10/pages").Count == 3 && stub.Api.Requests("/spaces/10/pages").All(r => r.Param("sort") == "-modified-date"), "the listing stops after the change: " + stub.Api.Requests("/spaces/10/pages").Count);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 0, 4, "nothing changed");
                    }),

                    Case("Hierarchy_AndAuthors", "The space, folders, and page tree become HAS_PART and authors become CREATED_BY; moving a page moves its relationship, and hidden names are left out", async (StubConfluence stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        stub.Folders.Add(new StubRecord { Id = "f1", Title = "Policies" });
                        stub.Add("HR", "5", "Remote work", "f1", "acc-hidden").ParentType = "folder";
                        stub.Add("HR", "6", "Expenses", "f1", null).ParentType = "folder";
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        CrawlOperation run = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(run, 6, 0, 0, 0, "first run");
                        string parts = await CrawlAssert.EdgesAsync(rig, Ontology.EdgeHasPart, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(parts == "Handbook > Leave; Handbook > Travel; Leave > Sick leave; People team > Handbook; People team > Policies; Policies > Expenses; Policies > Remote work", "hierarchy: " + parts);
                        string authors = await CrawlAssert.EdgesAsync(rig, Ontology.EdgeCreatedBy, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(authors == "Handbook > Ada Byron; Leave > Ada Byron; Sick leave > Grace Hopper; Travel > Ada Byron", "authors: " + authors);
                        CrawlAssert.Expect((await CrawlAssert.NodesAsync(rig, "Person", ct).ConfigureAwait(false)).Count == 2 && (await CrawlAssert.NodesAsync(rig, "Collection", ct).ConfigureAwait(false)).Count == 2, "one node per person and container");

                        stub.Change("4", r => r.ParentId = "3");
                        stub.Delete("5");
                        await ForceFullAsync(rig, plan, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 1, 1, 4, "a move and a delete");
                        await rig.RunDeletionsAsync(plan.Id, ct).ConfigureAwait(false);
                        parts = await CrawlAssert.EdgesAsync(rig, Ontology.EdgeHasPart, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(parts == "Handbook > Leave; Handbook > Travel; People team > Handbook; People team > Policies; Policies > Expenses; Travel > Sick leave", "after the move: " + parts);

                        stub.Delete("6");
                        await ForceFullAsync(rig, plan, ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        await rig.RunDeletionsAsync(plan.Id, ct).ConfigureAwait(false);
                        parts = await CrawlAssert.EdgesAsync(rig, Ontology.EdgeHasPart, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(!parts.Contains("Policies", StringComparison.Ordinal) && (await CrawlAssert.NodesAsync(rig, "Collection", ct).ConfigureAwait(false)).Single().Name == "People team", "the empty folder goes: " + parts);
                    }),

                    Case("Deleted_FoundByFullListing", "A deleted page stays until a full listing is due, and is removed then, or on the next run with an interval of 0", async (StubConfluence stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        stub.Delete("4");
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 0, 4, "not due yet");
                        await ForceFullAsync(rig, plan, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 1, 3, "due");

                        CrawlPlan always = await PlanAsync(rig, stub, s => s.ReconcileHours = 0, ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(always.Id, ct).ConfigureAwait(false);
                        stub.Delete("3");
                        CrawlAssert.Counts(await rig.RunToEndAsync(always.Id, ct).ConfigureAwait(false), 0, 0, 1, 2, "every run");
                    }),

                    Case("Attachments_Downloaded", "Attached files are ingested, the credentials stay off the file host, and later runs find new and changed files", async (StubConfluence stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        stub.Files.Add(new StubRecord { Id = "a1", Title = "form.txt", ParentId = "2", Body = "Leave form", AuthorId = "acc-grace" });
                        CrawlPlan plan = await PlanAsync(rig, stub, s => s.IncludeAttachments = true, ct).ConfigureAwait(false);
                        CrawlOperation run = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(run, 5, 0, 0, 0, "pages and a file");
                        CrawlAssert.Expect(stub.FileHost.Requests("/file/a1").Single().Authorization == null, "no credentials on the file host");
                        CrawlAssert.Expect((await CrawlAssert.EdgesAsync(rig, Ontology.EdgeHasPart, ct).ConfigureAwait(false)).Contains("Leave > form.txt", StringComparison.Ordinal), "the page has the file");

                        stub.Files[0].Version++;
                        stub.Files[0].UpdatedUtc = DateTime.UtcNow;
                        stub.Files.Add(new StubRecord { Id = "a2", Title = "elsewhere.txt", ParentId = "999", Body = "x", UpdatedUtc = DateTime.UtcNow });
                        stub.Files.Add(new StubRecord { Id = "a3", Title = "new.txt", ParentId = "3", Body = "y", UpdatedUtc = DateTime.UtcNow });
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 1, 1, 0, 4, "a changed and a new file, not one of another space");
                    }),

                    Case("Pages_EmptyLastAndChanging", "Several pages of results, an empty last page, and a page edited while the listing runs are all read once", async (StubConfluence stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        stub.PageSize = 2;
                        stub.EndsWithEmptyPage = true;
                        CrawlPlan plan = await PlanAsync(rig, stub, s => s.Spaces.Add("ENG"), ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 5, 0, 0, 0, "paged");
                        stub.Change("1", r => r.Body = "<p>a</p>");
                        stub.Change("3", r => r.Body = "<p>b</p>");
                        stub.Change("2", r => r.Body = "<p>c</p>");
                        bool edited = false;
                        stub.AfterPage = served =>
                        {
                            if (edited) return;
                            edited = true;
                            stub.Change("4", r => r.Body = "<p>d</p>");
                        };
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 3, 0, 2, "edits before the run");
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 1, 0, 4, "the edit made during it");
                    }),

                    Case("Storage_BecomesHtml", "Storage format becomes HTML: code and link text survive, macro settings do not", async (StubConfluence stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        stub.Records[0].Body = "<p>Use <ac:link><ri:page ri:content-title=\"Leave\" /></ac:link> &amp; <ac:link><ri:page ri:content-title=\"X\"/><ac:plain-text-link-body><![CDATA[this <guide>]]></ac:plain-text-link-body></ac:link></p><ac:structured-macro ac:name=\"code\"><ac:parameter ac:name=\"language\">sqlsecret</ac:parameter><ac:plain-text-body><![CDATA[SELECT a < b]]></ac:plain-text-body></ac:structured-macro>";
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        string html = await TextAsync(rig, plan, "page/1", ct).ConfigureAwait(false);
                        CrawlAssert.Expect(html.Contains("<h1>Handbook</h1>", StringComparison.Ordinal) && html.Contains("<p>Use Leave &amp; this &lt;guide&gt;</p><pre>SELECT a &lt; b</pre>", StringComparison.Ordinal) && !html.Contains("sqlsecret", StringComparison.Ordinal), "html: " + html);
                    }),

                    Case("Throttled_AndRefused", "A 429 is retried; a refused token or an unreadable space fails the run, names the cause, deletes nothing, and never shows the token", async (StubConfluence stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        stub.Api.Fail("/spaces/10/pages", 429, 1, 1);
                        DateTime start = DateTime.UtcNow;
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 4, 0, 0, 0, "throttled");
                        CrawlAssert.Expect((DateTime.UtcNow - start).TotalMilliseconds >= 900, "Retry-After was honored");
                        stub.Unreadable.Add("HR");
                        CrawlOperation hidden = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(hidden.Status == CrawlOperationStatusEnum.Failed && hidden.Deleted == 0 && hidden.Error!.Contains("'HR'", StringComparison.Ordinal), "unreadable space: " + hidden.Error);
                        CrawlPlan bad = await PlanAsync(rig, stub, s => s.ApiToken = "wrongsecret", ct).ConfigureAwait(false);
                        CrawlOperation refused = await rig.RunToEndAsync(bad.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(refused.Status == CrawlOperationStatusEnum.Failed && refused.Error!.Contains("401", StringComparison.Ordinal) && !refused.Error.Contains("wrongsecret", StringComparison.Ordinal), "bad token: " + refused.Error);
                    }),

                    Case("Connectivity_NamesTheLayer", "The connectivity test reports the API, the sign-in, and each space", async (StubConfluence stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        stub.Unreadable.Add("ENG");
                        ConfluenceCrawlSettings settings = stub.Settings();
                        CrawlAssert.Expect((await TestAsync(rig, settings, ct).ConfigureAwait(false)).Success, "all layers pass");
                        settings.Spaces.Add("ENG");
                        ConnectivityResult space = await TestAsync(rig, settings, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(String.Join(",", space.Layers.Select(l => l.Name + "=" + l.Success)) == "settings=True,api=True,auth=True,space HR=True,space ENG=False", "layers: " + CrawlAssert.Describe(space));
                        settings.ApiToken = "wrong";
                        ConnectivityResult auth = await TestAsync(rig, settings, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(auth.Layers.Last().Name == "auth" && !auth.Success && auth.Layers[1].Success, "auth: " + CrawlAssert.Describe(auth));
                        settings.BaseUrl = "http://127.0.0.1:1";
                        ConnectivityResult api = await TestAsync(rig, settings, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(api.Layers.Last().Name == "api" && !api.Success, "api: " + CrawlAssert.Describe(api));
                        settings.Spaces = new List<string> { "HR\" OR type=page" };
                        CrawlAssert.Expect((await TestAsync(rig, settings, ct).ConfigureAwait(false)).Layers.Single().Name == "settings", "a key that is not one is refused");
                    })
                });
        }

        #endregion

        #region Private-Methods

        private static void Seed(StubConfluence stub)
        {
            stub.Add("HR", "1", "Handbook");
            stub.Add("HR", "2", "Leave", "1");
            stub.Add("HR", "3", "Travel", "1");
            stub.Add("HR", "4", "Sick leave", "2", "acc-grace");
            stub.Add("ENG", "20", "Runbook");
            for (int i = 0; i < stub.Records.Count; i++) stub.Records[i].UpdatedUtc = DateTime.UtcNow.AddDays(-3 - i);
        }

        private static TestCaseDescriptor Case(string name, string description, Func<StubConfluence, CrawlTestRig, CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(_Suite, name, description, executeAsync: async ct =>
            {
                using (StubConfluence stub = new StubConfluence())
                using (StubModelServer model = new StubModelServer())
                using (CrawlHttpClient http = CrawlAssert.LoopbackHttp())
                await using (CrawlTestRig rig = await CrawlTestRig.CreateAsync(model.BaseUrl, ct).ConfigureAwait(false))
                {
                    rig.Crawlers.Register(new ConfluenceCrawler(CrawlAssert.Rest(http)));
                    await body(stub, rig, ct).ConfigureAwait(false);
                }
            });
        }

        private static Task<CrawlPlan> PlanAsync(CrawlTestRig rig, StubConfluence stub, Action<ConfluenceCrawlSettings>? configure, CancellationToken ct)
        {
            ConfluenceCrawlSettings settings = stub.Settings();
            configure?.Invoke(settings);
            return rig.CreatePlanAsync(p =>
            {
                p.Name = "Confluence";
                p.Type = CrawlPlanTypeEnum.Confluence;
                p.Web = null;
                p.Confluence = settings;
                p.ProcessDeletions = true;
                p.MaxDeletionFraction = 1;
            }, ct);
        }

        private static async Task<string> TextAsync(CrawlTestRig rig, CrawlPlan plan, string key, CancellationToken ct)
        {
            CrawlPlan full = (await rig.Plans.ReadWithSecretsAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false))!;
            ResolvedContent content = await rig.Crawlers.Get(CrawlPlanTypeEnum.Confluence)!.OpenAsync(full, key, ct).ConfigureAwait(false);
            return Encoding.UTF8.GetString(content.Bytes);
        }

        private static async Task<ConnectivityResult> TestAsync(CrawlTestRig rig, ConfluenceCrawlSettings settings, CancellationToken ct)
        {
            return await rig.Crawlers.Get(CrawlPlanTypeEnum.Confluence)!.TestAsync(new CrawlPlan { Type = CrawlPlanTypeEnum.Confluence, Confluence = settings }, ct).ConfigureAwait(false);
        }

        /// <summary>Make the next run list everything, as when the interval has passed.</summary>
        private static async Task ForceFullAsync(CrawlTestRig rig, CrawlPlan plan, CancellationToken ct)
        {
            await rig.H.Db.CrawlPlanStates.SavePendingAsync(plan.TenantId, plan.Id, "cop_test", new Dictionary<string, string?> { { "reconciled", DateTime.UtcNow.AddHours(-25).ToString("O") } }, ct).ConfigureAwait(false);
            await rig.H.Db.CrawlPlanStates.CommitAsync(plan.TenantId, plan.Id, "cop_test", ct).ConfigureAwait(false);
        }

        #endregion
    }
}
