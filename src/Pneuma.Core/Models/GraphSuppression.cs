namespace Pneuma.Core.Models
{
    using System;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Helpers;

    /// <summary>
    /// A fact a person removed from a subject's knowledge graph and that ingestion must not put back. A node is matched
    /// by its type and canonical name; an edge by its two end nodes and its type.
    /// </summary>
    public class GraphSuppression
    {
        #region Public-Members

        /// <summary>Suppression identifier (prefix "gsup_").</summary>
        public string Id
        {
            get { return _Id; }
            set { if (String.IsNullOrWhiteSpace(value)) throw new ArgumentNullException(nameof(Id)); _Id = value; }
        }

        /// <summary>Owning tenant identifier.</summary>
        public string TenantId
        {
            get { return _TenantId; }
            set { if (String.IsNullOrWhiteSpace(value)) throw new ArgumentNullException(nameof(TenantId)); _TenantId = value; }
        }

        /// <summary>The subject the suppression applies to.</summary>
        public string SubjectId
        {
            get { return _SubjectId; }
            set { if (String.IsNullOrWhiteSpace(value)) throw new ArgumentNullException(nameof(SubjectId)); _SubjectId = value; }
        }

        /// <summary>Whether a node or an edge is suppressed.</summary>
        public GraphEntityKindEnum EntityKind { get; set; } = GraphEntityKindEnum.Node;

        /// <summary>For a node: the suppressed node type.</summary>
        public string? NodeType { get; set; } = null;

        /// <summary>For a node: the suppressed canonical name.</summary>
        public string? CanonicalName { get; set; } = null;

        /// <summary>For an edge: the source node identifier.</summary>
        public string? FromNodeId { get; set; } = null;

        /// <summary>For an edge: the target node identifier.</summary>
        public string? ToNodeId { get; set; } = null;

        /// <summary>For an edge: the suppressed edge type.</summary>
        public string? EdgeType { get; set; } = null;

        /// <summary>The delete edit that created the suppression.</summary>
        public string? EditId { get; set; } = null;

        /// <summary>The user who deleted the element.</summary>
        public string? CreatedByUserId { get; set; } = null;

        /// <summary>UTC creation timestamp.</summary>
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        #endregion

        #region Private-Members

        private string _Id = IdGenerator.GenerateGraphSuppressionId();
        private string _TenantId = String.Empty;
        private string _SubjectId = String.Empty;

        #endregion
    }
}
