namespace Pneuma.Core.Crawling.Sql
{
    using System.Collections.Generic;

    /// <summary>
    /// How a row becomes part of the graph: the node it describes, that node's properties, the relationships it has, and the
    /// text to make searchable. Types must come from the subject's approved ontology.
    /// </summary>
    public class SqlGraphMapping
    {
        #region Public-Members

        /// <summary>The ontology node type each row becomes.</summary>
        public string NodeType { get; set; } = string.Empty;

        /// <summary>The column holding the node's name.</summary>
        public string NameColumn { get; set; } = string.Empty;

        /// <summary>
        /// What the key column identifies, for example "departments". Two plans (or a plan and another plan's relationship)
        /// that use the same key space and node type and the same key value mean the same node. Null keeps the keys private to
        /// the plan.
        /// </summary>
        public string? KeySpace { get; set; } = null;

        /// <summary>Columns stored as properties of the node. Never null.</summary>
        public List<SqlPropertyMapping> Properties
        {
            get { return _Properties; }
            set { _Properties = value ?? new List<SqlPropertyMapping>(); }
        }

        /// <summary>Relationships of the node. Never null.</summary>
        public List<SqlEdgeMapping> Edges
        {
            get { return _Edges; }
            set { _Edges = value ?? new List<SqlEdgeMapping>(); }
        }

        /// <summary>Columns whose text is chunked, embedded, and searchable. Never null.</summary>
        public List<string> TextColumns
        {
            get { return _TextColumns; }
            set { _TextColumns = value ?? new List<string>(); }
        }

        #endregion

        #region Private-Members

        private List<SqlPropertyMapping> _Properties = new List<SqlPropertyMapping>();
        private List<SqlEdgeMapping> _Edges = new List<SqlEdgeMapping>();
        private List<string> _TextColumns = new List<string>();

        #endregion
    }
}
