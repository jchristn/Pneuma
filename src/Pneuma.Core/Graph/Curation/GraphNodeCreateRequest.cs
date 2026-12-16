namespace Pneuma.Core.Graph.Curation
{
    using System;
    using System.Collections.Generic;

    /// <summary>A request to add a node to a subject's knowledge graph by hand.</summary>
    public class GraphNodeCreateRequest
    {
        #region Public-Members

        /// <summary>The subject the node belongs to.</summary>
        public string SubjectId { get; set; } = String.Empty;

        /// <summary>The node type, such as Person or Organization.</summary>
        public string NodeType { get; set; } = String.Empty;

        /// <summary>Display name.</summary>
        public string Name { get; set; } = String.Empty;

        /// <summary>Canonical name used to match the same entity across sources; defaults to the name.</summary>
        public string? CanonicalName { get; set; } = null;

        /// <summary>Optional description or content.</summary>
        public string? Content { get; set; } = null;

        /// <summary>Optional labels; the node type is always added.</summary>
        public List<string>? Labels { get; set; } = null;

        /// <summary>Optional tags; reserved keys are refused.</summary>
        public Dictionary<string, string>? Tags { get; set; } = null;

        /// <summary>Why the node is being added.</summary>
        public string? Reason { get; set; } = null;

        #endregion
    }
}
