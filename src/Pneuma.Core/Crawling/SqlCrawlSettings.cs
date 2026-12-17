namespace Pneuma.Core.Crawling
{
    using Pneuma.Core.Crawling.Sql;

    /// <summary>
    /// Settings for a SQL crawl plan: one query against one database, whose rows are ingested as documents or mapped to
    /// graph nodes and relationships without a model.
    /// </summary>
    public class SqlCrawlSettings
    {
        #region Public-Members

        /// <summary>Database kind: PostgreSql, MySql, SqlServer, or Sqlite.</summary>
        [CrawlSetting("Database", "The kind of database.", Required = true, Options = new[] { "PostgreSql", "MySql", "SqlServer", "Sqlite" })]
        public string Provider { get; set; } = "PostgreSql";

        /// <summary>Host name or IP address of the database server. Not for Sqlite.</summary>
        [CrawlSetting("Hostname", "Host name or IP address of the database server, for example db.example.com. For a named SQL Server instance: host\\INSTANCE.", Required = true, DependsOn = "provider", DependsOnValues = new[] { "PostgreSql", "MySql", "SqlServer" })]
        public string? Hostname { get; set; } = null;

        /// <summary>Port, or null for the database's usual one. Not for Sqlite.</summary>
        [CrawlSetting("Port", "Leave empty for the usual port: 5432 for PostgreSQL, 3306 for MySQL, 1433 for SQL Server.", Min = 1, Max = 65535, DependsOn = "provider", DependsOnValues = new[] { "PostgreSql", "MySql", "SqlServer" })]
        public int? Port { get; set; } = null;

        /// <summary>Database name. Not for Sqlite.</summary>
        [CrawlSetting("Database name", "The database to read.", Required = true, DependsOn = "provider", DependsOnValues = new[] { "PostgreSql", "MySql", "SqlServer" })]
        public string? DatabaseName { get; set; } = null;

        /// <summary>Schema in which unqualified table names are looked up. PostgreSql only.</summary>
        [CrawlSetting("Schema", "The schema that holds the tables. Leave empty for the user's default, usually public.", DependsOn = "provider", DependsOnValues = new[] { "PostgreSql" })]
        public string? Schema { get; set; } = null;

        /// <summary>User name. Not for Sqlite.</summary>
        [CrawlSetting("Username", "The database user. Use one that can only read the tables the query needs.", Required = true, DependsOn = "provider", DependsOnValues = new[] { "PostgreSql", "MySql", "SqlServer" })]
        public string? Username { get; set; } = null;

        /// <summary>Password. Secret. Not for Sqlite.</summary>
        [CrawlSetting("Password", "The user's password. Stored encrypted and never returned.", Secret = true, DependsOn = "provider", DependsOnValues = new[] { "PostgreSql", "MySql", "SqlServer" })]
        public string? Password { get; set; } = null;

        /// <summary>Connection encryption: Preferred, Required, VerifyCertificate, or Disabled. Not for Sqlite.</summary>
        [CrawlSetting("Encryption", "Preferred encrypts the connection when the server can. Required fails if it cannot. VerifyCertificate also checks the server's certificate and host name. Disabled does not ask for encryption.", Options = new[] { "Preferred", "Required", "VerifyCertificate", "Disabled" }, DependsOn = "provider", DependsOnValues = new[] { "PostgreSql", "MySql", "SqlServer" })]
        public string Encryption { get; set; } = "Preferred";

        /// <summary>SQLite file on the server, as an absolute path or a file: URI. Sqlite only.</summary>
        [CrawlSetting("SQLite file", "Absolute path or file: URI of the database file on the Pneuma server, for example /data/hr.db. It must be under a folder the administrator allows.", Required = true, DependsOn = "provider", DependsOnValues = new[] { "Sqlite" })]
        public string? Filename { get; set; } = null;

        /// <summary>The query.</summary>
        [CrawlSetting("Query", "A single SELECT statement. Pneuma runs it as a subquery in a read-only transaction and adds its own conditions, so leave out ORDER BY and the final semicolon. On SQL Server, write schema.table for tables outside the user's default schema.", Required = true, Multiline = true)]
        public string Query { get; set; } = string.Empty;

        /// <summary>The result column that identifies a row.</summary>
        [CrawlSetting("Key column", "The result column that identifies a row. Its values must be unique and never null.", Required = true)]
        public string KeyColumn { get; set; } = string.Empty;

        /// <summary>The result column that grows whenever a row changes.</summary>
        [CrawlSetting("Version column", "A result column that increases whenever a row changes (an updated-at time, a row version). With it, later runs read only changed rows; without it, every run reads and compares every row.")]
        public string? VersionColumn { get; set; } = null;

        /// <summary>The result column used as each row's title.</summary>
        [CrawlSetting("Title column", "The result column shown as the title of each row's source. Leave empty to use the key.")]
        public string? TitleColumn { get; set; } = null;

        /// <summary>What a row becomes: Document or Mapping.</summary>
        [CrawlSetting("Mode", "Document turns each row into text and ingests it like any document. Mapping turns columns into graph nodes and relationships as configured, without a model.", Options = new[] { "Document", "Mapping" })]
        public string Mode { get; set; } = "Document";

        /// <summary>Text template of a row, in Document mode.</summary>
        [CrawlSetting("Template", "Document mode: the text of each row, with {{column}} where a value goes. Leave empty to list every column and its value.", Multiline = true)]
        public string? Template { get; set; } = null;

        /// <summary>Command timeout in seconds.</summary>
        [CrawlSetting("Command timeout (seconds)", "How long one database command may run.", Min = 1, Max = 3600)]
        public int CommandTimeoutSeconds { get; set; } = 60;

        /// <summary>Rows read per batch.</summary>
        [CrawlSetting("Batch size", "How many rows are read at a time while listing.", Min = 1, Max = 50000)]
        public int BatchSize { get; set; } = 2000;

        /// <summary>The graph mapping, in Mapping mode.</summary>
        public SqlGraphMapping? Mapping { get; set; } = null;

        #endregion
    }
}
