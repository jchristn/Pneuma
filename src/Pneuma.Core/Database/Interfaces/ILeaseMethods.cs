namespace Pneuma.Core.Database.Interfaces
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Models;

    /// <summary>Named, time-limited leases that let one of several server instances do singleton work.</summary>
    public interface ILeaseMethods
    {
        /// <summary>
        /// Acquire the lease, or renew it when this holder already has it. Succeeds when the lease is free, has lapsed,
        /// or is held by the same holder.
        /// </summary>
        /// <param name="name">Lease name.</param>
        /// <param name="holder">Instance identifier of the caller.</param>
        /// <param name="expiresUtc">When the lease should lapse unless renewed.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>True when the caller holds the lease after the call.</returns>
        Task<bool> TryAcquireAsync(string name, string holder, DateTime expiresUtc, CancellationToken token = default);

        /// <summary>Release the lease when this holder has it; otherwise do nothing.</summary>
        /// <param name="name">Lease name.</param>
        /// <param name="holder">Instance identifier of the caller.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>A task.</returns>
        Task ReleaseAsync(string name, string holder, CancellationToken token = default);

        /// <summary>Read a lease.</summary>
        /// <param name="name">Lease name.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The lease, or null when it has never been taken.</returns>
        Task<Lease?> ReadAsync(string name, CancellationToken token = default);
    }
}
