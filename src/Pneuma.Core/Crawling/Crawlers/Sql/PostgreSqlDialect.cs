namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Data;
    using System.Data.Common;
    using System.Threading;
    using System.Threading.Tasks;
    using Npgsql;
    using NpgsqlTypes;

    /// <summary>PostgreSQL.</summary>
    internal class PostgreSqlDialect : SqlDialect
    {
        #region Public-Methods

        /// <inheritdoc />
        internal override async Task<DbTransaction> BeginReadOnlyAsync(DbConnection connection, CancellationToken token)
        {
            DbTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token).ConfigureAwait(false);
            using (DbCommand command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                // Once a transaction has read something it cannot be made writable again. The session setting covers a
                // transaction that the query starts itself; the pool clears it.
                command.CommandText = "SET TRANSACTION READ ONLY; SET SESSION CHARACTERISTICS AS TRANSACTION READ ONLY; SELECT 1";
                await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }
            return transaction;
        }

        /// <inheritdoc />
        internal override void AddParameter(DbCommand command, string name, object value, SqlColumn column)
        {
            NpgsqlParameter parameter = new NpgsqlParameter { ParameterName = name, Value = value };
            // char(n) values arrive padded, and only compare equal to padded text as char(n) themselves.
            if (value is string && column.DatabaseType.StartsWith("character", StringComparison.Ordinal) && !column.DatabaseType.StartsWith("character varying", StringComparison.Ordinal)) parameter.NpgsqlDbType = NpgsqlDbType.Char;
            command.Parameters.Add(parameter);
        }

        #endregion

        #region Private-Methods

        /// <inheritdoc />
        protected override bool HasSchema => true;

        /// <inheritdoc />
        protected override DbConnection Create(SqlCrawlSettings settings)
        {
            NpgsqlConnectionStringBuilder builder = new NpgsqlConnectionStringBuilder
            {
                Host = settings.Hostname!.Trim(),
                Database = settings.DatabaseName!.Trim(),
                Username = settings.Username!.Trim(),
                SslMode = SslModeOf(settings.Encryption),
                ApplicationName = "Pneuma",
                Enlist = false,
                PersistSecurityInfo = false
            };
            if (settings.Port != null) builder.Port = settings.Port.Value;
            if (!String.IsNullOrEmpty(settings.Password)) builder.Password = settings.Password;
            if (!String.IsNullOrWhiteSpace(settings.Schema)) builder.SearchPath = Quote(settings.Schema.Trim());
            return new NpgsqlConnection(builder.ConnectionString);
        }

        private static SslMode SslModeOf(string encryption)
        {
            switch (encryption)
            {
                case "Disabled": return SslMode.Disable;
                case "Required": return SslMode.Require;
                case "VerifyCertificate": return SslMode.VerifyFull;
                default: return SslMode.Prefer;
            }
        }

        #endregion
    }
}
