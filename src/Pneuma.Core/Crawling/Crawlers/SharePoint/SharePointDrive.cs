namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    /// <summary>A document library in a plan's scope.</summary>
    public class SharePointDrive
    {
        #region Public-Members

        /// <summary>Drive id.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Library name.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>The site's name.</summary>
        public string SiteName { get; set; } = string.Empty;

        #endregion
    }
}
