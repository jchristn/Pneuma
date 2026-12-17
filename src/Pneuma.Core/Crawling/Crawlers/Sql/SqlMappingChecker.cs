namespace Pneuma.Core.Crawling.Crawlers.Sql
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling.Sql;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph.Curation;
    using Pneuma.Core.Models;
    using Pneuma.Core.Ontologies;

    /// <summary>
    /// Checks a graph mapping: that it is complete, and that the subject's approved ontology version has its types and allows
    /// its relationships. The ontology is checked when the plan is saved and at the start of every run, because the subject may
    /// have moved to another version in between.
    /// </summary>
    internal static class SqlMappingChecker
    {
        #region Public-Methods

        /// <summary>Problems in the mapping itself.</summary>
        /// <param name="mapping">The mapping, or null.</param>
        /// <returns>The problems.</returns>
        internal static List<string> Check(SqlGraphMapping? mapping)
        {
            List<string> problems = new List<string>();
            if (mapping == null)
            {
                problems.Add("sql.mapping is required in Mapping mode.");
                return problems;
            }
            if (String.IsNullOrWhiteSpace(mapping.NodeType)) problems.Add("sql.mapping.nodeType is required.");
            if (String.IsNullOrWhiteSpace(mapping.NameColumn)) problems.Add("sql.mapping.nameColumn is required.");
            if (mapping.Properties.Any(p => String.IsNullOrWhiteSpace(p.Column))) problems.Add("sql.mapping.properties: every property needs a column.");
            if (mapping.TextColumns.Any(c => String.IsNullOrWhiteSpace(c))) problems.Add("sql.mapping.textColumns holds a blank column.");
            string? repeated = mapping.Properties.Where(p => !String.IsNullOrWhiteSpace(p.Column)).GroupBy(p => (String.IsNullOrWhiteSpace(p.Name) ? p.Column : p.Name!).Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1)?.Key;
            if (repeated != null) problems.Add("sql.mapping.properties names '" + repeated + "' twice.");
            if (SqlGraphMapper.ColumnsOf(mapping).Concat(mapping.Properties.Select(p => p.Name ?? String.Empty))
                .Concat(mapping.Edges.SelectMany(e => new[] { e.EdgeType, e.TargetNodeType, e.TargetKeySpace ?? String.Empty }))
                .Concat(new[] { mapping.NodeType, mapping.KeySpace ?? String.Empty }).Any(v => v != null && v.Length > 200)) problems.Add("sql.mapping: names are at most 200 characters.");
            for (int i = 0; i < mapping.Edges.Count; i++)
            {
                SqlEdgeMapping edge = mapping.Edges[i];
                string at = "sql.mapping.edges[" + i + "]";
                if (String.IsNullOrWhiteSpace(edge.EdgeType)) problems.Add(at + ".edgeType is required.");
                if (String.IsNullOrWhiteSpace(edge.TargetNodeType)) problems.Add(at + ".targetNodeType is required.");
                if (String.IsNullOrWhiteSpace(edge.TargetKeyColumn) && String.IsNullOrWhiteSpace(edge.TargetNameColumn)) problems.Add(at + " needs a targetKeyColumn, a targetNameColumn, or both.");
            }
            return problems;
        }

        /// <summary>Problems with the mapping against the subject's ontology.</summary>
        /// <param name="db">Database driver.</param>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="mapping">The mapping.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The problems.</returns>
        internal static async Task<List<string>> CheckOntologyAsync(DatabaseDriverBase db, string tenantId, string subjectId, SqlGraphMapping mapping, CancellationToken token)
        {
            List<string> problems = new List<string>();
            Subject? subject = await db.Subjects.ReadAsync(tenantId, subjectId, token).ConfigureAwait(false);
            OntologyVersion? version = String.IsNullOrWhiteSpace(subject?.OntologyVersionId) ? null : await db.OntologyVersions.ReadAsync(tenantId, subject!.OntologyVersionId!, token).ConfigureAwait(false);
            if (version == null || version.Status != OntologyVersionStatusEnum.Approved)
            {
                problems.Add("Mapping mode needs the subject to use an approved ontology version. Choose one in the subject's ontology settings.");
                return problems;
            }

            OntologyTypeResolver types = new OntologyTypeResolver(version);
            string where = " the subject's ontology (version " + version.VersionNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
            CheckNodeType(types, mapping.NodeType, "sql.mapping.nodeType", where, problems);
            for (int i = 0; i < mapping.Edges.Count; i++)
            {
                SqlEdgeMapping edge = mapping.Edges[i];
                string at = "sql.mapping.edges[" + i + "]";
                bool known = CheckNodeType(types, edge.TargetNodeType, at + ".targetNodeType", where, problems);
                if (GraphCurationService.StructuralEdgeTypes.Contains(edge.EdgeType.Trim())) problems.Add(at + ".edgeType: " + edge.EdgeType + " is reserved for Pneuma's own provenance.");
                else if (!types.AcceptsEdge(edge.EdgeType)) problems.Add(at + ".edgeType: relationship type '" + edge.EdgeType + "' is not in" + where + ".");
                else if (known)
                {
                    List<OntologyRule> rules = OntologyRuleChecks.EndpointRules(version.Rules, types.CanonicalEdge(edge.EdgeType));
                    string from = types.CanonicalNode(edge.Incoming ? edge.TargetNodeType : mapping.NodeType);
                    string to = types.CanonicalNode(edge.Incoming ? mapping.NodeType : edge.TargetNodeType);
                    if (rules.Count > 0 && !OntologyRuleChecks.Allows(rules, from, to))
                        problems.Add(at + ": " + edge.EdgeType + " from " + from + " to " + to + " is not allowed by" + where + "; allowed: " + OntologyRuleChecks.Directions(rules) + ".");
                }
            }
            return problems;
        }

        #endregion

        #region Private-Methods

        private static bool CheckNodeType(OntologyTypeResolver types, string type, string at, string where, List<string> problems)
        {
            if (GraphCurationService.SystemNodeTypes.Contains((type ?? String.Empty).Trim())) problems.Add(at + ": " + type + " nodes are created by Pneuma.");
            else if (!types.AcceptsNode(type)) problems.Add(at + ": node type '" + type + "' is not in" + where + ".");
            else return true;
            return false;
        }

        #endregion
    }
}
