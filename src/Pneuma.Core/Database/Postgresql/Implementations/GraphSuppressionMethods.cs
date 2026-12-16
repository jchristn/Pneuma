namespace Pneuma.Core.Database.Postgresql.Implementations
{
    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Globalization;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Database.Interfaces;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Models;

    /// <summary>Postgresql graph suppression methods.</summary>
    internal class GraphSuppressionMethods : PostgresqlMethodsBase, IGraphSuppressionMethods
    {
        internal GraphSuppressionMethods(DatabaseDriverBase db) : base(db) { }

        /// <inheritdoc />
        public async Task<GraphSuppression> CreateAsync(GraphSuppression suppression, CancellationToken token = default)
        {
            if (suppression == null) throw new ArgumentNullException(nameof(suppression));
            string sql =
                "INSERT INTO graphsuppressions (id, tenantid, subjectid, entitykind, nodetype, canonicalname, fromnodeid, tonodeid, edgetype, editid, createdbyuserid, createdutc) VALUES (" +
                Sanitizer.Str(suppression.Id) + ", " + Sanitizer.Str(suppression.TenantId) + ", " + Sanitizer.Str(suppression.SubjectId) + ", " +
                Sanitizer.Str(suppression.EntityKind.ToString()) + ", " + Sanitizer.Str(suppression.NodeType) + ", " + Sanitizer.Str(suppression.CanonicalName) + ", " +
                Sanitizer.Str(suppression.FromNodeId) + ", " + Sanitizer.Str(suppression.ToNodeId) + ", " + Sanitizer.Str(suppression.EdgeType) + ", " +
                Sanitizer.Str(suppression.EditId) + ", " + Sanitizer.Str(suppression.CreatedByUserId) + ", " + Sanitizer.Ts(suppression.CreatedUtc) + ");";
            await Query(sql, token).ConfigureAwait(false);
            return suppression;
        }

        /// <inheritdoc />
        public async Task<GraphSuppression?> ReadAsync(string tenantId, string id, CancellationToken token = default)
        {
            DataTable table = await Query("SELECT * FROM graphsuppressions WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND id = " + Sanitizer.Str(id) + ";", token).ConfigureAwait(false);
            if (table.Rows.Count == 0) return null;
            return Map(table.Rows[0]);
        }

        /// <inheritdoc />
        public async Task<List<GraphSuppression>> EnumerateBySubjectAsync(string tenantId, string subjectId, int skip, int maxResults, CancellationToken token = default)
        {
            string sql = "SELECT * FROM graphsuppressions WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND subjectid = " + Sanitizer.Str(subjectId) + " ORDER BY createdutc DESC, id DESC LIMIT " + Math.Max(1, maxResults).ToString(CultureInfo.InvariantCulture) + " OFFSET " + Math.Max(0, skip).ToString(CultureInfo.InvariantCulture) + ";";
            DataTable table = await Query(sql, token).ConfigureAwait(false);
            List<GraphSuppression> result = new List<GraphSuppression>();
            foreach (DataRow row in table.Rows) result.Add(Map(row));
            return result;
        }

        /// <inheritdoc />
        public async Task<long> CountBySubjectAsync(string tenantId, string subjectId, CancellationToken token = default)
        {
            DataTable table = await Query("SELECT COUNT(*) AS cnt FROM graphsuppressions WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND subjectid = " + Sanitizer.Str(subjectId) + ";", token).ConfigureAwait(false);
            if (table.Rows.Count == 0) return 0;
            return RowReader.GetLong(table.Rows[0], "cnt");
        }

        /// <inheritdoc />
        public async Task<bool> DeleteAsync(string tenantId, string id, CancellationToken token = default)
        {
            string where = " WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND id = " + Sanitizer.Str(id) + ";";
            return await DeleteIfExistsAsync("SELECT id FROM graphsuppressions" + where, "DELETE FROM graphsuppressions" + where, token).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task DeleteByEditAsync(string tenantId, string editId, CancellationToken token = default)
        {
            await Query("DELETE FROM graphsuppressions WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND editid = " + Sanitizer.Str(editId) + ";", token).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task DeleteBySubjectAsync(string tenantId, string subjectId, CancellationToken token = default)
        {
            await Query("DELETE FROM graphsuppressions WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND subjectid = " + Sanitizer.Str(subjectId) + ";", token).ConfigureAwait(false);
        }

        internal static GraphSuppression Map(DataRow row)
        {
            return new GraphSuppression
            {
                Id = RowReader.GetString(row, "id"),
                TenantId = RowReader.GetString(row, "tenantid"),
                SubjectId = RowReader.GetString(row, "subjectid"),
                EntityKind = RowReader.GetEnum<GraphEntityKindEnum>(row, "entitykind", GraphEntityKindEnum.Node),
                NodeType = RowReader.GetNullableString(row, "nodetype"),
                CanonicalName = RowReader.GetNullableString(row, "canonicalname"),
                FromNodeId = RowReader.GetNullableString(row, "fromnodeid"),
                ToNodeId = RowReader.GetNullableString(row, "tonodeid"),
                EdgeType = RowReader.GetNullableString(row, "edgetype"),
                EditId = RowReader.GetNullableString(row, "editid"),
                CreatedByUserId = RowReader.GetNullableString(row, "createdbyuserid"),
                CreatedUtc = RowReader.GetDateTime(row, "createdutc")
            };
        }
    }
}
