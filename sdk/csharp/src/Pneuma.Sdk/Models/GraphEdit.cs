namespace Pneuma.Sdk.Models
{
    using System;
    using Pneuma.Sdk.Enums;

    /// <summary>
    /// A recorded manual change to the knowledge graph (a curation edit). Edits can be listed and reverted.
    /// </summary>
    public class GraphEdit
    {
        /// <summary>Graph edit identifier.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Tenant identifier.</summary>
        public string TenantId { get; set; } = string.Empty;

        /// <summary>Subject identifier.</summary>
        public string SubjectId { get; set; } = string.Empty;

        /// <summary>Whether the edit applies to a node or an edge.</summary>
        public GraphEntityKindEnum EntityKind { get; set; } = GraphEntityKindEnum.Node;

        /// <summary>Identifier of the node or edge that was changed.</summary>
        public string EntityId { get; set; } = string.Empty;

        /// <summary>The operation performed.</summary>
        public GraphEditOperationEnum Operation { get; set; } = GraphEditOperationEnum.Update;

        /// <summary>JSON snapshot of the element before the edit, or null for a create.</summary>
        public string? BeforeJson { get; set; } = null;

        /// <summary>JSON snapshot of the element after the edit, or null for a delete.</summary>
        public string? AfterJson { get; set; } = null;

        /// <summary>Free-text reason given by the curator.</summary>
        public string? Reason { get; set; } = null;

        /// <summary>Identifier of the user who made the edit.</summary>
        public string? UserId { get; set; } = null;

        /// <summary>When this edit is a revert, the identifier of the edit it reverts.</summary>
        public string? RevertsEditId { get; set; } = null;

        /// <summary>When this edit has been reverted, the identifier of the reverting edit.</summary>
        public string? RevertedByEditId { get; set; } = null;

        /// <summary>UTC creation timestamp.</summary>
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    }
}
