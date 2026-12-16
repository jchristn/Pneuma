namespace Pneuma.Sdk.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>The kind of graph element a curation edit or suppression applies to.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum GraphEntityKindEnum
    {
        /// <summary>A node.</summary>
        Node,
        /// <summary>An edge.</summary>
        Edge
    }
}
