namespace Pneuma.Core.Crawling.Crawlers.ServiceNow
{
    using System.Collections.Generic;

    /// <summary>One record from the Table API with both values of each field.</summary>
    public class ServiceNowRecord
    {
        #region Public-Members

        /// <summary>Field name to value.</summary>
        public Dictionary<string, ServiceNowValue> Result { get; set; } = new Dictionary<string, ServiceNowValue>();

        #endregion
    }
}
