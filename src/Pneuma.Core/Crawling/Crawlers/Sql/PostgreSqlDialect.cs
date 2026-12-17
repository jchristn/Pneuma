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
                command.CommandText = "SET TRANSACTION READ ONLY";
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
        protected override DbConnection Create(string connectionString)
        {
            NpgsqlConnectionStringBuilder builder = new NpgsqlConnectionStringBuilder(connectionString);
            if (String.IsNullOrWhiteSpace(builder.Host)) throw new SqlSettingsException("The connection string has no Host.");
            if (String.IsNullOrWhiteSpace(builder.ApplicationName)) builder.ApplicationName = "Pneuma";
            builder.Enlist = false;
            builder.PersistSecurityInfo = false;
            return new NpgsqlConnection(builder.ConnectionString);
        }

        #endregion
    }
}
