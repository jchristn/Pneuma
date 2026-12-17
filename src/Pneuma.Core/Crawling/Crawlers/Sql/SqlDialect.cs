namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Data;
    using System.Data.Common;
    using System.Linq;
    using System.Net;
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

        /// <summary>What is wrong with a plan's connection settings, starting with the setting's name, or null.</summary>
        /// <param name="settings">The settings.</param>
        /// <returns>The problem, or null. It never repeats a setting's value.</returns>
        internal virtual string? Problem(SqlCrawlSettings settings)
        {
            if (String.IsNullOrWhiteSpace(settings.Hostname)) return "hostname is required.";
            if (String.IsNullOrWhiteSpace(settings.DatabaseName)) return "databaseName is required.";
            if (String.IsNullOrWhiteSpace(settings.Username)) return "username is required.";
            if (!IsHostname(settings.Hostname.Trim())) return "hostname must be only a host name or IP address. Put the port in port, and the database and user in their own settings.";
            if (!String.IsNullOrWhiteSpace(settings.Schema) && !HasSchema) return "schema applies to PostgreSQL only. Write schema.table in the query instead.";
            return null;
        }

        /// <summary>Create a closed connection from a plan's settings, with the options Pneuma requires.</summary>
        /// <param name="settings">The settings, with the password.</param>
        /// <returns>The connection.</returns>
        /// <exception cref="SqlSettingsException">Thrown when the settings are incomplete or ask for something not allowed.</exception>
        internal DbConnection Connect(SqlCrawlSettings settings)
        {
            string? problem = Problem(settings);
            if (problem != null) throw new SqlSettingsException(problem);
            try
            {
                return Create(settings);
            }
            catch (Exception e) when ((e is ArgumentException || e is FormatException || e is InvalidCastException || e is OverflowException) && !(e is SqlSettingsException))
            {
                // The drivers quote the part they could not use, which may be the password.
                throw new SqlSettingsException("The connection settings are not valid for this kind of database.");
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

        /// <summary>True when a connection can be told which schema to look in.</summary>
        protected virtual bool HasSchema => false;

        /// <summary>True when a host name is one this database's driver reads as a plain host, not as a list, a path, or options.</summary>
        /// <param name="hostname">The trimmed host name.</param>
        /// <returns>True when it may be used.</returns>
        protected virtual bool IsHostname(string hostname)
        {
            return IPAddress.TryParse(hostname, out IPAddress? _) || hostname.All(c => Char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_');
        }

        /// <summary>Create the connection; exceptions are translated by <see cref="Connect"/>.</summary>
        /// <param name="settings">Settings that passed <see cref="Problem"/>.</param>
        /// <returns>The connection.</returns>
        protected abstract DbConnection Create(SqlCrawlSettings settings);

        #endregion
    }
}
