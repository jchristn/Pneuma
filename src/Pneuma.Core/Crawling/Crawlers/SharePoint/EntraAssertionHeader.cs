namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    using System.Text.Json.Serialization;

    /// <summary>Header of a client assertion JWT.</summary>
    public class EntraAssertionHeader
    {
        #region Public-Members

        /// <summary>Signing algorithm.</summary>
        [JsonPropertyName("alg")]
        public string Algorithm { get; set; } = "PS256";

        /// <summary>Token type.</summary>
        [JsonPropertyName("typ")]
        public string Type { get; set; } = "JWT";

        /// <summary>Base64url SHA-256 of the certificate.</summary>
        [JsonPropertyName("x5t#S256")]
        public string Thumbprint { get; set; } = string.Empty;

        #endregion
    }
}
