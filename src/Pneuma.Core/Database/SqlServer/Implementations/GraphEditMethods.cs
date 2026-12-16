namespace Pneuma.Core.Database.SqlServer.Implementations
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

    /// <summary>SqlServer graph curation edit methods.</summary>
    internal class GraphEditMethods : SqlServerMethodsBase, IGraphEditMethods
    {
        internal GraphEditMethods(DatabaseDriverBase db) : base(db) { }

        /// <inheritdoc />
        public async Task<GraphEdit> CreateAsync(GraphEdit edit, CancellationToken token = default)
        {
            if (edit == null) throw new ArgumentNullException(nameof(edit));
            string sql =
                "INSERT INTO graphedits (id, tenantid, subjectid, entitykind, entityid, operation, beforejson, afterjson, reason, userid, revertseditid, revertedbyeditid, createdutc) VALUES (" +
                Sanitizer.Str(edit.Id) + ", " + Sanitizer.Str(edit.TenantId) + ", " + Sanitizer.Str(edit.SubjectId) + ", " +
                Sanitizer.Str(edit.EntityKind.ToString()) + ", " + Sanitizer.Str(edit.EntityId) + ", " + Sanitizer.Str(edit.Operation.ToString()) + ", " +
                Sanitizer.Str(edit.BeforeJson) + ", " + Sanitizer.Str(edit.AfterJson) + ", " + Sanitizer.Str(edit.Reason) + ", " +
                Sanitizer.Str(edit.UserId) + ", " + Sanitizer.Str(edit.RevertsEditId) + ", " + Sanitizer.Str(edit.RevertedByEditId) + ", " +
                Sanitizer.Ts(edit.CreatedUtc) + ");";
            await Query(sql, token).ConfigureAwait(false);
            return edit;
        }

        /// <inheritdoc />
        public async Task<GraphEdit?> ReadAsync(string tenantId, string id, CancellationToken token = default)
        {
            DataTable table = await Query("SELECT * FROM graphedits WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND id = " + Sanitizer.Str(id) + ";", token).ConfigureAwait(false);
            if (table.Rows.Count == 0) return null;
            return Map(table.Rows[0]);
        }

        /// <inheritdoc />
        public async Task<List<GraphEdit>> EnumerateBySubjectAsync(string tenantId, string subjectId, string? entityId, int skip, int maxResults, CancellationToken token = default)
        {
            string sql = "SELECT * FROM graphedits" + Where(tenantId, subjectId, entityId) + " ORDER BY createdutc DESC, id DESC OFFSET " + Math.Max(0, skip).ToString(CultureInfo.InvariantCulture) + " ROWS FETCH NEXT " + Math.Max(1, maxResults).ToString(CultureInfo.InvariantCulture) + " ROWS ONLY;";
            DataTable table = await Query(sql, token).ConfigureAwait(false);
            List<GraphEdit> result = new List<GraphEdit>();
            foreach (DataRow row in table.Rows) result.Add(Map(row));
            return result;
        }

        /// <inheritdoc />
        public async Task<long> CountBySubjectAsync(string tenantId, string subjectId, string? entityId, CancellationToken token = default)
        {
            DataTable table = await Query("SELECT COUNT(*) AS cnt FROM graphedits" + Where(tenantId, subjectId, entityId) + ";", token).ConfigureAwait(false);
            if (table.Rows.Count == 0) return 0;
            return RowReader.GetLong(table.Rows[0], "cnt");
        }

        /// <inheritdoc />
        public async Task<GraphEdit?> ReadLatestOpenForEntityAsync(string tenantId, string entityId, CancellationToken token = default)
        {
            string where = "* FROM graphedits WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND entityid = " + Sanitizer.Str(entityId) + " AND revertseditid IS NULL AND revertedbyeditid IS NULL";
            DataTable table = await Query("SELECT TOP (1) " + where + " ORDER BY createdutc DESC, id DESC;", token).ConfigureAwait(false);
            if (table.Rows.Count == 0) return null;
            return Map(table.Rows[0]);
        }

        /// <inheritdoc />
        public async Task MarkRevertedAsync(string tenantId, string id, string revertedByEditId, CancellationToken token = default)
        {
            await Query("UPDATE graphedits SET revertedbyeditid = " + Sanitizer.Str(revertedByEditId) + " WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND id = " + Sanitizer.Str(id) + ";", token).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task DeleteBySubjectAsync(string tenantId, string subjectId, CancellationToken token = default)
        {
            await Query("DELETE FROM graphedits WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND subjectid = " + Sanitizer.Str(subjectId) + ";", token).ConfigureAwait(false);
        }

        private static string Where(string tenantId, string subjectId, string? entityId)
        {
            string where = " WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND subjectid = " + Sanitizer.Str(subjectId);
            if (!String.IsNullOrEmpty(entityId)) where += " AND entityid = " + Sanitizer.Str(entityId);
            return where;
        }

        internal static GraphEdit Map(DataRow row)
        {
            return new GraphEdit
            {
                Id = RowReader.GetString(row, "id"),
                TenantId = RowReader.GetString(row, "tenantid"),
                SubjectId = RowReader.GetString(row, "subjectid"),
                EntityKind = RowReader.GetEnum<GraphEntityKindEnum>(row, "entitykind", GraphEntityKindEnum.Node),
                EntityId = RowReader.GetString(row, "entityid"),
                Operation = RowReader.GetEnum<GraphEditOperationEnum>(row, "operation", GraphEditOperationEnum.Update),
                BeforeJson = RowReader.GetNullableString(row, "beforejson"),
                AfterJson = RowReader.GetNullableString(row, "afterjson"),
                Reason = RowReader.GetNullableString(row, "reason"),
                UserId = RowReader.GetNullableString(row, "userid"),
                RevertsEditId = RowReader.GetNullableString(row, "revertseditid"),
                RevertedByEditId = RowReader.GetNullableString(row, "revertedbyeditid"),
                CreatedUtc = RowReader.GetDateTime(row, "createdutc")
            };
        }
    }
}
