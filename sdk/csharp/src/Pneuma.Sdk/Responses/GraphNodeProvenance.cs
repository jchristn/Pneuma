namespace Pneuma.Sdk.Responses
{
    using System;
    using System.Collections.Generic;

    /// <summary>Where a knowledge-graph node came from: its sources and excerpts that mention it.</summary>
    public class GraphNodeProvenance
    {
        /// <summary>Node identifier.</summary>
        public string NodeId { get; set; } = string.Empty;

        /// <summary>True when the node was created or edited by a curator.</summary>
        public bool Curated { get; set; } = false;

        /// <summary>Sources the node was extracted from.</summary>
        public List<GraphProvenanceSource> Sources { get; set; } = new List<GraphProvenanceSource>();

        /// <summary>Up to five source cells that mention the node's name.</summary>
        public List<GraphProvenanceExcerpt> Excerpts { get; set; } = new List<GraphProvenanceExcerpt>();
    }
}
