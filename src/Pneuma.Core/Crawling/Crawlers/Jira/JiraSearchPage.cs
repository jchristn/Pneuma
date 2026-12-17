namespace Pneuma.Core.Crawling.Crawlers.Jira
{
    using System.Collections.Generic;

    /// <summary>A page of issues from the Jira search.</summary>
    public class JiraSearchPage
    {
        #region Public-Members

        /// <summary>Issues on this page.</summary>
        public List<JiraIssue> Issues { get; set; } = new List<JiraIssue>();

        /// <summary>Token of the next page, or null on the last.</summary>
        public string? NextPageToken { get; set; } = null;

        #endregion
    }
}
