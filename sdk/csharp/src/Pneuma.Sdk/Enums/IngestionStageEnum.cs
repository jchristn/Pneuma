namespace Pneuma.Sdk.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>
    /// The pipeline stage an ingestion job is on (or failed at).
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum IngestionStageEnum
    {
        /// <summary>Not yet started.</summary>
        Pending,
        /// <summary>Fetch of the source content.</summary>
        ContentRetrieval,
        /// <summary>Document type detection.</summary>
        TypeDetection,
        /// <summary>Semantic cell extraction.</summary>
        CellExtraction,
        /// <summary>Ontology classification into a candidate subgraph.</summary>
        Classification,
        /// <summary>Categorization of the candidate plan before it is committed.</summary>
        Categorization,
        /// <summary>Start of the hydration phase: the candidate plan is committed to the graph and index.</summary>
        Hydration,
        /// <summary>Normalize candidate node and edge types to the canonical ontology.</summary>
        OntologyCanonicalization,
        /// <summary>Resolve candidate nodes against existing entities (merge duplicates or queue them for review).</summary>
        EntityResolution,
        /// <summary>Knowledge-graph subgraph merge.</summary>
        GraphMerge,
        /// <summary>Merge re-asserted relationships and create new ones.</summary>
        RelationshipConsolidation,
        /// <summary>Summarization of the extracted cells.</summary>
        Summarization,
        /// <summary>Chunking of the cell and summary text.</summary>
        Chunking,
        /// <summary>Embedding of the produced chunks.</summary>
        Embedding,
        /// <summary>Search indexing.</summary>
        Indexing,
        /// <summary>Terminal stage after successful indexing.</summary>
        Done
    }
}
