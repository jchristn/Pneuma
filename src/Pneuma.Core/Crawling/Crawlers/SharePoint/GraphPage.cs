namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    /// <summary>One page of a Microsoft Graph collection.</summary>
    public class GraphPage<T>
    {
        #region Public-Members

        /// <summary>The items.</summary>
        public List<T> Value { get; set; } = new List<T>();

        /// <summary>The next page, or null on the last one.</summary>
        [JsonPropertyName("@odata.nextLink")]
        public string? NextLink { get; set; } = null;

        /// <summary>Where the next delta query starts, on the last page of a delta query.</summary>
        [JsonPropertyName("@odata.deltaLink")]
        public string? DeltaLink { get; set; } = null;

        #endregion
    }
}
