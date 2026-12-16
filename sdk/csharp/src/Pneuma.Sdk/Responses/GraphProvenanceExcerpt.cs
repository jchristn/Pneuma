namespace Pneuma.Sdk.Responses
{
    using System;

    /// <summary>A source cell that mentions a knowledge-graph node's name.</summary>
    public class GraphProvenanceExcerpt
    {
        /// <summary>Cell node identifier.</summary>
        public string NodeId { get; set; } = string.Empty;

        /// <summary>Identifier of the source node the cell belongs to.</summary>
        public string? SourceNodeId { get; set; } = null;

        /// <summary>Excerpt text.</summary>
        public string Text { get; set; } = string.Empty;
    }
}
