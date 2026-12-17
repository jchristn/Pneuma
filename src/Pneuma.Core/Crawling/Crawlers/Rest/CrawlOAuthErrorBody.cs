namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System.Text.Json.Serialization;

    /// <summary>An OAuth 2.0 token endpoint's error answer.</summary>
    public class CrawlOAuthErrorBody
    {
        #region Public-Members

        /// <summary>Error code, for example "invalid_client".</summary>
        public string? Error { get; set; } = null;

        /// <summary>What went wrong.</summary>
        [JsonPropertyName("error_description")]
        public string? ErrorDescription { get; set; } = null;

        #endregion
    }
}
