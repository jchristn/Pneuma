namespace Pneuma.Core.Crawling
{
    using System;
    using System.Collections.Generic;
    using Pneuma.Core.Models;

    /// <summary>A source's listing with what the delta planner compares it to.</summary>
    public class CrawlSourceListing
    {
        #region Public-Members

        /// <summary>What the crawler listed.</summary>
        public CrawlListing Listing { get; set; } = new CrawlListing();

        /// <summary>The objects the plan tracks.</summary>
        public List<CrawlObject> Baseline { get; set; } = new List<CrawlObject>();

        /// <summary>
        /// The plan's links by id, for telling that an unchanged object was renamed or moved. Empty for crawlers whose
        /// keys change when an object is renamed.
        /// </summary>
        public Dictionary<string, SubjectLink> Links { get; set; } = new Dictionary<string, SubjectLink>(StringComparer.Ordinal);

        /// <summary>Changes to the plan's stored state (null removes a name), or null when the crawler keeps none.</summary>
        public Dictionary<string, string?>? StateChanges { get; set; } = null;

        #endregion
    }
}
