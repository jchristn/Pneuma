namespace Pneuma.Core.Crawling.Crawlers.Jira
{
    /// <summary>A Jira issue.</summary>
    public class JiraIssue
    {
        #region Public-Members

        /// <summary>Id, which a move between projects keeps.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Key, such as HR-12.</summary>
        public string Key { get; set; } = string.Empty;

        /// <summary>Field values.</summary>
        public JiraFields? Fields { get; set; } = null;

        /// <summary>Field values as HTML.</summary>
        public JiraRenderedFields? RenderedFields { get; set; } = null;

        #endregion
    }
}
