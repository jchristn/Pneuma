namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    /// <summary>A folder of a document library as remembered between runs.</summary>
    public class SharePointFolder
    {
        #region Public-Members

        /// <summary>The parent folder's item id; empty for the root.</summary>
        public string ParentId { get; set; } = string.Empty;

        /// <summary>The folder's name; empty for the root.</summary>
        public string Name { get; set; } = string.Empty;

        #endregion
    }
}
