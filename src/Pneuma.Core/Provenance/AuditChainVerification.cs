namespace Pneuma.Core.Provenance
{
    using System;

    /// <summary>The result of walking the audit hash chain.</summary>
    public class AuditChainVerification
    {
        #region Public-Members

        /// <summary>True when every sealed record checked matches its hash and links to the one before it.</summary>
        public bool Valid { get; set; } = true;

        /// <summary>Number of sealed records checked.</summary>
        public long Checked { get; set; } = 0;

        /// <summary>Sequence of the first record checked (null when nothing is sealed).</summary>
        public long? FirstSequence { get; set; } = null;

        /// <summary>Sequence of the last record checked.</summary>
        public long? LastSequence { get; set; } = null;

        /// <summary>
        /// The previous hash carried by the first record checked: 64 zeros at the start of the chain, or the hash of a record
        /// retention pruning removed.
        /// </summary>
        public string? AnchorHash { get; set; } = null;

        /// <summary>Sequence of the first record whose hash or link does not match (null when valid).</summary>
        public long? BrokenAtSequence { get; set; } = null;

        /// <summary>What did not match, in words (null when valid).</summary>
        public string? Reason { get; set; } = null;

        /// <summary>Records written but not sealed yet; they are covered once the sealer runs.</summary>
        public long UnsealedCount { get; set; } = 0;

        /// <summary>True when the walk stopped at the record limit before the end of the chain.</summary>
        public bool Truncated { get; set; } = false;

        /// <summary>When the verification ran.</summary>
        public DateTime VerifiedUtc { get; set; } = DateTime.UtcNow;

        #endregion
    }
}
