namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Data;
    using System.Data.Common;
    using System.Globalization;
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
        protected override DbConnection Create(string connectionString)
        {
            SqlConnectionStringBuilder builder = new SqlConnectionStringBuilder(connectionString);
            if (String.IsNullOrWhiteSpace(builder.DataSource)) throw new SqlSettingsException("The connection string has no Server.");
            if (!String.IsNullOrWhiteSpace(builder.AttachDBFilename)) throw new SqlSettingsException("AttachDbFilename is not allowed.");
            builder.ApplicationIntent = ApplicationIntent.ReadOnly;
            builder.PersistSecurityInfo = false;
            builder.Enlist = false;
            return new SqlConnection(builder.ConnectionString);
        }

        #endregion
    }
}
