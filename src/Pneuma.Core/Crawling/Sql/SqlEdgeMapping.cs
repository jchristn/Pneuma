namespace Pneuma.Core.Crawling.Sql
{
    /// <summary>
    /// A relationship between the mapped node and another node that a column identifies, by key, by name, or both. A row whose
    /// target columns are null has no such relationship.
    /// </summary>
    public class SqlEdgeMapping
    {
        #region Public-Members

        /// <summary>The ontology relationship type.</summary>
        public string EdgeType { get; set; } = string.Empty;

        /// <summary>The ontology node type at the other end.</summary>
        public string TargetNodeType { get; set; } = string.Empty;

        /// <summary>The column holding the other node's key (a foreign key), or null.</summary>
        public string? TargetKeyColumn { get; set; } = null;

        /// <summary>The column holding the other node's name, or null.</summary>
        public string? TargetNameColumn { get; set; } = null;

        /// <summary>
        /// The key space of the target key. Null means the mapped node's own key space when the target has the same node type
        /// (a manager, a parent), and otherwise a key space private to the plan and target type.
        /// </summary>
        public string? TargetKeySpace { get; set; } = null;

        /// <summary>True when the relationship runs from the other node to the mapped node.</summary>
        public bool Incoming { get; set; } = false;

        /// <summary>The column saying when the relationship became true, or null.</summary>
        public string? ValidFromColumn { get; set; } = null;

        /// <summary>The column saying when the relationship stopped being true, or null.</summary>
        public string? ValidToColumn { get; set; } = null;

        #endregion
    }
}
