namespace Pneuma.Core.Crawling.Crawlers.Confluence
{
    using System.Text.Json.Serialization;

    /// <summary>A file attached to a Confluence page.</summary>
    public class ConfluenceAttachment
    {
        #region Public-Members

        /// <summary>Id.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>File name.</summary>
        public string? Title { get; set; } = null;

        /// <summary>Status.</summary>
        public string? Status { get; set; } = null;

        /// <summary>The page it is attached to, or null when it is attached to something else.</summary>
        public string? PageId { get; set; } = null;

        /// <summary>Media type.</summary>
        public string? MediaType { get; set; } = null;

        /// <summary>Size in bytes.</summary>
        public long FileSize { get; set; } = 0;

        /// <summary>Download address, relative to the base.</summary>
        public string? DownloadLink { get; set; } = null;

        /// <summary>The file in the browser, relative to the base.</summary>
        public string? WebuiLink { get; set; } = null;

        /// <summary>Current version.</summary>
        public ConfluenceVersion? Version { get; set; } = null;

        /// <summary>Links.</summary>
        [JsonPropertyName("_links")]
        public ConfluenceLinks? Links { get; set; } = null;

        #endregion
    }
}
