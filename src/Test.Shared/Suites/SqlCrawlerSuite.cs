namespace Test.Shared.Suites
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling;
    using Pneuma.Core.Crawling.Crawlers;
    using Pneuma.Core.Enums;
    using Test.Shared.Support;
    using Touchstone.Core;

    /// <summary>The SQL crawler's connection, incremental runs, deletes, and Document mode, against SQLite files.</summary>
    public static class SqlCrawlerSuite
    {
        #region Private-Members

        private const string _Suite = "SqlCrawler";

        private const string _Articles =
            "CREATE TABLE articles (id INTEGER PRIMARY KEY, title TEXT, body TEXT, updated_at TEXT);" +
            "INSERT INTO articles VALUES (1, 'Alpha', 'First body', '2026-01-01T00:00:00'), (2, 'Beta', 'Second body', '2026-01-02T00:00:00'), (3, 'Gamma', 'Third body', '2026-01-02T00:00:00')," +
            "(4, 'Delta', 'Fourth body', '2026-01-02T00:00:00'), (5, 'Epsilon', 'Fifth body', '2026-01-03T00:00:00');";

        #endregion

        #region Public-Methods

        /// <summary>Build the suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: _Suite,
                displayName: "SQL crawler: connection, incremental runs, Document mode",
                cases: new List<TestCaseDescriptor>
                {
                    Case("Document_FirstAndIncremental", "Rows become documents through the template; a later run ingests only new and changed rows, in batches, past the saved watermark", async (SqlFixture db, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        SqlCrawlSettings settings = db.Settings("SELECT * FROM articles -- every article", "updated_at");
                        settings.Template = "{{title}}\n\n{{ BODY }} (no. {{id}})";
                        settings.TitleColumn = "title";
                        CrawlPlan plan = await db.PlanAsync(rig, settings, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 5, 0, 0, 0, "first run");
                        CrawlAssert.Expect(await CrawlAssert.TitlesAsync(rig, plan.Id, ct).ConfigureAwait(false) == "Alpha,Beta,Delta,Epsilon,Gamma", "titles: " + await CrawlAssert.TitlesAsync(rig, plan.Id, ct).ConfigureAwait(false));
                        CrawlAssert.Expect(await TextAsync(db, rig, plan, "2", ct).ConfigureAwait(false) == "Beta\n\nSecond body (no. 2)", "template: " + await TextAsync(db, rig, plan, "2", ct).ConfigureAwait(false));
                        Dictionary<string, string> state = await rig.H.Db.CrawlPlanStates.ReadAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(state["sql.version"] == "s:2026-01-03T00:00:00" && state["sql.key"] == "i:5", "watermark: " + state["sql.version"] + " " + state["sql.key"]);

                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 0, 5, "nothing changed");
                        db.Execute("UPDATE articles SET body = 'Revised', updated_at = '2026-01-04T00:00:00' WHERE id = 1; INSERT INTO articles VALUES (6, 'Zeta', 'Sixth', '2026-01-04T00:00:00');");
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 1, 1, 0, 4, "a change and an addition");
                    }),

                    Case("SharedVersion_NeitherSkippedNorRepeated", "Rows sharing one version value all arrive, across batches and across runs", async (SqlFixture db, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        db.Execute("UPDATE articles SET updated_at = '2026-02-01T00:00:00';");
                        CrawlPlan plan = await db.PlanAsync(rig, db.Settings("SELECT * FROM articles", "updated_at"), ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 5, 0, 0, 0, "one version, three batches");
                        // The same version again: one key after the watermark's, one before it.
                        db.Execute("INSERT INTO articles VALUES (9, 'After', 'x', '2026-02-01T00:00:00'), (0, 'Before', 'x', '2026-02-01T00:00:00');");
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 2, 0, 0, 5, "two more rows with the watermark's version");
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 0, 0, 7, "nothing is read twice");
                    }),

                    Case("Deleted_FoundByKeys", "Deleted rows are found by comparing keys, with and without a version column, and a null version is compared every run", async (SqlFixture db, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        CrawlPlan versioned = await db.PlanAsync(rig, db.Settings("SELECT * FROM articles", "updated_at"), ct).ConfigureAwait(false);
                        CrawlPlan plain = await db.PlanAsync(rig, db.Settings("SELECT id, title, body FROM articles", null), ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(versioned.Id, ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plain.Id, ct).ConfigureAwait(false);
                        db.Execute("DELETE FROM articles WHERE id IN (2, 5); UPDATE articles SET body = 'Changed', updated_at = NULL WHERE id = 3;");
                        CrawlAssert.Counts(await rig.RunToEndAsync(versioned.Id, ct).ConfigureAwait(false), 0, 1, 2, 2, "with a version column");
                        CrawlAssert.Counts(await rig.RunToEndAsync(plain.Id, ct).ConfigureAwait(false), 0, 1, 2, 2, "without a version column");
                        CrawlAssert.Counts(await rig.RunToEndAsync(versioned.Id, ct).ConfigureAwait(false), 0, 0, 0, 3, "the null version did not change again");
                        CrawlAssert.Expect(await rig.RunDeletionsAsync(versioned.Id, ct).ConfigureAwait(false) == 2, "two links deleted");
                    }),

                    Case("Edited_ReingestsRows", "Editing the template re-ingests every row; failed runs do not move the watermark", async (SqlFixture db, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        SqlCrawlSettings settings = db.Settings("SELECT * FROM articles", "updated_at");
                        CrawlPlan plan = await db.PlanAsync(rig, settings, ct).ConfigureAwait(false);
                        await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlPlan edit = (await rig.Plans.ReadWithSecretsAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false))!;
                        edit.Sql!.Template = "Title: {{title}}";
                        await rig.Plans.UpdateAsync((await rig.H.Db.CrawlPlans.ReadAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false))!, edit, null, ct).ConfigureAwait(false);
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 0, 5, 0, 0, "new template");

                        string before = (await rig.H.Db.CrawlPlanStates.ReadAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false))["sql.version"];
                        db.Execute("INSERT INTO articles VALUES (7, 'Eta', 'x', '2026-03-01T00:00:00'); ALTER TABLE articles RENAME TO hidden;");
                        CrawlOperation failed = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(failed.Status == CrawlOperationStatusEnum.Failed && failed.Deleted == 0 && failed.Error!.Contains("articles", StringComparison.Ordinal), "the failing query fails the run: " + failed.Status + " " + failed.Error);
                        CrawlAssert.Expect((await rig.H.Db.CrawlPlanStates.ReadAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false))["sql.version"] == before, "the watermark stays");
                        db.Execute("ALTER TABLE hidden RENAME TO articles;");
                        CrawlAssert.Counts(await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false), 1, 0, 0, 5, "the next run catches up");
                    }),

                    Case("DuplicateKeys_FailTheRun", "A key shared by two rows, or a null key, fails the run and says which", async (SqlFixture db, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        CrawlPlan plan = await db.PlanAsync(rig, db.Settings("SELECT id, title FROM articles UNION ALL SELECT 4, 'Again'", null), ct).ConfigureAwait(false);
                        CrawlOperation run = await rig.RunToEndAsync(plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(run.Status == CrawlOperationStatusEnum.Failed && run.Added == 0 && run.Error!.Contains("'4' in more than one row", StringComparison.Ordinal), "duplicate key: " + run.Status + " " + run.Error);
                        CrawlPlan nulls = await db.PlanAsync(rig, db.Settings("SELECT id, title FROM articles UNION ALL SELECT NULL, 'None'", null), ct).ConfigureAwait(false);
                        CrawlOperation nullRun = await rig.RunToEndAsync(nulls.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(nullRun.Status == CrawlOperationStatusEnum.Failed && nullRun.Error!.Contains("null", StringComparison.Ordinal), "null key: " + nullRun.Error);
                    }),

                    Case("Connectivity_NamesTheLayer", "The connectivity test reports settings, connection, query, columns, and key separately, and names the one that failed", async (SqlFixture db, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        SqlCrawler crawler = db.Crawler(rig);
                        ConnectivityResult good = await TestAsync(crawler, db.Settings("SELECT * FROM articles", "updated_at"), ct).ConfigureAwait(false);
                        CrawlAssert.Expect(good.Success && String.Join(",", good.Layers.Select(l => l.Name)) == "settings,connection,query,columns,key", "layers: " + CrawlAssert.Describe(good));

                        SqlCrawlSettings refused = db.Settings("SELECT 1 AS id", null);
                        refused.Provider = "PostgreSql";
                        refused.Hostname = "127.0.0.1";
                        refused.Port = 1;
                        refused.DatabaseName = "d";
                        refused.Username = "u";
                        refused.Password = "hunter2secret";
                        ConnectivityResult connection = await ExpectLayerAsync(crawler, refused, "connection", ct).ConfigureAwait(false);
                        CrawlAssert.Expect(!CrawlAssert.Describe(connection).Contains("hunter2", StringComparison.Ordinal), "the password is never shown");
                        await ExpectLayerAsync(crawler, db.Settings("SELEC * FROM articles", null), "query", ct).ConfigureAwait(false);
                        await ExpectLayerAsync(crawler, db.Settings("DELETE FROM articles RETURNING id", null), "query", ct).ConfigureAwait(false);
                        ConnectivityResult key = await ExpectLayerAsync(crawler, db.Settings("SELECT title FROM articles", null), "columns", ct).ConfigureAwait(false);
                        CrawlAssert.Expect(CrawlAssert.Describe(key).Contains("'id'", StringComparison.Ordinal), "names the key column: " + CrawlAssert.Describe(key));
                        ConnectivityResult version = await ExpectLayerAsync(crawler, db.Settings("SELECT id FROM articles", "updated_at"), "columns", ct).ConfigureAwait(false);
                        CrawlAssert.Expect(CrawlAssert.Describe(version).Contains("'updated_at'", StringComparison.Ordinal), "names the version column: " + CrawlAssert.Describe(version));
                        SqlCrawlSettings template = db.Settings("SELECT id FROM articles", null);
                        template.Template = "{{missing}}";
                        await ExpectLayerAsync(crawler, template, "columns", ct).ConfigureAwait(false);
                        await ExpectLayerAsync(crawler, db.Settings("SELECT id FROM articles UNION ALL SELECT 1", null), "key", ct).ConfigureAwait(false);
                    }),

                    Case("MissingColumns_FailTheRun", "A run whose query lost the key or version column fails without deleting anything", async (SqlFixture db, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        CrawlPlan noVersion = await db.PlanAsync(rig, db.Settings("SELECT id, title FROM articles", "updated_at"), ct).ConfigureAwait(false);
                        CrawlOperation run = await rig.RunToEndAsync(noVersion.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(run.Status == CrawlOperationStatusEnum.Failed && run.Error!.Contains("'updated_at'", StringComparison.Ordinal), "missing version column: " + run.Error);
                        CrawlPlan noKey = await db.PlanAsync(rig, db.Settings("SELECT title FROM articles", null), ct).ConfigureAwait(false);
                        run = await rig.RunToEndAsync(noKey.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(run.Status == CrawlOperationStatusEnum.Failed && run.Error!.Contains("'id'", StringComparison.Ordinal), "missing key column: " + run.Error);
                    }),

                    Case("Connection_Checked", "Incomplete or smuggled connection settings are refused by name, and so are SQLite files outside the allowed roots: directly, through a relative path, and through a link", (SqlFixture db, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        SqlCrawler crawler = db.Crawler(rig);
                        string outside = Path.Combine(Path.GetTempPath(), "pneuma-outside-" + Guid.NewGuid().ToString("N") + ".db");
                        File.WriteAllText(outside, String.Empty);
                        string link = Path.Combine(db.Root, "link.db");
                        File.CreateSymbolicLink(link, outside);
                        try
                        {
                            string uri = "file://" + (db.File.StartsWith('/') ? db.File : "/" + db.File.Replace('\\', '/'));
                            foreach (string accepted in new[] { db.File, uri })
                                CrawlAssert.Expect(Problems(crawler, accepted).Length == 0, accepted + " is accepted: " + Problems(crawler, accepted));
                            foreach (string refused in new[] { outside, "file://" + outside, db.Root + "/../" + Path.GetFileName(outside), link })
                                CrawlAssert.Expect(Problems(crawler, refused).Contains("not under an allowed root", StringComparison.Ordinal), refused + ": " + Problems(crawler, refused));
                            foreach (string refused in new[] { ":memory:", uri + "?mode=memory", "file://elsewhere/source.db", "source.db", "Data Source=" + db.File })
                                CrawlAssert.Expect(Problems(crawler, refused).Contains("sql.filename", StringComparison.Ordinal), refused + " is refused");
                            CrawlAssert.Expect(Problems(new SqlCrawler(rig.H.Db, new List<string>()), db.File).Contains("disabled", StringComparison.Ordinal), "no roots, no SQLite");

                            foreach (string provider in new[] { "PostgreSql", "MySql", "SqlServer" })
                            {
                                CrawlAssert.Expect(ServerProblems(crawler, provider, "db.example.com").Length == 0, provider + " accepts a host: " + ServerProblems(crawler, provider, "db.example.com"));
                                CrawlAssert.Expect(ServerProblems(crawler, provider, "::1").Length == 0, provider + " accepts an IPv6 address");
                                foreach (string refused in new[] { "db:5432", "db,1433", "a b", "/var/run/postgresql", "postgres://db", "db;Password=hunter2secret" })
                                {
                                    string problem = ServerProblems(crawler, provider, refused);
                                    CrawlAssert.Expect(problem.Contains("sql.hostname", StringComparison.Ordinal) && !problem.Contains("hunter2", StringComparison.Ordinal), provider + " refuses " + refused + ": " + problem);
                                }
                                CrawlAssert.Expect((ServerProblems(crawler, provider, "db\\SQLEXPRESS").Length == 0) == (provider == "SqlServer"), provider + " and a named instance");
                            }

                            string[] missing = CrawlSettingsCodec.Validate(new SqlCrawlSettings { Query = "SELECT 1 AS id", KeyColumn = "id" }).ToArray();
                            CrawlAssert.Expect(missing.SequenceEqual(new[] { "hostname is required.", "databaseName is required.", "username is required." }), "a server needs these: " + String.Join(" ", missing));
                            missing = CrawlSettingsCodec.Validate(new SqlCrawlSettings { Provider = "Sqlite", Port = 0, Query = "SELECT 1 AS id", KeyColumn = "id" }).ToArray();
                            CrawlAssert.Expect(missing.SequenceEqual(new[] { "filename is required." }), "SQLite needs only a file: " + String.Join(" ", missing));
                            List<CrawlSettingField> fields = CrawlSettingsCodec.Describe(typeof(SqlCrawlSettings));
                            CrawlAssert.Expect(!fields.Any(x => x.Name.Contains("connection", StringComparison.OrdinalIgnoreCase)), "no connection string is asked for");
                            CrawlSettingField port = fields.Single(x => x.Name == "port");
                            CrawlAssert.Expect(port.Kind == "integer" && port.Default == null && port.DependsOn == "provider" && !port.DependsOnValues.Contains("Sqlite"), "port is optional and hidden for SQLite");
                        }
                        finally
                        {
                            File.Delete(outside);
                        }
                        return Task.CompletedTask;
                    }),

                    Case("Password_NeverReturned", "Connection settings are stored as fields; the password is stored encrypted and is absent from the stored plan", async (SqlFixture db, CrawlTestRig rig, CancellationToken ct) =>
                    {
                        SqlCrawlSettings settings = Server("PostgreSql", "db.example.com");
                        settings.Port = 6543;
                        settings.Schema = "hr";
                        settings.Password = "hunter2;secret='";
                        CrawlPlan plan = await db.PlanAsync(rig, settings, ct).ConfigureAwait(false);
                        CrawlPlan stored = (await rig.H.Db.CrawlPlans.ReadAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false))!;
                        SqlCrawlSettings sql = stored.Sql!;
                        CrawlAssert.Expect(sql.Hostname == "db.example.com" && sql.Port == 6543 && sql.DatabaseName == "hr" && sql.Schema == "hr" && sql.Username == "reader" && sql.Filename == null, "fields round-trip");
                        CrawlAssert.Expect(sql.Password == null && stored.SecretsSet.Single() == "password", "only the password's name is stored in the clear");
                        Dictionary<string, string> secrets = await rig.H.Db.CrawlPlans.ReadSecretsAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false);
                        CrawlAssert.Expect(!secrets["password"].Contains("hunter2", StringComparison.Ordinal), "encrypted");
                        CrawlAssert.Expect((await rig.Plans.ReadWithSecretsAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false))!.Sql!.Password == "hunter2;secret='", "read back for a run");
                    })
                });
        }

        #endregion

        #region Private-Methods

        private static TestCaseDescriptor Case(string name, string description, Func<SqlFixture, CrawlTestRig, CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(_Suite, name, description, executeAsync: async ct =>
            {
                using (SqlFixture db = new SqlFixture(_Articles))
                await using (CrawlTestRig rig = await CrawlTestRig.CreateAsync(ct).ConfigureAwait(false))
                {
                    await body(db, rig, ct).ConfigureAwait(false);
                }
            });
        }

        private static async Task<string> TextAsync(SqlFixture db, CrawlTestRig rig, CrawlPlan plan, string key, CancellationToken ct)
        {
            CrawlPlan full = (await rig.Plans.ReadWithSecretsAsync(plan.TenantId, plan.Id, ct).ConfigureAwait(false))!;
            return System.Text.Encoding.UTF8.GetString((await db.Crawler(rig).OpenAsync(full, key, ct).ConfigureAwait(false)).Bytes);
        }

        private static Task<ConnectivityResult> TestAsync(SqlCrawler crawler, SqlCrawlSettings settings, CancellationToken ct)
        {
            return crawler.TestAsync(new CrawlPlan { Type = CrawlPlanTypeEnum.Sql, Sql = settings }, ct);
        }

        private static async Task<ConnectivityResult> ExpectLayerAsync(SqlCrawler crawler, SqlCrawlSettings settings, string layer, CancellationToken ct)
        {
            ConnectivityResult result = await TestAsync(crawler, settings, ct).ConfigureAwait(false);
            CrawlAssert.Expect(!result.Success && result.Layers.Last().Name == layer && result.Layers.Count(l => !l.Success) == 1, layer + " fails alone and last: " + CrawlAssert.Describe(result));
            return result;
        }

        private static string Problems(SqlCrawler crawler, string filename)
        {
            return Problems(crawler, new SqlCrawlSettings { Provider = "Sqlite", Filename = filename, Query = "SELECT 1 AS id", KeyColumn = "id" });
        }

        private static string ServerProblems(SqlCrawler crawler, string provider, string hostname)
        {
            return Problems(crawler, Server(provider, hostname));
        }

        private static string Problems(SqlCrawler crawler, SqlCrawlSettings settings)
        {
            return String.Join(" ", crawler.CheckSettings(new CrawlPlan { Type = CrawlPlanTypeEnum.Sql, Sql = settings }));
        }

        private static SqlCrawlSettings Server(string provider, string hostname)
        {
            return new SqlCrawlSettings { Provider = provider, Hostname = hostname, DatabaseName = "hr", Username = "reader", Query = "SELECT 1 AS id", KeyColumn = "id" };
        }

        #endregion
    }
}
