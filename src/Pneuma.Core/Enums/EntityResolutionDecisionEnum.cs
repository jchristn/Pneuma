namespace Pneuma.Core.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>The outcome of entity resolution for an extracted entity and an existing node.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum EntityResolutionDecisionEnum
    {
        /// <summary>The two are the same entity; the candidate was resolved to (or merged into) the existing node.</summary>
        Merged,
        /// <summary>The two are different entities; the pair is never suggested again.</summary>
        Distinct,
        /// <summary>Undecided; a new node was created and the pair waits for a person.</summary>
        Review
    }
}
