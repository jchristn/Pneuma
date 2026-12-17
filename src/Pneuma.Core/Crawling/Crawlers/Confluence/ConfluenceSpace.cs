namespace Pneuma.Core.Crawling.Crawlers.Confluence
{
    /// <summary>A Confluence space.</summary>
    public class ConfluenceSpace
    {
        #region Public-Members

        /// <summary>Id.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Key.</summary>
        public string Key { get; set; } = string.Empty;

        /// <summary>Name.</summary>
        public string? Name { get; set; } = null;

        #endregion
    }
}
