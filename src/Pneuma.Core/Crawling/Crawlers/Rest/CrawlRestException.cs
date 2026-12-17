namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;
    using System.Net;
    using System.Net.Http;

    /// <summary>A REST API answered with an error. The message names the URL without its query, and the service's own reason.</summary>
    public class CrawlRestException : HttpRequestException
    {
        #region Public-Members

        /// <summary>The service's error code (for example "accessDenied"), or null.</summary>
        public string? ErrorCode { get; }

        /// <summary>The response's Location header, or null.</summary>
        public string? Location { get; }

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate.</summary>
        /// <param name="message">What failed and why.</param>
        /// <param name="statusCode">HTTP status.</param>
        /// <param name="errorCode">The service's error code, or null.</param>
        /// <param name="location">The response's Location header, or null.</param>
        public CrawlRestException(string message, int statusCode, string? errorCode, string? location)
            : base(message, null, (HttpStatusCode)statusCode)
        {
            ErrorCode = errorCode;
            Location = location;
        }

        #endregion
    }
}
