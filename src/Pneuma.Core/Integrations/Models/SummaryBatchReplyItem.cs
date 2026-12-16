namespace Pneuma.Core.Integrations.Models
{
    using System.Text.Json.Serialization;

    /// <summary>One entry of a model's reply to a batched summarization request: <c>{"n": 1, "summary": "..."}</c>.</summary>
    public class SummaryBatchReplyItem
    {
        #region Public-Members

        /// <summary>The number of the text the summary is for, as given in the request (from 1); null when missing.</summary>
        [JsonPropertyName("n")]
        public int? N { get; set; } = null;

        /// <summary>The summary; null when missing.</summary>
        [JsonPropertyName("summary")]
        public string? Summary { get; set; } = null;

        #endregion
    }
}
