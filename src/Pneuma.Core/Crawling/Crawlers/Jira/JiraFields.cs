namespace Pneuma.Core.Crawling.Crawlers.Jira
{
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    /// <summary>Field values of a Jira issue.</summary>
    public class JiraFields
    {
        #region Public-Members

        /// <summary>Summary.</summary>
        public string? Summary { get; set; } = null;

        /// <summary>When it last changed.</summary>
        public string? Updated { get; set; } = null;

        /// <summary>Issue type.</summary>
        [JsonPropertyName("issuetype")]
        public JiraNamed? IssueType { get; set; } = null;

        /// <summary>Status.</summary>
        public JiraNamed? Status { get; set; } = null;

        /// <summary>Priority.</summary>
        public JiraNamed? Priority { get; set; } = null;

        /// <summary>Resolution.</summary>
        public JiraNamed? Resolution { get; set; } = null;

        /// <summary>Project.</summary>
        public JiraNamed? Project { get; set; } = null;

        /// <summary>Components.</summary>
        public List<JiraNamed>? Components { get; set; } = null;

        /// <summary>Labels.</summary>
        public List<string>? Labels { get; set; } = null;

        /// <summary>The epic of an issue, or the issue of a sub-task.</summary>
        public JiraIssue? Parent { get; set; } = null;

        /// <summary>Who created it.</summary>
        public JiraUser? Creator { get; set; } = null;

        /// <summary>Who reported it.</summary>
        public JiraUser? Reporter { get; set; } = null;

        /// <summary>Who it is assigned to.</summary>
        public JiraUser? Assignee { get; set; } = null;

        #endregion
    }
}
