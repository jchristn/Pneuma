namespace Pneuma.Core.Graph.Curation
{
    using System;
    using System.Collections.Generic;

    /// <summary>A request to add a relationship between two nodes of the same subject.</summary>
    public class GraphEdgeCreateRequest
    {
        #region Public-Members

        /// <summary>Source node identifier.</summary>
        public string FromNodeId { get; set; } = String.Empty;

        /// <summary>Target node identifier.</summary>
        public string ToNodeId { get; set; } = String.Empty;

        /// <summary>Relationship type, such as CREATED_BY.</summary>
        public string EdgeType { get; set; } = String.Empty;

        /// <summary>Confidence from 0 to 1; defaults to 1.</summary>
        public double? Confidence { get; set; } = null;

        /// <summary>When the relationship became true: <c>YYYY</c>, <c>YYYY-MM</c>, or <c>YYYY-MM-DD</c>. Null leaves it open.</summary>
        public string? ValidFrom { get; set; } = null;

        /// <summary>When the relationship stopped being true (inclusive, same format). Null leaves it open.</summary>
        public string? ValidTo { get; set; } = null;

        /// <summary>Optional tags; reserved keys are refused.</summary>
        public Dictionary<string, string>? Tags { get; set; } = null;

        /// <summary>Why the relationship is being added.</summary>
        public string? Reason { get; set; } = null;

        #endregion
    }
}
