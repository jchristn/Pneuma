namespace Pneuma.Core.Database.Interfaces
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Models;
    using Pneuma.Core.Ingestion.Models;

    /// <summary>
    /// Audit record data access methods.
    /// </summary>
    public interface IAuditMethods
    {
        /// <summary>Insert an audit record.</summary>
        /// <param name="record">Record to insert.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Created record.</returns>
        Task<AuditRecord> CreateAsync(AuditRecord record, CancellationToken token = default);

        /// <summary>Read an audit record by identifier.</summary>
        /// <param name="id">Record identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Record, or null if not found.</returns>
        Task<AuditRecord?> ReadAsync(string id, CancellationToken token = default);

        /// <summary>Enumerate audit records for a tenant, most recent first, with a limit.</summary>
        /// <param name="tenantId">Tenant identifier, or null for all tenants (admin).</param>
        /// <param name="maxResults">Maximum records to return.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Records.</returns>
        Task<List<AuditRecord>> EnumerateAsync(string? tenantId, int maxResults, CancellationToken token = default);

        /// <summary>Prune audit records older than the given UTC cutoff.</summary>
        /// <param name="olderThanUtc">UTC cutoff.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Number of rows deleted.</returns>
        Task<int> PruneAsync(DateTime olderThanUtc, CancellationToken token = default);
    

        /// <summary>List the oldest records not yet sealed into the audit chain, in sealing order (creation time, then id).</summary>
        /// <param name="maxResults">Maximum records to return.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Unsealed records, oldest first.</returns>
        Task<List<AuditRecord>> EnumerateUnsealedAsync(int maxResults, CancellationToken token = default);

        /// <summary>Count the records not yet sealed into the audit chain.</summary>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The number of unsealed records.</returns>
        Task<long> CountUnsealedAsync(CancellationToken token = default);

        /// <summary>Read the sealed record with the highest sequence.</summary>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The last sealed record, or null when nothing is sealed.</returns>
        Task<AuditRecord?> ReadLastSealedAsync(CancellationToken token = default);

        /// <summary>
        /// Seal one record: store its sequence, previous hash, hash, and sealing time. Only an unsealed record is changed.
        /// </summary>
        /// <param name="record">The record with <see cref="AuditRecord.Sequence"/>, <see cref="AuditRecord.PreviousHash"/>,
        /// <see cref="AuditRecord.Hash"/>, and <see cref="AuditRecord.SealedUtc"/> set.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>True when the record was sealed; false when it was already sealed or no longer exists.</returns>
        Task<bool> SealAsync(AuditRecord record, CancellationToken token = default);

        /// <summary>List sealed records in chain order starting at a sequence.</summary>
        /// <param name="fromSequence">First sequence to return (inclusive).</param>
        /// <param name="maxResults">Maximum records to return.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Sealed records ordered by sequence.</returns>
        Task<List<AuditRecord>> EnumerateSealedAsync(long fromSequence, int maxResults, CancellationToken token = default);
    }
}
