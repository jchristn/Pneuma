namespace Pneuma.Core.Crawling
{
    using System;
    using System.Collections.Generic;

    /// <summary>Settings for a Confluence Cloud crawl plan: the pages of one or more spaces, and optionally their attachments.</summary>
    public class ConfluenceCrawlSettings
    {
        #region Public-Members

        /// <summary>Site base URL.</summary>
        [CrawlSetting("Site URL", "The Atlassian site, for example https://example.atlassian.net. For an API token with scopes, use https://api.atlassian.com/ex/confluence/{cloudId}.", Required = true)]
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>Account email.</summary>
        [CrawlSetting("Email", "Email address of the Atlassian account the API token belongs to. Pneuma reads what this account can read.", Required = true)]
        public string Email { get; set; } = string.Empty;

        /// <summary>API token. Secret.</summary>
        [CrawlSetting("API token", "API token of the account (id.atlassian.com, Security, API tokens). Stored encrypted and never returned.", Secret = true, Required = true)]
        public string? ApiToken { get; set; } = null;

        /// <summary>Space keys.</summary>
        [CrawlSetting("Spaces", "Space keys to crawl, one per line (for example HR).", Required = true)]
        public List<string> Spaces { get; set; } = new List<string>();

        /// <summary>Also crawl attached files.</summary>
        [CrawlSetting("Include attachments", "Also ingest the files attached to pages. Full listings then make one more request per page.")]
        public bool IncludeAttachments { get; set; } = false;

        /// <summary>Hours between full listings, which find deletions; 0 for every run.</summary>
        [CrawlSetting("Find deletions every (hours)", "Confluence does not report deleted pages, so a run lists every page at this interval to find them. 0 does so on every run.", Min = 0, Max = 8760)]
        public int ReconcileHours
        {
            get { return _ReconcileHours; }
            set { _ReconcileHours = Math.Clamp(value, 0, 8760); }
        }

        #endregion

        #region Private-Members

        private int _ReconcileHours = 24;

        #endregion
    }
}
