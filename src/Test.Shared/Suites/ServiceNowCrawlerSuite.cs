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

    /// <summary>The ServiceNow crawler against a loopback stand-in for its API.</summary>
    public static class ServiceNowCrawlerSuite
    {
        #region Private-Members

        private const string _Suite = "ServiceNowCrawler";

        #endregion

        #region Public-Methods

        /// <summary>Build the suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: _Suite,
                displayName: "ServiceNow crawler",
                cases: new List<TestCaseDescriptor>
                {
                    Case("Incremental_OnlyChangesAreRead", "The first run ingests published articles; a later run asks only for recent updates and re-ingests what changed", async (StubServiceNow stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 3, 0, 0, 0, "first run, without the draft");
                        CrawlAssert.Expect(stub.Queries.All(q => q == "workflow_state=published^ORDERBYsys_id"), "a full listing in a fixed order: " + stub.Queries[0]);
                        stub.Queries.Clear();
                        stub.Change("k2", r => r.Body = "<p>New text</p>");
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 1, 0, 2, "a change");
                        CrawlAssert.Expect(stub.Queries.All(q => q.StartsWith("workflow_state=published^sys_updated_on>", StringComparison.Ordinal) && q.Contains("^ORDERBYsys_updated_on", StringComparison.Ordinal)), "only updates: " + stub.Queries[0]);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 0, 3, "nothing changed");
                    }),

                    Case("Hierarchy_AndAuthors", "Knowledge base, categories, and articles become HAS_PART, and authors CREATED_BY; a category moved or emptied follows", async (StubServiceNow stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        string parts = await CrawlAssert.EdgesAsync(rig, Ontology.EdgeHasPart, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(parts == "Hardware > KB1: Reset; Hardware > Printers; IT knowledge > Hardware; IT knowledge > KB3: Policy; Printers > KB2: Jam", "hierarchy: " + parts);
                        string authors = await CrawlAssert.EdgesAsync(rig, Ontology.EdgeCreatedBy, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(authors == "KB1: Reset > Ada Byron; KB2: Jam > Grace Hopper; KB3: Policy > Ada Byron", "authors: " + authors);
                        CrawlAssert.Expect((await TextAsync(rig, plan, "kb_knowledge/k2", ct).ConfigureAwait(false)).Contains("<p>Jam text.</p>", StringComparison.Ordinal), "the article's HTML");
                        CrawlAssert.Expect(!(await TextAsync(rig, plan, "kb_knowledge/k2", ct).ConfigureAwait(false)).Contains("Printers", StringComparison.Ordinal), "its category is a fact, not text");

                        stub.Delete("k2");
                        await ForceFullAsync(rig, plan, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 1, 2, "a delete");
                        await rig.RunDeletionsAsync(plan.Id, ct).ConfigureAwait(false);
                        parts = await CrawlAssert.EdgesAsync(rig, Ontology.EdgeHasPart, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(parts == "Hardware > KB1: Reset; IT knowledge > Hardware; IT knowledge > KB3: Policy", "the empty category goes, the one above it stays: " + parts);
                    }),

                    Case("OtherTables_ReadGenerically", "The records of another table are read field by field, without a knowledge hierarchy", async (StubServiceNow stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        stub.Add("incident", "i1", "Email down").Key = "INC1";
                        CrawlPlan plan = await PlanAsync(rig, stub, s => s.Tables = new List<string> { "incident" }, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 1, 0, 0, 0, "one incident");
                        string html = await TextAsync(rig, plan, "incident/i1", ct).ConfigureAwait(false);
                        CrawlAssert.Expect(html.Contains("<h1>INC1: Email down</h1>", StringComparison.Ordinal) && html.Contains("Description: ", StringComparison.Ordinal) && !html.Contains("Ada Byron", StringComparison.Ordinal) && !html.Contains("Sys id", StringComparison.Ordinal), "text: " + html);
                        CrawlAssert.Expect(stub.Queries.All(q => !q.Contains("workflow_state", StringComparison.Ordinal)), "the published filter is for articles");
                    }),

                    Case("Pages_HiddenAndChanging", "Pages cut short by records the user may not read do not end the listing, and a record deleted or updated while it runs hides no other", async (StubServiceNow stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        for (int i = 1; i <= 9; i++) stub.Add("kb_knowledge", "k" + i, "Article " + i).Key = "KB" + i;
                        stub.Hidden.UnionWith(new[] { "k5", "k6", "k7", "k8" });
                        CrawlPlan plan = await PlanAsync(rig, stub, s => { s.PageSize = 4; s.ReconcileHours = 0; }, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 5, 0, 0, 0, "a page with every record hidden is not the end");
                        stub.Hidden.Clear();
                        int served = 0;
                        stub.AfterPage = page =>
                        {
                            if (++served <= 2) stub.Delete("k" + served);
                        };
                        CrawlOperation run = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(run.Status == CrawlOperationStatusEnum.Succeeded && run.Added == 4 && run.Deleted == 0, "the total shrank by one a page, and no record slipped past: +" + run.Added + " -" + run.Deleted + " " + run.Error);
                        stub.AfterPage = null;
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 2, 7, "the deleted ones");
                    }),

                    Case("OAuth_SignsIn", "Client credentials sign in once for a run, and refused ones fail it without showing the secret", async (StubServiceNow stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, s => { s.Authentication = "OAuth"; s.Username = null; s.ClientId = "app"; s.ClientSecret = s.Password; s.Password = null; }, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 3, 0, 0, 0, "OAuth run");
                        CrawlAssert.Expect(stub.Api.Requests("/oauth_token.do").Count == 1, "one token");
                        CrawlPlan bad = await PlanAsync(rig, stub, s => { s.Authentication = "OAuth"; s.ClientId = "app"; s.ClientSecret = "wrongsecret"; }, ct).ConfigureAwait(false);
                        CrawlOperation refused = await rig.RunToEndAsync(bad.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(refused.Status == CrawlOperationStatusEnum.Failed && refused.Error!.Contains("access_denied", StringComparison.Ordinal) && !refused.Error.Contains("wrongsecret", StringComparison.Ordinal), "refused: " + refused.Error);
                    }),

                    Case("Throttled_AndRefused", "A 429 is retried; a refused password or an unreadable table fails the run, names the cause, and deletes nothing", async (StubServiceNow stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        stub.Api.Fail("/table/kb_knowledge", 429, 1, 1);
                        DateTime start = DateTime.UtcNow;
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 3, 0, 0, 0, "throttled");
                        CrawlAssert.Expect((DateTime.UtcNow - start).TotalMilliseconds >= 900, "Retry-After was honored");
                        stub.Unreadable.Add("kb_knowledge");
                        CrawlOperation hidden = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(hidden.Status == CrawlOperationStatusEnum.Failed && hidden.Deleted == 0 && hidden.Error!.Contains("kb_knowledge returned 403", StringComparison.Ordinal), "unreadable table: " + hidden.Error);
                        CrawlPlan bad = await PlanAsync(rig, stub, s => { s.Password = "wrongsecret"; s.Tables = new List<string> { "incident" }; }, ct).ConfigureAwait(false);
                        CrawlOperation refused = await rig.RunToEndAsync(bad.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(refused.Status == CrawlOperationStatusEnum.Failed && refused.Error!.Contains("401", StringComparison.Ordinal) && !refused.Error.Contains("wrongsecret", StringComparison.Ordinal), "bad password: " + refused.Error);
                    }),

                    Case("Connectivity_NamesTheLayer", "The connectivity test reports the API, the sign-in, and each table; missing credentials are refused when a plan is saved", async (StubServiceNow stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        stub.Unreadable.Add("incident");
                        ServiceNowCrawlSettings settings = stub.Settings();
                        settings.Tables = new List<string> { "incident", "kb_knowledge" };
                        ConnectivityResult table = await TestAsync(rig, settings, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(String.Join(",", table.Layers.Select(l => l.Name + "=" + l.Success)) == "settings=True,api=True,auth=True,table incident=False,table kb_knowledge=True", "layers: " + CrawlAssert.Describe(table));
                        settings.Password = "wrong";
                        ConnectivityResult auth = await TestAsync(rig, settings, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(auth.Layers.Last().Name == "auth" && !auth.Success, "auth: " + CrawlAssert.Describe(auth));
                        settings.BaseUrl = "http://127.0.0.1:1";
                        CrawlAssert.Expect((await TestAsync(rig, settings, ct).ConfigureAwait(false)).Layers.Last().Name == "api", "api");
                        settings.Password = null;
                        settings.Tables = new List<string> { "kb_knowledge/../sys_user" };
                        ConnectivityResult incomplete = await TestAsync(rig, settings, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(incomplete.Layers.Single().Message.Contains("serviceNow.password is required", StringComparison.Ordinal) && incomplete.Layers.Single().Message.Contains("is not a table name", StringComparison.Ordinal), "settings: " + CrawlAssert.Describe(incomplete));
                    })
                });
        }

        #endregion

        #region Private-Methods

        private static void Seed(StubServiceNow stub)
        {
            stub.Categories.Add(new StubRecord { Id = "c1", Title = "Hardware" });
            stub.Categories.Add(new StubRecord { Id = "c2", Title = "Printers", ParentId = "c1" });
            stub.Add("kb_knowledge", "k1", "Reset", "c1").Key = "KB1";
            stub.Add("kb_knowledge", "k2", "Jam", "c2", "acc-grace").Key = "KB2";
            stub.Add("kb_knowledge", "k3", "Policy").Key = "KB3";
            stub.Add("kb_knowledge", "k4", "Unfinished").ParentType = "draft";
        }

        private static TestCaseDescriptor Case(string name, string description, Func<StubServiceNow, CrawlTestRig, CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(_Suite, name, description, executeAsync: async ct =>
            {
                using (StubServiceNow stub = new StubServiceNow())
                using (StubModelServer model = new StubModelServer())
                using (CrawlHttpClient http = CrawlAssert.LoopbackHttp())
                await using (CrawlTestRig rig = await CrawlTestRig.CreateAsync(model.BaseUrl, ct).ConfigureAwait(false))
                {
                    rig.Crawlers.Register(new ServiceNowCrawler(CrawlAssert.Rest(http)));
                    await body(stub, rig, ct).ConfigureAwait(false);
                }
            });
        }

        private static Task<CrawlPlan> PlanAsync(CrawlTestRig rig, StubServiceNow stub, Action<ServiceNowCrawlSettings>? configure, CancellationToken ct)
        {
            ServiceNowCrawlSettings settings = stub.Settings();
            configure?.Invoke(settings);
            return rig.CreatePlanAsync(p =>
            {
                p.Name = "ServiceNow";
                p.Type = CrawlPlanTypeEnum.ServiceNow;
                p.Web = null;
                p.ServiceNow = settings;
                p.ProcessDeletions = true;
                p.MaxDeletionFraction = 1;
            }, ct);
        }

        private static async Task<string> TextAsync(CrawlTestRig rig, CrawlPlan plan, string key, CancellationToken ct)
        {
            CrawlPlan full = (await rig.Plans.ReadWithSecretsAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false))!;
            ResolvedContent content = await rig.Crawlers.Get(CrawlPlanTypeEnum.ServiceNow)!.OpenAsync(full, key, ct).ConfigureAwait(false);
            return Encoding.UTF8.GetString(content.Bytes);
        }

        private static async Task<ConnectivityResult> TestAsync(CrawlTestRig rig, ServiceNowCrawlSettings settings, CancellationToken ct)
        {
            return await rig.Crawlers.Get(CrawlPlanTypeEnum.ServiceNow)!.TestAsync(new CrawlPlan { Type = CrawlPlanTypeEnum.ServiceNow, ServiceNow = settings }, ct).ConfigureAwait(false);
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
