namespace Pneuma.Core.Crawling.Crawlers.ServiceNow
{
    using System.Text.Json.Serialization;

    /// <summary>A field of a ServiceNow record.</summary>
    public class ServiceNowValue
    {
        #region Public-Members

        /// <summary>Stored value; the sys_id for a reference, UTC for a time.</summary>
        public string? Value { get; set; } = null;

        /// <summary>Value as shown to people.</summary>
        [JsonPropertyName("display_value")]
        public string? DisplayValue { get; set; } = null;

        #endregion
    }
}
