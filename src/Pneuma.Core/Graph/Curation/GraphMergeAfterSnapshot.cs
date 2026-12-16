namespace Pneuma.Core.Graph.Curation
{
    using System.Collections.Generic;

    /// <summary>What a node merge's edit record stores as "after": the remaining node and what happened to each relationship.</summary>
    public class GraphMergeAfterSnapshot
    {
        #region Public-Members

        /// <summary>The remaining node after the merge.</summary>
        public GraphNode Target { get; set; } = new GraphNode();

        /// <summary>Relationships moved onto the remaining node, each with its identifier before and after the merge.</summary>
        public List<GraphMergeMovedEdge> MovedEdges { get; set; } = new List<GraphMergeMovedEdge>();

        /// <summary>The identifiers of the moved relationships after the merge (the same relationships as <see cref="MovedEdges"/>).</summary>
        public List<string> MovedEdgeIds { get; set; } = new List<string>();

        /// <summary>
        /// Relationships of the merged node that duplicated one the remaining node already had; they were folded into it
        /// (weights combined) and deleted. A merge with any of these cannot be reverted faithfully.
        /// </summary>
        public List<string> ConsolidatedEdgeIds { get; set; } = new List<string>();

        /// <summary>Relationships between the two nodes (or from the merged node to itself), deleted by the merge.</summary>
        public List<string> DroppedEdgeIds { get; set; } = new List<string>();

        #endregion
    }
}
