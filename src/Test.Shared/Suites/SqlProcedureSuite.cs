namespace Test.Shared.Suites
{
    using System;
    using System.Collections.Generic;
    using System.Data.Common;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling;
    using Pneuma.Core.Crawling.Crawlers;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Test.Shared.Support;
    using Touchstone.Core;

    /// <summary>
    /// What the query of a SQL plan may be, against the database the suites run on: stored procedures, scripts, and queries
    /// with the clauses that some databases refuse in a subquery.
    /// </summary>
    public static class SqlProcedureSuite
    {
        #region Private-Members

        private const string _Suite = "SqlProcedure";

        #endregion

        #region Public-Methods

        /// <summary>Build the suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: _Suite,
                displayName: "SQL crawler: stored procedures and query forms",
                cases: new List<TestCaseDescriptor>
                {
                    Case("QueryForms_Incremental", "ORDER BY, a final semicolon, comments, and WITH are accepted, and a later run still finds changes", async (DatabaseDriverBase db, DatabaseTypeEnum type, CancellationToken ct) =>
                    {
                        List<string> queries = new List<string>
                        {
                            "SELECT * FROM sp_rows ORDER BY name DESC;",
                            "-- rows; all of them\nSELECT id, name, changed /* ; ( */ FROM sp_rows WHERE name <> ';)' ORDER BY id ; -- done",
                            ";WITH r AS (SELECT * FROM sp_rows) SELECT * FROM r ORDER BY name"
                        };
                        if (type == DatabaseTypeEnum.SqlServer)
                        {
                            queries.Add("SELECT TOP (100) * FROM sp_rows ORDER BY name");
                            queries.Add("SELECT * FROM sp_rows WHERE id < 2 UNION ALL SELECT * FROM sp_rows WHERE id >= 2 ORDER BY id");
                            queries.Add("SELECT * INTO #work FROM sp_rows SELECT * FROM #work");
                            queries.Add("SELECT * FROM sp_rows ORDER BY id OPTION (MAXDOP 1)");
                        }
                        foreach (string query in queries)
                        {
                            CrawlPlan plan = Plan(db, query, "changed");
                            SqlCrawler crawler = Crawler(db);
                            ConnectivityResult test = await crawler.TestAsync(plan, ct).ConfigureAwait(false);
                            CrawlAssert.Expect(test.Success, query + ": " + CrawlAssert.Describe(test));
                            CrawlListing first = await ListAsync(crawler, plan, null, ct).ConfigureAwait(false);
                            CrawlAssert.Expect(first.Objects.Count == 3, query + " lists three rows: " + first.Objects.Count);
                            CrawlListing idle = await ListAsync(crawler, plan, first, ct).ConfigureAwait(false);
                            bool filtered = type != DatabaseTypeEnum.SqlServer || !(query.Contains("WITH", StringComparison.Ordinal) || query.Contains("#work", StringComparison.Ordinal) || query.Contains("OPTION", StringComparison.Ordinal));
                            CrawlAssert.Expect(idle.IsComplete == !filtered && idle.Objects.Count == (filtered ? 0 : 3), query + " reads only changes: " + idle.Objects.Count);
                            CrawlAssert.Expect(idle.Objects.All(o => first.Objects.Single(f => f.Key == o.Key).VersionToken == o.VersionToken), query + " has stable tokens");
                        }
                    }),

                    Case("Procedure_RunsAndSeesChanges", "A stored procedure's rows are listed, opened, and compared; new, changed, and deleted rows show up", async (DatabaseDriverBase db, DatabaseTypeEnum type, CancellationToken ct) =>
                    {
                        if (type == DatabaseTypeEnum.Sqlite) return;
                        await CreateProcedureAsync(db, type, ct).ConfigureAwait(false);
                        foreach (string query in Calls(type))
                        foreach (string? version in new[] { "changed", null })
                        {
                            CrawlPlan plan = Plan(db, query, version);
                            SqlCrawler crawler = Crawler(db);
                            ConnectivityResult test = await crawler.TestAsync(plan, ct).ConfigureAwait(false);
                            CrawlAssert.Expect(test.Success && test.Layers.Count == 5, query + ": " + CrawlAssert.Describe(test));
                            CrawlListing first = await ListAsync(crawler, plan, null, ct).ConfigureAwait(false);
                            CrawlAssert.Expect(first.IsComplete && String.Join(",", first.Objects.Select(o => o.Key).OrderBy(k => k)) == "1,2,3", query + " lists: " + first.Objects.Count);

                            await db.ExecuteQueryAsync("DELETE FROM sp_rows WHERE id = 2;", false, ct).ConfigureAwait(false);
                            CrawlAssert.Expect(await TextAsync(crawler, plan, "2", ct).ConfigureAwait(false) == "Beta!", "a listed row opens without running the procedure again");
                            CrawlAssert.Expect(await TextAsync(Crawler(db), plan, "3", ct).ConfigureAwait(false) == "Gamma!", "a row that is not held runs the procedure");
                            try
                            {
                                await Crawler(db).OpenAsync(plan, "2", ct).ConfigureAwait(false);
                                throw new Exception("a deleted row opened");
                            }
                            catch (Pneuma.Core.Ingestion.Stages.IngestionHardFailException) { }

                            await db.ExecuteQueryAsync("UPDATE sp_rows SET name = 'Gamma 2', changed = 30 WHERE id = 3;", false, ct).ConfigureAwait(false);
                            CrawlListing later = await ListAsync(crawler, plan, first, ct).ConfigureAwait(false);
                            CrawlAssert.Expect(later.IsComplete && later.Objects.Count == 2, "the deleted row is absent");
                            CrawlAssert.Expect(TokenOf(later, "1") == TokenOf(first, "1") && TokenOf(later, "3") != TokenOf(first, "3"), "only the changed row has a new token");
                            CrawlAssert.Expect(await TextAsync(crawler, plan, "3", ct).ConfigureAwait(false) == "Gamma 2!", "the new listing replaces what was held");
                            await db.ExecuteQueryAsync("INSERT INTO sp_rows VALUES (2, 'Beta', 20); UPDATE sp_rows SET name = 'Gamma', changed = 20 WHERE id = 3;", false, ct).ConfigureAwait(false);
                        }
                    }),

                    Case("Procedure_CannotWrite", "A procedure that writes changes nothing, and neither does one that commits", async (DatabaseDriverBase db, DatabaseTypeEnum type, CancellationToken ct) =>
                    {
                        if (type == DatabaseTypeEnum.Sqlite) return;
                        await CreateWritersAsync(db, type, ct).ConfigureAwait(false);
                        string call = type == DatabaseTypeEnum.SqlServer ? "EXEC " : "CALL ";
                        string end = type == DatabaseTypeEnum.SqlServer ? String.Empty : "()";
                        List<string> queries = new List<string> { call + "sp_delete" + end, call + "sp_delete" + end + "; SELECT * FROM sp_rows" };
                        if (type != DatabaseTypeEnum.SqlServer) queries.Add(call + "sp_commit" + end + "; SELECT * FROM sp_rows");
                        if (type == DatabaseTypeEnum.Postgresql) queries.Add("SET TRANSACTION READ WRITE; DELETE FROM sp_rows; SELECT 1 AS id");
                        foreach (string query in queries)
                        {
                            try { await ListAsync(Crawler(db), Plan(db, query, null), null, ct).ConfigureAwait(false); }
                            catch (Exception e) when (e is DbException || e is InvalidOperationException) { }
                            CrawlListing after = await ListAsync(Crawler(db), Plan(db, "SELECT * FROM sp_rows", null), null, ct).ConfigureAwait(false);
                            CrawlAssert.Expect(after.Objects.Count == 3, query + " deleted nothing: " + after.Objects.Count + " left");
                        }
                        // The pooled connections that ran these must be usable, and Pneuma's own must still write.
                        await db.ExecuteQueryAsync("UPDATE sp_rows SET changed = 99 WHERE id = 1;", false, ct).ConfigureAwait(false);
                    }),

                    Case("Procedure_BadResults", "A repeated key, a null key, no result, and an error after the result each fail with a reason", async (DatabaseDriverBase db, DatabaseTypeEnum type, CancellationToken ct) =>
                    {
                        if (type == DatabaseTypeEnum.Sqlite) return;
                        string none = type == DatabaseTypeEnum.SqlServer ? "DECLARE @a int = 1;" : "SET @a = 1";
                        if (type == DatabaseTypeEnum.Postgresql) none = "SET LOCAL work_mem = '8MB'";
                        await ExpectAsync(db, "SELECT 1 AS id, 'a' AS name; SELECT * FROM missing_table", "missing_table", ct).ConfigureAwait(false);
                        await ExpectAsync(db, "SELECT 1 AS id, 'a' AS name UNION ALL SELECT 1, 'b'; SELECT 1", "more than one row", ct).ConfigureAwait(false);
                        await ExpectAsync(db, "SELECT CAST(NULL AS CHAR(1)) AS id, 'a' AS name; SELECT 1", "null or empty", ct).ConfigureAwait(false);
                        await ExpectAsync(db, none, "returned no rows to read", ct).ConfigureAwait(false);
                        await ExpectAsync(db, "ROLLBACK; SELECT 1 AS id", "cannot use ROLLBACK", ct).ConfigureAwait(false);
                    }),

                    Case("Sqlite_OneStatementOnly", "SQLite accepts one query, so a plan cannot attach a file outside the allowed folders", async (DatabaseDriverBase db, DatabaseTypeEnum type, CancellationToken ct) =>
                    {
                        if (type != DatabaseTypeEnum.Sqlite) return;
                        string other = Path.Combine(Path.GetTempPath(), "pneuma-attach-" + Guid.NewGuid().ToString("N") + ".db");
                        foreach (string query in new[]
                        {
                            "ATTACH '" + other + "' AS o; SELECT * FROM sp_rows",
                            "SELECT 1 AS id) a; ATTACH '" + other + "' AS o; SELECT * FROM (SELECT * FROM sp_rows",
                            "SELECT 1 AS id /* ( */) a; ATTACH '" + other + "' AS o; SELECT * FROM (SELECT [a] FROM sp_rows",
                            "EXEC sp_list"
                        })
                        {
                            await ExpectAsync(db, query, "SQLite has no stored procedures", ct).ConfigureAwait(false);
                        }
                        CrawlAssert.Expect(!File.Exists(other), "nothing was attached");
                    }),

                    new TestCaseDescriptor(_Suite, "Guidance_PerDatabase", "The settings schema has query guidance for every kind of database, and a worked template example", executeAsync: ct =>
                    {
                        List<CrawlSettingField> fields = CrawlSettingsCodec.Describe(typeof(SqlCrawlSettings));
                        CrawlSettingField query = fields.Single(f => f.Name == "query");
                        CrawlAssert.Expect(fields.Single(f => f.Name == "provider").Options.All(o => query.Guidance.Single(g => g.DependsOnValue == o).Lines.Count >= 3 && query.Guidance.All(g => g.DependsOn == "provider")), "one per database");
                        CrawlAssert.Expect(!query.Help.Contains("ORDER BY", StringComparison.Ordinal) && !query.Help.Contains("semicolon", StringComparison.Ordinal), "help: " + query.Help);
                        CrawlAssert.Expect(query.Guidance.Concat(fields.Single(f => f.Name == "template").Guidance).SelectMany(g => g.Lines).All(l => l.Count(c => c == '`') % 2 == 0), "backticks are paired");
                        return Task.CompletedTask;
                    })
                });
        }

        #endregion

        #region Private-Methods

        private static TestCaseDescriptor Case(string name, string description, Func<DatabaseDriverBase, DatabaseTypeEnum, CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(_Suite, name, description, executeAsync: async ct =>
            {
                await using (DatabaseDriverBase db = await TestDatabase.CreateAsync(ct).ConfigureAwait(false))
                {
                    await db.ExecuteQueryAsync("CREATE TABLE sp_rows (id INTEGER PRIMARY KEY, name VARCHAR(40), changed INTEGER);", false, ct).ConfigureAwait(false);
                    await db.ExecuteQueryAsync("INSERT INTO sp_rows VALUES (1, 'Alpha', 10), (2, 'Beta', 20), (3, 'Gamma', 20);", false, ct).ConfigureAwait(false);
                    await body(db, TestDatabase.SettingsOf(db).Type, ct).ConfigureAwait(false);
                }
            });
        }

        private static async Task CreateProcedureAsync(DatabaseDriverBase db, DatabaseTypeEnum type, CancellationToken ct)
        {
            switch (type)
            {
                case DatabaseTypeEnum.Postgresql:
                    await db.ExecuteQueryAsync("CREATE PROCEDURE sp_list(INOUT c refcursor) LANGUAGE plpgsql AS $$ BEGIN OPEN c FOR SELECT * FROM sp_rows WHERE id > 0; END $$;", false, ct).ConfigureAwait(false);
                    await db.ExecuteQueryAsync("CREATE FUNCTION fn_list(low integer) RETURNS SETOF sp_rows LANGUAGE sql AS $$ SELECT * FROM sp_rows WHERE id > low $$;", false, ct).ConfigureAwait(false);
                    break;
                case DatabaseTypeEnum.Mysql:
                    await db.ExecuteQueryAsync("CREATE PROCEDURE sp_list(IN low INT, OUT total INT) BEGIN SELECT COUNT(*) INTO total FROM sp_rows; SELECT * FROM sp_rows WHERE id > low ORDER BY name; SELECT 'second result' AS other; END", false, ct).ConfigureAwait(false);
                    break;
                default:
                    await db.ExecuteQueryAsync("CREATE PROCEDURE sp_list @low int = 0 AS BEGIN SELECT * INTO #work FROM sp_rows WHERE id > @low; SELECT * FROM #work ORDER BY name; SELECT 'second result' AS other; END", false, ct).ConfigureAwait(false);
                    break;
            }
        }

        private static string[] Calls(DatabaseTypeEnum type)
        {
            switch (type)
            {
                case DatabaseTypeEnum.Postgresql: return new[] { "CALL sp_list('c'); FETCH ALL FROM c", "CALL sp_list('c');\nFETCH ALL FROM c;" };
                case DatabaseTypeEnum.Mysql: return new[] { "CALL sp_list(0, @total)", "SET @low = 0; CALL sp_list(@low, @total);" };
                default: return new[] { "EXEC sp_list", "EXECUTE dbo.sp_list @low = 0;", "dbo.sp_list 0", "DECLARE @from int = 0;\nEXEC sp_list @low = @from;" };
            }
        }

        private static async Task CreateWritersAsync(DatabaseDriverBase db, DatabaseTypeEnum type, CancellationToken ct)
        {
            string body = "DELETE FROM sp_rows;";
            switch (type)
            {
                case DatabaseTypeEnum.Postgresql:
                    await db.ExecuteQueryAsync("CREATE PROCEDURE sp_delete() LANGUAGE plpgsql AS $$ BEGIN " + body + " END $$;", false, ct).ConfigureAwait(false);
                    await db.ExecuteQueryAsync("CREATE PROCEDURE sp_commit() LANGUAGE plpgsql AS $$ BEGIN COMMIT; " + body + " COMMIT; END $$;", false, ct).ConfigureAwait(false);
                    break;
                case DatabaseTypeEnum.Mysql:
                    await db.ExecuteQueryAsync("CREATE PROCEDURE sp_delete() BEGIN " + body + " SELECT 1 AS id; END", false, ct).ConfigureAwait(false);
                    await db.ExecuteQueryAsync("CREATE PROCEDURE sp_commit() BEGIN COMMIT; " + body + " COMMIT; END", false, ct).ConfigureAwait(false);
                    break;
                default:
                    await db.ExecuteQueryAsync("CREATE PROCEDURE sp_delete AS BEGIN " + body + " SELECT 1 AS id; END", false, ct).ConfigureAwait(false);
                    break;
            }
        }

        private static async Task ExpectAsync(DatabaseDriverBase db, string query, string reason, CancellationToken ct)
        {
            CrawlPlan plan = Plan(db, query, null);
            plan.Sql!.Template = null;
            ConnectivityResult test = await Crawler(db).TestAsync(plan, ct).ConfigureAwait(false);
            CrawlAssert.Expect(!test.Success && CrawlAssert.Describe(test).Contains(reason, StringComparison.OrdinalIgnoreCase), query + " should say '" + reason + "': " + CrawlAssert.Describe(test));
            try
            {
                await ListAsync(Crawler(db), plan, null, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is DbException || e is InvalidOperationException)
            {
                CrawlAssert.Expect(e.Message.Contains(reason, StringComparison.OrdinalIgnoreCase), query + " fails a run with '" + reason + "': " + e.Message);
                return;
            }
            throw new Exception(query + " should fail a run.");
        }

        private static Task<CrawlListing> ListAsync(SqlCrawler crawler, CrawlPlan plan, CrawlListing? previous, CancellationToken ct)
        {
            Dictionary<string, string> state = new Dictionary<string, string>(StringComparer.Ordinal);
            List<CrawlObject> baseline = new List<CrawlObject>();
            if (previous != null)
            {
                foreach (KeyValuePair<string, string> item in previous.State) state[item.Key] = item.Value;
                baseline = previous.Objects.Select(o => new CrawlObject { ExternalKey = o.Key, VersionToken = o.VersionToken }).ToList();
            }
            return crawler.ListAsync(plan, state, baseline, ct);
        }

        private static string TokenOf(CrawlListing listing, string key)
        {
            return listing.Objects.Single(o => o.Key == key).VersionToken!;
        }

        private static async Task<string> TextAsync(SqlCrawler crawler, CrawlPlan plan, string key, CancellationToken ct)
        {
            return Encoding.UTF8.GetString((await crawler.OpenAsync(plan, key, ct).ConfigureAwait(false)).Bytes);
        }

        private static CrawlPlan Plan(DatabaseDriverBase db, string query, string? version)
        {
            SqlCrawlSettings settings = TestDatabase.CrawlSettingsOf(db);
            settings.Query = query;
            settings.KeyColumn = "id";
            settings.VersionColumn = version;
            settings.Template = "{{name}}!";
            return new CrawlPlan { Type = CrawlPlanTypeEnum.Sql, Sql = settings };
        }

        private static SqlCrawler Crawler(DatabaseDriverBase db)
        {
            return new SqlCrawler(db, new List<string> { Path.GetTempPath() });
        }

        #endregion
    }
}
