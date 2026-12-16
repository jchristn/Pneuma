namespace Pneuma.Core.Ingestion.Models
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json.Serialization;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Helpers;

    /// <summary>
    /// A unit of ingestion work moving a single artifact through the pipeline stages.
    /// </summary>
    public class IngestionJob
    {
        #region Public-Members

        /// <summary>Job identifier (prefix "job_").</summary>
        public string Id
        {
            get { return _Id; }
            set { if (String.IsNullOrWhiteSpace(value)) throw new ArgumentNullException(nameof(Id)); _Id = value; }
        }

        /// <summary>Owning tenant identifier.</summary>
        public string TenantId
        {
            get { return _TenantId; }
            set { if (String.IsNullOrWhiteSpace(value)) throw new ArgumentNullException(nameof(TenantId)); _TenantId = value; }
        }

        /// <summary>Subject identifier.</summary>
        public string SubjectId
        {
            get { return _SubjectId; }
            set { if (String.IsNullOrWhiteSpace(value)) throw new ArgumentNullException(nameof(SubjectId)); _SubjectId = value; }
        }

        /// <summary>Originating link identifier.</summary>
        public string LinkId
        {
            get { return _LinkId; }
            set { if (String.IsNullOrWhiteSpace(value)) throw new ArgumentNullException(nameof(LinkId)); _LinkId = value; }
        }

        /// <summary>The source URL being ingested.</summary>
        public string SourceUrl { get; set; } = String.Empty;

        /// <summary>
        /// Operator-supplied labels carried from the originating link. Stamped onto every chunk this job
        /// produces (as filterable retrieval labels) and onto the link's source graph node.
        /// </summary>
        public List<string> Labels { get; set; } = new List<string>();

        /// <summary>
        /// Operator-supplied key/value tags carried from the originating link. Stamped onto every chunk this
        /// job produces (as filterable retrieval tags) and onto the link's source graph node.
        /// </summary>
        public Dictionary<string, string> Tags { get; set; } = new Dictionary<string, string>();

        /// <summary>Overall job status.</summary>
        public IngestionStatusEnum Status { get; set; } = IngestionStatusEnum.Queued;

        /// <summary>What created the job. Set at creation and never changed.</summary>
        public IngestionTriggerEnum Trigger { get; set; } = IngestionTriggerEnum.Submit;

        /// <summary>Current (or failed) pipeline stage.</summary>
        public IngestionStageEnum Stage { get; set; } = IngestionStageEnum.Pending;

        /// <summary>Number of processing attempts.</summary>
        public int AttemptCount
        {
            get { return _AttemptCount; }
            set { _AttemptCount = value < 0 ? 0 : value; }
        }

        /// <summary>Last error message, if failed.</summary>
        public string? Error { get; set; } = null;

        /// <summary>Why the job failed, or null when it has not failed.</summary>
        public IngestionFailureCategoryEnum? FailureCategory { get; set; } = null;

        /// <summary>
        /// Warnings describing work the job dropped but completed without (a failed classification batch, a failed
        /// summary, a cell node that could not be created). Empty for a complete ingest.
        /// </summary>
        public List<string> Warnings { get; set; } = new List<string>();

        /// <summary>Counts of what each stage received and produced.</summary>
        public IngestionCompleteness Completeness
        {
            get { return _Completeness; }
            set { _Completeness = value ?? new IngestionCompleteness(); }
        }

        /// <summary>
        /// Transient (not persisted): set when the pipeline has already recorded this job's terminal failure
        /// event in place — e.g. by resolving a contended stage's queued entry to Failed — so the failure
        /// handler updates job/link status and metrics without inserting a duplicate event. Reset per use.
        /// </summary>
        [JsonIgnore]
        public bool StageFailureRecorded { get; set; } = false;

        /// <summary>Detected document type from DocumentAtom.</summary>
        public string? DocumentType { get; set; } = null;

        /// <summary>BLOB storage key of the persisted raw artifact.</summary>
        public string? BlobKey { get; set; } = null;

        /// <summary>SHA-256 (lowercase hex) of the source bytes as ingested; null for jobs ingested before v0.2.0.</summary>
        public string? SourceSha256 { get; set; } = null;

        /// <summary>Chosen embedding endpoint identifier; null to resolve server-side.</summary>
        public string? EmbeddingEndpointId { get; set; } = null;

        /// <summary>Chosen completion endpoint identifier; null to resolve server-side.</summary>
        public string? CompletionEndpointId { get; set; } = null;

        /// <summary>RecallDB collection identifier the ingested chunks are stored in and searched from.</summary>
        public string? CollectionId { get; set; } = null;

        /// <summary>Graph node identifiers created or updated during merge.</summary>
        public List<string> GraphNodeIds { get; set; } = new List<string>();

        /// <summary>UTC time processing started, if started.</summary>
        public DateTime? StartedUtc { get; set; } = null;

        /// <summary>UTC time processing completed or failed, if finished.</summary>
        public DateTime? CompletedUtc { get; set; } = null;

        /// <summary>
        /// Background cascade-deletion state. <see cref="JobDeletionStatusEnum.None"/> for a live job; set to
        /// <see cref="JobDeletionStatusEnum.Pending"/> when the operator requests deletion, then advanced by the
        /// background job-deletion worker.
        /// </summary>
        public JobDeletionStatusEnum DeletionStatus { get; set; } = JobDeletionStatusEnum.None;

        /// <summary>UTC creation timestamp.</summary>
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        /// <summary>UTC last-update timestamp.</summary>
        public DateTime LastUpdateUtc { get; set; } = DateTime.UtcNow;

        #endregion

        #region Private-Members

        private string _Id = IdGenerator.GenerateJobId();
        private string _TenantId = String.Empty;
        private string _SubjectId = String.Empty;
        private string _LinkId = String.Empty;
        private int _AttemptCount = 0;
        private IngestionCompleteness _Completeness = new IngestionCompleteness();

        #endregion
    }
}
