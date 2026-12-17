namespace Pneuma.Core.Crawling.Crawlers.Jira
{
    /// <summary>An Atlassian account.</summary>
    public class JiraUser
    {
        #region Public-Members

        /// <summary>Account id.</summary>
        public string? AccountId { get; set; } = null;

        /// <summary>Display name.</summary>
        public string? DisplayName { get; set; } = null;

        /// <summary>Time zone, given for the signed-in account only.</summary>
        public string? TimeZone { get; set; } = null;

        #endregion
    }
}
