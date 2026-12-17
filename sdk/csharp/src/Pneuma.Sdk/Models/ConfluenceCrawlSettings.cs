namespace Pneuma.Sdk.Models
{
    using System;
    using System.Collections.Generic;

    /// <summary>Settings for a Confluence Cloud crawl plan: the pages of one or more spaces, and optionally their attachments.</summary>
    public class ConfluenceCrawlSettings
    {
        /// <summary>Site base URL.</summary>
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>Account email.</summary>
        public string Email { get; set; } = string.Empty;

        /// <summary>API token. Write-only.</summary>
        public string? ApiToken { get; set; } = null;

        /// <summary>Space keys.</summary>
        public List<string> Spaces { get; set; } = new List<string>();

        /// <summary>Also crawl attached files.</summary>
        public bool IncludeAttachments { get; set; } = false;

        /// <summary>Hours between full listings, which find deletions; 0 for every run.</summary>
        public int ReconcileHours
        {
            get { return _ReconcileHours; }
            set { _ReconcileHours = Math.Clamp(value, 0, 8760); }
        }

        private int _ReconcileHours = 24;
    }
}
