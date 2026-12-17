namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Data.Common;
    using System.Globalization;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.Data.Sqlite;

    /// <summary>A SQLite file on the Pneuma server, under a folder the administrator allows, opened read-only.</summary>
    internal class SqliteDialect : SqlDialect
    {
        #region Private-Members

        private readonly SqliteFilePolicy _Files;

        #endregion

        #region Constructors-and-Factories

        internal SqliteDialect(SqliteFilePolicy files)
        {
            _Files = files ?? throw new ArgumentNullException(nameof(files));
        }

        #endregion

        #region Public-Methods

        /// <inheritdoc />
        internal override async Task<DbTransaction> BeginReadOnlyAsync(DbConnection connection, CancellationToken token)
        {
            using (DbCommand command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA query_only = ON";
                await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }
            return ((SqliteConnection)connection).BeginTransaction(true);
        }

        /// <inheritdoc />
        internal override string KeyEquals(DbCommand command, SqlColumn column, string key, string name)
        {
            // SQLite types values, not columns, so the key's text alone does not say whether it was a number.
            base.AddParameter(command, name, key, column);
            string condition = Quote(column.Name) + " = @" + name;
            if (Int64.TryParse(key, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer)) condition += Or(command, column, name + "n", integer);
            else if (Double.TryParse(key, NumberStyles.Float, CultureInfo.InvariantCulture, out double real)) condition += Or(command, column, name + "n", real);
            if (key.Length > 0 && SqlValue.Parse(key, typeof(byte[])) is byte[] bytes) condition += Or(command, column, name + "b", bytes);
            return "(" + condition + ")";
        }

        #endregion

        #region Private-Methods

        /// <inheritdoc />
        protected override DbConnection Create(string connectionString)
        {
            SqliteConnectionStringBuilder given = new SqliteConnectionStringBuilder(connectionString);
            string? problem = _Files.Problem(given);
            if (problem != null) throw new SqlSettingsException(problem);
            SqliteConnectionStringBuilder builder = new SqliteConnectionStringBuilder
            {
                DataSource = given.DataSource.Trim(),
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            };
            if (!String.IsNullOrEmpty(given.Password)) builder.Password = given.Password;
            return new SqliteConnection(builder.ConnectionString);
        }

        private string Or(DbCommand command, SqlColumn column, string name, object value)
        {
            base.AddParameter(command, name, value, column);
            return " OR " + Quote(column.Name) + " = @" + name;
        }

        #endregion
    }
}
