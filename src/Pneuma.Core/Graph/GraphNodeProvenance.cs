namespace Pneuma.Core.Graph
{
    using System;
    using System.Collections.Generic;

    /// <summary>Where a node came from: its sources and passages that mention it.</summary>
    public class GraphNodeProvenance
    {
        #region Public-Members

        /// <summary>The node.</summary>
        public string NodeId { get; set; } = String.Empty;

        /// <summary>True when a person created or changed the node.</summary>
        public bool Curated { get; set; } = false;

        /// <summary>The sources the node was extracted from.</summary>
        public List<GraphProvenanceSource> Sources { get; set; } = new List<GraphProvenanceSource>();

        /// <summary>Up to five source passages that mention the node's name.</summary>
        public List<GraphProvenanceExcerpt> Excerpts { get; set; } = new List<GraphProvenanceExcerpt>();

        #endregion
    }
}
