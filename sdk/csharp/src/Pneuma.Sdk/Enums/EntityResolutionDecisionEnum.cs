namespace Pneuma.Sdk.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>The outcome of an entity-resolution decision.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum EntityResolutionDecisionEnum
    {
        /// <summary>The candidate was merged into the matched node.</summary>
        Merged,
        /// <summary>The candidate was kept as a distinct node.</summary>
        Distinct,
        /// <summary>The candidate awaits a curator decision in the review queue.</summary>
        Review
    }
}
