namespace Pneuma.Sdk.Responses
{
    using System;
    using System.Collections.Generic;

    /// <summary>The result of verifying a page of a subject's ingested sources against their recorded hashes.</summary>
    public class ProvenanceVerifyResult
    {
        /// <summary>Subject identifier.</summary>
        public string SubjectId { get; set; } = string.Empty;

        /// <summary>Number of sources checked on this page.</summary>
        public int Checked { get; set; } = 0;

        /// <summary>Number of sources that matched.</summary>
        public int Matched { get; set; } = 0;

        /// <summary>Number of sources whose hashes disagree.</summary>
        public int Mismatched { get; set; } = 0;

        /// <summary>Number of sources whose blob or graph node is missing.</summary>
        public int Missing { get; set; } = 0;

        /// <summary>Number of sources with no recorded hash.</summary>
        public int NotRecorded { get; set; } = 0;

        /// <summary>Number of jobs skipped before this page.</summary>
        public int Skip { get; set; } = 0;

        /// <summary>Page size requested.</summary>
        public int MaxResults { get; set; } = 50;

        /// <summary>True when this page is the last.</summary>
        public bool EndOfResults { get; set; } = true;

        /// <summary>Per-source results, newest first.</summary>
        public List<ProvenanceVerifyItem> Results { get; set; } = new List<ProvenanceVerifyItem>();
    }
}
