namespace Pneuma.Sdk.Models
{
    using System;
    using Pneuma.Sdk.Enums;

    /// <summary>
    /// A recorded entity-resolution decision: a candidate node from ingestion (or a manual merge) matched against an
    /// existing node and either merged, kept distinct, or queued for curator review.
    /// </summary>
    public class EntityResolution
    {
        #region Public-Members

        /// <summary>Entity resolution identifier.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Tenant identifier.</summary>
        public string TenantId { get; set; } = string.Empty;

        /// <summary>Subject identifier.</summary>
        public string SubjectId { get; set; } = string.Empty;

        /// <summary>Identifier of the ingestion job that produced the candidate, or null for a manual merge.</summary>
        public string? JobId { get; set; } = null;

        /// <summary>Node type of the candidate.</summary>
        public string NodeType { get; set; } = string.Empty;

        /// <summary>The candidate's name as extracted.</summary>
        public string CandidateName { get; set; } = string.Empty;

        /// <summary>The candidate's normalized name used for matching.</summary>
        public string NormalizedName { get; set; } = string.Empty;

        /// <summary>Identifier of the node created for the candidate, or null when it was merged on ingestion.</summary>
        public string? CreatedNodeId { get; set; } = null;

        /// <summary>Identifier of the existing node the candidate matched, or null.</summary>
        public string? MatchedNodeId { get; set; } = null;

        /// <summary>Name of the existing node the candidate matched, or null.</summary>
        public string? MatchedNodeName { get; set; } = null;

        /// <summary>Match score, clamped to the range 0..1.</summary>
        public double Score
        {
            get
            {
                return _Score;
            }
            set
            {
                _Score = Math.Clamp(value, 0.0, 1.0);
            }
        }

        /// <summary>How the candidate was matched.</summary>
        public EntityResolutionMethodEnum Method { get; set; } = EntityResolutionMethodEnum.Similarity;

        /// <summary>The decision.</summary>
        public EntityResolutionDecisionEnum Decision { get; set; } = EntityResolutionDecisionEnum.Review;

        /// <summary>Free-text reason for the decision.</summary>
        public string? Reason { get; set; } = null;

        /// <summary>Identifier of the graph edit recording the merge, or null.</summary>
        public string? EditId { get; set; } = null;

        /// <summary>Identifier of the user who decided, or null for an automatic decision.</summary>
        public string? DecidedByUserId { get; set; } = null;

        /// <summary>UTC timestamp of the decision, or null while under review.</summary>
        public DateTime? DecidedUtc { get; set; } = null;

        /// <summary>UTC creation timestamp.</summary>
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        /// <summary>UTC last-update timestamp.</summary>
        public DateTime LastUpdateUtc { get; set; } = DateTime.UtcNow;

        #endregion

        #region Private-Members

        private double _Score = 0.0;

        #endregion
    }
}
