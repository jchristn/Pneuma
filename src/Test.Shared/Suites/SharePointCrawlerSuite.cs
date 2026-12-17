namespace Test.Shared.Suites
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling;
    using Pneuma.Core.Crawling.Crawlers;
    using Pneuma.Core.Crawling.Crawlers.Rest;
    using Pneuma.Core.Enums;
    using Test.Shared.Support;
    using Touchstone.Core;

    /// <summary>The SharePoint Online crawler against loopback stand-ins for Entra ID, Microsoft Graph, and the download host.</summary>
    public static class SharePointCrawlerSuite
    {
        #region Private-Members

        private const string _Suite = "SharePointCrawler";

        #endregion

        #region Public-Methods

        /// <summary>Build the suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: _Suite,
                displayName: "SharePoint Online crawler",
                cases: new List<TestCaseDescriptor>
                {
                    Case("Incremental_OnlyChangesAreRead", "The first run ingests every file; later runs read only the changes: an addition, a content change, and a delete by item id", async (StubSharePoint stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 3, 0, 0, 0, "first run");
                        CrawlAssert.Expect(stub.Downloads.Requests("/download/").Count == 3 && stub.Downloads.Requests("/download/").All(r => r.Authorization == null), "each file downloaded once, without credentials");
                        Dictionary<string, string> state = await rig.H.Db.CrawlPlanStates.ReadAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(state["delta." + StubSharePoint.DriveId].Contains("token=", StringComparison.Ordinal), "the delta link is saved");

                        stub.Graph.Reset();
                        stub.Downloads.Reset();
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 0, 3, "nothing changed");
                        CrawlAssert.Expect(stub.Graph.Requests("/items/").Count == 0 && stub.Graph.Requests("/root/delta").Count == 1, "an idle run reads no items");

                        stub.File("f4", "new.txt", "New file", "dir1");
                        stub.Change("f1", i => { i.Content = "Leave policy, revised"; i.ContentVersion++; });
                        stub.Change("f2", i => i.Deleted = true);
                        stub.Graph.Reset();
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 1, 1, 1, 1, "changes");
                        CrawlAssert.Expect(stub.Downloads.Requests("/download/").Count == 2, "only the new and changed files are downloaded");
                        CrawlAssert.Expect(await CrawlAssert.TitlesAsync(rig, plan.Id, ct).ConfigureAwait(false) == "leave.txt,new.txt,old.txt", "links: " + await CrawlAssert.TitlesAsync(rig, plan.Id, ct).ConfigureAwait(false));
                    }),

                    Case("Rename_DoesNotReingest", "Renaming or moving a file, or renaming a folder above it, updates the link without downloading the file", async (StubSharePoint stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        stub.Downloads.Reset();

                        stub.Change("f1", i => { i.Name = "leave-2026.txt"; i.ParentId = "dir2"; });
                        stub.Change("dir1", i => i.Name = "Current");
                        CrawlOperation run = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(run, 0, 0, 0, 3, "rename");
                        CrawlAssert.Expect(stub.Downloads.Requests("/download/").Count == 0, "nothing is downloaded");
                        List<Pneuma.Core.Models.SubjectLink> links = await rig.H.Db.SubjectLinks.EnumerateByCrawlPlanAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(links.Any(l => l.Title == "leave-2026.txt" && l.Url!.EndsWith("/Archive/leave-2026.txt", StringComparison.Ordinal)), "the renamed file's link: " + String.Join(", ", links.Select(l => l.Title + " " + l.Url)));
                        CrawlAssert.Expect(links.Any(l => l.Title == "travel.txt" && l.Url!.EndsWith("/Current/travel.txt", StringComparison.Ordinal)), "a file under the renamed folder follows it: " + String.Join(", ", links.Select(l => l.Url)));
                    }),

                    Case("Delta_PagedAndRepeated", "A delta spread over pages is read to the end, and an item reported twice counts as last reported", async (StubSharePoint stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        stub.PageSize = 2;
                        stub.RepeatItems = true;
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 3, 0, 0, 0, "paged run");
                        CrawlAssert.Expect(stub.Graph.Requests("/root/delta").Count > 3, "several pages");
                        CrawlAssert.Expect(await CrawlAssert.TitlesAsync(rig, plan.Id, ct).ConfigureAwait(false) == "leave.txt,old.txt,travel.txt", "the last names win");
                    }),

                    Case("Folder_ScopedOnOurSide", "A folder setting keeps only the files under it, and a file moved out of it is removed", async (StubSharePoint stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        stub.Folder("sib", "Policies Old");
                        stub.File("f9", "sibling.txt", "Not in scope", "sib");
                        CrawlPlan plan = await PlanAsync(rig, stub, s => s.FolderPath = "/policies/", ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 2, 0, 0, 0, "scoped run");
                        CrawlAssert.Expect(stub.Graph.Requests("/root/delta").Count == 1 && stub.Graph.Requests("/items/f3").Count == 0, "delta runs on the root, and files outside the folder are not read");

                        stub.Change("f1", i => i.ParentId = "dir2");
                        stub.Change("f3", i => i.ParentId = "dir1");
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 1, 0, 1, 1, "moves across the scope");

                        stub.Change("dir1", i => i.Name = "Elsewhere");
                        CrawlOperation gone = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(gone, 0, 0, 2, 0, "the folder itself renamed away");
                    }),

                    Case("Certificate_SignsIn", "A certificate (PEM or PFX) signs in with a client assertion, and no secret is sent", async (StubSharePoint stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        using (RSA key = RSA.Create(2048))
                        {
                            CertificateRequest request = new CertificateRequest("CN=pneuma-test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                            stub.Certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
                            // A one-line form field turns line breaks into spaces.
                            string pem = (stub.Certificate.ExportCertificatePem() + "\n" + key.ExportPkcs8PrivateKeyPem()).Replace('\n', ' ');
                            CrawlPlan plan = await PlanAsync(rig, stub, s => { s.Authentication = "Certificate"; s.ClientSecret = null; s.Certificate = pem; }, ct).ConfigureAwait(false);
                            CrawlOperation run = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                            CrawlAssert.Expect(stub.AssertionProblem == null, "the assertion is valid: " + stub.AssertionProblem);
                            CrawlAssert.Counts(run, 3, 0, 0, 0, "certificate run");
                            CrawlAssert.Expect(stub.Graph.Requests("/token").All(r => !r.Form.ContainsKey("client_secret")), "no secret is sent");

                            SharePointCrawlSettings pfx = stub.Settings();
                            pfx.Authentication = "Certificate";
                            pfx.Certificate = Convert.ToBase64String(stub.Certificate.Export(X509ContentType.Pkcs12, "pw"));
                            pfx.CertificatePassword = "pw";
                            ConnectivityResult test = await TestAsync(pfx, ct).ConfigureAwait(false);
                            CrawlAssert.Expect(test.Success, "PFX: " + stub.AssertionProblem + " " + CrawlAssert.Describe(test));
                        }
                    }),

                    Case("Throttled_RetriesThenSucceeds", "A 429 with Retry-After is retried and the run succeeds", async (StubSharePoint stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        stub.Graph.Fail("/root/delta", 429, 1, 1);
                        DateTime start = DateTime.UtcNow;
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 3, 0, 0, 0, "throttled run");
                        CrawlAssert.Expect((DateTime.UtcNow - start).TotalMilliseconds >= 900, "Retry-After was honored");
                    }),

                    Case("Throttled_GivesUp", "A service that keeps throttling fails the run, deletes nothing, and keeps the old delta link", async (StubSharePoint stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        Dictionary<string, string> before = await rig.H.Db.CrawlPlanStates.ReadAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false);
                        stub.Change("f2", i => i.Deleted = true);
                        stub.Graph.Reset();
                        stub.Graph.Fail("/root/delta", 429, 10, 0);
                        CrawlOperation failed = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(failed.Status == CrawlOperationStatusEnum.Failed && failed.Error!.Contains("429", StringComparison.Ordinal) && failed.Error.Contains("4 attempts", StringComparison.Ordinal), "failed: " + failed.Status + " " + failed.Error);
                        CrawlAssert.Expect(stub.Graph.Requests("/root/delta").Count == 4, "bounded retries");
                        Dictionary<string, string> after = await rig.H.Db.CrawlPlanStates.ReadAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(after["delta." + StubSharePoint.DriveId] == before["delta." + StubSharePoint.DriveId], "the delta link is unchanged");
                        stub.Graph.Reset();
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 1, 2, "the next run picks up the delete");
                    }),

                    Case("Secret_Refused", "A refused secret fails the run with the service's reason and never shows the secret", async (StubSharePoint stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, s => s.ClientSecret = "wrong-secret", ct).ConfigureAwait(false);
                        CrawlOperation failed = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(failed.Status == CrawlOperationStatusEnum.Failed && failed.Error!.Contains("AADSTS7000215", StringComparison.Ordinal) && !failed.Error.Contains("wrong-secret", StringComparison.Ordinal), "failed: " + failed.Error);
                    }),

                    Case("Site_Forbidden", "A site the application cannot read fails the run and is named", async (StubSharePoint stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, s => s.Sites.Add("https://contoso.example/sites/secret"), ct).ConfigureAwait(false);
                        CrawlOperation failed = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(failed.Status == CrawlOperationStatusEnum.Failed && failed.Error!.Contains("403", StringComparison.Ordinal) && failed.Error.Contains("sites/secret", StringComparison.Ordinal), "failed: " + failed.Error);
                    }),

                    Case("DeltaExpired_Reconciles", "An expired delta link (410) lists everything again and reconciles it: new and changed files are ingested, vanished ones deleted", async (StubSharePoint stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        stub.Change("f1", i => { i.Content = "Leave policy, revised"; i.ContentVersion++; });
                        stub.Change("f2", i => i.Deleted = true);
                        stub.File("f4", "new.txt", "New file", "dir1");
                        stub.OldestToken = 1000;
                        stub.Graph.Reset();
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 1, 1, 1, 1, "reconciled run");
                        CrawlAssert.Expect(stub.Graph.Requests("/root/delta").Any(r => r.Param("fresh") == "1"), "the Location the service named is followed");
                    }),

                    Case("Download_Fails", "A failing download fails that file only, without showing its pre-authorized address, and the next run retries it", async (StubSharePoint stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        Seed(stub);
                        CrawlPlan plan = await PlanAsync(rig, stub, null, ct).ConfigureAwait(false);
                        stub.Downloads.Fail("/download/f1", 500, 50);
                        CrawlOperation run = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(run.Status == CrawlOperationStatusEnum.PartiallySucceeded && run.Failed == 1, "partial: " + run.Status + " failed " + run.Failed);
                        List<CrawlObject> objects = await rig.H.Db.CrawlObjects.EnumerateByPlanAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false);
                        CrawlObject broken = objects.Single(o => o.Status == CrawlObjectStatusEnum.Failed);
                        CrawlAssert.Expect(broken.LastError!.Contains("download host returned 500", StringComparison.Ordinal) && !broken.LastError.Contains("tempauth", StringComparison.Ordinal), "error: " + broken.LastError);
                        stub.Downloads.Reset();
                        CrawlOperation again = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(again.Status == CrawlOperationStatusEnum.Succeeded && again.Failed == 0 && stub.Downloads.Requests("/download/f1").Count == 1, "retried: " + again.Status);
                    }),

                    Case("Connectivity_NamesTheLayer", "The connectivity test reports sign-in, Graph, each site, and each library, and names the one that failed", async (StubSharePoint stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        ConnectivityResult ok = await TestAsync(stub.Settings(), ct).ConfigureAwait(false);
                        CrawlAssert.Expect(ok.Success && String.Join(",", ok.Layers.Select(l => l.Name)) == "settings,token,graph,site https://contoso.example/sites/policies,drive Policies/Documents", "layers: " + CrawlAssert.Describe(ok));

                        SharePointCrawlSettings bad = stub.Settings();
                        bad.ClientSecret = "wrong-secret";
                        await ExpectLayerAsync(bad, "token", ct).ConfigureAwait(false);

                        SharePointCrawlSettings sites = stub.Settings();
                        sites.Sites.Insert(0, "https://contoso.example/sites/secret");
                        ConnectivityResult site = await ExpectLayerAsync(sites, "site https://contoso.example/sites/secret", ct).ConfigureAwait(false);
                        CrawlAssert.Expect(site.Layers.Last().Name == "drive Policies/Documents" && site.Layers.Last().Success, "the other site is still tested: " + CrawlAssert.Describe(site));

                        SharePointCrawlSettings library = stub.Settings();
                        library.Drives = new List<string> { "Documents", "Nowhere" };
                        await ExpectLayerAsync(library, "drive Nowhere", ct).ConfigureAwait(false);

                        stub.Graph.Fail("/sites/root", 500, 10);
                        await ExpectLayerAsync(stub.Settings(), "graph", ct).ConfigureAwait(false);
                        stub.Graph.Reset();
                        stub.Graph.Fail("!main/root", 403, 10);
                        await ExpectLayerAsync(stub.Settings(), "drive Policies/Documents", ct).ConfigureAwait(false);
                    }),

                    Case("Settings_Checked", "Missing credentials, bad site addresses, and unreadable certificates are refused when a plan is saved; stored secrets count", (StubSharePoint stub, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        CrawlPlan plan = new CrawlPlan { TenantId = rig.H.TenantId, SubjectId = rig.H.SubjectId, Name = "SharePoint", Type = CrawlPlanTypeEnum.SharePoint, SharePoint = stub.Settings() };
                        CrawlAssert.Expect(rig.Plans.Validate(plan, null).Count == 0, "valid: " + String.Join(" ", rig.Plans.Validate(plan, null)));
                        plan.SharePoint.ClientSecret = null;
                        CrawlAssert.Expect(rig.Plans.Validate(plan, null).Any(e => e.Contains("clientSecret", StringComparison.Ordinal)), "secret required");
                        CrawlAssert.Expect(rig.Plans.Validate(plan, new List<string> { "clientSecret" }).Count == 0, "a stored secret counts");
                        plan.SharePoint.Authentication = "Certificate";
                        plan.SharePoint.Certificate = "not a certificate";
                        List<string> errors = rig.Plans.Validate(plan, null);
                        CrawlAssert.Expect(errors.Any(e => e.Contains("certificate", StringComparison.Ordinal)) && !errors.Any(e => e.Contains("not a certificate", StringComparison.Ordinal)), "certificate: " + String.Join(" ", errors));
                        plan.SharePoint = stub.Settings();
                        plan.SharePoint.Sites = new List<string> { "contoso/sites/policies" };
                        CrawlAssert.Expect(rig.Plans.Validate(plan, null).Any(e => e.Contains("sites", StringComparison.Ordinal)), "bad site");
                        return Task.CompletedTask;
                    })
                });
        }

        #endregion

        #region Private-Methods

        private static void Seed(StubSharePoint stub)
        {
            stub.Folder("dir1", "Policies");
            stub.Folder("dir2", "Archive");
            stub.File("f1", "leave.txt", "Leave policy: twenty five days a year.", "dir1");
            stub.File("f2", "travel.txt", "Travel policy: book early.", "dir1");
            stub.File("f3", "old.txt", "An archived policy.", "dir2");
            stub.File("f5", "~$leave.txt", "lock file", "dir1");
        }

        private static TestCaseDescriptor Case(string name, string description, Func<StubSharePoint, CrawlTestRig, CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(_Suite, name, description, executeAsync: async ct =>
            {
                using (StubSharePoint stub = new StubSharePoint())
                using (CrawlHttpClient http = CrawlAssert.LoopbackHttp())
                await using (CrawlTestRig rig = await CrawlTestRig.CreateAsync(ct).ConfigureAwait(false))
                {
                    rig.Crawlers.Register(new SharePointCrawler(CrawlAssert.Rest(http)));
                    await body(stub, rig, ct).ConfigureAwait(false);
                }
            });
        }

        private static Task<CrawlPlan> PlanAsync(CrawlTestRig rig, StubSharePoint stub, Action<SharePointCrawlSettings>? configure, CancellationToken ct)
        {
            return rig.CreatePlanAsync(p =>
            {
                p.Name = "SharePoint";
                p.Type = CrawlPlanTypeEnum.SharePoint;
                p.Web = null;
                p.SharePoint = stub.Settings();
                p.ProcessDeletions = true;
                p.MaxDeletionFraction = 1.0;
                configure?.Invoke(p.SharePoint);
            }, ct);
        }

        private static async Task<ConnectivityResult> TestAsync(SharePointCrawlSettings settings, CancellationToken ct)
        {
            using (CrawlHttpClient http = CrawlAssert.LoopbackHttp())
            {
                return await new SharePointCrawler(CrawlAssert.Rest(http)).TestAsync(new CrawlPlan { Type = CrawlPlanTypeEnum.SharePoint, SharePoint = settings }, ct).ConfigureAwait(false);
            }
        }

        private static async Task<ConnectivityResult> ExpectLayerAsync(SharePointCrawlSettings settings, string layer, CancellationToken ct)
        {
            ConnectivityResult result = await TestAsync(settings, ct).ConfigureAwait(false);
            List<string> failed = result.Layers.Where(l => !l.Success).Select(l => l.Name).ToList();
            CrawlAssert.Expect(failed.Count == 1 && failed[0] == layer, "only '" + layer + "' fails: " + CrawlAssert.Describe(result));
            return result;
        }

        #endregion
    }
}
