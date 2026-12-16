namespace Pneuma.Sdk.Requests
{
    using System;
    using System.Collections.Generic;

    /// <summary>Request to update a knowledge-graph edge. Omitted (null) fields keep their value.</summary>
    public class GraphEdgeUpdateRequest
    {
        /// <summary>New edge type, or null to keep it.</summary>
        public string? EdgeType { get; set; } = null;

        /// <summary>New confidence (0 to 1), or null to keep it.</summary>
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

        /// <summary>New start of the valid period (<c>YYYY</c>, <c>YYYY-MM</c>, or <c>YYYY-MM-DD</c>). Null keeps it; an empty string clears it.</summary>
        public string? ValidFrom { get; set; } = null;

        /// <summary>New end of the valid period (inclusive, same format). Null keeps it; an empty string clears it.</summary>
        public string? ValidTo { get; set; } = null;

        /// <summary>Replacement non-reserved tags, or null to keep them.</summary>
        public Dictionary<string, string>? Tags { get; set; } = null;

        /// <summary>Free-text reason recorded on the graph edit.</summary>
        public string? Reason { get; set; } = null;

        private double? _Confidence = null;
    }
}
