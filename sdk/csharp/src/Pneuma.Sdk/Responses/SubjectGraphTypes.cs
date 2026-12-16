namespace Pneuma.Sdk.Responses
{
    using System;
    using System.Collections.Generic;

    /// <summary>The node types present in a subject's graph, with counts.</summary>
    public class SubjectGraphTypes
    {
        /// <summary>Subject identifier.</summary>
        public string SubjectId { get; set; } = string.Empty;

        /// <summary>Node types and counts.</summary>
        public List<GraphNodeTypeCount> NodeTypes { get; set; } = new List<GraphNodeTypeCount>();

        /// <summary>True when the counts were taken over a bounded node set and may be incomplete.</summary>
        public bool Truncated { get; set; } = false;
    }
}
