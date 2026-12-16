namespace Pneuma.Core.Graph
{
    using System;

    /// <summary>A source a node was extracted from.</summary>
    public class GraphProvenanceSource
    {
        #region Public-Members

        /// <summary>The Source node.</summary>
        public string NodeId { get; set; } = String.Empty;

        /// <summary>The Source node's name (normally the source URL or file name).</summary>
        public string Name { get; set; } = String.Empty;

        /// <summary>The source URL as ingested (null when unknown).</summary>
        public string? Url { get; set; } = null;

        /// <summary>The content link (null when unknown).</summary>
        public string? LinkId { get; set; } = null;

        /// <summary>The ingestion job that created the Source node.</summary>
        public string? JobId { get; set; } = null;

        /// <summary>SHA-256 of the source bytes as ingested (null for sources ingested before v0.2.0).</summary>
        public string? Sha256 { get; set; } = null;

        #endregion
    }
}
