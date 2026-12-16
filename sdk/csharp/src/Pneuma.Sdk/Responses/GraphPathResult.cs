namespace Pneuma.Sdk.Responses
{
    using System;
    using System.Collections.Generic;
    using Pneuma.Sdk.Models;

    /// <summary>The shortest undirected path between two knowledge-graph nodes.</summary>
    public class GraphPathResult
    {
        /// <summary>True when a path was found within the maximum depth.</summary>
        public bool Found { get; set; } = false;

        /// <summary>Nodes on the path, in order.</summary>
        public List<GraphNode> Nodes { get; set; } = new List<GraphNode>();

        /// <summary>Edges on the path, in order.</summary>
        public List<GraphEdge> Edges { get; set; } = new List<GraphEdge>();

        /// <summary>Number of nodes visited during the search.</summary>
        public int Visited { get; set; } = 0;
    }
}
