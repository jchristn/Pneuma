namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Data.Common;
    using System.Globalization;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling;

    /// <summary>
    /// Runs a plan's query over one connection and one read-only transaction. A single query is a subquery; the conditions,
    /// order, and limit around it are Pneuma's, with every value passed as a parameter, and rows are read in batches. A stored
    /// procedure or several statements run once, as written, and <see cref="ReadAllAsync"/> reads the result.
    /// </summary>
    internal sealed class SqlReader : IDisposable
    {
        #region Public-Members

        /// <summary>True when the query runs as a subquery; false when it runs as written and only <see cref="ReadAllAsync"/> reads it.</summary>
        internal bool IsSubquery => _Statement.Subquery != null;

        /// <summary>The query's columns, once <see cref="DescribeAsync"/> has run.</summary>
        internal List<SqlColumn> Columns { get; } = new List<SqlColumn>();

        /// <summary>The key column.</summary>
        internal SqlColumn Key => Require(_Settings.KeyColumn, "key");

        /// <summary>The version column, or null when the plan has none.</summary>
        internal SqlColumn? Version => String.IsNullOrWhiteSpace(_Settings.VersionColumn) ? null : Require(_Settings.VersionColumn!, "version");

        #endregion

        #region Private-Members

        private const int _KeysPerLookup = 100;

        private readonly SqlCrawlSettings _Settings;
        private readonly SqlDialect _Dialect;
        private readonly DbConnection _Connection;
        private readonly string _From;
        private readonly SqlStatement _Statement;
        private DbTransaction? _Transaction = null;
        private DbCommand? _ResultCommand = null;
        private DbDataReader? _Result = null;

        #endregion

        #region Constructors-and-Factories

        private SqlReader(SqlCrawlSettings settings, SqlDialect dialect, DbConnection connection)
        {
            _Settings = settings;
            _Dialect = dialect;
            _Connection = connection;
            _Statement = new SqlStatement(settings.Query, settings.Provider);
            // The line breaks keep a trailing "-- comment" in the query from swallowing the closing parenthesis.
            _From = "FROM (\n" + _Statement.Subquery + "\n) pneuma_source";
        }

        /// <summary>Connect and start the read-only transaction.</summary>
        /// <param name="settings">The plan's settings, with the password.</param>
        /// <param name="files">Which SQLite files may be read.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The reader. Dispose it to close the connection.</returns>
        /// <exception cref="SqlSettingsException">Thrown when the connection settings cannot be used.</exception>
        /// <exception cref="DbException">Thrown when the database refuses the connection.</exception>
        internal static async Task<SqlReader> OpenAsync(SqlCrawlSettings settings, SqliteFilePolicy files, CancellationToken token)
        {
            SqlDialect dialect = SqlDialect.For(settings.Provider, files);
            SqlReader reader = new SqlReader(settings, dialect, dialect.Connect(settings));
            try
            {
                await reader._Connection.OpenAsync(token).ConfigureAwait(false);
                reader._Transaction = await dialect.BeginReadOnlyAsync(reader._Connection, token).ConfigureAwait(false);
                return reader;
            }
            catch (Exception)
            {
                reader.Dispose();
                throw;
            }
        }

        #endregion

        #region Public-Methods

        /// <summary>A fingerprint of which database this is, so state from another one is never reused.</summary>
        /// <returns>A short hexadecimal hash.</returns>
        internal string DatabaseFingerprint()
        {
            string text = _Settings.Provider + "\n" + _Connection.DataSource + "\n" + _Connection.Database + "\n" + _Settings.Schema;
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 8).ToLowerInvariant();
        }

        /// <summary>Compile the query, or run it when it runs as written, and read its columns.</summary>
        /// <param name="token">Cancellation token.</param>
        /// <exception cref="InvalidOperationException">Thrown when the query is refused or returns no result.</exception>
        internal async Task DescribeAsync(CancellationToken token)
        {
            Columns.Clear();
            if (_Statement.Refusal != null) throw new InvalidOperationException(_Statement.Refusal);
            if (!IsSubquery)
            {
                await ExecuteAsync(token).ConfigureAwait(false);
                return;
            }
            using (DbCommand command = Command())
            {
                command.CommandText = _Dialect.Select("*", _From, 1);
                using (DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
                {
                    await reader.ReadAsync(token).ConfigureAwait(false);
                    AddColumns(reader);
                }
            }
        }

        /// <summary>Read every row of a query that runs as written, once, after <see cref="DescribeAsync"/>.</summary>
        /// <param name="receive">Called with each row.</param>
        /// <param name="token">Cancellation token.</param>
        /// <exception cref="InvalidOperationException">Thrown when the result was already read.</exception>
        internal async Task ReadAllAsync(Action<SqlRow> receive, CancellationToken token)
        {
            DbDataReader result = _Result ?? throw new InvalidOperationException("The result was already read.");
            while (await result.ReadAsync(token).ConfigureAwait(false)) receive(Row(result));
            // An error in a later statement only shows up when the results before it have been passed.
            while (await result.NextResultAsync(token).ConfigureAwait(false)) { }
            CloseResult();
        }

        /// <summary>The result column a setting names, or null.</summary>
        /// <param name="name">The configured name, in any case.</param>
        /// <returns>The column, or null.</returns>
        internal SqlColumn? Column(string? name)
        {
            if (String.IsNullOrWhiteSpace(name)) return null;
            string wanted = name.Trim();
            return Columns.FirstOrDefault(c => String.Equals(c.Name, wanted, StringComparison.Ordinal)) ?? Columns.FirstOrDefault(c => String.Equals(c.Name, wanted, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Fail when a key is null or is shared by two rows.</summary>
        /// <param name="token">Cancellation token.</param>
        /// <exception cref="InvalidOperationException">Thrown when the key column does not identify rows.</exception>
        internal async Task RequireUniqueKeysAsync(CancellationToken token)
        {
            if (!IsSubquery)
            {
                string column = Key.Name;
                HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
                await ReadAllAsync(row =>
                {
                    string value = SqlValue.Text(row.Value(column));
                    if (value.Length == 0) throw new InvalidOperationException(NullMessage());
                    if (!seen.Add(value)) throw new InvalidOperationException(DuplicateMessage(value));
                }, token).ConfigureAwait(false);
                return;
            }
            string key = _Dialect.Quote(Key.Name);
            List<SqlRow> nulls = await ReadAsync(key, "WHERE " + key + " IS NULL", 1, null, token).ConfigureAwait(false);
            if (nulls.Count > 0) throw new InvalidOperationException(NullMessage());
            List<SqlRow> repeated = await ReadAsync(key, "GROUP BY " + key + " HAVING COUNT(*) > 1", 1, null, token).ConfigureAwait(false);
            if (repeated.Count > 0) throw new InvalidOperationException(DuplicateMessage(SqlValue.Text(repeated[0].Value(Key.Name))));
        }

        /// <summary>The error for a key that more than one row has.</summary>
        /// <param name="key">The key.</param>
        /// <returns>The message.</returns>
        internal string DuplicateMessage(string key)
        {
            return "The key column '" + Key.Name + "' has the value '" + key + "' in more than one row. Choose a column that identifies a row, or make the query return one row per key.";
        }

        /// <summary>
        /// Read rows that have a version, ordered by version and key, in batches, after a watermark. Ordering by both means
        /// rows that share a version are neither skipped nor read twice.
        /// </summary>
        /// <param name="columns">Columns to read.</param>
        /// <param name="afterVersion">The watermark's version, or null to start from the beginning.</param>
        /// <param name="afterKey">The watermark's key.</param>
        /// <param name="receive">Called with each row.</param>
        /// <param name="token">Cancellation token.</param>
        internal async Task ReadByVersionAsync(IEnumerable<SqlColumn> columns, object? afterVersion, object? afterKey, Action<SqlRow> receive, CancellationToken token)
        {
            SqlColumn versionColumn = Version!;
            SqlColumn keyColumn = Key;
            string version = _Dialect.Quote(versionColumn.Name);
            string key = _Dialect.Quote(keyColumn.Name);
            string select = List(columns);
            // An append-only table may use its key as the version; SQL Server refuses to order by one column twice.
            string order = String.Equals(version, key, StringComparison.Ordinal) ? version : version + ", " + key;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                object? fromVersion = afterVersion;
                object? fromKey = afterKey;
                string where = "WHERE " + version + " IS NOT NULL";
                if (fromVersion != null && fromKey != null) where += " AND (" + version + " > @v OR (" + version + " = @v AND " + key + " > @k))";
                List<SqlRow> rows = await ReadAsync(select, where + " ORDER BY " + order, _Settings.BatchSize, command =>
                {
                    if (fromVersion == null || fromKey == null) return;
                    _Dialect.AddParameter(command, "v", fromVersion, versionColumn);
                    _Dialect.AddParameter(command, "k", fromKey, keyColumn);
                }, token).ConfigureAwait(false);
                foreach (SqlRow row in rows) receive(row);
                if (rows.Count < _Settings.BatchSize) return;
                afterVersion = rows[rows.Count - 1].Value(versionColumn.Name);
                afterKey = rows[rows.Count - 1].Value(keyColumn.Name);
            }
        }

        /// <summary>Read rows ordered by key, in batches.</summary>
        /// <param name="columns">Columns to read; null for all.</param>
        /// <param name="onlyWithoutVersion">True to read only rows whose version is null.</param>
        /// <param name="receive">Called with each row.</param>
        /// <param name="token">Cancellation token.</param>
        internal async Task ReadByKeyAsync(IEnumerable<SqlColumn>? columns, bool onlyWithoutVersion, Action<SqlRow> receive, CancellationToken token)
        {
            SqlColumn keyColumn = Key;
            string key = _Dialect.Quote(keyColumn.Name);
            string select = List(columns ?? Columns);
            object? after = null;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                object? from = after;
                List<string> conditions = new List<string>();
                if (onlyWithoutVersion) conditions.Add(_Dialect.Quote(Version!.Name) + " IS NULL");
                if (from != null) conditions.Add(key + " > @k");
                string where = conditions.Count == 0 ? String.Empty : "WHERE " + String.Join(" AND ", conditions) + " ";
                List<SqlRow> rows = await ReadAsync(select, where + "ORDER BY " + key, _Settings.BatchSize, command =>
                {
                    if (from != null) _Dialect.AddParameter(command, "k", from, keyColumn);
                }, token).ConfigureAwait(false);
                foreach (SqlRow row in rows) receive(row);
                if (rows.Count < _Settings.BatchSize) return;
                after = rows[rows.Count - 1].Value(keyColumn.Name);
            }
        }

        /// <summary>Read the rows with the given keys.</summary>
        /// <param name="columns">Columns to read; null for all.</param>
        /// <param name="keys">The keys, as text.</param>
        /// <param name="receive">Called with each row.</param>
        /// <param name="token">Cancellation token.</param>
        internal async Task ReadKeysAsync(IEnumerable<SqlColumn>? columns, IReadOnlyList<string> keys, Action<SqlRow> receive, CancellationToken token)
        {
            string select = List(columns ?? Columns);
            SqlColumn keyColumn = Key;
            for (int start = 0; start < keys.Count; start += _KeysPerLookup)
            {
                token.ThrowIfCancellationRequested();
                List<string> part = keys.Skip(start).Take(_KeysPerLookup).ToList();
                using (DbCommand command = Command())
                {
                    string where = String.Join(" OR ", part.Select((k, i) => _Dialect.KeyEquals(command, keyColumn, k, "k" + i.ToString(CultureInfo.InvariantCulture))));
                    command.CommandText = _Dialect.Select(select, _From + " WHERE " + where, part.Count + 1);
                    foreach (SqlRow row in await ReadAsync(command, token).ConfigureAwait(false)) receive(row);
                }
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            try
            {
                // Closing a half-read result would otherwise read the rest of it first.
                _ResultCommand?.Cancel();
                CloseResult();
            }
            catch (DbException) { }
            catch (InvalidOperationException) { }
            // Nothing was written, so ending the transaction is only tidiness; a broken connection must not hide the real error.
            try { _Transaction?.Dispose(); }
            catch (DbException) { }
            catch (InvalidOperationException) { }
            _Connection.Dispose();
        }

        #endregion

        #region Private-Methods

        private async Task ExecuteAsync(CancellationToken token)
        {
            CloseResult();
            _ResultCommand = Command();
            _ResultCommand.CommandText = _Settings.Query;
            _Result = await _ResultCommand.ExecuteReaderAsync(token).ConfigureAwait(false);
            // Skip statements that return nothing, and the cursor names that a PostgreSQL CALL returns before a FETCH.
            while (_Result.FieldCount == 0 || IsCursors(_Result))
                if (!await _Result.NextResultAsync(token).ConfigureAwait(false)) throw new InvalidOperationException("The query ran but returned no rows to read. It must end in a result, such as a SELECT or a procedure that selects rows.");
            AddColumns(_Result);
        }

        private static bool IsCursors(DbDataReader reader)
        {
            return Enumerable.Range(0, reader.FieldCount).All(i => String.Equals(reader.GetDataTypeName(i), "refcursor", StringComparison.Ordinal));
        }

        private void CloseResult()
        {
            _Result?.Dispose();
            _Result = null;
            _ResultCommand?.Dispose();
            _ResultCommand = null;
        }

        private void AddColumns(DbDataReader reader)
        {
            for (int i = 0; i < reader.FieldCount; i++)
                Columns.Add(new SqlColumn { Name = reader.GetName(i), Type = reader.GetFieldType(i) ?? typeof(string), DatabaseType = reader.GetDataTypeName(i) ?? String.Empty });
        }

        private static SqlRow Row(DbDataReader reader)
        {
            SqlRow row = new SqlRow();
            for (int i = 0; i < reader.FieldCount; i++) row.Add(reader.GetName(i), reader.GetValue(i));
            return row;
        }

        private string NullMessage()
        {
            return "The key column '" + Key.Name + "' is null or empty in at least one row. Every row needs a key.";
        }

        private SqlColumn Require(string name, string role)
        {
            return Column(name) ?? throw new InvalidOperationException("The query returns no " + role + " column '" + name.Trim() + "'. It returns: " + String.Join(", ", Columns.Select(c => c.Name)) + ".");
        }

        private string List(IEnumerable<SqlColumn> columns)
        {
            return String.Join(", ", columns.Select(c => c.Name).Distinct(StringComparer.Ordinal).Select(n => _Dialect.Quote(n)));
        }

        private DbCommand Command()
        {
            DbCommand command = _Connection.CreateCommand();
            command.Transaction = _Transaction;
            command.CommandTimeout = _Settings.CommandTimeoutSeconds;
            return command;
        }

        private async Task<List<SqlRow>> ReadAsync(string select, string rest, int limit, Action<DbCommand>? bind, CancellationToken token)
        {
            using (DbCommand command = Command())
            {
                command.CommandText = _Dialect.Select(select, _From + " " + rest, limit);
                bind?.Invoke(command);
                return await ReadAsync(command, token).ConfigureAwait(false);
            }
        }

        private static async Task<List<SqlRow>> ReadAsync(DbCommand command, CancellationToken token)
        {
            List<SqlRow> rows = new List<SqlRow>();
            using (DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(token).ConfigureAwait(false)) rows.Add(Row(reader));
            }
            return rows;
        }

        #endregion
    }
}
