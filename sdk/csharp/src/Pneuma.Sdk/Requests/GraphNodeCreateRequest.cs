namespace Pneuma.Sdk.Requests
{
    using System;
    using System.Collections.Generic;

    /// <summary>Request to create a curated knowledge-graph node.</summary>
    public class GraphNodeCreateRequest
    {
        /// <summary>Subject identifier the node belongs to.</summary>
        public string SubjectId { get; set; } = string.Empty;

        /// <summary>Node type (a label from the subject's ontology).</summary>
        public string NodeType { get; set; } = string.Empty;

        /// <summary>Display name.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Canonical name used for entity resolution; derived from the name when omitted.</summary>
        public string? CanonicalName { get; set; } = null;

        /// <summary>Free-text content.</summary>
        public string? Content { get; set; } = null;

        /// <summary>Labels to apply.</summary>
        public List<string>? Labels { get; set; } = null;

        /// <summary>Tags to apply. Reserved tag keys are rejected with 400.</summary>
        public Dictionary<string, string>? Tags { get; set; } = null;

        /// <summary>Free-text reason recorded on the graph edit.</summary>
        public string? Reason { get; set; } = null;
    }
}
