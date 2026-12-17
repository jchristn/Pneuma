namespace Pneuma.Core.Crawling.Crawlers.Confluence
{
    using System.Collections.Generic;

    /// <summary>A request for accounts by id.</summary>
    public class ConfluenceUserQuery
    {
        #region Public-Members

        /// <summary>Account ids.</summary>
        public List<string> AccountIds { get; set; } = new List<string>();

        #endregion
    }
}
