namespace Pneuma.Sdk.Models
{
    using System;
    using System.Collections.Generic;

    /// <summary>Settings for a Jira Cloud crawl plan: the issues of one or more projects, with their comments.</summary>
    public class JiraCrawlSettings
    {
        /// <summary>Site base URL.</summary>
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>Account email.</summary>
        public string Email { get; set; } = string.Empty;

        /// <summary>API token. Write-only.</summary>
        public string? ApiToken { get; set; } = null;

        /// <summary>Project keys.</summary>
        public List<string> Projects { get; set; } = new List<string>();

        /// <summary>Also read the issues' comments.</summary>
        public bool IncludeComments { get; set; } = true;

        /// <summary>How far back each run looks past the last change seen, in minutes.</summary>
        public int OverlapMinutes
        {
            get { return _OverlapMinutes; }
            set { _OverlapMinutes = Math.Clamp(value, 1, 1440); }
        }

        /// <summary>Hours between full listings, which find deletions; 0 for every run.</summary>
        public int ReconcileHours
        {
            get { return _ReconcileHours; }
            set { _ReconcileHours = Math.Clamp(value, 0, 8760); }
        }

        private int _OverlapMinutes = 5;
        private int _ReconcileHours = 24;
    }
}
