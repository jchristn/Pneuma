namespace Pneuma.Core.Crawling.Crawlers.Confluence
{
    /// <summary>An Atlassian account.</summary>
    public class ConfluenceUser
    {
        #region Public-Members

        /// <summary>"anonymous" when the credentials were not accepted.</summary>
        public string? Type { get; set; } = null;

        /// <summary>Account id.</summary>
        public string? AccountId { get; set; } = null;

        /// <summary>Display name, or null when hidden.</summary>
        public string? DisplayName { get; set; } = null;

        /// <summary>Public name.</summary>
        public string? PublicName { get; set; } = null;

        #endregion
    }
}
