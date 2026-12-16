namespace Pneuma.Core.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>The outcome of re-hashing one ingested source against its recorded hashes.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum ProvenanceStatusEnum
    {
        /// <summary>The stored copy, the job record, and the graph Source node all carry the same SHA-256.</summary>
        Match,
        /// <summary>At least one of the hashes differs from the others.</summary>
        Mismatch,
        /// <summary>The stored source copy is missing, so it cannot be re-hashed.</summary>
        MissingBlob,
        /// <summary>The graph Source node for the job is missing or carries no hash.</summary>
        MissingNode,
        /// <summary>No hash was recorded for the job (it was ingested before hashes were recorded).</summary>
        NotRecorded
    }
}
