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

    /// <summary>The Jira crawler against a loopback stand-in for its API.</summary>
    public static class JiraCrawlerSuite
    {
        #region Private-Members

        private const string _Suite = "JiraCrawler";

        #endregion

        #region Public-Methods

        /// <summary>Build the suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: _Suite,
                displayName: "Jira crawler",
                cases: new List<TestCaseDescriptor>
                {
                    Case("Incremental_OverlapWindow", "Later runs ask only for recent updates in the account's time zone; an edit made in the same minute as the last one seen is caught, and nothing is ingested twice", async (StubJira stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 3, 0, 0, 0, "first run");
                        DateTime minute = new DateTime(2026, 11, 1, 14, 30, 0, DateTimeKind.Utc);
                        stub.Change("1", r => { r.Body = "<p>First edit</p>"; r.UpdatedUtc = minute.AddSeconds(40); });
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 1, 0, 2, "an edit");
                        // Another issue, saved earlier in the same minute, that the search did not show at the time.
                        stub.Change("2", r => { r.Body = "<p>Second edit</p>"; r.UpdatedUtc = minute.AddSeconds(5); });
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 1, 0, 2, "an edit in the same minute");
                        CrawlAssert.Expect(stub.Queries.Last() == "project = \"HR\" AND updated >= \"2026-11-01 09:25\" ORDER BY updated ASC, key ASC", "five minutes back, in New York time: " + stub.Queries.Last());
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 0, 3, "the overlap is not ingested again");
                    }),

                    Case("Hierarchy_AndText", "Epic, issue, and sub-task become HAS_PART, the reporter CREATED_BY, and the text holds the rendered description and every comment", async (StubJira stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        stub.PageSize = 2;
                        stub.OverstatesComments = true;
                        stub.Records[1].Comments.AddRange(new[] { "One", "Two", "Three" });
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 3, 0, 0, 0, "first run, two pages");
                        string parts = await CrawlAssert.EdgesAsync(rig, Ontology.EdgeHasPart, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(parts == "HR-1: Onboarding > HR-2: Laptops; HR-2: Laptops > HR-3: Order; People team > HR-1: Onboarding", "hierarchy: " + parts);
                        string authors = await CrawlAssert.EdgesAsync(rig, Ontology.EdgeCreatedBy, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(authors == "HR-1: Onboarding > Ada Byron; HR-2: Laptops > Ada Byron; HR-3: Order > Grace Hopper", "reporters: " + authors);
                        GraphNode issue = (await CrawlAssert.NodesAsync(rig, "Work", ct).ConfigureAwait(false)).Single(n => n.Name == "HR-2: Laptops");
                        CrawlAssert.Expect(issue.Tags[Ontology.PropertyTagPrefix + "status"] == "In Progress" && issue.Tags[Ontology.TagSourceKey] == "2", "properties and provenance");
                        string html = await TextAsync(rig, plan, "2", ct).ConfigureAwait(false);
                        CrawlAssert.Expect(html.Contains("<p>Laptops text.</p>", StringComparison.Ordinal) && html.Contains("Status: In Progress", StringComparison.Ordinal) && !html.Contains("Onboarding", StringComparison.Ordinal) && !html.Contains("Ada Byron", StringComparison.Ordinal) && html.Contains("<h3>Grace Hopper, 2026-01-02</h3>\n<p>One</p>", StringComparison.Ordinal) && html.Contains("<p>Three</p>", StringComparison.Ordinal) && !html.Contains("paragraph", StringComparison.Ordinal), "text: " + html);
                    }),

                    Case("Deleted_FoundByFullListing", "A deleted issue is removed by the next full listing, and an issue renumbered by a move keeps its link", async (StubJira stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, s => s.Projects.Add("ENG"), ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        stub.Delete("3");
                        stub.Change("2", r => { r.Container = "ENG"; r.Key = "ENG-9"; });
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 1, 0, 2, "a move; the delete is not seen yet");
                        await ForceFullAsync(rig, plan, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 1, 2, "the delete");
                        CrawlAssert.Expect(await CrawlAssert.TitlesAsync(rig, plan.Id, ct).ConfigureAwait(false) == "ENG-9: Laptops,HR-1: Onboarding", "links: " + await CrawlAssert.TitlesAsync(rig, plan.Id, ct).ConfigureAwait(false));
                    }),

                    Case("Pages_EmptyLastAndChanging", "An empty last page ends the search, and an issue edited while it runs is listed once, as it is last", async (StubJira stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        stub.PageSize = 1;
                        stub.EndsWithEmptyPage = true;
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 3, 0, 0, 0, "paged");
                        foreach (string id in new[] { "1", "2", "3" }) stub.Change(id, r => r.UpdatedUtc = DateTime.UtcNow.AddSeconds(-30));
                        bool edited = false;
                        stub.AfterPage = served =>
                        {
                            if (edited) return;
                            edited = true;
                            stub.Change("3", r => { r.Title = "Order now"; r.UpdatedUtc = DateTime.UtcNow.AddSeconds(5); });
                        };
                        CrawlOperation run = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(run, 0, 3, 0, 0, "edits");
                        CrawlAssert.Expect((await CrawlAssert.TitlesAsync(rig, plan.Id, ct).ConfigureAwait(false)).Contains("HR-3: Order now", StringComparison.Ordinal), "the last state");
                    }),

                    Case("TimeZones_NeverLate", "A query time is never later than intended: in an hour that a clock change repeats, and when the zone is unknown", async (StubJira stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        // 05:35 UTC on 1 November 2026 is 01:35 in New York for the first time that night.
                        stub.Change("1", r => r.UpdatedUtc = new DateTime(2026, 11, 1, 5, 35, 0, DateTimeKind.Utc));
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(stub.Queries.Last().Contains("\"2026-10-31 23:30\"", StringComparison.Ordinal), "before the repeated hour: " + stub.Queries.Last());
                        stub.Api.Handler = Wrap(stub.Api.Handler);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(stub.Queries.Last().Contains("\"2026-10-31 17:30\"", StringComparison.Ordinal), "as if 12 hours behind UTC: " + stub.Queries.Last());
                    }),

                    Case("Throttled_AndRefused", "A 429 is retried; a refused token or an unreadable project fails the run, names the cause, and deletes nothing", async (StubJira stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        stub.Api.Fail("/search/jql", 429, 1, 1);
                        DateTime start = DateTime.UtcNow;
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 3, 0, 0, 0, "throttled");
                        CrawlAssert.Expect((DateTime.UtcNow - start).TotalMilliseconds >= 900, "Retry-After was honored");
                        stub.Unreadable.Add("HR");
                        CrawlOperation hidden = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(hidden.Status == CrawlOperationStatusEnum.Failed && hidden.Deleted == 0 && hidden.Error!.Contains("'HR'", StringComparison.Ordinal), "unreadable project: " + hidden.Error);
                        CrawlPlan bad = await PlanAsync(rig, stub, s => s.ApiToken = "wrongsecret", ct).ConfigureAwait(false);
                        CrawlOperation refused = await rig.RunToEndAsync(bad.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(refused.Status == CrawlOperationStatusEnum.Failed && refused.Error!.Contains("401", StringComparison.Ordinal) && !refused.Error.Contains("wrongsecret", StringComparison.Ordinal), "bad token: " + refused.Error);
                    }),

                    Case("Connectivity_NamesTheLayer", "The connectivity test reports the API, the sign-in, and each project", async (StubJira stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        stub.Unreadable.Add("ENG");
                        JiraCrawlSettings settings = stub.Settings();
                        settings.Projects.Add("ENG");
                        ConnectivityResult project = await TestAsync(rig, settings, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(String.Join(",", project.Layers.Select(l => l.Name + "=" + l.Success)) == "settings=True,api=True,auth=True,project HR=True,project ENG=False", "layers: " + CrawlAssert.Describe(project));
                        settings.ApiToken = "wrong";
                        ConnectivityResult auth = await TestAsync(rig, settings, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(auth.Layers.Last().Name == "auth" && !auth.Success, "auth: " + CrawlAssert.Describe(auth));
                        settings.BaseUrl = "http://127.0.0.1:1";
                        CrawlAssert.Expect((await TestAsync(rig, settings, ct).ConfigureAwait(false)).Layers.Last().Name == "api", "api");
                        settings.Projects = new List<string> { "HR\" OR key is not empty" };
                        CrawlAssert.Expect((await TestAsync(rig, settings, ct).ConfigureAwait(false)).Layers.Single().Name == "settings", "a key that is not one is refused");
                    })
                });
        }

        #endregion

        #region Private-Methods

        private static void Seed(StubJira stub)
        {
            stub.Add("HR", "1", "Onboarding").Key = "HR-1";
            stub.Add("HR", "2", "Laptops", "1").Key = "HR-2";
            stub.Add("HR", "3", "Order", "2", "acc-grace").Key = "HR-3";
            DateTime old = new DateTime(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc);
            foreach (StubRecord record in stub.Records) record.UpdatedUtc = old;
        }

        /// <summary>Hide the account's time zone.</summary>
        private static Func<StubApiRequest, StubPage?> Wrap(Func<StubApiRequest, StubPage?> inner)
        {
            return request => request.Path == "/rest/api/3/myself" ? StubApi.Json(new { accountId = "acc-reader" }) : inner(request);
        }

        private static TestCaseDescriptor Case(string name, string description, Func<StubJira, CrawlTestRig, CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(_Suite, name, description, executeAsync: async ct =>
            {
                using (StubJira stub = new StubJira())
                using (StubModelServer model = new StubModelServer())
                using (CrawlHttpClient http = CrawlAssert.LoopbackHttp())
                await using (CrawlTestRig rig = await CrawlTestRig.CreateAsync(model.BaseUrl, ct).ConfigureAwait(false))
                {
                    rig.Crawlers.Register(new JiraCrawler(CrawlAssert.Rest(http)));
                    await body(stub, rig, ct).ConfigureAwait(false);
                }
            });
        }

        private static Task<CrawlPlan> PlanAsync(CrawlTestRig rig, StubJira stub, Action<JiraCrawlSettings>? configure, CancellationToken ct)
        {
            JiraCrawlSettings settings = stub.Settings();
            configure?.Invoke(settings);
            return rig.CreatePlanAsync(p =>
            {
                p.Name = "Jira";
                p.Type = CrawlPlanTypeEnum.Jira;
                p.Web = null;
                p.Jira = settings;
                p.ProcessDeletions = true;
                p.MaxDeletionFraction = 1;
            }, ct);
        }

        private static async Task<string> TextAsync(CrawlTestRig rig, CrawlPlan plan, string key, CancellationToken ct)
        {
            CrawlPlan full = (await rig.Plans.ReadWithSecretsAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false))!;
            ResolvedContent content = await rig.Crawlers.Get(CrawlPlanTypeEnum.Jira)!.OpenAsync(full, key, ct).ConfigureAwait(false);
            return Encoding.UTF8.GetString(content.Bytes);
        }

        private static async Task<ConnectivityResult> TestAsync(CrawlTestRig rig, JiraCrawlSettings settings, CancellationToken ct)
        {
            return await rig.Crawlers.Get(CrawlPlanTypeEnum.Jira)!.TestAsync(new CrawlPlan { Type = CrawlPlanTypeEnum.Jira, Jira = settings }, ct).ConfigureAwait(false);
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
