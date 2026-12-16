namespace Pneuma.Core.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>The kind of knowledge-graph element a curation edit or suppression refers to.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum GraphEntityKindEnum
    {
        /// <summary>A graph node.</summary>
        Node,
        /// <summary>A graph edge (relationship).</summary>
        Edge
    }
}
