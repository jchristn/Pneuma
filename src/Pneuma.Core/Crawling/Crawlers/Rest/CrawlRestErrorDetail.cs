namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    /// <summary>The error object of a Microsoft Graph or ServiceNow error answer.</summary>
    public class CrawlRestErrorDetail
    {
        #region Public-Members

        /// <summary>Error code (Graph).</summary>
        public string? Code { get; set; } = null;

        /// <summary>What went wrong.</summary>
        public string? Message { get; set; } = null;

        /// <summary>More about it (ServiceNow).</summary>
        public string? Detail { get; set; } = null;

        #endregion
    }
}
