namespace Pneuma.Core.Models
{
    using System;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Helpers;

    /// <summary>
    /// One change a person made to a subject's knowledge graph: a node or edge created, changed, or deleted, with the
    /// element as it was before and after, the reason given, and who made it. Edit records are what the editor's
    /// history shows and what a revert reads.
    /// </summary>
    public class GraphEdit
    {
        #region Public-Members

        /// <summary>Edit identifier (prefix "gedit_").</summary>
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

        /// <summary>The subject whose graph was changed.</summary>
        public string SubjectId
        {
            get { return _SubjectId; }
            set { if (String.IsNullOrWhiteSpace(value)) throw new ArgumentNullException(nameof(SubjectId)); _SubjectId = value; }
        }

        /// <summary>Whether a node or an edge was changed.</summary>
        public GraphEntityKindEnum EntityKind { get; set; } = GraphEntityKindEnum.Node;

        /// <summary>The graph identifier of the node or edge.</summary>
        public string EntityId { get; set; } = String.Empty;

        /// <summary>What was done.</summary>
        public GraphEditOperationEnum Operation { get; set; } = GraphEditOperationEnum.Update;

        /// <summary>The element before the change (null for a create), as a graph snapshot.</summary>
        public string? BeforeJson { get; set; } = null;

        /// <summary>The element after the change (null for a delete), as a graph snapshot.</summary>
        public string? AfterJson { get; set; } = null;

        /// <summary>Why the change was made, as given by the person.</summary>
        public string? Reason
        {
            get { return _Reason; }
            set { _Reason = value == null ? null : (value.Length > 1000 ? value.Substring(0, 1000) : value); }
        }

        /// <summary>The user who made the change (null for an API key without a user).</summary>
        public string? UserId { get; set; } = null;

        /// <summary>When this edit reverts an earlier one, the earlier edit's identifier.</summary>
        public string? RevertsEditId { get; set; } = null;

        /// <summary>When this edit has been reverted, the identifier of the edit that reverted it.</summary>
        public string? RevertedByEditId { get; set; } = null;

        /// <summary>UTC timestamp of the change.</summary>
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        #endregion

        #region Private-Members

        private string _Id = IdGenerator.GenerateGraphEditId();
        private string _TenantId = String.Empty;
        private string _SubjectId = String.Empty;
        private string? _Reason = null;

        #endregion
    }
}
