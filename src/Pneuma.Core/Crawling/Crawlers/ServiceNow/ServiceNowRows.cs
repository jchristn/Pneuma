namespace Pneuma.Core.Crawling.Crawlers.ServiceNow
{
    using System.Collections.Generic;

    /// <summary>Records from the Table API with plain values.</summary>
    public class ServiceNowRows
    {
        #region Public-Members

        /// <summary>The records: field name to value.</summary>
        public List<Dictionary<string, string?>> Result { get; set; } = new List<Dictionary<string, string?>>();

        #endregion
    }
}
