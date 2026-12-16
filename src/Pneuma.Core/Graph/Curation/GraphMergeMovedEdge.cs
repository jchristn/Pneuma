namespace Pneuma.Core.Graph.Curation
{
    using System;

    /// <summary>A relationship a merge moved from the merged node to the remaining node.</summary>
    public class GraphMergeMovedEdge
    {
        #region Public-Members

        /// <summary>The relationship's identifier before the merge.</summary>
        public string OriginalId { get; set; } = String.Empty;

        /// <summary>The relationship's identifier after the merge (the same unless the graph store had to re-create it).</summary>
        public string Id { get; set; } = String.Empty;

        #endregion
    }
}
