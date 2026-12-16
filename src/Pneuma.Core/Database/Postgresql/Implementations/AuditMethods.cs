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
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Models;
    using Pneuma.Core.Ingestion.Models;

    /// <summary>PostgreSQL audit record methods.</summary>
    internal class AuditMethods : PostgresqlMethodsBase, IAuditMethods
    {
        internal AuditMethods(DatabaseDriverBase db) : base(db) { }

        /// <inheritdoc />
        public async Task<AuditRecord> CreateAsync(AuditRecord record, CancellationToken token = default)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            record.CreatedUtc = DateTime.UtcNow;

            string sql =
                "INSERT INTO audit (id, eventtype, tenantid, userid, credentialid, sessionid, resourceid, principaltype, authscheme, requestid, httpmethod, urlpath, sourceip, authenticationresult, authorizationresult, requiredresourcetype, requiredoperation, denialreason, bypassreason, statuscode, createdutc, sequence, previoushash, hash, sealedutc) VALUES (" +
                Sanitizer.Str(record.Id) + ", " + Sanitizer.Str(record.EventType.ToString()) + ", " +
                Sanitizer.Str(record.TenantId) + ", " + Sanitizer.Str(record.UserId) + ", " +
                Sanitizer.Str(record.CredentialId) + ", " + Sanitizer.Str(record.SessionId) + ", " +
                Sanitizer.Str(record.ResourceId) + ", " + Sanitizer.Str(NullableEnum(record.PrincipalType)) + ", " +
                Sanitizer.Str(NullableEnum(record.AuthScheme)) + ", " + Sanitizer.Str(record.RequestId) + ", " +
                Sanitizer.Str(record.HttpMethod) + ", " + Sanitizer.Str(record.UrlPath) + ", " +
                Sanitizer.Str(record.SourceIp) + ", " + Sanitizer.Str(NullableEnum(record.AuthenticationResult)) + ", " +
                Sanitizer.Str(NullableEnum(record.AuthorizationResult)) + ", " + Sanitizer.Str(NullableEnum(record.RequiredResourceType)) + ", " +
                Sanitizer.Str(NullableEnum(record.RequiredOperation)) + ", " + Sanitizer.Str(record.DenialReason) + ", " +
                Sanitizer.Str(record.BypassReason) + ", " + NullableInt(record.StatusCode) + ", " +
                Sanitizer.Ts(record.CreatedUtc) + ", NULL, NULL, NULL, NULL);";
            record.Sequence = null;
            record.PreviousHash = null;
            record.Hash = null;
            record.SealedUtc = null;
            await Query(sql, token).ConfigureAwait(false);
            return record;
        }

        /// <inheritdoc />
        public async Task<AuditRecord?> ReadAsync(string id, CancellationToken token = default)
        {
            DataTable table = await Query("SELECT * FROM audit WHERE id = " + Sanitizer.Str(id) + ";", token).ConfigureAwait(false);
            if (table.Rows.Count == 0) return null;
            return Map(table.Rows[0]);
        }

        /// <inheritdoc />
        public async Task<List<AuditRecord>> EnumerateAsync(string? tenantId, int maxResults, CancellationToken token = default)
        {
            string sql;
            if (tenantId == null)
            {
                sql = "SELECT * FROM audit ORDER BY createdutc DESC LIMIT " + maxResults.ToString(CultureInfo.InvariantCulture) + ";";
            }
            else
            {
                sql = "SELECT * FROM audit WHERE tenantid = " + Sanitizer.Str(tenantId) + " ORDER BY createdutc DESC LIMIT " + maxResults.ToString(CultureInfo.InvariantCulture) + ";";
            }

            DataTable table = await Query(sql, token).ConfigureAwait(false);
            List<AuditRecord> result = new List<AuditRecord>();
            foreach (DataRow row in table.Rows) result.Add(Map(row));
            return result;
        }

        /// <inheritdoc />
        public async Task<int> PruneAsync(DateTime olderThanUtc, CancellationToken token = default)
        {
            string where = " WHERE createdutc < " + Sanitizer.Ts(olderThanUtc);
            DataTable count = await Query("SELECT COUNT(*) AS cnt FROM audit" + where + ";", token).ConfigureAwait(false);
            int affected = count.Rows.Count == 0 ? 0 : RowReader.GetInt(count.Rows[0], "cnt");
            if (affected == 0) return 0;
            await Query("DELETE FROM audit" + where + ";", token).ConfigureAwait(false);
            return affected;
        }

        /// <inheritdoc />
        public async Task<List<AuditRecord>> EnumerateUnsealedAsync(int maxResults, CancellationToken token = default)
        {
            DataTable table = await Query("SELECT * FROM audit WHERE sequence IS NULL ORDER BY createdutc, id LIMIT " + Math.Max(1, maxResults).ToString(CultureInfo.InvariantCulture) + ";", token).ConfigureAwait(false);
            List<AuditRecord> result = new List<AuditRecord>();
            foreach (DataRow row in table.Rows) result.Add(Map(row));
            return result;
        }

        /// <inheritdoc />
        public async Task<long> CountUnsealedAsync(CancellationToken token = default)
        {
            DataTable table = await Query("SELECT COUNT(*) AS cnt FROM audit WHERE sequence IS NULL;", token).ConfigureAwait(false);
            if (table.Rows.Count == 0) return 0;
            return RowReader.GetLong(table.Rows[0], "cnt");
        }

        /// <inheritdoc />
        public async Task<AuditRecord?> ReadLastSealedAsync(CancellationToken token = default)
        {
            DataTable table = await Query("SELECT * FROM audit WHERE sequence IS NOT NULL ORDER BY sequence DESC LIMIT 1;", token).ConfigureAwait(false);
            if (table.Rows.Count == 0) return null;
            return Map(table.Rows[0]);
        }

        /// <inheritdoc />
        public async Task<bool> SealAsync(AuditRecord record, CancellationToken token = default)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            if (!record.Sequence.HasValue) throw new ArgumentException("A sealed record needs a sequence.", nameof(record));
            string where = " WHERE id = " + Sanitizer.Str(record.Id) + " AND sequence IS NULL";
            DataTable before = await Query("SELECT COUNT(*) AS cnt FROM audit" + where + ";", token).ConfigureAwait(false);
            if (before.Rows.Count == 0 || RowReader.GetLong(before.Rows[0], "cnt") == 0) return false;
            await Query(
                "UPDATE audit SET sequence = " + record.Sequence.Value.ToString(CultureInfo.InvariantCulture) +
                ", previoushash = " + Sanitizer.Str(record.PreviousHash) + ", hash = " + Sanitizer.Str(record.Hash) +
                ", sealedutc = " + Sanitizer.Ts(record.SealedUtc) + where + ";",
                token).ConfigureAwait(false);
            return true;
        }

        /// <inheritdoc />
        public async Task<List<AuditRecord>> EnumerateSealedAsync(long fromSequence, int maxResults, CancellationToken token = default)
        {
            DataTable table = await Query("SELECT * FROM audit WHERE sequence >= " + fromSequence.ToString(CultureInfo.InvariantCulture) + " ORDER BY sequence LIMIT " + Math.Max(1, maxResults).ToString(CultureInfo.InvariantCulture) + ";", token).ConfigureAwait(false);
            List<AuditRecord> result = new List<AuditRecord>();
            foreach (DataRow row in table.Rows) result.Add(Map(row));
            return result;
        }

        private static string? NullableEnum<T>(T? value) where T : struct, Enum
        {
            return value.HasValue ? value.Value.ToString() : null;
        }

        private static string NullableInt(int? value)
        {
            return value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "NULL";
        }

        internal static AuditRecord Map(DataRow row)
        {
            return new AuditRecord
            {
                Id = RowReader.GetString(row, "id"),
                EventType = RowReader.GetEnum<AuditEventTypeEnum>(row, "eventtype", AuditEventTypeEnum.AuthorizationDenied),
                TenantId = RowReader.GetNullableString(row, "tenantid"),
                UserId = RowReader.GetNullableString(row, "userid"),
                CredentialId = RowReader.GetNullableString(row, "credentialid"),
                SessionId = RowReader.GetNullableString(row, "sessionid"),
                ResourceId = RowReader.GetNullableString(row, "resourceid"),
                PrincipalType = RowReader.GetNullableEnum<PrincipalTypeEnum>(row, "principaltype"),
                AuthScheme = RowReader.GetNullableEnum<AuthSchemeEnum>(row, "authscheme"),
                RequestId = RowReader.GetNullableString(row, "requestid"),
                HttpMethod = RowReader.GetNullableString(row, "httpmethod"),
                UrlPath = RowReader.GetNullableString(row, "urlpath"),
                SourceIp = RowReader.GetNullableString(row, "sourceip"),
                AuthenticationResult = RowReader.GetNullableEnum<AuthenticationResultEnum>(row, "authenticationresult"),
                AuthorizationResult = RowReader.GetNullableEnum<AuthorizationResultEnum>(row, "authorizationresult"),
                RequiredResourceType = RowReader.GetNullableEnum<ResourceTypeEnum>(row, "requiredresourcetype"),
                RequiredOperation = RowReader.GetNullableEnum<OperationTypeEnum>(row, "requiredoperation"),
                DenialReason = RowReader.GetNullableString(row, "denialreason"),
                BypassReason = RowReader.GetNullableString(row, "bypassreason"),
                StatusCode = (row["statuscode"] == null || row["statuscode"] == DBNull.Value) ? (int?)null : RowReader.GetInt(row, "statuscode"),
                CreatedUtc = RowReader.GetDateTime(row, "createdutc"),
                Sequence = (row["sequence"] == null || row["sequence"] == DBNull.Value) ? (long?)null : RowReader.GetLong(row, "sequence"),
                PreviousHash = RowReader.GetNullableString(row, "previoushash"),
                Hash = RowReader.GetNullableString(row, "hash"),
                SealedUtc = RowReader.GetNullableDateTime(row, "sealedutc")
            };
        }
    }
}
