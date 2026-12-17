namespace Pneuma.Core.Database.Interfaces
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// What a crawl plan remembers about its source between runs (a delta link per drive, a watermark, the last change
    /// seen). A run's changes are stored as pending under its operation and only become the plan's state when the
    /// operation succeeds, so a failed run is repeated from where the last good one ended.
    /// </summary>
    public interface ICrawlPlanStateMethods
    {
        /// <summary>Read a plan's committed state.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="planId">Plan identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Values by name; empty when nothing was committed.</returns>
        Task<Dictionary<string, string>> ReadAsync(string tenantId, string planId, CancellationToken token = default);

        /// <summary>Store an operation's pending changes, discarding any other operation's.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="planId">Plan identifier.</param>
        /// <param name="operationId">Operation identifier.</param>
        /// <param name="changes">New values by name; a null value removes the name.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>A task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation or the changes are missing.</exception>
        Task SavePendingAsync(string tenantId, string planId, string operationId, Dictionary<string, string?> changes, CancellationToken token = default);

        /// <summary>Make an operation's pending changes the plan's state. Does nothing when there are none.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="planId">Plan identifier.</param>
        /// <param name="operationId">Operation identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>A task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation is missing.</exception>
        Task CommitAsync(string tenantId, string planId, string operationId, CancellationToken token = default);

        /// <summary>Discard an operation's pending changes.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="planId">Plan identifier.</param>
        /// <param name="operationId">Operation identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>A task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation is missing.</exception>
        Task DiscardAsync(string tenantId, string planId, string operationId, CancellationToken token = default);
    }
}
