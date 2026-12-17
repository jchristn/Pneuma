namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    /// <summary>A SharePoint site.</summary>
    public class GraphSite
    {
        #region Public-Members

        /// <summary>Site id.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Display name.</summary>
        public string? DisplayName { get; set; } = null;

        /// <summary>Address.</summary>
        public string? WebUrl { get; set; } = null;

        #endregion
    }
}
