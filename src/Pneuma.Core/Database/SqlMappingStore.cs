namespace Pneuma.Core.Database
{
    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Globalization;
    using System.Linq;
    using Pneuma.Core.Crawling;
    using Pneuma.Core.Crawling.Sql;
    using Pneuma.Core.Enums;

    /// <summary>
    /// The statements and row reading for a SQL crawl plan's graph mapping, which lives in three child tables of crawlplans:
    /// crawlsqlmappings (one row per plan), crawlsqlcolumns, and crawlsqledges. The statements are the same for every
    /// provider; only the string literals differ, so each provider passes its own quoting.
    /// </summary>
    internal static class SqlMappingStore
    {
        #region Public-Members

        /// <summary>The mapping tables.</summary>
        internal static readonly string[] Tables = { "crawlsqledges", "crawlsqlcolumns", "crawlsqlmappings" };

        #endregion

        #region Private-Members

        private const string _PropertyKind = "Property";
        private const string _TextKind = "Text";

        #endregion

        #region Public-Methods

        /// <summary>Statements that store a plan's mapping (none when it has no mapping).</summary>
        /// <param name="plan">The plan.</param>
        /// <param name="quote">The provider's string literal.</param>
        /// <returns>The statements.</returns>
        internal static List<string> InsertSql(CrawlPlan plan, Func<string?, string> quote)
        {
            List<string> statements = new List<string>();
            SqlGraphMapping? mapping = plan.Type == CrawlPlanTypeEnum.Sql ? plan.Sql?.Mapping : null;
            if (mapping == null) return statements;
            string owner = quote(plan.TenantId) + ", " + quote(plan.Id) + ", ";

            statements.Add("INSERT INTO crawlsqlmappings (tenantid, planid, nodetype, namecolumn, keyspace) VALUES (" + owner +
                quote(mapping.NodeType) + ", " + quote(mapping.NameColumn) + ", " + quote(mapping.KeySpace) + ");");
            int ordinal = 0;
            foreach (SqlPropertyMapping property in mapping.Properties)
                statements.Add(ColumnSql(owner, ordinal++, _PropertyKind, property.Column, property.Name, quote));
            foreach (string column in mapping.TextColumns)
                statements.Add(ColumnSql(owner, ordinal++, _TextKind, column, null, quote));
            ordinal = 0;
            foreach (SqlEdgeMapping edge in mapping.Edges)
            {
                statements.Add("INSERT INTO crawlsqledges (tenantid, planid, ordinal, edgetype, targetnodetype, targetkeycolumn, targetnamecolumn, targetkeyspace, incoming, validfromcolumn, validtocolumn) VALUES (" +
                    owner + (ordinal++).ToString(CultureInfo.InvariantCulture) + ", " + quote(edge.EdgeType) + ", " + quote(edge.TargetNodeType) + ", " +
                    quote(edge.TargetKeyColumn) + ", " + quote(edge.TargetNameColumn) + ", " + quote(edge.TargetKeySpace) + ", " + (edge.Incoming ? "1" : "0") + ", " +
                    quote(edge.ValidFromColumn) + ", " + quote(edge.ValidToColumn) + ");");
            }
            return statements;
        }

        /// <summary>Statements that delete mappings.</summary>
        /// <param name="where">The condition on tenantid and planid.</param>
        /// <returns>The statements.</returns>
        internal static List<string> DeleteSql(string where)
        {
            return Tables.Select(t => "DELETE FROM " + t + " WHERE " + where + ";").ToList();
        }

        /// <summary>Attach stored mappings to their plans.</summary>
        /// <param name="plans">Plans whose settings are loaded.</param>
        /// <param name="mappings">Rows of crawlsqlmappings.</param>
        /// <param name="columns">Rows of crawlsqlcolumns.</param>
        /// <param name="edges">Rows of crawlsqledges.</param>
        internal static void Apply(IEnumerable<CrawlPlan> plans, DataTable mappings, DataTable columns, DataTable edges)
        {
            foreach (CrawlPlan plan in plans)
            {
                DataRow? head = RowsOf(mappings, plan.Id).FirstOrDefault();
                if (head == null || plan.Sql == null) continue;
                SqlGraphMapping mapping = new SqlGraphMapping
                {
                    NodeType = RowReader.GetString(head, "nodetype"),
                    NameColumn = RowReader.GetString(head, "namecolumn"),
                    KeySpace = RowReader.GetNullableString(head, "keyspace")
                };
                foreach (DataRow row in RowsOf(columns, plan.Id).OrderBy(r => RowReader.GetInt(r, "ordinal")))
                {
                    string column = RowReader.GetString(row, "columnname");
                    if (RowReader.GetString(row, "kind") == _TextKind) mapping.TextColumns.Add(column);
                    else mapping.Properties.Add(new SqlPropertyMapping { Column = column, Name = RowReader.GetNullableString(row, "propertyname") });
                }
                foreach (DataRow row in RowsOf(edges, plan.Id).OrderBy(r => RowReader.GetInt(r, "ordinal")))
                {
                    mapping.Edges.Add(new SqlEdgeMapping
                    {
                        EdgeType = RowReader.GetString(row, "edgetype"),
                        TargetNodeType = RowReader.GetString(row, "targetnodetype"),
                        TargetKeyColumn = RowReader.GetNullableString(row, "targetkeycolumn"),
                        TargetNameColumn = RowReader.GetNullableString(row, "targetnamecolumn"),
                        TargetKeySpace = RowReader.GetNullableString(row, "targetkeyspace"),
                        Incoming = RowReader.GetBool(row, "incoming"),
                        ValidFromColumn = RowReader.GetNullableString(row, "validfromcolumn"),
                        ValidToColumn = RowReader.GetNullableString(row, "validtocolumn")
                    });
                }
                plan.Sql.Mapping = mapping;
            }
        }

        #endregion

        #region Private-Methods

        private static string ColumnSql(string owner, int ordinal, string kind, string column, string? name, Func<string?, string> quote)
        {
            return "INSERT INTO crawlsqlcolumns (tenantid, planid, ordinal, kind, columnname, propertyname) VALUES (" + owner +
                ordinal.ToString(CultureInfo.InvariantCulture) + ", '" + kind + "', " + quote(column) + ", " + quote(name) + ");";
        }

        private static IEnumerable<DataRow> RowsOf(DataTable table, string planId)
        {
            return table.Rows.Cast<DataRow>().Where(r => RowReader.GetString(r, "planid") == planId);
        }

        #endregion
    }
}
