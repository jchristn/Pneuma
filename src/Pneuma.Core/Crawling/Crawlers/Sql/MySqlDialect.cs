namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Data;
    using System.Data.Common;
    using System.Threading;
    using System.Threading.Tasks;
    using MySqlConnector;

    /// <summary>MySQL and MariaDB.</summary>
    internal class MySqlDialect : SqlDialect
    {
        #region Public-Methods

        /// <inheritdoc />
        internal override async Task<DbTransaction> BeginReadOnlyAsync(DbConnection connection, CancellationToken token)
        {
            using (DbCommand command = connection.CreateCommand())
            {
                // For a transaction that a procedure starts itself; the pool clears it.
                command.CommandText = "SET SESSION TRANSACTION READ ONLY";
                await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }
            return await ((MySqlConnection)connection).BeginTransactionAsync(IsolationLevel.RepeatableRead, true, token).ConfigureAwait(false);
        }

        /// <inheritdoc />
        internal override string Quote(string name)
        {
            return "`" + name.Replace("`", "``") + "`";
        }

        #endregion

        #region Private-Methods

        /// <inheritdoc />
        protected override DbConnection Create(SqlCrawlSettings settings)
        {
            MySqlConnectionStringBuilder builder = new MySqlConnectionStringBuilder
            {
                Server = settings.Hostname!.Trim(),
                Database = settings.DatabaseName!.Trim(),
                UserID = settings.Username!.Trim(),
                Password = settings.Password ?? String.Empty,
                SslMode = SslModeOf(settings.Encryption),
                // A hostile server could otherwise ask for files from the machine Pneuma runs on.
                AllowLoadLocalInfile = false,
                // Procedures return output parameters in @variables.
                AllowUserVariables = true,
                PersistSecurityInfo = false,
                AutoEnlist = false,
                ConvertZeroDateTime = false,
                AllowZeroDateTime = false
            };
            if (settings.Port != null) builder.Port = (uint)settings.Port.Value;
            return new MySqlConnection(builder.ConnectionString);
        }

        private static MySqlSslMode SslModeOf(string encryption)
        {
            switch (encryption)
            {
                case "Disabled": return MySqlSslMode.Disabled;
                case "Required": return MySqlSslMode.Required;
                case "VerifyCertificate": return MySqlSslMode.VerifyFull;
                default: return MySqlSslMode.Preferred;
            }
        }

        #endregion
    }
}
