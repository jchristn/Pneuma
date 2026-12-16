namespace Pneuma.Sdk.Responses
{
    using System;
    using System.Collections.Generic;
    using Pneuma.Sdk.Models;

    /// <summary>The nodes and edges around a knowledge-graph node.</summary>
    public class GraphSubgraph
    {
        /// <summary>Nodes in the subgraph.</summary>
        public List<GraphNode> Nodes { get; set; } = new List<GraphNode>();

        /// <summary>Edges in the subgraph.</summary>
        public List<GraphEdge> Edges { get; set; } = new List<GraphEdge>();
    }
}
