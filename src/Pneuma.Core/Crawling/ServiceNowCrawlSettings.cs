namespace Pneuma.Core.Crawling
{
    using System;
    using System.Collections.Generic;

    /// <summary>Settings for a ServiceNow crawl plan: the records of one or more tables, knowledge articles by default.</summary>
    public class ServiceNowCrawlSettings
    {
        #region Public-Members

        /// <summary>Instance base URL.</summary>
        [CrawlSetting("Instance URL", "The ServiceNow instance, for example https://example.service-now.com.", Required = true)]
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>How to sign in: Basic or OAuth.</summary>
        [CrawlSetting("Authentication", "Basic signs in as a user. OAuth uses client credentials from an application in the instance's Application Registry.", Options = new[] { "Basic", "OAuth" })]
        public string Authentication { get; set; } = "Basic";

        /// <summary>User name, for Basic.</summary>
        [CrawlSetting("User name", "For Basic sign-in. Pneuma reads what this user can read.")]
        public string? Username { get; set; } = null;

        /// <summary>Password, for Basic. Secret.</summary>
        [CrawlSetting("Password", "For Basic sign-in. Stored encrypted and never returned.", Secret = true)]
        public string? Password { get; set; } = null;

        /// <summary>Client id, for OAuth.</summary>
        [CrawlSetting("Client ID", "For OAuth sign-in. Pneuma reads what the application's OAuth user can read.")]
        public string? ClientId { get; set; } = null;

        /// <summary>Client secret, for OAuth. Secret.</summary>
        [CrawlSetting("Client secret", "For OAuth sign-in. Stored encrypted and never returned.", Secret = true)]
        public string? ClientSecret { get; set; } = null;

        /// <summary>Table names.</summary>
        [CrawlSetting("Tables", "Tables to crawl, one per line, by name (for example kb_knowledge).", Required = true)]
        public List<string> Tables { get; set; } = new List<string> { "kb_knowledge" };

        /// <summary>Leave out knowledge articles that are not published.</summary>
        [CrawlSetting("Published articles only", "Leave out drafts, retired articles, and older versions in kb_knowledge. Other tables are not affected.")]
        public bool PublishedOnly { get; set; } = true;

        /// <summary>Records per request.</summary>
        [CrawlSetting("Page size", "Records read per request when listing a table.", Min = 2, Max = 10000)]
        public int PageSize
        {
            get { return _PageSize; }
            set { _PageSize = Math.Clamp(value, 2, 10000); }
        }

        /// <summary>Hours between full listings, which find deletions; 0 for every run.</summary>
        [CrawlSetting("Find deletions every (hours)", "ServiceNow does not report deleted records, so a run lists every record at this interval to find them. 0 does so on every run.", Min = 0, Max = 8760)]
        public int ReconcileHours
        {
            get { return _ReconcileHours; }
            set { _ReconcileHours = Math.Clamp(value, 0, 8760); }
        }

        #endregion

        #region Private-Members

        private int _PageSize = 500;
        private int _ReconcileHours = 24;

        #endregion
    }
}
