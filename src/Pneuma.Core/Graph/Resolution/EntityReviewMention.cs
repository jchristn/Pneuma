namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Collections.Generic;
    using Pneuma.Core.Ingestion.Graph;

    /// <summary>
    /// A name of one job in the review band, collected by the resolver's first pass for the batched model call: the
    /// candidates that carry it (a name the classifier extracted more than once is asked about once) and its best matches.
    /// </summary>
    internal class EntityReviewMention
    {
        #region Public-Members

        /// <summary>The node type.</summary>
        public string NodeType { get; set; } = String.Empty;

        /// <summary>The candidate's normalized name.</summary>
        public string Normalized { get; set; } = String.Empty;

        /// <summary>The candidates that carry this name, in subgraph order; the first one's context is shown to the model.</summary>
        public List<CandidateNode> Candidates { get; } = new List<CandidateNode>();

        /// <summary>The matches offered as options, best score first (at most the configured options per mention).</summary>
        public List<EntityCandidateMatch> Matches { get; set; } = new List<EntityCandidateMatch>();

        #endregion
    }
}
