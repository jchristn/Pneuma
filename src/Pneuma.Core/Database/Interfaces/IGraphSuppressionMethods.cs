namespace Pneuma.Core.Database.Interfaces
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Models;

    /// <summary>Persistence for graph suppressions: facts ingestion must not re-create.</summary>
    public interface IGraphSuppressionMethods
    {
        /// <summary>Store a suppression.</summary>
        /// <param name="suppression">The suppression.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The stored suppression.</returns>
        Task<GraphSuppression> CreateAsync(GraphSuppression suppression, CancellationToken token = default);

        /// <summary>Read one suppression within a tenant.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="id">Suppression identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The suppression, or null when not found.</returns>
        Task<GraphSuppression?> ReadAsync(string tenantId, string id, CancellationToken token = default);

        /// <summary>List a page of a subject's suppressions, newest first.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="skip">Records to skip.</param>
        /// <param name="maxResults">Maximum records to return.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The page of suppressions.</returns>
        Task<List<GraphSuppression>> EnumerateBySubjectAsync(string tenantId, string subjectId, int skip, int maxResults, CancellationToken token = default);

        /// <summary>Count a subject's suppressions.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The number of suppressions.</returns>
        Task<long> CountBySubjectAsync(string tenantId, string subjectId, CancellationToken token = default);

        /// <summary>Delete one suppression.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="id">Suppression identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>True when a suppression was deleted.</returns>
        Task<bool> DeleteAsync(string tenantId, string id, CancellationToken token = default);

        /// <summary>Delete the suppressions a delete edit created.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="editId">The delete edit's identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>A task.</returns>
        Task DeleteByEditAsync(string tenantId, string editId, CancellationToken token = default);

        /// <summary>Delete all of a subject's suppressions.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>A task.</returns>
        Task DeleteBySubjectAsync(string tenantId, string subjectId, CancellationToken token = default);
    }
}
