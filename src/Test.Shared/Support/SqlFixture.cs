namespace Test.Shared.Support
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.Data.Sqlite;
    using Pneuma.Core.Crawling;
    using Pneuma.Core.Crawling.Crawlers;
    using Pneuma.Core.Enums;

    /// <summary>A SQLite file under an allowed folder, and plans that crawl it.</summary>
    public sealed class SqlFixture : IDisposable
    {
        #region Public-Members

        /// <summary>The allowed folder.</summary>
        public string Root { get; }

        /// <summary>The database file.</summary>
        public string File { get; }

        /// <summary>A connection string for the file.</summary>
        public string ConnectionString => "Data Source=" + File;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Create the file and run statements against it.</summary>
        /// <param name="sql">Statements.</param>
        public SqlFixture(string sql)
        {
            Root = Directory.CreateTempSubdirectory("pneuma-sql-").FullName;
            File = Path.Combine(Root, "source.db");
            Execute(sql);
        }

        #endregion

        #region Public-Methods

        /// <summary>Run statements against the file.</summary>
        /// <param name="sql">Statements.</param>
        public void Execute(string sql)
        {
            using (SqliteConnection connection = new SqliteConnection("Data Source=" + File + ";Pooling=False"))
            {
                connection.Open();
                using (SqliteCommand command = connection.CreateCommand())
                {
                    command.CommandText = sql;
                    command.ExecuteNonQuery();
                }
            }
        }

        /// <summary>Settings that read a query from the file.</summary>
        /// <param name="query">The query.</param>
        /// <param name="version">Version column, or null.</param>
        /// <returns>The settings.</returns>
        public SqlCrawlSettings Settings(string query, string? version)
        {
            return new SqlCrawlSettings { Provider = "Sqlite", ConnectionString = ConnectionString, Query = query, KeyColumn = "id", VersionColumn = version, BatchSize = 2 };
        }

        /// <summary>A crawler that may read this folder.</summary>
        /// <param name="rig">The rig.</param>
        /// <returns>The crawler.</returns>
        public SqlCrawler Crawler(CrawlTestRig rig)
        {
            return new SqlCrawler(rig.H.Db, new List<string> { Root });
        }

        /// <summary>Register the crawler and create a plan that deletes what disappears.</summary>
        /// <param name="rig">The rig.</param>
        /// <param name="settings">The settings.</param>
        /// <param name="ct">Cancellation token.</param>
        /// <returns>The stored plan.</returns>
        public Task<CrawlPlan> PlanAsync(CrawlTestRig rig, SqlCrawlSettings settings, CancellationToken ct)
        {
            if (!rig.Crawlers.IsAvailable(CrawlPlanTypeEnum.Sql)) rig.Crawlers.Register(Crawler(rig));
            return rig.CreatePlanAsync(p =>
            {
                p.Name = "Rows";
                p.Type = CrawlPlanTypeEnum.Sql;
                p.Web = null;
                p.Sql = settings;
                p.ProcessDeletions = true;
                p.MaxDeletionFraction = 1;
            }, ct);
        }

        /// <summary>Delete the folder.</summary>
        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(Root, true);
        }

        #endregion
    }
}
