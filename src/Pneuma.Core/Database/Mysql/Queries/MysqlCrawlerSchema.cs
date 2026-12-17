namespace Pneuma.Core.Database.Mysql.Queries
{
    using System.Collections.Generic;
    using Pneuma.Core.Database;

    /// <summary>MySQL migrations for the crawlers that keep state between runs.</summary>
    internal static class MysqlCrawlerSchema
    {
        /// <summary>The migrations, in order.</summary>
        /// <returns>The migrations.</returns>
        internal static List<SchemaMigration> Migrations()
        {
            return new List<SchemaMigration>
            {
                new SchemaMigration(40, "Add crawl plan state (delta links and watermarks kept between runs)", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS crawlplanstates (tenantid VARCHAR(64) NOT NULL, planid VARCHAR(64) NOT NULL, operationid VARCHAR(64) NOT NULL DEFAULT '', name VARCHAR(200) NOT NULL, statevalue TEXT, lastupdateutc VARCHAR(32) NOT NULL, UNIQUE KEY idx_crawlplanstates_plan_operation_name (tenantid, planid, operationid, name));"
                }),
                new SchemaMigration(41, "Add the graph mappings of SQL crawl plans", new List<string>
                {
                    "CREATE TABLE IF NOT EXISTS crawlsqlmappings (tenantid VARCHAR(64) NOT NULL, planid VARCHAR(64) NOT NULL, nodetype VARCHAR(256) NOT NULL, namecolumn VARCHAR(256) NOT NULL, keyspace VARCHAR(256), UNIQUE KEY idx_crawlsqlmappings_plan (tenantid, planid));",
                    "CREATE TABLE IF NOT EXISTS crawlsqlcolumns (tenantid VARCHAR(64) NOT NULL, planid VARCHAR(64) NOT NULL, ordinal INT NOT NULL, kind VARCHAR(64) NOT NULL, columnname VARCHAR(256) NOT NULL, propertyname VARCHAR(256), UNIQUE KEY idx_crawlsqlcolumns_plan (tenantid, planid, ordinal));",
                    "CREATE TABLE IF NOT EXISTS crawlsqledges (tenantid VARCHAR(64) NOT NULL, planid VARCHAR(64) NOT NULL, ordinal INT NOT NULL, edgetype VARCHAR(256) NOT NULL, targetnodetype VARCHAR(256) NOT NULL, targetkeycolumn VARCHAR(256), targetnamecolumn VARCHAR(256), targetkeyspace VARCHAR(256), incoming INT NOT NULL DEFAULT 0, validfromcolumn VARCHAR(256), validtocolumn VARCHAR(256), UNIQUE KEY idx_crawlsqledges_plan (tenantid, planid, ordinal));"
                })
            };
        }
    }
}
