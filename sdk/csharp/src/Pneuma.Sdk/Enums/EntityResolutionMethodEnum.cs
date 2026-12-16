namespace Pneuma.Sdk.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>How an entity-resolution candidate was matched to an existing node.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum EntityResolutionMethodEnum
    {
        /// <summary>Matched on an exact alias or canonical name.</summary>
        Alias,
        /// <summary>Matched on name similarity.</summary>
        Similarity,
        /// <summary>Matched by a model judgment.</summary>
        Model,
        /// <summary>Matched by a curator.</summary>
        Manual
    }
}
