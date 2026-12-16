namespace Pneuma.Core.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>How an entity resolution outcome was reached.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum EntityResolutionMethodEnum
    {
        /// <summary>The candidate's normalized name matched an alias of an existing node.</summary>
        Alias,
        /// <summary>The candidate's name was similar enough to an existing node's name.</summary>
        Similarity,
        /// <summary>The subject's model judged the pair.</summary>
        Model,
        /// <summary>A person decided.</summary>
        Manual
    }
}
