namespace Pneuma.Core.Crawling
{
    using System;
    using System.Collections.Generic;

    /// <summary>Settings for a Jira Cloud crawl plan: the issues of one or more projects, with their comments.</summary>
    public class JiraCrawlSettings
    {
        #region Public-Members

        /// <summary>Site base URL.</summary>
        [CrawlSetting("Site URL", "The Atlassian site, for example https://example.atlassian.net.", Required = true)]
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>Account email.</summary>
        [CrawlSetting("Email", "Email address of the Atlassian account the API token belongs to. Pneuma reads what this account can read.", Required = true)]
        public string Email { get; set; } = string.Empty;

        /// <summary>API token. Secret.</summary>
        [CrawlSetting("API token", "API token of the account (id.atlassian.com, Security, API tokens). Stored encrypted and never returned.", Secret = true, Required = true)]
        public string? ApiToken { get; set; } = null;

        /// <summary>Project keys.</summary>
        [CrawlSetting("Projects", "Project keys to crawl, one per line (for example HR).", Required = true)]
        public List<string> Projects { get; set; } = new List<string>();

        /// <summary>Also read the issues' comments.</summary>
        [CrawlSetting("Include comments", "Add the comments to the issue's text.")]
        public bool IncludeComments { get; set; } = true;

        /// <summary>How far back each run looks past the last change seen, in minutes.</summary>
        [CrawlSetting("Overlap (minutes)", "Each run looks this far back past the last change it saw. Jira compares times to the minute and can list a change late; issues already seen are not ingested again.", Min = 1, Max = 1440)]
        public int OverlapMinutes
        {
            get { return _OverlapMinutes; }
            set { _OverlapMinutes = Math.Clamp(value, 1, 1440); }
        }

        /// <summary>Hours between full listings, which find deletions; 0 for every run.</summary>
        [CrawlSetting("Find deletions every (hours)", "Jira does not report deleted issues, so a run lists every issue at this interval to find them. 0 does so on every run.", Min = 0, Max = 8760)]
        public int ReconcileHours
        {
            get { return _ReconcileHours; }
            set { _ReconcileHours = Math.Clamp(value, 0, 8760); }
        }

        #endregion

        #region Private-Members

        private int _OverlapMinutes = 5;
        private int _ReconcileHours = 24;

        #endregion
    }
}
