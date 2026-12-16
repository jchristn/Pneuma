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

    /// <summary>SqlServer entity resolution methods.</summary>
    internal class EntityResolutionMethods : SqlServerMethodsBase, IEntityResolutionMethods
    {
        internal EntityResolutionMethods(DatabaseDriverBase db) : base(db) { }

        /// <inheritdoc />
        public async Task<EntityResolution> CreateAsync(EntityResolution record, CancellationToken token = default)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            string sql =
                "INSERT INTO entityresolutions (id, tenantid, subjectid, jobid, nodetype, candidatename, normalizedname, creatednodeid, matchednodeid, matchednodename, score, method, decision, reason, editid, decidedbyuserid, decidedutc, createdutc, lastupdateutc) VALUES (" +
                Sanitizer.Str(record.Id) + ", " + Sanitizer.Str(record.TenantId) + ", " + Sanitizer.Str(record.SubjectId) + ", " + Sanitizer.Str(record.JobId) + ", " +
                Sanitizer.Str(record.NodeType) + ", " + Sanitizer.Str(record.CandidateName) + ", " + Sanitizer.Str(record.NormalizedName) + ", " +
                Sanitizer.Str(record.CreatedNodeId) + ", " + Sanitizer.Str(record.MatchedNodeId) + ", " + Sanitizer.Str(record.MatchedNodeName) + ", " +
                Sanitizer.Num(record.Score) + ", " + Sanitizer.Str(record.Method.ToString()) + ", " + Sanitizer.Str(record.Decision.ToString()) + ", " +
                Sanitizer.Str(record.Reason) + ", " + Sanitizer.Str(record.EditId) + ", " + Sanitizer.Str(record.DecidedByUserId) + ", " + Sanitizer.Ts(record.DecidedUtc) + ", " +
                Sanitizer.Ts(record.CreatedUtc) + ", " + Sanitizer.Ts(record.LastUpdateUtc) + ");";
            await Query(sql, token).ConfigureAwait(false);
            return record;
        }

        /// <inheritdoc />
        public async Task<EntityResolution?> ReadAsync(string tenantId, string id, CancellationToken token = default)
        {
            DataTable table = await Query("SELECT * FROM entityresolutions WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND id = " + Sanitizer.Str(id) + ";", token).ConfigureAwait(false);
            if (table.Rows.Count == 0) return null;
            return Map(table.Rows[0]);
        }

        /// <inheritdoc />
        public async Task<List<EntityResolution>> EnumerateBySubjectAsync(string tenantId, string subjectId, EntityResolutionDecisionEnum? decision, int skip, int maxResults, CancellationToken token = default)
        {
            string sql = "SELECT * FROM entityresolutions" + Where(tenantId, subjectId, decision) + " ORDER BY createdutc DESC, id DESC OFFSET " + Math.Max(0, skip).ToString(CultureInfo.InvariantCulture) + " ROWS FETCH NEXT " + Math.Max(1, maxResults).ToString(CultureInfo.InvariantCulture) + " ROWS ONLY;";
            DataTable table = await Query(sql, token).ConfigureAwait(false);
            List<EntityResolution> result = new List<EntityResolution>();
            foreach (DataRow row in table.Rows) result.Add(Map(row));
            return result;
        }

        /// <inheritdoc />
        public async Task<long> CountBySubjectAsync(string tenantId, string subjectId, EntityResolutionDecisionEnum? decision, CancellationToken token = default)
        {
            DataTable table = await Query("SELECT COUNT(*) AS cnt FROM entityresolutions" + Where(tenantId, subjectId, decision) + ";", token).ConfigureAwait(false);
            if (table.Rows.Count == 0) return 0;
            return RowReader.GetLong(table.Rows[0], "cnt");
        }

        /// <inheritdoc />
        public async Task<EntityResolution> UpdateDecisionAsync(EntityResolution record, CancellationToken token = default)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            record.LastUpdateUtc = DateTime.UtcNow;
            string sql = "UPDATE entityresolutions SET decision = " + Sanitizer.Str(record.Decision.ToString()) +
                ", method = " + Sanitizer.Str(record.Method.ToString()) +
                ", reason = " + Sanitizer.Str(record.Reason) +
                ", editid = " + Sanitizer.Str(record.EditId) +
                ", decidedbyuserid = " + Sanitizer.Str(record.DecidedByUserId) +
                ", decidedutc = " + Sanitizer.Ts(record.DecidedUtc) +
                ", lastupdateutc = " + Sanitizer.Ts(record.LastUpdateUtc) +
                " WHERE tenantid = " + Sanitizer.Str(record.TenantId) + " AND id = " + Sanitizer.Str(record.Id) + ";";
            await Query(sql, token).ConfigureAwait(false);
            return record;
        }

        /// <inheritdoc />
        public async Task DeleteByJobAsync(string tenantId, string jobId, bool onlyUndecided, CancellationToken token = default)
        {
            string keep = onlyUndecided ? " AND decidedbyuserid IS NULL;" : " AND NOT (decision = 'Distinct' AND decidedbyuserid IS NOT NULL);";
            await Query("DELETE FROM entityresolutions WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND jobid = " + Sanitizer.Str(jobId) + keep, token).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task DeleteBySubjectAsync(string tenantId, string subjectId, CancellationToken token = default)
        {
            await Query("DELETE FROM entityresolutions WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND subjectid = " + Sanitizer.Str(subjectId) + ";", token).ConfigureAwait(false);
        }

        private static string Where(string tenantId, string subjectId, EntityResolutionDecisionEnum? decision)
        {
            string where = " WHERE tenantid = " + Sanitizer.Str(tenantId) + " AND subjectid = " + Sanitizer.Str(subjectId);
            if (decision.HasValue) where += " AND decision = " + Sanitizer.Str(decision.Value.ToString());
            return where;
        }

        internal static EntityResolution Map(DataRow row)
        {
            return new EntityResolution
            {
                Id = RowReader.GetString(row, "id"),
                TenantId = RowReader.GetString(row, "tenantid"),
                SubjectId = RowReader.GetString(row, "subjectid"),
                JobId = RowReader.GetNullableString(row, "jobid"),
                NodeType = RowReader.GetString(row, "nodetype"),
                CandidateName = RowReader.GetString(row, "candidatename"),
                NormalizedName = RowReader.GetString(row, "normalizedname"),
                CreatedNodeId = RowReader.GetNullableString(row, "creatednodeid"),
                MatchedNodeId = RowReader.GetNullableString(row, "matchednodeid"),
                MatchedNodeName = RowReader.GetNullableString(row, "matchednodename"),
                Score = RowReader.GetDouble(row, "score"),
                Method = RowReader.GetEnum<EntityResolutionMethodEnum>(row, "method", EntityResolutionMethodEnum.Similarity),
                Decision = RowReader.GetEnum<EntityResolutionDecisionEnum>(row, "decision", EntityResolutionDecisionEnum.Review),
                Reason = RowReader.GetNullableString(row, "reason"),
                EditId = RowReader.GetNullableString(row, "editid"),
                DecidedByUserId = RowReader.GetNullableString(row, "decidedbyuserid"),
                DecidedUtc = RowReader.GetNullableDateTime(row, "decidedutc"),
                CreatedUtc = RowReader.GetDateTime(row, "createdutc"),
                LastUpdateUtc = RowReader.GetDateTime(row, "lastupdateutc")
            };
        }
    }
}
