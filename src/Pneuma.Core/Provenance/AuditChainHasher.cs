namespace Pneuma.Core.Provenance
{
    using System;
    using System.Globalization;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.Json;
    using Pneuma.Core.Models;

    /// <summary>
    /// Computes the hash that links an audit record into the chain: SHA-256 over a fixed, ordered JSON array of the record's
    /// fields, its sequence, and the previous record's hash.
    /// </summary>
    public static class AuditChainHasher
    {
        #region Public-Members

        /// <summary>The previous hash of the first record in a chain: 64 zeros.</summary>
        public static readonly string GenesisHash = new string('0', 64);

        #endregion

        #region Public-Methods

        /// <summary>Compute a record's chain hash from its fields, <see cref="AuditRecord.Sequence"/>, and <see cref="AuditRecord.PreviousHash"/>.</summary>
        /// <param name="record">The record.</param>
        /// <returns>Lowercase hex SHA-256.</returns>
        /// <exception cref="ArgumentNullException">Thrown when record is null.</exception>
        public static string Compute(AuditRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            string?[] fields = new string?[]
            {
                "pneuma-audit-v1",
                record.Id,
                record.EventType.ToString(),
                record.TenantId,
                record.UserId,
                record.CredentialId,
                record.SessionId,
                record.ResourceId,
                record.PrincipalType?.ToString(),
                record.AuthScheme?.ToString(),
                record.RequestId,
                record.HttpMethod,
                record.UrlPath,
                record.SourceIp,
                record.AuthenticationResult?.ToString(),
                record.AuthorizationResult?.ToString(),
                record.RequiredResourceType?.ToString(),
                record.RequiredOperation?.ToString(),
                record.DenialReason,
                record.BypassReason,
                record.StatusCode?.ToString(CultureInfo.InvariantCulture),
                record.CreatedUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
                record.Sequence?.ToString(CultureInfo.InvariantCulture),
                record.PreviousHash
            };
            byte[] canonical = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields));
            return Convert.ToHexString(SHA256.HashData(canonical)).ToLowerInvariant();
        }

        #endregion
    }
}
