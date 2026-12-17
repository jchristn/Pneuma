namespace Pneuma.Core.Database.SqlServer.Queries
{
    using System.Collections.Generic;
    using Pneuma.Core.Database;

    /// <summary>SQL Server migrations for the crawlers that keep state between runs.</summary>
    internal static class SqlServerCrawlerSchema
    {
        /// <summary>The migrations, in order.</summary>
        /// <returns>The migrations.</returns>
        internal static List<SchemaMigration> Migrations()
        {
            return new List<SchemaMigration>
            {
                new SchemaMigration(40, "Add crawl plan state (delta links and watermarks kept between runs)", new List<string>
                {
                    "IF OBJECT_ID(N'dbo.crawlplanstates', N'U') IS NULL CREATE TABLE dbo.crawlplanstates (tenantid NVARCHAR(64) NOT NULL, planid NVARCHAR(64) NOT NULL, operationid NVARCHAR(64) NOT NULL DEFAULT '', name NVARCHAR(200) NOT NULL, statevalue NVARCHAR(MAX), lastupdateutc NVARCHAR(32) NOT NULL);",
                    "IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'idx_crawlplanstates_plan_operation_name' AND object_id = OBJECT_ID(N'dbo.crawlplanstates')) CREATE UNIQUE INDEX idx_crawlplanstates_plan_operation_name ON dbo.crawlplanstates (tenantid, planid, operationid, name);"
                }),
                new SchemaMigration(41, "Add the graph mappings of SQL crawl plans", new List<string>
                {
                    "IF OBJECT_ID(N'dbo.crawlsqlmappings', N'U') IS NULL CREATE TABLE dbo.crawlsqlmappings (tenantid NVARCHAR(64) NOT NULL, planid NVARCHAR(64) NOT NULL, nodetype NVARCHAR(256) NOT NULL, namecolumn NVARCHAR(256) NOT NULL, keyspace NVARCHAR(256));",
                    "IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'idx_crawlsqlmappings_plan' AND object_id = OBJECT_ID(N'dbo.crawlsqlmappings')) CREATE UNIQUE INDEX idx_crawlsqlmappings_plan ON dbo.crawlsqlmappings (tenantid, planid);",
                    "IF OBJECT_ID(N'dbo.crawlsqlcolumns', N'U') IS NULL CREATE TABLE dbo.crawlsqlcolumns (tenantid NVARCHAR(64) NOT NULL, planid NVARCHAR(64) NOT NULL, ordinal INT NOT NULL, kind NVARCHAR(64) NOT NULL, columnname NVARCHAR(256) NOT NULL, propertyname NVARCHAR(256));",
                    "IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'idx_crawlsqlcolumns_plan' AND object_id = OBJECT_ID(N'dbo.crawlsqlcolumns')) CREATE UNIQUE INDEX idx_crawlsqlcolumns_plan ON dbo.crawlsqlcolumns (tenantid, planid, ordinal);",
                    "IF OBJECT_ID(N'dbo.crawlsqledges', N'U') IS NULL CREATE TABLE dbo.crawlsqledges (tenantid NVARCHAR(64) NOT NULL, planid NVARCHAR(64) NOT NULL, ordinal INT NOT NULL, edgetype NVARCHAR(256) NOT NULL, targetnodetype NVARCHAR(256) NOT NULL, targetkeycolumn NVARCHAR(256), targetnamecolumn NVARCHAR(256), targetkeyspace NVARCHAR(256), incoming INT NOT NULL DEFAULT 0, validfromcolumn NVARCHAR(256), validtocolumn NVARCHAR(256));",
                    "IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'idx_crawlsqledges_plan' AND object_id = OBJECT_ID(N'dbo.crawlsqledges')) CREATE UNIQUE INDEX idx_crawlsqledges_plan ON dbo.crawlsqledges (tenantid, planid, ordinal);"
                })
            };
        }
    }
}
