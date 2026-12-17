namespace Pneuma.Core.Crawling.Crawlers.Confluence
{
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    /// <summary>A page of results from the Confluence v2 API.</summary>
    /// <typeparam name="T">Item type.</typeparam>
    public class ConfluenceResults<T>
    {
        #region Public-Members

        /// <summary>Items on this page.</summary>
        public List<T> Results { get; set; } = new List<T>();

        /// <summary>Links, including the next page.</summary>
        [JsonPropertyName("_links")]
        public ConfluenceLinks? Links { get; set; } = null;

        #endregion
    }
}
