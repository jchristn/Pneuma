namespace Pneuma.Core.Graph
{
    using System;
    using System.Collections.Generic;

    /// <summary>The node types in a subject's graph, with counts.</summary>
    public class GraphTypeSummary
    {
        #region Public-Members

        /// <summary>The subject.</summary>
        public string SubjectId { get; set; } = String.Empty;

        /// <summary>Node types, most common first.</summary>
        public List<GraphTypeCount> NodeTypes { get; set; } = new List<GraphTypeCount>();

        /// <summary>True when the subject has more nodes than were counted.</summary>
        public bool Truncated { get; set; } = false;

        #endregion
    }
}
