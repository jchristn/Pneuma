namespace Pneuma.Core.Ingestion.Graph
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    /// <summary>
    /// A node in a model-produced candidate subgraph, before merge into the live graph.
    /// </summary>
    public class CandidateNode
    {
        #region Public-Members

        /// <summary>Local reference identifier, used by candidate edges before real GUIDs exist.</summary>
        public string Ref { get; set; } = String.Empty;

        /// <summary>Node type (a label from the ontology).</summary>
        public string NodeType { get; set; } = String.Empty;

        /// <summary>Display name.</summary>
        public string Name { get; set; } = String.Empty;

        /// <summary>Canonical name for entity resolution. Defaults to Name when omitted.</summary>
        public string? CanonicalName { get; set; } = null;

        /// <summary>Free-text content.</summary>
        public string? Content { get; set; } = null;

        /// <summary>Rights classification (for example SubjectOwned, PublicDomain, Restricted).</summary>
        public string? Rights { get; set; } = null;

        /// <summary>Authority classification (for example Canonical, SubjectValidated, ThirdParty).</summary>
        public string? Authority { get; set; } = null;

        /// <summary>Model confidence (0..1).</summary>
        public double Confidence { get; set; } = 0.5;

        /// <summary>
        /// The existing node entity resolution matched this candidate to (by alias, name similarity, or the model), or null.
        /// The graph merge uses it instead of the canonical-name lookup. Not part of the classifier's output.
        /// </summary>
        [JsonIgnore]
        public string? ResolvedNodeId { get; set; } = null;

        /// <summary>True for a node a crawler asserted from structured data rather than a model from text.</summary>
        [JsonIgnore]
        public bool IsStructured { get; set; } = false;

        /// <summary>What <see cref="ExternalId"/> identifies (for example a table's keys), or null when the node has no key.</summary>
        [JsonIgnore]
        public string? KeySpace { get; set; } = null;

        /// <summary>
        /// The node's key in its source. Two nodes of one type with the same key in the same key space are the same entity;
        /// with different keys they never are, whatever their names.
        /// </summary>
        [JsonIgnore]
        public string? ExternalId { get; set; } = null;

        /// <summary>False when only the key is known, so <see cref="Name"/> is made up and must not match anything.</summary>
        [JsonIgnore]
        public bool IsNameKnown { get; set; } = true;

        /// <summary>True for the node that is the crawled object itself (the row, the page), not one it refers to.</summary>
        [JsonIgnore]
        public bool IsPrimary { get; set; } = false;

        /// <summary>Extra graph tags (properties and provenance) of a structured node. Never null.</summary>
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
