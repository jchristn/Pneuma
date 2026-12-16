namespace Pneuma.Core.Provenance
{
    using System;
    using Pneuma.Core.Enums;

    /// <summary>The outcome of re-hashing one ingested source.</summary>
    public class SourceVerificationResult
    {
        #region Public-Members

        /// <summary>The ingestion job that ingested the source.</summary>
        public string JobId { get; set; } = String.Empty;

        /// <summary>The content link the job ingested.</summary>
        public string LinkId { get; set; } = String.Empty;

        /// <summary>The source URL (or inline content reference) as ingested.</summary>
        public string SourceUrl { get; set; } = String.Empty;

        /// <summary>The graph Source node for the job (null when not found).</summary>
        public string? SourceNodeId { get; set; } = null;

        /// <summary>SHA-256 recorded on the job at ingestion.</summary>
        public string? RecordedSha256 { get; set; } = null;

        /// <summary>SHA-256 recorded on the graph Source node.</summary>
        public string? GraphSha256 { get; set; } = null;

        /// <summary>SHA-256 of the stored source copy, computed now.</summary>
        public string? ActualSha256 { get; set; } = null;

        /// <summary>The outcome.</summary>
        public ProvenanceStatusEnum Status { get; set; } = ProvenanceStatusEnum.NotRecorded;

        #endregion
    }
}
