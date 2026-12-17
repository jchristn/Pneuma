namespace Pneuma.Core.Crawling.Crawlers.Rest
{
    using System;

    /// <summary>An access token and when to stop using it.</summary>
    public class CachedCrawlToken
    {
        #region Public-Members

        /// <summary>The access token.</summary>
        public string AccessToken { get; set; } = String.Empty;

        /// <summary>When to obtain another one (shortly before it expires).</summary>
        public DateTime RefreshUtc { get; set; } = DateTime.MinValue;

        #endregion
    }
}
