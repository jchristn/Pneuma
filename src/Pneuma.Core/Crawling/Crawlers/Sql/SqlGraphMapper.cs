namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Text;
    using Pneuma.Core.Crawling.Sql;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Ingestion.Graph;

    /// <summary>Applies a graph mapping to a row: the row's node with its properties, and a relationship per mapped edge. No model is involved.</summary>
    internal class SqlGraphMapper
    {
        #region Private-Members

        private const string _RowRef = "sql:row";
        private const int _MaxSourceLength = 256;

        private readonly string _PlanId;
        private readonly SqlGraphMapping _Mapping;
        private readonly string _Source;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate for a plan.</summary>
        /// <param name="planId">The plan.</param>
        /// <param name="mapping">Its mapping.</param>
        /// <param name="query">Its query, recorded as provenance.</param>
        internal SqlGraphMapper(string planId, SqlGraphMapping mapping, string query)
        {
            _PlanId = planId;
            _Mapping = mapping;
            string source = String.Join(" ", (query ?? String.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            _Source = source.Length > _MaxSourceLength ? source.Substring(0, _MaxSourceLength) : source;
        }

        #endregion

        #region Public-Methods

        /// <summary>The columns a mapping uses.</summary>
        /// <param name="mapping">The mapping.</param>
        /// <returns>The column names.</returns>
        internal static List<string> ColumnsOf(SqlGraphMapping mapping)
        {
            List<string?> columns = new List<string?> { mapping.NameColumn };
            columns.AddRange(mapping.Properties.Select(p => p.Column));
            columns.AddRange(mapping.TextColumns);
            foreach (SqlEdgeMapping edge in mapping.Edges)
            {
                columns.Add(edge.TargetKeyColumn);
                columns.Add(edge.TargetNameColumn);
                columns.Add(edge.ValidFromColumn);
                columns.Add(edge.ValidToColumn);
            }
            return columns.Where(c => !String.IsNullOrWhiteSpace(c)).Select(c => c!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Map a row.</summary>
        /// <param name="row">The row.</param>
        /// <param name="rowKey">Its key.</param>
        /// <returns>The nodes and relationships.</returns>
        internal CandidateSubgraph Map(SqlRow row, string rowKey)
        {
            CandidateSubgraph facts = new CandidateSubgraph();
            string keySpace = String.IsNullOrWhiteSpace(_Mapping.KeySpace) ? _PlanId : _Mapping.KeySpace.Trim();
            Dictionary<string, string> provenance = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { Ontology.TagCrawlPlanId, _PlanId },
                { Ontology.TagSourceObject, _Source },
                { Ontology.TagSourceKey, rowKey }
            };

            CandidateNode node = Node(_RowRef, _Mapping.NodeType, keySpace, rowKey, row.Text(_Mapping.NameColumn));
            node.IsPrimary = true;
            node.Tags = new Dictionary<string, string>(provenance, StringComparer.Ordinal);
            StringBuilder content = new StringBuilder();
            foreach (SqlPropertyMapping property in _Mapping.Properties)
            {
                string? value = row.Text(property.Column);
                if (value == null) continue;
                string name = String.IsNullOrWhiteSpace(property.Name) ? property.Column.Trim() : property.Name.Trim();
                node.Tags[Ontology.PropertyTagPrefix + name] = value;
                if (content.Length > 0) content.Append('\n');
                content.Append(name).Append(": ").Append(value);
            }
            node.Content = content.ToString();
            facts.Nodes.Add(node);

            for (int i = 0; i < _Mapping.Edges.Count; i++)
            {
                SqlEdgeMapping mapped = _Mapping.Edges[i];
                string? targetKey = row.Text(mapped.TargetKeyColumn);
                string? targetName = row.Text(mapped.TargetNameColumn);
                if (targetKey == null && targetName == null) continue;

                bool sameType = String.Equals(Ontology.NormalizeKey(mapped.TargetNodeType), Ontology.NormalizeKey(_Mapping.NodeType), StringComparison.Ordinal);
                string targetSpace = !String.IsNullOrWhiteSpace(mapped.TargetKeySpace) ? mapped.TargetKeySpace.Trim()
                    : sameType ? keySpace : _PlanId + "." + Ontology.NormalizeKey(mapped.TargetNodeType);
                string ordinal = i.ToString(CultureInfo.InvariantCulture);
                // A row that points at itself (a top-level manager, often) says nothing.
                if (sameType && targetKey == rowKey && String.Equals(targetSpace, keySpace, StringComparison.OrdinalIgnoreCase)) continue;

                facts.Nodes.Add(Node("sql:target" + ordinal, mapped.TargetNodeType, targetKey == null ? null : targetSpace, targetKey, targetName));
                facts.Edges.Add(new CandidateEdge
                {
                    FromRef = mapped.Incoming ? "sql:target" + ordinal : _RowRef,
                    ToRef = mapped.Incoming ? _RowRef : "sql:target" + ordinal,
                    EdgeType = mapped.EdgeType,
                    Confidence = 1.0,
                    ValidFrom = DateOf(row, mapped.ValidFromColumn),
                    ValidTo = DateOf(row, mapped.ValidToColumn),
                    AssertionKey = _PlanId + "/" + rowKey + "#" + ordinal,
                    Tags = new Dictionary<string, string>(provenance, StringComparer.Ordinal)
                });
            }
            return facts;
        }

        /// <summary>The row's searchable text: its name followed by each text column, or empty when they are all blank.</summary>
        /// <param name="row">The row.</param>
        /// <returns>The text.</returns>
        internal string TextOf(SqlRow row)
        {
            List<string> parts = _Mapping.TextColumns.Select(c => row.Text(c)).Where(t => t != null).Select(t => t!).ToList();
            if (parts.Count == 0) return String.Empty;
            string? name = row.Text(_Mapping.NameColumn);
            if (name != null) parts.Insert(0, name);
            return String.Join("\n\n", parts);
        }

        #endregion

        #region Private-Methods

        private static CandidateNode Node(string reference, string type, string? keySpace, string? key, string? name)
        {
            return new CandidateNode
            {
                Ref = reference,
                NodeType = type.Trim(),
                Name = name ?? type.Trim() + " " + key,
                IsNameKnown = name != null,
                IsStructured = true,
                KeySpace = keySpace,
                ExternalId = key,
                Confidence = 1.0
            };
        }

        private static string? DateOf(SqlRow row, string? column)
        {
            string? text = row.Text(column);
            if (text == null) return null;
            // "2024-03-01 00:00:00" is how SQLite and text columns usually hold a date.
            if (text.Length > 10 && (text[10] == ' ' || text[10] == 'T')) text = text.Substring(0, 10);
            return TemporalPeriod.Normalize(text);
        }

        #endregion
    }
}
