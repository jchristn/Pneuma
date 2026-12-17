namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Data;
    using System.Data.Common;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>What differs between the databases a SQL crawl plan can read.</summary>
    internal abstract class SqlDialect
    {
        #region Public-Methods

        /// <summary>The dialect of a plan's provider.</summary>
        /// <param name="provider">PostgreSql, MySql, SqlServer, or Sqlite.</param>
        /// <param name="files">Which SQLite files may be read.</param>
        /// <returns>The dialect.</returns>
        /// <exception cref="ArgumentException">Thrown for another provider.</exception>
        internal static SqlDialect For(string provider, SqliteFilePolicy files)
        {
            switch (provider)
            {
                case "PostgreSql": return new PostgreSqlDialect();
                case "MySql": return new MySqlDialect();
                case "SqlServer": return new SqlServerDialect();
                case "Sqlite": return new SqliteDialect(files);
                default: throw new ArgumentException("Unknown database kind '" + provider + "'.");
            }
        }

        /// <summary>Create a closed connection for a connection string, with the options Pneuma requires.</summary>
        /// <param name="connectionString">The connection string.</param>
        /// <returns>The connection.</returns>
        /// <exception cref="ArgumentException">Thrown when the string is malformed or asks for something not allowed. The message never repeats it.</exception>
        internal DbConnection Connect(string connectionString)
        {
            if (String.IsNullOrWhiteSpace(connectionString)) throw new ArgumentException("A connection string is required.");
            try
            {
                return Create(connectionString);
            }
            catch (Exception e) when ((e is ArgumentException || e is FormatException || e is InvalidCastException || e is OverflowException) && !(e is SqlSettingsException))
            {
                // The drivers quote the part they could not read, which may be the password.
                throw new SqlSettingsException("The connection string is not valid for this kind of database.");
            }
        }

        /// <summary>Start a transaction that cannot write, where the database has one.</summary>
        /// <param name="connection">An open connection.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The transaction.</returns>
        internal abstract Task<DbTransaction> BeginReadOnlyAsync(DbConnection connection, CancellationToken token);

        /// <summary>A select statement limited to some rows.</summary>
        /// <param name="columns">The select list.</param>
        /// <param name="rest">Everything from FROM on.</param>
        /// <param name="limit">Most rows to return.</param>
        /// <returns>The statement.</returns>
        internal virtual string Select(string columns, string rest, int limit)
        {
            return "SELECT " + columns + " " + rest + " LIMIT " + limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Quote an identifier.</summary>
        /// <param name="name">The name.</param>
        /// <returns>The quoted name.</returns>
        internal virtual string Quote(string name)
        {
            return "\"" + name.Replace("\"", "\"\"") + "\"";
        }

        /// <summary>The condition that a column equals a key given as text, and its parameters.</summary>
        /// <param name="command">The command to add the parameters to.</param>
        /// <param name="column">The key column.</param>
        /// <param name="key">The key's text.</param>
        /// <param name="name">A parameter name unique in the command.</param>
        /// <returns>The condition.</returns>
        internal virtual string KeyEquals(DbCommand command, SqlColumn column, string key, string name)
        {
            AddParameter(command, name, SqlValue.Parse(key, column.Type), column);
            return Quote(column.Name) + " = @" + name;
        }

        /// <summary>Add a parameter that compares with a column.</summary>
        /// <param name="command">The command.</param>
        /// <param name="name">The parameter's name, without the prefix.</param>
        /// <param name="value">The value.</param>
        /// <param name="column">The column it is compared with.</param>
        internal virtual void AddParameter(DbCommand command, string name, object value, SqlColumn column)
        {
            DbParameter parameter = command.CreateParameter();
            parameter.ParameterName = "@" + name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        #endregion

        #region Private-Methods

        /// <summary>Create the connection; exceptions are translated by <see cref="Connect"/>.</summary>
        /// <param name="connectionString">The connection string.</param>
        /// <returns>The connection.</returns>
        protected abstract DbConnection Create(string connectionString);

        #endregion
    }
}
