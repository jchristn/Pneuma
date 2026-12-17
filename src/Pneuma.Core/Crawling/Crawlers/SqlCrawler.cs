namespace Pneuma.Core.Crawling.Crawlers
{
    using System;
    using System.Collections.Generic;
    using System.Data.Common;
    using System.Linq;
    using System.Net.Sockets;
    using System.Runtime.CompilerServices;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling.Crawlers.Sql;
    using Pneuma.Core.Crawling.Sql;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Ingestion.Models;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Ingestion.Stages;
    using Pneuma.Core.Serialization;

    /// <summary>
    /// Crawls the rows of a SQL query or stored procedure. Each row is an object: a document in Document mode, or graph nodes and relationships in
    /// Mapping mode. With a version column, later runs read only the rows past the last watermark; every run also reads the
    /// keys, because a version column cannot show that a row was deleted. A stored procedure cannot be filtered, so every run
    /// reads its whole result.
    /// </summary>
    public class SqlCrawler : IIncrementalCrawler
    {
        #region Public-Members

        /// <inheritdoc />
        public CrawlPlanTypeEnum Type => CrawlPlanTypeEnum.Sql;

        /// <inheritdoc />
        public string DisplayName => "SQL database";

        /// <inheritdoc />
        public string Description => "Ingests the rows of a query or stored procedure against PostgreSQL, MySQL, SQL Server, or SQLite, read-only. Each row becomes a document, or is mapped straight to graph nodes and relationships without a model. With a version column later runs read only changed rows; deleted rows are found by comparing keys.";

        #endregion

        #region Private-Members

        private const string _DatabaseState = "sql.database";
        private const string _VersionState = "sql.version";
        private const string _KeyState = "sql.key";

        private readonly DatabaseDriverBase _Db;
        private readonly SqliteFilePolicy _Files;
        private readonly SqlRowCache _Rows = new SqlRowCache();
        private readonly SemaphoreSlim[] _Gates = Enumerable.Range(0, 32).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="db">Pneuma's own database, for the subject's ontology.</param>
        /// <param name="allowedRoots">Folders that may hold SQLite files (Crawling.AllowedLocalRoots).</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public SqlCrawler(DatabaseDriverBase db, IEnumerable<string> allowedRoots)
        {
            _Db = db ?? throw new ArgumentNullException(nameof(db));
            _Files = new SqliteFilePolicy(allowedRoots);
        }

        #endregion

        #region Public-Methods

        /// <summary>Check the plan's settings.</summary>
        /// <param name="plan">The plan.</param>
        /// <returns>The problems.</returns>
        public List<string> CheckSettings(CrawlPlan plan)
        {
            List<string> problems = new List<string>();
            SqlCrawlSettings? settings = plan?.Sql;
            if (settings == null) return problems;
            // Missing values and an unknown provider are reported by the settings codec.
            if (CrawlSettingsCodec.Validate(settings).Count == 0)
            {
                string? problem = SqlDialect.For(settings.Provider, _Files).Problem(settings);
                if (problem != null) problems.Add("sql." + problem);
            }
            if (IsMapping(settings)) problems.AddRange(SqlMappingChecker.Check(settings.Mapping));
            return problems;
        }

        /// <inheritdoc />
        public async Task<List<string>> CheckRunAsync(CrawlPlan plan, CancellationToken token)
        {
            SqlCrawlSettings settings = Settings(plan);
            if (!IsMapping(settings)) return new List<string>();
            List<string> problems = SqlMappingChecker.Check(settings.Mapping);
            if (problems.Count > 0) return problems;
            return await SqlMappingChecker.CheckOntologyAsync(_Db, plan.TenantId, plan.SubjectId, settings.Mapping!, token).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<ConnectivityResult> TestAsync(CrawlPlan plan, CancellationToken token)
        {
            ConnectivityResult result = new ConnectivityResult();
            List<string> problems = plan?.Sql == null
                ? new List<string> { "SQL settings are required." }
                : CrawlSettingsCodec.Validate(plan.Sql).Concat(CheckSettings(plan)).ToList();
            if (!result.Add("settings", problems.Count == 0, problems.Count == 0 ? "Settings are complete." : String.Join(" ", problems))) return result;

            SqlCrawlSettings settings = plan!.Sql!;
            SqlReader? reader = null;
            try
            {
                if (!await StepAsync(result, "connection", "Connected to the database.", "Check the hostname, port, database name, username, password, and encryption.",
                    async () => { reader = await SqlReader.OpenAsync(settings, _Files, token).ConfigureAwait(false); }).ConfigureAwait(false)) return result;
                if (!await StepAsync(result, "query", "The query ran.", "See the (i) next to Query for what this database accepts, and give every column its own name.",
                    () => reader!.DescribeAsync(token)).ConfigureAwait(false)) return result;

                List<string> missing = MissingColumns(reader!, settings);
                if (!result.Add("columns", missing.Count == 0, missing.Count == 0
                    ? "The query returns every column the plan uses."
                    : "The query does not return " + String.Join(", ", missing) + ". It returns: " + String.Join(", ", reader!.Columns.Select(c => c.Name)) + ".")) return result;
                if (!await StepAsync(result, "key", "The key column identifies every row.", String.Empty, () => reader!.RequireUniqueKeysAsync(token)).ConfigureAwait(false)) return result;
                if (IsMapping(settings))
                {
                    List<string> mapping = await CheckRunAsync(plan, token).ConfigureAwait(false);
                    result.Add("mapping", mapping.Count == 0, mapping.Count == 0 ? "The mapping matches the subject's ontology." : String.Join(" ", mapping));
                }
                return result;
            }
            finally
            {
                reader?.Dispose();
            }
        }

        /// <inheritdoc />
        public async IAsyncEnumerable<CrawledObject> EnumerateAsync(CrawlPlan plan, [EnumeratorCancellation] CancellationToken token)
        {
            CrawlListing listing = await ListAsync(plan, new Dictionary<string, string>(), new List<CrawlObject>(), token).ConfigureAwait(false);
            foreach (CrawledObject obj in listing.Objects) yield return obj;
        }

        /// <inheritdoc />
        /// <exception cref="InvalidOperationException">Thrown when the query lacks a configured column, or a key is null or repeated.</exception>
        /// <exception cref="DbException">Thrown when the database cannot be read.</exception>
        public async Task<CrawlListing> ListAsync(CrawlPlan plan, IReadOnlyDictionary<string, string> state, IReadOnlyCollection<CrawlObject> baseline, CancellationToken token)
        {
            SqlCrawlSettings settings = Settings(plan);
            CrawlListing listing = new CrawlListing();
            HashSet<string> listed = new HashSet<string>(StringComparer.Ordinal);
            string form = FormOf(settings);
            using (SqlReader reader = await SqlReader.OpenAsync(settings, _Files, token).ConfigureAwait(false))
            {
                await DescribeAsync(reader, settings, token).ConfigureAwait(false);
                if (reader.IsSubquery) await reader.RequireUniqueKeysAsync(token).ConfigureAwait(false);
                string keyColumn = reader.Key.Name;
                void Receive(SqlRow row)
                {
                    CrawledObject obj = Describe(plan, settings, reader, row, form);
                    if (!listed.Add(obj.Key)) throw new InvalidOperationException(reader.DuplicateMessage(obj.Key));
                    listing.Objects.Add(obj);
                }

                if (!reader.IsSubquery)
                {
                    SqlRowWindow window = SqlRowCache.NewWindow();
                    await reader.ReadAllAsync(row =>
                    {
                        Receive(row);
                        window.Add(SqlValue.Text(row.Value(keyColumn)), row);
                    }, token).ConfigureAwait(false);
                    _Rows.Save(SourceOf(plan, settings), window);
                    return listing;
                }

                if (reader.Version == null)
                {
                    await reader.ReadByKeyAsync(null, false, Receive, token).ConfigureAwait(false);
                    return listing;
                }

                string database = reader.DatabaseFingerprint();
                string? savedVersion = null;
                string? savedKey = null;
                bool resumes = state.TryGetValue(_DatabaseState, out string? savedDatabase) && savedDatabase == database
                    && state.TryGetValue(_VersionState, out savedVersion) && state.TryGetValue(_KeyState, out savedKey);
                object? lastVersion = resumes ? SqlValue.Decode(savedVersion!) : null;
                object? lastKey = resumes ? SqlValue.Decode(savedKey!) : null;
                List<SqlColumn> columns = new List<SqlColumn> { reader.Key, reader.Version };
                SqlColumn? title = reader.Column(TitleColumnOf(settings));
                if (title != null) columns.Add(title);

                string versionColumn = reader.Version.Name;
                await reader.ReadByVersionAsync(columns, lastVersion, lastKey, row =>
                {
                    Receive(row);
                    lastVersion = row.Value(versionColumn);
                    lastKey = row.Value(keyColumn);
                }, token).ConfigureAwait(false);
                // A row without a version cannot be placed before or after the watermark, so it is compared on every run.
                await reader.ReadByKeyAsync(null, true, Receive, token).ConfigureAwait(false);

                if (resumes)
                {
                    listing.IsComplete = false;
                    await CompareKeysAsync(reader, columns, baseline, listed, listing, Receive, token).ConfigureAwait(false);
                }
                listing.State[_DatabaseState] = database;
                if (lastVersion != null && lastKey != null)
                {
                    listing.State[_VersionState] = SqlValue.Encode(lastVersion, versionColumn);
                    listing.State[_KeyState] = SqlValue.Encode(lastKey, keyColumn);
                }
                return listing;
            }
        }

        /// <inheritdoc />
        /// <exception cref="IngestionHardFailException">Thrown when the row no longer exists.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the query lacks a configured column, or the key is in more than one row.</exception>
        public async Task<ResolvedContent> OpenAsync(CrawlPlan plan, string key, CancellationToken token)
        {
            SqlCrawlSettings settings = Settings(plan);
            SqlRow row = await RowAsync(plan, settings, key, token).ConfigureAwait(false);
            if (!IsMapping(settings)) return new ResolvedContent { Bytes = Encoding.UTF8.GetBytes(SqlTemplate.Render(settings.Template, row)), DeclaredDocumentType = "Text" };
            SqlGraphMapper mapper = new SqlGraphMapper(plan.Id, settings.Mapping!, settings.Query);
            return new ResolvedContent
            {
                Bytes = Encoding.UTF8.GetBytes(mapper.TextOf(row)),
                DeclaredDocumentType = "Text",
                Facts = mapper.Map(row, key.Trim()),
                UsesModel = false
            };
        }

        #endregion

        #region Private-Methods

        private async Task<SqlRow> RowAsync(CrawlPlan plan, SqlCrawlSettings settings, string key, CancellationToken token)
        {
            if (new SqlStatement(settings.Query, settings.Provider).Subquery != null) return await ReadRowAsync(plan, settings, key, token).ConfigureAwait(false);
            string source = SourceOf(plan, settings);
            SqlRow? held = _Rows.Find(source, key);
            if (held != null) return held;
            // Jobs of a plan that miss at the same time wait for one of them to run the procedure, and then find their rows.
            SemaphoreSlim gate = _Gates[Convert.ToByte(source.Substring(0, 2), 16) % _Gates.Length];
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return _Rows.Find(source, key) ?? await ReadRowAsync(plan, settings, key, token).ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        }

        private async Task<SqlRow> ReadRowAsync(CrawlPlan plan, SqlCrawlSettings settings, string key, CancellationToken token)
        {
            List<SqlRow> rows = new List<SqlRow>();
            using (SqlReader reader = await SqlReader.OpenAsync(settings, _Files, token).ConfigureAwait(false))
            {
                await DescribeAsync(reader, settings, token).ConfigureAwait(false);
                SqlRowWindow window = SqlRowCache.NewWindow();
                if (reader.IsSubquery) await reader.ReadKeysAsync(null, new List<string> { key }, rows.Add, token).ConfigureAwait(false);
                else
                {
                    string keyColumn = reader.Key.Name;
                    await reader.ReadAllAsync(row =>
                    {
                        string rowKey = SqlValue.Text(row.Value(keyColumn));
                        if (rowKey == key) rows.Add(row);
                        // Rows are ingested roughly in order, so the ones after this are wanted next.
                        if (rows.Count > 0) window.Add(rowKey, row);
                    }, token).ConfigureAwait(false);
                }
                if (rows.Count == 0) throw new IngestionHardFailException(IngestionStageEnum.ContentRetrieval, IngestionFailureCategoryEnum.NoContent, "The query no longer returns a row with key '" + key + "'. The next run removes it.");
                if (rows.Count > 1) throw new InvalidOperationException(reader.DuplicateMessage(key));
                if (!reader.IsSubquery) _Rows.Save(SourceOf(plan, settings), window);
                return rows[0];
            }
        }

        private static async Task DescribeAsync(SqlReader reader, SqlCrawlSettings settings, CancellationToken token)
        {
            await reader.DescribeAsync(token).ConfigureAwait(false);
            List<string> missing = MissingColumns(reader, settings);
            if (missing.Count > 0) throw new InvalidOperationException("The query does not return " + String.Join(", ", missing) + ". It returns: " + String.Join(", ", reader.Columns.Select(c => c.Name)) + ".");
        }

        /// <summary>
        /// Read every key. Tracked keys that are gone were deleted. Keys seen for the first time below the watermark belong to
        /// rows committed late, or restored, and are listed too.
        /// </summary>
        private static async Task CompareKeysAsync(SqlReader reader, List<SqlColumn> columns, IReadOnlyCollection<CrawlObject> baseline, HashSet<string> listed, CrawlListing listing, Action<SqlRow> receive, CancellationToken token)
        {
            string keyColumn = reader.Key.Name;
            HashSet<string> gone = new HashSet<string>(baseline.Select(o => o.ExternalKey), StringComparer.Ordinal);
            HashSet<string> tracked = new HashSet<string>(gone, StringComparer.Ordinal);
            List<string> unseen = new List<string>();
            await reader.ReadByKeyAsync(new List<SqlColumn> { reader.Key }, false, row =>
            {
                string key = SqlValue.Text(row.Value(keyColumn));
                gone.Remove(key);
                if (!tracked.Contains(key) && !listed.Contains(key)) unseen.Add(key);
            }, token).ConfigureAwait(false);
            foreach (string key in gone) listing.RemovedKeys.Add(key);
            if (unseen.Count > 0) await reader.ReadKeysAsync(columns, unseen, receive, token).ConfigureAwait(false);
        }

        private static CrawledObject Describe(CrawlPlan plan, SqlCrawlSettings settings, SqlReader reader, SqlRow row, string form)
        {
            string key = SqlValue.Text(row.Value(reader.Key.Name));
            if (key.Length == 0) throw new InvalidOperationException("The key column '" + reader.Key.Name + "' is null or empty in at least one row. Every row needs a key.");
            object? version = reader.Version == null ? null : row.Value(reader.Version.Name);
            CrawledObject obj = new CrawledObject
            {
                Key = key,
                Uri = "sql://" + plan.Id + "/" + Uri.EscapeDataString(key),
                Title = row.Text(TitleColumnOf(settings)) ?? key,
                ContentType = "text/plain",
                VersionToken = form + "|" + (version == null ? "h:" + row.Hash() : SqlValue.Encode(version, reader.Version!.Name))
            };
            if (version is DateTime changed) obj.ModifiedUtc = changed.Kind == DateTimeKind.Local ? changed.ToUniversalTime() : DateTime.SpecifyKind(changed, DateTimeKind.Utc);
            else if (version is DateTimeOffset offset) obj.ModifiedUtc = offset.UtcDateTime;
            return obj;
        }

        private static List<string> MissingColumns(SqlReader reader, SqlCrawlSettings settings)
        {
            List<string> used = new List<string> { settings.KeyColumn };
            if (!String.IsNullOrWhiteSpace(settings.VersionColumn)) used.Add(settings.VersionColumn!);
            if (!String.IsNullOrWhiteSpace(settings.TitleColumn)) used.Add(settings.TitleColumn!);
            if (IsMapping(settings)) used.AddRange(SqlGraphMapper.ColumnsOf(settings.Mapping!));
            else used.AddRange(SqlTemplate.Fields(settings.Template));
            return used.Where(c => reader.Column(c) == null).Select(c => "'" + c.Trim() + "'").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static string? TitleColumnOf(SqlCrawlSettings settings)
        {
            if (!String.IsNullOrWhiteSpace(settings.TitleColumn)) return settings.TitleColumn;
            return IsMapping(settings) ? settings.Mapping!.NameColumn : null;
        }

        /// <summary>A fingerprint of what a row is turned into, so editing the query, template, or mapping re-ingests every row.</summary>
        private static string FormOf(SqlCrawlSettings settings)
        {
            string text = settings.Query + "\u001f" + settings.Mode + "\u001f" + settings.KeyColumn + "\u001f" + settings.VersionColumn + "\u001f" +
                (IsMapping(settings) ? Json.Serialize(settings.Mapping!) : settings.Template);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 4).ToLowerInvariant();
        }

        /// <summary>What identifies a procedure's result: the plan, what it runs, and where and as whom.</summary>
        private static string SourceOf(CrawlPlan plan, SqlCrawlSettings settings)
        {
            string text = String.Join("\u001f", plan.TenantId, plan.Id, settings.Provider, settings.Hostname, settings.Port, settings.DatabaseName, settings.Schema, settings.Username, settings.Password, settings.Encryption, settings.KeyColumn, settings.Query);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        }

        private static bool IsMapping(SqlCrawlSettings settings)
        {
            return String.Equals(settings.Mode, "Mapping", StringComparison.Ordinal);
        }

        private static async Task<bool> StepAsync(ConnectivityResult result, string name, string success, string advice, Func<Task> action)
        {
            try
            {
                await action().ConfigureAwait(false);
                return result.Add(name, true, success);
            }
            catch (Exception e) when (e is DbException || e is ArgumentException || e is InvalidOperationException || e is NotSupportedException || e is TimeoutException || e is SocketException || e is System.IO.IOException)
            {
                return result.Add(name, false, (e.Message + " " + advice).Trim());
            }
        }

        private static SqlCrawlSettings Settings(CrawlPlan plan)
        {
            return plan?.Sql ?? throw new ArgumentException("A SQL plan needs sql settings.");
        }

        #endregion
    }
}
