namespace Pneuma.Core.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>What a graph curation edit did to its element.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum GraphEditOperationEnum
    {
        /// <summary>The element was created.</summary>
        Create,
        /// <summary>The element was changed.</summary>
        Update,
        /// <summary>The element was deleted.</summary>
        Delete
    }
}
