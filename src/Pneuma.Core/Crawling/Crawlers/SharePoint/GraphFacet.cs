namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    /// <summary>A Microsoft Graph facet whose presence is all that matters (folder, root, deleted, package).</summary>
    public class GraphFacet
    {
        #region Public-Members

        /// <summary>State, when the facet has one.</summary>
        public string? State { get; set; } = null;

        #endregion
    }
}
