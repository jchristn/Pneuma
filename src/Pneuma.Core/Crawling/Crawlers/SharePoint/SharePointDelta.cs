namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    using System;
    using System.Collections.Generic;

    /// <summary>What a delta query on one library returned: each item once, as last reported.</summary>
    public class SharePointDelta
    {
        #region Public-Members

        /// <summary>Items by id.</summary>
        public Dictionary<string, GraphItem> Items { get; set; } = new Dictionary<string, GraphItem>(StringComparer.Ordinal);

        /// <summary>Where the next run starts.</summary>
        public string DeltaLink { get; set; } = String.Empty;

        /// <summary>True when the library was enumerated from the beginning.</summary>
        public bool IsFull { get; set; } = false;

        #endregion
    }
}
