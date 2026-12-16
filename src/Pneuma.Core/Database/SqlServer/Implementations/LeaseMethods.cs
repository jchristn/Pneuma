namespace Pneuma.Core.Database.SqlServer.Implementations
{
    using System;
    using System.Data;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Database.Interfaces;
    using Pneuma.Core.Models;

    /// <summary>SqlServer lease methods.</summary>
    internal class LeaseMethods : SqlServerMethodsBase, ILeaseMethods
    {
        internal LeaseMethods(DatabaseDriverBase db) : base(db) { }

        /// <inheritdoc />
        public async Task<bool> TryAcquireAsync(string name, string holder, DateTime expiresUtc, CancellationToken token = default)
        {
            if (String.IsNullOrWhiteSpace(name)) throw new ArgumentNullException(nameof(name));
            if (String.IsNullOrWhiteSpace(holder)) throw new ArgumentNullException(nameof(holder));
            DateTime now = DateTime.UtcNow;

            // Three steps that are each atomic on every provider: create the row if it is missing, take it over when it is
            // free, lapsed, or already ours, then read who holds it.
            try
            {
                await Query("IF NOT EXISTS (SELECT 1 FROM leases WHERE name = " + Sanitizer.Str(name) + ") INSERT INTO leases (name, holder, expiresutc, updatedutc) VALUES (" + Sanitizer.Str(name) + ", " + Sanitizer.Str(holder) + ", " + Sanitizer.Ts(expiresUtc) + ", " + Sanitizer.Ts(now) + ");", token).ConfigureAwait(false);
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                // Another instance inserted the row at the same moment; the conditional update below decides.
            }

            await Query(
                "UPDATE leases SET holder = " + Sanitizer.Str(holder) + ", expiresutc = " + Sanitizer.Ts(expiresUtc) + ", updatedutc = " + Sanitizer.Ts(now) +
                " WHERE name = " + Sanitizer.Str(name) + " AND (holder = " + Sanitizer.Str(holder) + " OR expiresutc < " + Sanitizer.Ts(now) + ");",
                token).ConfigureAwait(false);

            Lease? lease = await ReadAsync(name, token).ConfigureAwait(false);
            return lease != null && String.Equals(lease.Holder, holder, StringComparison.Ordinal) && lease.ExpiresUtc > now;
        }

        /// <inheritdoc />
        public async Task ReleaseAsync(string name, string holder, CancellationToken token = default)
        {
            await Query(
                "UPDATE leases SET expiresutc = " + Sanitizer.Ts(DateTime.UnixEpoch) + ", updatedutc = " + Sanitizer.Ts(DateTime.UtcNow) +
                " WHERE name = " + Sanitizer.Str(name) + " AND holder = " + Sanitizer.Str(holder) + ";",
                token).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<Lease?> ReadAsync(string name, CancellationToken token = default)
        {
            DataTable table = await Query("SELECT * FROM leases WHERE name = " + Sanitizer.Str(name) + ";", token).ConfigureAwait(false);
            if (table.Rows.Count == 0) return null;
            DataRow row = table.Rows[0];
            return new Lease
            {
                Name = RowReader.GetString(row, "name"),
                Holder = RowReader.GetString(row, "holder"),
                ExpiresUtc = RowReader.GetDateTime(row, "expiresutc"),
                UpdatedUtc = RowReader.GetDateTime(row, "updatedutc")
            };
        }
    }
}
