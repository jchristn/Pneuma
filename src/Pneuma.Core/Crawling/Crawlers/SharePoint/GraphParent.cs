namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    /// <summary>Where a drive item lives.</summary>
    public class GraphParent
    {
        #region Public-Members

        /// <summary>The parent folder's item id.</summary>
        public string? Id { get; set; } = null;

        /// <summary>The drive id.</summary>
        public string? DriveId { get; set; } = null;

        /// <summary>The parent's path from the drive root. Delta queries leave it out.</summary>
        public string? Path { get; set; } = null;

        #endregion
    }
}
