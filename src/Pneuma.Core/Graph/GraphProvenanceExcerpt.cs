namespace Pneuma.Core.Graph
{
    using System;

    /// <summary>A passage of a source that mentions a node.</summary>
    public class GraphProvenanceExcerpt
    {
        #region Public-Members

        /// <summary>The Cell node holding the passage.</summary>
        public string NodeId { get; set; } = String.Empty;

        /// <summary>The Source node the cell came from.</summary>
        public string SourceNodeId { get; set; } = String.Empty;

        /// <summary>The passage text, trimmed around the mention.</summary>
        public string Text { get; set; } = String.Empty;

        #endregion
    }
}
