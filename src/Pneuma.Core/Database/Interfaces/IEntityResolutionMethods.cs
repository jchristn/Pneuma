namespace Pneuma.Core.Database.Interfaces
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Models;

    /// <summary>Persistence for entity resolution outcomes: the review queue and the remembered decisions.</summary>
    public interface IEntityResolutionMethods
    {
        /// <summary>Store an outcome.</summary>
        /// <param name="record">The outcome.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The stored outcome.</returns>
        Task<EntityResolution> CreateAsync(EntityResolution record, CancellationToken token = default);

        /// <summary>Read one outcome within a tenant.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="id">Record identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The outcome, or null when not found.</returns>
        Task<EntityResolution?> ReadAsync(string tenantId, string id, CancellationToken token = default);

        /// <summary>List a page of a subject's outcomes, newest first, optionally of one decision.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="decision">Only outcomes with this decision, or null for all.</param>
        /// <param name="skip">Records to skip.</param>
        /// <param name="maxResults">Maximum records to return.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The page of outcomes.</returns>
        Task<List<EntityResolution>> EnumerateBySubjectAsync(string tenantId, string subjectId, EntityResolutionDecisionEnum? decision, int skip, int maxResults, CancellationToken token = default);

        /// <summary>Count a subject's outcomes, optionally of one decision.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="decision">Only outcomes with this decision, or null for all.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The number of outcomes.</returns>
        Task<long> CountBySubjectAsync(string tenantId, string subjectId, EntityResolutionDecisionEnum? decision, CancellationToken token = default);

        /// <summary>Record a decision on an outcome: its decision, method, reason, edit, deciding user, and time.</summary>
        /// <param name="record">The outcome with the new decision fields.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The updated outcome.</returns>
        Task<EntityResolution> UpdateDecisionAsync(EntityResolution record, CancellationToken token = default);

        /// <summary>
        /// Delete a job's outcomes. With <paramref name="onlyUndecided"/> (a retried job clearing its earlier attempt), only
        /// outcomes no person has decided are removed; otherwise (the job is deleted) everything but the Distinct decisions a
        /// person made, which are about names rather than the job.
        /// </summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="jobId">Ingestion job identifier.</param>
        /// <param name="onlyUndecided">True to remove only outcomes no person has decided.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>A task.</returns>
        Task DeleteByJobAsync(string tenantId, string jobId, bool onlyUndecided, CancellationToken token = default);

        /// <summary>Delete all of a subject's outcomes.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>A task.</returns>
        Task DeleteBySubjectAsync(string tenantId, string subjectId, CancellationToken token = default);
    }
}
