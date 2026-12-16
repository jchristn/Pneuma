namespace Pneuma.Core.Graph.Curation
{
    using System.Collections.Generic;

    /// <summary>A node as an edit record stores it: the node and, for a delete, the edges that were removed with it.</summary>
    public class GraphNodeSnapshot
    {
        #region Public-Members

        /// <summary>The node.</summary>
        public GraphNode Node { get; set; } = new GraphNode();

        /// <summary>The node's edges at the time of a delete; empty for other operations.</summary>
        public List<GraphEdge> Edges { get; set; } = new List<GraphEdge>();

        #endregion
    }
}
