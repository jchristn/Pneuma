namespace Pneuma.Core.Crawling.Crawlers.Jira
{
    using System.Collections.Generic;

    /// <summary>A page of comments on an issue.</summary>
    public class JiraCommentPage
    {
        #region Public-Members

        /// <summary>Comments on this page.</summary>
        public List<JiraComment> Comments { get; set; } = new List<JiraComment>();

        /// <summary>Comments in all.</summary>
        public int Total { get; set; } = 0;

        #endregion
    }
}
