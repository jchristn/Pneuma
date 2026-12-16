namespace Pneuma.Sdk.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>The operation a graph curation edit performed.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum GraphEditOperationEnum
    {
        /// <summary>The element was created.</summary>
        Create,
        /// <summary>The element was updated.</summary>
        Update,
        /// <summary>The element was deleted.</summary>
        Delete,
        /// <summary>The node was merged into another node.</summary>
        Merge
    }
}
