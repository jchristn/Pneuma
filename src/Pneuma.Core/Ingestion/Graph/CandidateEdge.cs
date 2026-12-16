namespace Pneuma.Core.Ingestion.Graph
{
    using System;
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

        #endregion
    }
}
