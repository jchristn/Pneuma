namespace Pneuma.Sdk.Responses
{
    using System;
    using Pneuma.Sdk.Enums;

    /// <summary>The verification outcome for one ingested source.</summary>
    public class ProvenanceVerifyItem
    {
        /// <summary>Ingestion job identifier.</summary>
        public string JobId { get; set; } = string.Empty;

        /// <summary>Subject link identifier.</summary>
        public string? LinkId { get; set; } = null;

        /// <summary>Source URL.</summary>
        public string? SourceUrl { get; set; } = null;

        /// <summary>Graph Source node identifier.</summary>
        public string? SourceNodeId { get; set; } = null;

        /// <summary>SHA-256 recorded on the ingestion job.</summary>
        public string? RecordedSha256 { get; set; } = null;

        /// <summary>SHA-256 recorded on the graph Source node.</summary>
        public string? GraphSha256 { get; set; } = null;

        /// <summary>SHA-256 of the stored source blob, computed now.</summary>
        public string? ActualSha256 { get; set; } = null;

        /// <summary>Verification status.</summary>
        public ProvenanceStatusEnum Status { get; set; } = ProvenanceStatusEnum.NotRecorded;
    }
}
