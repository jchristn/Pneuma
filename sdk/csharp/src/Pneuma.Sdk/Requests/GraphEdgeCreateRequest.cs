namespace Pneuma.Sdk.Requests
{
    using System;
    using System.Collections.Generic;

    /// <summary>Request to create a curated knowledge-graph edge.</summary>
    public class GraphEdgeCreateRequest
    {
        /// <summary>Source node identifier.</summary>
        public string FromNodeId { get; set; } = string.Empty;

        /// <summary>Target node identifier.</summary>
        public string ToNodeId { get; set; } = string.Empty;

        /// <summary>Edge type (a relationship label from the subject's ontology).</summary>
        public string EdgeType { get; set; } = string.Empty;

        /// <summary>Optional confidence, 0 to 1.</summary>
        public double? Confidence
        {
            get
            {
                return _Confidence;
            }
            set
            {
                _Confidence = value.HasValue ? Math.Clamp(value.Value, 0.0, 1.0) : null;
            }
        }

        /// <summary>When the relationship began: <c>YYYY</c>, <c>YYYY-MM</c>, or <c>YYYY-MM-DD</c>. Null leaves it open.</summary>
        public string? ValidFrom { get; set; } = null;

        /// <summary>When the relationship ended (inclusive, same format). Null leaves it open.</summary>
        public string? ValidTo { get; set; } = null;

        /// <summary>Tags to apply. Reserved tag keys are rejected with 400.</summary>
        public Dictionary<string, string>? Tags { get; set; } = null;

        /// <summary>Free-text reason recorded on the graph edit.</summary>
        public string? Reason { get; set; } = null;

        private double? _Confidence = null;
    }
}
