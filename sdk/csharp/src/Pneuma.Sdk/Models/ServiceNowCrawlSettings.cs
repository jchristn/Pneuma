namespace Pneuma.Sdk.Models
{
    using System;
    using System.Collections.Generic;

    /// <summary>Settings for a ServiceNow crawl plan: the records of one or more tables, knowledge articles by default.</summary>
    public class ServiceNowCrawlSettings
    {
        /// <summary>Instance base URL.</summary>
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>How to sign in: Basic or OAuth.</summary>
        public string Authentication { get; set; } = "Basic";

        /// <summary>User name, for Basic.</summary>
        public string? Username { get; set; } = null;

        /// <summary>Password, for Basic. Write-only.</summary>
        public string? Password { get; set; } = null;

        /// <summary>Client id, for OAuth.</summary>
        public string? ClientId { get; set; } = null;

        /// <summary>Client secret, for OAuth. Write-only.</summary>
        public string? ClientSecret { get; set; } = null;

        /// <summary>Table names.</summary>
        public List<string> Tables { get; set; } = new List<string> { "kb_knowledge" };

        /// <summary>Leave out knowledge articles that are not published.</summary>
        public bool PublishedOnly { get; set; } = true;

        /// <summary>Records per request.</summary>
        public int PageSize
        {
            get { return _PageSize; }
            set { _PageSize = Math.Clamp(value, 2, 10000); }
        }

        /// <summary>Hours between full listings, which find deletions; 0 for every run.</summary>
        public int ReconcileHours
        {
            get { return _ReconcileHours; }
            set { _ReconcileHours = Math.Clamp(value, 0, 8760); }
        }

        private int _PageSize = 500;
        private int _ReconcileHours = 24;
    }
}
