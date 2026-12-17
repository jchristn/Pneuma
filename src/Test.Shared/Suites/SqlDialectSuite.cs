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
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Test.Shared.Support;
    using Touchstone.Core;

    /// <summary>
    /// The SQL crawler's statements against the database the suites run on (SQLite by default, or the server named by the
    /// provider options), with the key and version types that each provider compares in its own way.
    /// </summary>
    public static class SqlDialectSuite
    {
        #region Private-Members

        private const string _Suite = "SqlDialect";

        #endregion

        #region Public-Methods

        /// <summary>Build the suite.</summary>
        /// <returns>Suite descriptor.</returns>
        public static TestSuiteDescriptor Build()
        {
            return new TestSuiteDescriptor(
                suiteId: _Suite,
                displayName: "SQL crawler: dialects",
                cases: new List<TestCaseDescriptor>
                {
                    Case("TextKey_TimeVersion", "Text keys and microsecond timestamps resume exactly", "label", "changed"),
                    Case("IntegerKey_IntegerVersion", "Integer keys and versions resume exactly", "num", "num"),
                    Case("NativeKey_NativeVersion", "The provider's own identifier and row version types resume exactly", "native_id", "native_version"),
                    Case("Key_NoVersion", "Without a version column every row is compared", "native_id", null),
                    new TestCaseDescriptor(_Suite, "ReadOnly", "The query cannot change the database", executeAsync: async ct =>
                    {
                        await using (DatabaseDriverBase db = await TestDatabase.CreateAsync(ct).ConfigureAwait(false))
                        {
                            await CreateAsync(db, ct).ConfigureAwait(false);
                            foreach (string query in new[] { "DELETE FROM dialect_rows", "COMMIT; DELETE FROM dialect_rows; SELECT * FROM dialect_rows", "SELECT * FROM dialect_rows; DELETE FROM dialect_rows", "SELECT * FROM dialect_rows) x; DELETE FROM dialect_rows; SELECT * FROM (SELECT * FROM dialect_rows" })
                            {
                                CrawlPlan plan = Plan(db, "num", null);
                                plan.Sql!.Query = query;
                                await Crawler(db).TestAsync(plan, ct).ConfigureAwait(false);
                                try { await Crawler(db).ListAsync(plan, new Dictionary<string, string>(), new List<CrawlObject>(), ct).ConfigureAwait(false); }
                                catch (Exception e) when (e is System.Data.Common.DbException || e is InvalidOperationException || e is ArgumentException) { }
                                CrawlListing after = await Crawler(db).ListAsync(Plan(db, "num", null), new Dictionary<string, string>(), new List<CrawlObject>(), ct).ConfigureAwait(false);
                                CrawlAssert.Expect(after.Objects.Count == 5, "nothing was deleted by: " + query + " (" + after.Objects.Count + " left)");
                            }
                        }
                    }),
                    new TestCaseDescriptor(_Suite, "Connection_SchemaAndPassword", "The schema setting decides where PostgreSQL looks for tables and is refused elsewhere; a wrong password fails the connection step", executeAsync: async ct =>
                    {
                        await using (DatabaseDriverBase db = await TestDatabase.CreateAsync(ct).ConfigureAwait(false))
                        {
                            CrawlPlan plan = Plan(db, "num", null);
                            if (plan.Sql!.Provider == "Sqlite") return;
                            await CreateAsync(db, ct).ConfigureAwait(false);
                            plan.Sql.Schema = "Other Place";
                            ConnectivityResult result = await Crawler(db).TestAsync(plan, ct).ConfigureAwait(false);
                            if (plan.Sql.Provider == "PostgreSql")
                            {
                                CrawlAssert.Expect(!result.Success && result.Layers.Last().Name == "query", "the table is not in the schema: " + CrawlAssert.Describe(result));
                                await db.ExecuteQueryAsync("CREATE SCHEMA \"Other Place\"; CREATE TABLE \"Other Place\".dialect_rows (num INTEGER); INSERT INTO \"Other Place\".dialect_rows VALUES (77);", false, ct).ConfigureAwait(false);
                                CrawlListing listing = await Crawler(db).ListAsync(plan, new Dictionary<string, string>(), new List<CrawlObject>(), ct).ConfigureAwait(false);
                                CrawlAssert.Expect(listing.Objects.Single().Key == "77", "rows come from the schema");
                            }
                            else CrawlAssert.Expect(!result.Success && result.Layers.Last().Name == "settings" && CrawlAssert.Describe(result).Contains("schema", StringComparison.Ordinal), "schema is refused: " + CrawlAssert.Describe(result));

                            plan = Plan(db, "num", null);
                            plan.Sql!.Password = "hunter2;wrong='";
                            result = await Crawler(db).TestAsync(plan, ct).ConfigureAwait(false);
                            CrawlAssert.Expect(!result.Success && result.Layers.Last().Name == "connection" && !CrawlAssert.Describe(result).Contains("hunter2", StringComparison.Ordinal), "wrong password: " + CrawlAssert.Describe(result));
                        }
                    })
                });
        }

        #endregion

        #region Private-Methods

        private static TestCaseDescriptor Case(string name, string description, string key, string? version)
        {
            return new TestCaseDescriptor(_Suite, name, description, executeAsync: async ct =>
            {
                await using (DatabaseDriverBase db = await TestDatabase.CreateAsync(ct).ConfigureAwait(false))
                {
                    await CreateAsync(db, ct).ConfigureAwait(false);
                    CrawlPlan plan = Plan(db, key, version);
                    SqlCrawler crawler = Crawler(db);
                    ConnectivityResult test = await crawler.TestAsync(plan, ct).ConfigureAwait(false);
                    CrawlAssert.Expect(test.Success, "connectivity: " + CrawlAssert.Describe(test));

                    CrawlListing first = await crawler.ListAsync(plan, new Dictionary<string, string>(), new List<CrawlObject>(), ct).ConfigureAwait(false);
                    CrawlAssert.Expect(first.IsComplete && first.Objects.Count == 5, "five rows: " + first.Objects.Count);
                    foreach (CrawledObject row in first.Objects)
                    {
                        string text = System.Text.Encoding.UTF8.GetString((await crawler.OpenAsync(plan, row.Key, ct).ConfigureAwait(false)).Bytes);
                        CrawlAssert.Expect(text.Length > 0, "row " + row.Key + " opens by its key");
                    }

                    Dictionary<string, string> state = first.State.Where(s => s.Value != null).ToDictionary(s => s.Key, s => s.Value!, StringComparer.Ordinal);
                    List<CrawlObject> baseline = first.Objects.Select(o => new CrawlObject { ExternalKey = o.Key, VersionToken = o.VersionToken }).ToList();
                    CrawlListing idle = await crawler.ListAsync(plan, state, baseline, ct).ConfigureAwait(false);
                    if (version != null) CrawlAssert.Expect(!idle.IsComplete && idle.Objects.Count == 0 && idle.RemovedKeys.Count == 0, "an idle run lists nothing: " + String.Join(", ", idle.Objects.Select(o => o.Key + " " + o.VersionToken)) + " state " + String.Join(", ", state));
                    else CrawlAssert.Expect(idle.Objects.Select(o => o.VersionToken).SequenceEqual(first.Objects.Select(o => o.VersionToken)), "unchanged rows have unchanged tokens");

                    string deleted = first.Objects.Select(o => o.Key).First();
                    await db.ExecuteQueryAsync("DELETE FROM dialect_rows WHERE num = " + (key == "native_id" || key == "label" ? await NumOfAsync(crawler, db, deleted, key, ct).ConfigureAwait(false) : deleted) + ";", false, ct).ConfigureAwait(false);
                    await InsertAsync(db, 6, "Zed", ct).ConfigureAwait(false);
                    CrawlListing changed = await crawler.ListAsync(plan, state, baseline, ct).ConfigureAwait(false);
                    if (version != null) CrawlAssert.Expect(changed.Objects.Count == 1 && changed.RemovedKeys.Single() == deleted, "one added, one removed: " + changed.Objects.Count + " " + String.Join(",", changed.RemovedKeys));
                    else CrawlAssert.Expect(changed.Objects.Count == 5 && changed.Objects.All(o => o.Key != deleted), "the deleted row is absent");
                }
            });
        }

        private static async Task<string> NumOfAsync(SqlCrawler crawler, DatabaseDriverBase db, string value, string key, CancellationToken ct)
        {
            CrawlPlan plan = Plan(db, key, null);
            plan.Sql!.Template = "{{num}}";
            return System.Text.Encoding.UTF8.GetString((await crawler.OpenAsync(plan, value, ct).ConfigureAwait(false)).Bytes);
        }

        private static async Task CreateAsync(DatabaseDriverBase db, CancellationToken ct)
        {
            string columns;
            switch (TestDatabase.SettingsOf(db).Type)
            {
                case DatabaseTypeEnum.Postgresql: columns = "num INTEGER PRIMARY KEY, label CHAR(12), changed TIMESTAMP(6), native_id UUID, native_version TIMESTAMPTZ"; break;
                case DatabaseTypeEnum.Mysql: columns = "num INTEGER PRIMARY KEY, label VARCHAR(40), changed DATETIME(6), native_id BINARY(16), native_version BIGINT UNSIGNED"; break;
                case DatabaseTypeEnum.SqlServer: columns = "num INTEGER PRIMARY KEY, label NVARCHAR(40), changed DATETIME2, native_id UNIQUEIDENTIFIER, native_version ROWVERSION"; break;
                default: columns = "num INTEGER PRIMARY KEY, label TEXT, changed TEXT, native_id BLOB, native_version REAL"; break;
            }
            await db.ExecuteQueryAsync("CREATE TABLE dialect_rows (" + columns + ");", false, ct).ConfigureAwait(false);
            string[] labels = { "Ångström", "beta", "O'Brien", "gamma", "Delta 5" };
            for (int i = 0; i < labels.Length; i++) await InsertAsync(db, i + 1, labels[i], ct).ConfigureAwait(false);
        }

        private static Task InsertAsync(DatabaseDriverBase db, int num, string label, CancellationToken ct)
        {
            // Rows 2 to 4 share one timestamp.
            string changed = "'2026-01-0" + (num == 1 ? 1 : num <= 4 ? 2 : num) + " 10:00:00.123456'";
            string hex = num.ToString("x2") + "f00102030405060708090a0b0c0d0e";
            string guid = "'" + new Guid(Convert.FromHexString(hex)).ToString() + "'";
            string text = "'" + label.Replace("'", "''", StringComparison.Ordinal) + "'";
            string values;
            string names = "num, label, changed, native_id, native_version";
            switch (TestDatabase.SettingsOf(db).Type)
            {
                case DatabaseTypeEnum.Postgresql: values = text + ", " + changed + ", " + guid + ", " + changed; break;
                case DatabaseTypeEnum.Mysql: values = text + ", " + changed + ", 0x" + hex + ", " + (18446744073709551000UL + (ulong)num); break;
                case DatabaseTypeEnum.SqlServer: names = "num, label, changed, native_id"; values = "N" + text + ", " + changed + ", " + guid; break;
                default: values = text + ", " + changed + ", x'" + hex + "', " + num + ".1"; break;
            }
            return db.ExecuteQueryAsync("INSERT INTO dialect_rows (" + names + ") VALUES (" + num + ", " + values + ");", false, ct);
        }

        private static CrawlPlan Plan(DatabaseDriverBase db, string key, string? version)
        {
            SqlCrawlSettings settings = TestDatabase.CrawlSettingsOf(db);
            settings.Query = "SELECT * FROM dialect_rows";
            settings.KeyColumn = key;
            settings.VersionColumn = version;
            settings.BatchSize = 2;
            return new CrawlPlan { Type = CrawlPlanTypeEnum.Sql, Sql = settings };
        }

        private static SqlCrawler Crawler(DatabaseDriverBase db)
        {
            return new SqlCrawler(db, new List<string> { Path.GetTempPath() });
        }

        #endregion
    }
}
