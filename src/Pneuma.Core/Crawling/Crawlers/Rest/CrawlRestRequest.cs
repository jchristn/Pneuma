namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;
    using System.Collections.Generic;
    using System.Net.Http;

    /// <summary>One call to a REST API, described so it can be sent again on a retry.</summary>
    public class CrawlRestRequest
    {
        #region Public-Members

        /// <summary>HTTP method. Default GET.</summary>
        public HttpMethod Method { get; set; } = HttpMethod.Get;

        /// <summary>Absolute URL.</summary>
        public string Url { get; set; } = String.Empty;

        /// <summary>Credentials, or null to send none (a pre-authorized download URL must not receive them).</summary>
        public ICrawlCredentials? Credentials { get; set; } = null;

        /// <summary>Form fields sent as the body, or null for no body.</summary>
        public Dictionary<string, string>? Form { get; set; } = null;

        /// <summary>JSON body, or null for none.</summary>
        public string? JsonBody { get; set; } = null;

        /// <summary>Accept header. Default application/json.</summary>
        public string Accept { get; set; } = "application/json";

        #endregion
    }
}
