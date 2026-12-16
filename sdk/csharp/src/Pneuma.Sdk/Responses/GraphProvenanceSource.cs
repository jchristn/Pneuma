namespace Pneuma.Sdk.Responses
{
    using System;

    /// <summary>A source a knowledge-graph node was extracted from.</summary>
    public class GraphProvenanceSource
    {
        /// <summary>Source node identifier.</summary>
        public string NodeId { get; set; } = string.Empty;

        /// <summary>Source name.</summary>
        public string? Name { get; set; } = null;

        /// <summary>Source URL.</summary>
        public string? Url { get; set; } = null;

        /// <summary>Subject link identifier.</summary>
        public string? LinkId { get; set; } = null;

        /// <summary>Ingestion job identifier.</summary>
        public string? JobId { get; set; } = null;

        /// <summary>SHA-256 of the source content recorded at ingestion.</summary>
        public string? Sha256 { get; set; } = null;
    }
}
