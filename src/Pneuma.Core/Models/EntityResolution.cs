namespace Pneuma.Core.Models
{
    using System;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Helpers;

    /// <summary>
    /// One non-exact entity resolution outcome for a subject: an extracted entity (the candidate) and the existing node it
    /// was resolved to, judged different from, or queued for review against. Review rows are the review queue; Distinct rows
    /// are remembered so the pair is never suggested again.
    /// </summary>
    public class EntityResolution
    {
        #region Public-Members

        /// <summary>Record identifier (prefix "eres_").</summary>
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

        /// <summary>The subject whose graph the entity belongs to.</summary>
        public string SubjectId
        {
            get { return _SubjectId; }
            set { if (String.IsNullOrWhiteSpace(value)) throw new ArgumentNullException(nameof(SubjectId)); _SubjectId = value; }
        }

        /// <summary>The ingestion job that extracted the candidate; null for a person's merge in the graph editor.</summary>
        public string? JobId { get; set; } = null;

        /// <summary>The candidate's node type.</summary>
        public string NodeType
        {
            get { return _NodeType; }
            set { _NodeType = value ?? String.Empty; }
        }

        /// <summary>The candidate's name as extracted (or the merged node's name for a manual merge).</summary>
        public string CandidateName
        {
            get { return _CandidateName; }
            set { _CandidateName = value ?? String.Empty; }
        }

        /// <summary>The candidate's normalized name (the form names are compared and aliases are keyed by).</summary>
        public string NormalizedName
        {
            get { return _NormalizedName; }
            set { _NormalizedName = value ?? String.Empty; }
        }

        /// <summary>The node created for the candidate (review and distinct rows), or the merged node (manual merges).</summary>
        public string? CreatedNodeId { get; set; } = null;

        /// <summary>The existing node the candidate was compared with.</summary>
        public string? MatchedNodeId { get; set; } = null;

        /// <summary>The existing node's name when the outcome was recorded.</summary>
        public string? MatchedNodeName { get; set; } = null;

        /// <summary>Name similarity score, 0 to 1.</summary>
        public double Score
        {
            get { return _Score; }
            set { _Score = Double.IsNaN(value) ? 0.0 : Math.Clamp(value, 0.0, 1.0); }
        }

        /// <summary>How the outcome was reached.</summary>
        public EntityResolutionMethodEnum Method { get; set; } = EntityResolutionMethodEnum.Similarity;

        /// <summary>The outcome.</summary>
        public EntityResolutionDecisionEnum Decision { get; set; } = EntityResolutionDecisionEnum.Review;

        /// <summary>Why: the model's reason, a person's reason, or a note from the resolver.</summary>
        public string? Reason { get; set; } = null;

        /// <summary>The graph edit of a merge a person made from the review queue or the editor.</summary>
        public string? EditId { get; set; } = null;

        /// <summary>The user who decided, when a person did.</summary>
        public string? DecidedByUserId { get; set; } = null;

        /// <summary>UTC time a person decided.</summary>
        public DateTime? DecidedUtc { get; set; } = null;

        /// <summary>UTC creation timestamp.</summary>
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        /// <summary>UTC time of the last change.</summary>
        public DateTime LastUpdateUtc { get; set; } = DateTime.UtcNow;

        #endregion

        #region Private-Members

        private string _Id = IdGenerator.GenerateEntityResolutionId();
        private string _TenantId = String.Empty;
        private string _SubjectId = String.Empty;
        private string _NodeType = String.Empty;
        private string _CandidateName = String.Empty;
        private string _NormalizedName = String.Empty;
        private double _Score = 0.0;

        #endregion
    }
}
