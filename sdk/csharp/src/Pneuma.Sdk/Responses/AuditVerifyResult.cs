namespace Pneuma.Sdk.Responses
{
    using System;

    /// <summary>The result of verifying the tamper-evident audit hash chain.</summary>
    public class AuditVerifyResult
    {
        /// <summary>True when every checked record links to its predecessor and its hash recomputes.</summary>
        public bool Valid { get; set; } = true;

        /// <summary>Number of records checked.</summary>
        public long Checked { get; set; } = 0;

        /// <summary>Sequence of the first record checked.</summary>
        public long? FirstSequence { get; set; } = null;

        /// <summary>Sequence of the last record checked.</summary>
        public long? LastSequence { get; set; } = null;

        /// <summary>Hash of the last verified record, usable as an external anchor.</summary>
        public string? AnchorHash { get; set; } = null;

        /// <summary>Sequence of the first record that failed verification, when the chain is broken.</summary>
        public long? BrokenAtSequence { get; set; } = null;

        /// <summary>Why verification failed, when it did.</summary>
        public string? Reason { get; set; } = null;

        /// <summary>Number of records not yet sealed into the chain.</summary>
        public long UnsealedCount { get; set; } = 0;
    }
}
