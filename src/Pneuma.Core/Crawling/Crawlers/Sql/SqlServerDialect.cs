namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Data;
    using System.Data.Common;
    using System.Globalization;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.Data.SqlClient;

    /// <summary>SQL Server and Azure SQL. It has no read-only transaction, so the connection asks for a read-only replica and nothing is ever committed.</summary>
    internal class SqlServerDialect : SqlDialect
    {
        #region Public-Methods

        /// <inheritdoc />
        internal override async Task<DbTransaction> BeginReadOnlyAsync(DbConnection connection, CancellationToken token)
        {
            return await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, token).ConfigureAwait(false);
        }

        /// <inheritdoc />
        internal override string Select(string columns, string rest, int limit)
        {
            return "SELECT TOP (" + limit.ToString(CultureInfo.InvariantCulture) + ") " + columns + " " + rest;
        }

        /// <inheritdoc />
        internal override string Quote(string name)
        {
            return "[" + name.Replace("]", "]]") + "]";
        }

        /// <inheritdoc />
        internal override void AddParameter(DbCommand command, string name, object value, SqlColumn column)
        {
            SqlParameter parameter = new SqlParameter { ParameterName = "@" + name };
            if (value is DateTime)
            {
                // The default parameter type rounds to 1/300 s, which would miss or repeat datetime2 values.
                switch (column.DatabaseType.ToLowerInvariant())
                {
                    case "datetime": parameter.SqlDbType = SqlDbType.DateTime; break;
                    case "smalldatetime": parameter.SqlDbType = SqlDbType.SmallDateTime; break;
                    case "date": parameter.SqlDbType = SqlDbType.Date; break;
                    default: parameter.SqlDbType = SqlDbType.DateTime2; break;
                }
            }
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        #endregion

        #region Private-Methods

        /// <inheritdoc />
        protected override bool IsHostname(string hostname)
        {
            // host\INSTANCE names one of several instances on a machine.
            int slash = hostname.IndexOf('\\');
            if (slash < 0) return base.IsHostname(hostname);
            string instance = hostname.Substring(slash + 1);
            return slash > 0 && instance.Length > 0 && instance.All(c => Char.IsLetterOrDigit(c) || c == '_' || c == '$') && base.IsHostname(hostname.Substring(0, slash));
        }

        /// <inheritdoc />
        protected override DbConnection Create(SqlCrawlSettings settings)
        {
            string host = settings.Hostname!.Trim();
            SqlConnectionStringBuilder builder = new SqlConnectionStringBuilder
            {
                DataSource = settings.Port == null ? host : host + "," + settings.Port.Value.ToString(CultureInfo.InvariantCulture),
                InitialCatalog = settings.DatabaseName!.Trim(),
                UserID = settings.Username!.Trim(),
                Password = settings.Password ?? String.Empty,
                Encrypt = settings.Encryption == "Disabled" ? SqlConnectionEncryptOption.Optional : SqlConnectionEncryptOption.Mandatory,
                TrustServerCertificate = settings.Encryption != "VerifyCertificate",
                ApplicationIntent = ApplicationIntent.ReadOnly,
                PersistSecurityInfo = false,
                Enlist = false
            };
            return new SqlConnection(builder.ConnectionString);
        }

        #endregion
    }
}
