namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System.Collections.Generic;

    /// <summary>An error answer whose "error" is an object (Microsoft Graph, ServiceNow) or that lists messages (Atlassian).</summary>
    public class CrawlRestErrorBody
    {
        #region Public-Members

        /// <summary>The error object, or null.</summary>
        public CrawlRestErrorDetail? Error { get; set; } = null;

        /// <summary>A single message, or null.</summary>
        public string? Message { get; set; } = null;

        /// <summary>Messages (Jira), or null.</summary>
        public List<string>? ErrorMessages { get; set; } = null;

        #endregion
    }
}
