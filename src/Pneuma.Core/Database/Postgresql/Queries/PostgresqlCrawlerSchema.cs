namespace Pneuma.Core.Database.Postgresql.Queries
{
    using System.Collections.Generic;
    using Pneuma.Core.Database;

    /// <summary>PostgreSQL migrations for the crawlers that keep state between runs.</summary>
    internal static class PostgresqlCrawlerSchema
    {
        /// <summary>The migrations, in order.</summary>
        /// <returns>The migrations.</returns>
        internal static List<SchemaMigration> Migrations()
        {
            return new List<SchemaMigration>
            {
                new SchemaMigration(40, "Add crawl plan state (delta links and watermarks kept between runs)", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS crawlplanstates (tenantid TEXT NOT NULL, planid TEXT NOT NULL, operationid TEXT NOT NULL DEFAULT '', name TEXT NOT NULL, statevalue TEXT, lastupdateutc TEXT NOT NULL);",
                    "CREATE UNIQUE INDEX IF NOT EXISTS idx_crawlplanstates_plan_operation_name ON crawlplanstates (tenantid, planid, operationid, name);"
                }),
                new SchemaMigration(41, "Add the graph mappings of SQL crawl plans", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS crawlsqlmappings (tenantid TEXT NOT NULL, planid TEXT NOT NULL, nodetype TEXT NOT NULL, namecolumn TEXT NOT NULL, keyspace TEXT);",
                    "CREATE UNIQUE INDEX IF NOT EXISTS idx_crawlsqlmappings_plan ON crawlsqlmappings (tenantid, planid);",
                    "CREATE TABLE IF NOT EXISTS crawlsqlcolumns (tenantid TEXT NOT NULL, planid TEXT NOT NULL, ordinal INTEGER NOT NULL, kind TEXT NOT NULL, columnname TEXT NOT NULL, propertyname TEXT);",
                    "CREATE UNIQUE INDEX IF NOT EXISTS idx_crawlsqlcolumns_plan ON crawlsqlcolumns (tenantid, planid, ordinal);",
                    "CREATE TABLE IF NOT EXISTS crawlsqledges (tenantid TEXT NOT NULL, planid TEXT NOT NULL, ordinal INTEGER NOT NULL, edgetype TEXT NOT NULL, targetnodetype TEXT NOT NULL, targetkeycolumn TEXT, targetnamecolumn TEXT, targetkeyspace TEXT, incoming INTEGER NOT NULL DEFAULT 0, validfromcolumn TEXT, validtocolumn TEXT);",
                    "CREATE UNIQUE INDEX IF NOT EXISTS idx_crawlsqledges_plan ON crawlsqledges (tenantid, planid, ordinal);"
                })
            };
        }
    }
}
