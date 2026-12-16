namespace Pneuma.Core.Graph.Curation
{
    using System.Collections.Generic;

    /// <summary>A request to change a node. Omitted (null) fields keep their current value.</summary>
    public class GraphNodeUpdateRequest
    {
        #region Public-Members

        /// <summary>New node type.</summary>
        public string? NodeType { get; set; } = null;

        /// <summary>New display name.</summary>
        public string? Name { get; set; } = null;

        /// <summary>New canonical name.</summary>
        public string? CanonicalName { get; set; } = null;

        /// <summary>New content; an empty string clears it.</summary>
        public string? Content { get; set; } = null;

        /// <summary>New labels; the node type is always kept.</summary>
        public List<string>? Labels { get; set; } = null;

        /// <summary>New tags, replacing all non-reserved tags; reserved keys are refused.</summary>
        public Dictionary<string, string>? Tags { get; set; } = null;

        /// <summary>Why the node is being changed.</summary>
        public string? Reason { get; set; } = null;

        #endregion
    }
}
