namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    using System.Text.Json.Serialization;

    /// <summary>Claims of a client assertion JWT.</summary>
    public class EntraAssertionClaims
    {
        #region Public-Members

        /// <summary>The token endpoint.</summary>
        [JsonPropertyName("aud")]
        public string Audience { get; set; } = string.Empty;

        /// <summary>The application's client id.</summary>
        [JsonPropertyName("iss")]
        public string Issuer { get; set; } = string.Empty;

        /// <summary>The application's client id.</summary>
        [JsonPropertyName("sub")]
        public string Subject { get; set; } = string.Empty;

        /// <summary>A unique id, so an assertion cannot be replayed.</summary>
        [JsonPropertyName("jti")]
        public string Id { get; set; } = string.Empty;

        /// <summary>Start of validity, in Unix seconds.</summary>
        [JsonPropertyName("nbf")]
        public long NotBefore { get; set; } = 0;

        /// <summary>End of validity, in Unix seconds.</summary>
        [JsonPropertyName("exp")]
        public long Expires { get; set; } = 0;

        /// <summary>When it was issued, in Unix seconds.</summary>
        [JsonPropertyName("iat")]
        public long IssuedAt { get; set; } = 0;

        #endregion
    }
}
