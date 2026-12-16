namespace Pneuma.Core.Graph.Curation
{
    using System.Collections.Generic;

    /// <summary>A request to change a relationship. Omitted (null) fields keep their current value.</summary>
    public class GraphEdgeUpdateRequest
    {
        #region Public-Members

        /// <summary>New relationship type.</summary>
        public string? EdgeType { get; set; } = null;

        /// <summary>New confidence from 0 to 1 (also sets the weight).</summary>
        public double? Confidence { get; set; } = null;

        /// <summary>New start of the valid period (<c>YYYY</c>, <c>YYYY-MM</c>, or <c>YYYY-MM-DD</c>); an empty string clears it.</summary>
        public string? ValidFrom { get; set; } = null;

        /// <summary>New end of the valid period (inclusive, same format); an empty string clears it.</summary>
        public string? ValidTo { get; set; } = null;

        /// <summary>New tags, replacing all non-reserved tags; reserved keys are refused.</summary>
        public Dictionary<string, string>? Tags { get; set; } = null;

        /// <summary>Why the relationship is being changed.</summary>
        public string? Reason { get; set; } = null;

        #endregion
    }
}
