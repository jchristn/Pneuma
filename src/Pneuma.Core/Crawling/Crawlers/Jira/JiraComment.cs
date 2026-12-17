namespace Pneuma.Core.Crawling.Crawlers.Jira
{
    /// <summary>A comment on a Jira issue.</summary>
    public class JiraComment
    {
        #region Public-Members

        /// <summary>Id.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Who wrote it.</summary>
        public JiraUser? Author { get; set; } = null;

        /// <summary>When it was written.</summary>
        public string? Created { get; set; } = null;

        /// <summary>Text as HTML.</summary>
        public string? RenderedBody { get; set; } = null;

        #endregion
    }
}
