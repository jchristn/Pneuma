namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System.Text.Json.Serialization;

    /// <summary>An OAuth 2.0 token endpoint's answer.</summary>
    public class OAuthTokenResponse
    {
        #region Public-Members

        /// <summary>The access token.</summary>
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; } = null;

        /// <summary>Seconds until the token expires.</summary>
        [JsonPropertyName("expires_in")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int ExpiresIn { get; set; } = 0;

        #endregion
    }
}
