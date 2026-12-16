namespace Pneuma.Sdk.Models
{
    using System;
    using Pneuma.Sdk.Enums;

    /// <summary>
    /// A suppression recorded when a curator deletes a node or edge with suppression, so re-ingestion does not
    /// recreate it. Nodes are matched by node type and canonical name; edges by endpoints and edge type.
    /// </summary>
    public class GraphSuppression
    {
        /// <summary>Graph suppression identifier.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Tenant identifier.</summary>
        public string TenantId { get; set; } = string.Empty;

        /// <summary>Subject identifier.</summary>
        public string SubjectId { get; set; } = string.Empty;

        /// <summary>Whether a node or an edge is suppressed.</summary>
        public GraphEntityKindEnum EntityKind { get; set; } = GraphEntityKindEnum.Node;

        /// <summary>Suppressed node type (node suppressions).</summary>
        public string? NodeType { get; set; } = null;

        /// <summary>Suppressed canonical name (node suppressions).</summary>
        public string? CanonicalName { get; set; } = null;

        /// <summary>Source node identifier (edge suppressions).</summary>
        public string? FromNodeId { get; set; } = null;

        /// <summary>Target node identifier (edge suppressions).</summary>
        public string? ToNodeId { get; set; } = null;

        /// <summary>Suppressed edge type (edge suppressions).</summary>
        public string? EdgeType { get; set; } = null;

        /// <summary>Identifier of the delete edit that created the suppression.</summary>
        public string? EditId { get; set; } = null;

        /// <summary>Identifier of the user who created the suppression.</summary>
        public string? CreatedByUserId { get; set; } = null;

        /// <summary>UTC creation timestamp.</summary>
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    }
}
