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
        protected override DbConnection Create(string connectionString)
        {
            MySqlConnectionStringBuilder builder = new MySqlConnectionStringBuilder(connectionString);
            if (String.IsNullOrWhiteSpace(builder.Server)) throw new SqlSettingsException("The connection string has no Server.");
            // A hostile server could otherwise ask for files from the machine Pneuma runs on.
            builder.AllowLoadLocalInfile = false;
            builder.PersistSecurityInfo = false;
            builder.AutoEnlist = false;
            builder.ConvertZeroDateTime = false;
            builder.AllowZeroDateTime = false;
            return new MySqlConnection(builder.ConnectionString);
        }

        #endregion
    }
}
