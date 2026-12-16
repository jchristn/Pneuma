namespace Pneuma.Core.Provenance
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Models;
    using Pneuma.Core.Observability;

    /// <summary>Walks the sealed audit records in sequence, recomputing each hash and checking each link.</summary>
    public class AuditChainVerifier
    {
        #region Private-Members

        private const int _PageSize = 1000;
        private readonly DatabaseDriverBase _Db;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the verifier.</summary>
        /// <param name="db">Database driver.</param>
        /// <exception cref="ArgumentNullException">Thrown when db is null.</exception>
        public AuditChainVerifier(DatabaseDriverBase db)
        {
            _Db = db ?? throw new ArgumentNullException(nameof(db));
        }

        #endregion

        #region Public-Methods

        /// <summary>Verify the chain.</summary>
        /// <param name="fromSequence">First sequence to check; null starts at the oldest sealed record.</param>
        /// <param name="maxRecords">Most records to check (1 to 1000000).</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The verification result.</returns>
        public async Task<AuditChainVerification> VerifyAsync(long? fromSequence, int maxRecords, CancellationToken token = default)
        {
            int limit = Math.Clamp(maxRecords, 1, 1000000);
            AuditChainVerification result = new AuditChainVerification();
            result.UnsealedCount = await _Db.Audit.CountUnsealedAsync(token).ConfigureAwait(false);

            long next = Math.Max(0, fromSequence ?? 0);
            AuditRecord? previous = null;
            bool first = true;

            while (result.Checked < limit)
            {
                token.ThrowIfCancellationRequested();
                int page = (int)Math.Min(_PageSize, limit - result.Checked);
                List<AuditRecord> records = await _Db.Audit.EnumerateSealedAsync(next, page, token).ConfigureAwait(false);
                if (records.Count == 0) break;

                foreach (AuditRecord record in records)
                {
                    long sequence = record.Sequence ?? -1;
                    if (first)
                    {
                        result.FirstSequence = sequence;
                        result.AnchorHash = record.PreviousHash;
                        first = false;
                    }
                    else if (previous != null)
                    {
                        if (sequence != (previous.Sequence ?? -1) + 1)
                        {
                            return Broken(result, sequence, "Sequence " + ((previous.Sequence ?? -1) + 1) + " is missing: a sealed record was deleted.");
                        }
                        if (!String.Equals(record.PreviousHash, previous.Hash, StringComparison.Ordinal))
                        {
                            return Broken(result, sequence, "The record's previous hash does not match the hash of record " + previous.Sequence + ".");
                        }
                    }

                    string expected = AuditChainHasher.Compute(record);
                    if (!String.Equals(expected, record.Hash, StringComparison.Ordinal))
                    {
                        return Broken(result, sequence, "The record's contents do not match its hash: it was changed after it was sealed.");
                    }

                    result.Checked++;
                    result.LastSequence = sequence;
                    previous = record;
                    next = sequence + 1;
                    if (result.Checked >= limit) break;
                }

                if (records.Count < page) break;
            }

            if (result.Checked >= limit)
            {
                List<AuditRecord> more = await _Db.Audit.EnumerateSealedAsync(next, 1, token).ConfigureAwait(false);
                result.Truncated = more.Count > 0;
            }

            PneumaMetrics.RecordAuditChainVerification("valid");
            return result;
        }

        #endregion

        #region Private-Methods

        private static AuditChainVerification Broken(AuditChainVerification result, long sequence, string reason)
        {
            result.Valid = false;
            result.BrokenAtSequence = sequence;
            result.Reason = reason;
            PneumaMetrics.RecordAuditChainVerification("broken");
            return result;
        }

        #endregion
    }
}
