namespace Pneuma.Core.Provenance
{
    using System;
    using System.Collections.Generic;

    /// <summary>One page of source verification results for a subject.</summary>
    public class SourceVerificationReport
    {
        #region Public-Members

        /// <summary>The subject verified.</summary>
        public string SubjectId { get; set; } = String.Empty;

        /// <summary>Sources checked on this page.</summary>
        public int Checked { get; set; } = 0;

        /// <summary>Sources whose three hashes agree.</summary>
        public int Matched { get; set; } = 0;

        /// <summary>Sources with a differing hash.</summary>
        public int Mismatched { get; set; } = 0;

        /// <summary>Sources whose stored copy or graph Source node is missing.</summary>
        public int Missing { get; set; } = 0;

        /// <summary>Sources ingested before hashes were recorded.</summary>
        public int NotRecorded { get; set; } = 0;

        /// <summary>Completed jobs skipped before this page.</summary>
        public int Skip { get; set; } = 0;

        /// <summary>Page size requested.</summary>
        public int MaxResults { get; set; } = 50;

        /// <summary>Completed jobs for the subject in all.</summary>
        public long TotalRecords { get; set; } = 0;

        /// <summary>True when this page reaches the last job.</summary>
        public bool EndOfResults { get; set; } = true;

        /// <summary>Per-source results, newest job first.</summary>
        public List<SourceVerificationResult> Results { get; set; } = new List<SourceVerificationResult>();

        #endregion
    }
}
