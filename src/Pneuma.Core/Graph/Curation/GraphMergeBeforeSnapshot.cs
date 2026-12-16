namespace Pneuma.Core.Graph.Curation
{
    using System.Collections.Generic;

    /// <summary>What a node merge's edit record stores as "before": both nodes and the merged node's relationships.</summary>
    public class GraphMergeBeforeSnapshot
    {
        #region Public-Members

        /// <summary>The merged (deleted) node.</summary>
        public GraphNode Source { get; set; } = new GraphNode();

        /// <summary>The merged node's relationships, entity and provenance, as they were.</summary>
        public List<GraphEdge> SourceEdges { get; set; } = new List<GraphEdge>();

        /// <summary>The remaining node as it was.</summary>
        public GraphNode Target { get; set; } = new GraphNode();

        #endregion
    }
}
