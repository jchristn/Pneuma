namespace Pneuma.Sdk.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>The outcome of verifying one ingested source against its recorded hash.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum ProvenanceStatusEnum
    {
        /// <summary>The stored source, the graph Source node, and the recorded hash agree.</summary>
        Match,
        /// <summary>The hashes disagree.</summary>
        Mismatch,
        /// <summary>The stored source blob is missing.</summary>
        MissingBlob,
        /// <summary>The graph Source node is missing.</summary>
        MissingNode,
        /// <summary>No hash was recorded when the source was ingested.</summary>
        NotRecorded
    }
}
