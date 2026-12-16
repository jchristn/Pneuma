namespace Pneuma.Sdk.Requests
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Request to update a knowledge-graph node. Omitted (null) fields keep their value; <see cref="Tags"/>
    /// replaces the node's non-reserved tags.
    /// </summary>
    public class GraphNodeUpdateRequest
    {
        /// <summary>New node type, or null to keep it.</summary>
        public string? NodeType { get; set; } = null;

        /// <summary>New display name, or null to keep it.</summary>
        public string? Name { get; set; } = null;

        /// <summary>New canonical name, or null to keep it.</summary>
        public string? CanonicalName { get; set; } = null;

        /// <summary>New content, or null to keep it.</summary>
        public string? Content { get; set; } = null;

        /// <summary>New labels, or null to keep them.</summary>
        public List<string>? Labels { get; set; } = null;

        /// <summary>Replacement non-reserved tags, or null to keep them.</summary>
        public Dictionary<string, string>? Tags { get; set; } = null;

        /// <summary>Free-text reason recorded on the graph edit.</summary>
        public string? Reason { get; set; } = null;
    }
}
