namespace Pneuma.Core.Graph
{
    using System.Collections.Generic;

    /// <summary>The shortest path between two nodes, ignoring edge direction.</summary>
    public class GraphPathResult
    {
        #region Public-Members

        /// <summary>True when a path was found within the search limits.</summary>
        public bool Found { get; set; } = false;

        /// <summary>The nodes along the path, from the start to the end.</summary>
        public List<GraphNode> Nodes { get; set; } = new List<GraphNode>();

        /// <summary>The edges along the path, in order.</summary>
        public List<GraphEdge> Edges { get; set; } = new List<GraphEdge>();

        /// <summary>Nodes visited by the search.</summary>
        public int Visited { get; set; } = 0;

        #endregion
    }
}
