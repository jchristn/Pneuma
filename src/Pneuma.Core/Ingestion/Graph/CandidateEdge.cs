namespace Pneuma.Core.Ingestion.Graph
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json.Serialization;
    using Pneuma.Core.Serialization;

    /// <summary>
    /// An edge in a model-produced candidate subgraph, referencing candidate nodes by their local Ref.
    /// </summary>
    public class CandidateEdge
    {
        #region Public-Members

        /// <summary>Local reference of the source candidate node.</summary>
        public string FromRef { get; set; } = String.Empty;

        /// <summary>Local reference of the target candidate node.</summary>
        public string ToRef { get; set; } = String.Empty;

        /// <summary>Edge type (a relationship label from the ontology).</summary>
        public string EdgeType { get; set; } = String.Empty;

        /// <summary>Model confidence (0..1).</summary>
        public double Confidence { get; set; } = 0.5;

        /// <summary>When the relationship became true, if the source says (<c>YYYY</c>, <c>YYYY-MM</c>, or <c>YYYY-MM-DD</c>).</summary>
        [JsonConverter(typeof(LenientStringConverter))]
        public string? ValidFrom { get; set; } = null;

        /// <summary>When the relationship stopped being true, if the source says (same format as <see cref="ValidFrom"/>).</summary>
        [JsonConverter(typeof(LenientStringConverter))]
        public string? ValidTo { get; set; } = null;

        /// <summary>
        /// For a relationship a crawler asserted from structured data: which assertion this is (plan, object, and
        /// relationship), so the next ingest of the object updates the same edge. Null for a model's relationships.
        /// </summary>
        [JsonIgnore]
        public string? AssertionKey { get; set; } = null;

        /// <summary>
        /// True when many crawled objects assert this relationship alike (the place of a folder, say). The assertion key then
        /// names the node it points at, which has one such relationship at a time.
        /// </summary>
        [JsonIgnore]
        public bool IsShared { get; set; } = false;

        /// <summary>Extra graph tags (provenance) of a structured relationship. Never null.</summary>
        [JsonIgnore]
        public Dictionary<string, string> Tags
        {
            get { return _Tags; }
            set { _Tags = value ?? new Dictionary<string, string>(); }
        }

        #endregion

        #region Private-Members

        private Dictionary<string, string> _Tags = new Dictionary<string, string>();

        #endregion
    }
}
