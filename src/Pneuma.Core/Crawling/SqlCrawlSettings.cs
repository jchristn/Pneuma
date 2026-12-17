namespace Pneuma.Core.Crawling
{
    using Pneuma.Core.Crawling.Sql;

    /// <summary>
    /// Settings for a SQL crawl plan: one query or stored procedure against one database, whose rows are ingested as documents or mapped to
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

        /// <summary>The query: a SELECT, a stored procedure call, or several statements.</summary>
        [CrawlSetting("Query", "A SELECT statement, a stored procedure call, or several statements that end in a result. It must return one row per item, including the key column. Use the (i) next to the label for examples for the chosen database.", Required = true, Multiline = true)]
        [CrawlSettingGuidance("PostgreSQL queries",
            "Query: `SELECT id, title, body, updated_at FROM articles`",
            "Function that returns rows: `SELECT * FROM list_articles('public')`",
            "Procedure: `CALL` returns rows only through a cursor, so fetch from it: `CALL list_articles('c'); FETCH ALL FROM c`",
            "With several statements, the first one that returns rows is used.",
            "Unquoted names are read as lower case. Put names with capitals in double quotes: `\"UpdatedAt\"`",
            "Everything runs read-only. A function or procedure that writes, or creates a temporary table, fails.",
            "Only a single SELECT can use the version column to read just the changed rows. Anything else is read in full on every run, and the version column then only tells which rows changed.",
            DependsOn = "provider", DependsOnValue = "PostgreSql")]
        [CrawlSettingGuidance("MySQL queries",
            "Query: `SELECT id, title, body, updated_at FROM articles`",
            "Stored procedure: `CALL list_articles('public')`",
            "Output parameters need a variable: `CALL list_articles('public', @total)`",
            "If it returns several results, the first one is used.",
            "Write `database.table` for a table in another database. Leave out DELIMITER, which only the mysql client understands.",
            "Everything runs read-only. A procedure that writes, or creates a temporary table, fails.",
            "Only a single SELECT can use the version column to read just the changed rows. Anything else is read in full on every run, and the version column then only tells which rows changed.",
            DependsOn = "provider", DependsOnValue = "MySql")]
        [CrawlSettingGuidance("SQL Server queries",
            "Query: `SELECT id, title, body, updated_at FROM dbo.articles`",
            "Stored procedure: `EXEC dbo.ListArticles @Category = 'public'`",
            "With variables: `DECLARE @since date = DATEADD(year, -1, GETDATE());\nEXEC dbo.ListArticles @Since = @since;`",
            "If it returns several results, the first one is used.",
            "Write `schema.table` for tables outside the user's default schema, and put reserved names in brackets: `[Order]`",
            "Leave out GO, which only client tools understand, and COMMIT and ROLLBACK. Temporary tables work. Pneuma undoes every change when it finishes reading.",
            "Only a single SELECT can use the version column to read just the changed rows. Anything else, including a query that starts with WITH, is read in full on every run, and the version column then only tells which rows changed.",
            DependsOn = "provider", DependsOnValue = "SqlServer")]
        [CrawlSettingGuidance("SQLite queries",
            "Query: `SELECT id, title, body, updated_at FROM articles`",
            "SQLite has no stored procedures. Use one SELECT, which may start with WITH, or select from a view.",
            "The file is opened read-only.",
            DependsOn = "provider", DependsOnValue = "Sqlite")]
        public string Query { get; set; } = string.Empty;

        /// <summary>The result column that identifies a row.</summary>
        [CrawlSetting("Key column", "The result column that identifies a row. Its values must be unique and never null.", Required = true)]
        public string KeyColumn { get; set; } = string.Empty;

        /// <summary>The result column that grows whenever a row changes.</summary>
        [CrawlSetting("Version column", "A result column that increases whenever a row changes (an updated-at time, a row version). With it, later runs of a SELECT read only changed rows; without it, every run reads and compares every row.")]
        public string? VersionColumn { get; set; } = null;

        /// <summary>The result column used as each row's title.</summary>
        [CrawlSetting("Title column", "The result column shown as the title of each row's source. Leave empty to use the key.")]
        public string? TitleColumn { get; set; } = null;

        /// <summary>What a row becomes: Document or Mapping.</summary>
        [CrawlSetting("Mode", "Document turns each row into text and ingests it like any document. Mapping turns columns into graph nodes and relationships as configured, without a model.", Options = new[] { "Document", "Mapping" })]
        public string Mode { get; set; } = "Document";

        /// <summary>Text template of a row, in Document mode.</summary>
        [CrawlSetting("Template", "Document mode only. The text that Pneuma reads for each row. Write it the way it should read, and put a column name in double braces where that column's value goes, for example: {{title}} was written by {{author}}. Pneuma fills it in once per row. The names must be columns the query returns. Leave it empty to use every column, one per line, as name: value.", Multiline = true)]
        [CrawlSettingGuidance("Writing a template",
            "Suppose the query returns the columns `id`, `title`, `author`, and `body`, and one row is 7, Travel policy, Ana, Book two weeks ahead.",
            "This template: `# {{title}}\nWritten by {{author}}.\n\n{{body}}`",
            "Gives this text for that row: `# Travel policy\nWritten by Ana.\n\nBook two weeks ahead.`",
            "Left empty, the same row gives: `id: 7\ntitle: Travel policy\nauthor: Ana\nbody: Book two weeks ahead.`",
            "Upper and lower case do not matter in column names. A column without a value leaves its place blank.",
            "Full sentences that say what a value means give better search results and facts than bare values. Leave out columns that mean nothing to a reader, such as internal numbers.",
            "Changing the template ingests every row again on the next run.")]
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
