namespace Pneuma.Core.Crawling.Crawlers.Confluence
{
    using System.Text.Json.Serialization;

    /// <summary>Links on a Confluence answer.</summary>
    public class ConfluenceLinks
    {
        #region Public-Members

        /// <summary>The next page, relative to the site.</summary>
        public string? Next { get; set; } = null;

        /// <summary>The site, ending in /wiki.</summary>
        public string? Base { get; set; } = null;

        /// <summary>The item in the browser, relative to the base.</summary>
        [JsonPropertyName("webui")]
        public string? WebUi { get; set; } = null;

        #endregion
    }
}
