namespace Pneuma.Sdk.Models
{
    /// <summary>
    /// Settings for a SQL crawl plan: one query against one database, whose rows are ingested as documents or mapped to
    /// graph nodes and relationships without a model.
    /// </summary>
    public class SqlCrawlSettings
    {
        /// <summary>Database kind: PostgreSql, MySql, SqlServer, or Sqlite.</summary>
        public string Provider { get; set; } = "PostgreSql";

        /// <summary>Host name or IP address of the database server. Not for Sqlite.</summary>
        public string? Hostname { get; set; } = null;

        /// <summary>Port, or null for the database's usual one. Not for Sqlite.</summary>
        public int? Port { get; set; } = null;

        /// <summary>Database name. Not for Sqlite.</summary>
        public string? DatabaseName { get; set; } = null;

        /// <summary>Schema in which unqualified table names are looked up. PostgreSql only.</summary>
        public string? Schema { get; set; } = null;

        /// <summary>User name. Not for Sqlite.</summary>
        public string? Username { get; set; } = null;

        /// <summary>Password. Write-only. Not for Sqlite.</summary>
        public string? Password { get; set; } = null;

        /// <summary>Connection encryption: Preferred, Required, VerifyCertificate, or Disabled. Not for Sqlite.</summary>
        public string Encryption { get; set; } = "Preferred";

        /// <summary>SQLite file on the server, as an absolute path or a file: URI. Sqlite only.</summary>
        public string? Filename { get; set; } = null;

        /// <summary>The query.</summary>
        public string Query { get; set; } = string.Empty;

        /// <summary>The result column that identifies a row.</summary>
        public string KeyColumn { get; set; } = string.Empty;

        /// <summary>The result column that grows whenever a row changes.</summary>
        public string? VersionColumn { get; set; } = null;

        /// <summary>The result column used as each row's title.</summary>
        public string? TitleColumn { get; set; } = null;

        /// <summary>What a row becomes: Document or Mapping.</summary>
        public string Mode { get; set; } = "Document";

        /// <summary>Text template of a row, in Document mode.</summary>
        public string? Template { get; set; } = null;

        /// <summary>Command timeout in seconds.</summary>
        public int CommandTimeoutSeconds { get; set; } = 60;

        /// <summary>Rows read per batch.</summary>
        public int BatchSize { get; set; } = 2000;

        /// <summary>The graph mapping, in Mapping mode.</summary>
        public SqlGraphMapping? Mapping { get; set; } = null;
    }
}
