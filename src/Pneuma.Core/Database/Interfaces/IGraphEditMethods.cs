namespace Pneuma.Core.Database.Interfaces
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Models;

    /// <summary>Persistence for graph curation edit records.</summary>
    public interface IGraphEditMethods
    {
        /// <summary>Store an edit record.</summary>
        /// <param name="edit">The edit.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The stored edit.</returns>
        Task<GraphEdit> CreateAsync(GraphEdit edit, CancellationToken token = default);

        /// <summary>Read one edit within a tenant.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="id">Edit identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The edit, or null when not found.</returns>
        Task<GraphEdit?> ReadAsync(string tenantId, string id, CancellationToken token = default);

        /// <summary>List a subject's edits, newest first.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="entityId">Optional node or edge identifier to filter by.</param>
        /// <param name="skip">Records to skip.</param>
        /// <param name="maxResults">Maximum records to return.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The page of edits.</returns>
        Task<List<GraphEdit>> EnumerateBySubjectAsync(string tenantId, string subjectId, string? entityId, int skip, int maxResults, CancellationToken token = default);

        /// <summary>Count a subject's edits.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="entityId">Optional node or edge identifier to filter by.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The number of edits.</returns>
        Task<long> CountBySubjectAsync(string tenantId, string subjectId, string? entityId, CancellationToken token = default);

        /// <summary>
        /// Read the newest edit of an element that is neither a revert nor reverted: the edit a revert of that element
        /// would undo next.
        /// </summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="entityId">Node or edge identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The edit, or null when there is none.</returns>
        Task<GraphEdit?> ReadLatestOpenForEntityAsync(string tenantId, string entityId, CancellationToken token = default);

        /// <summary>Record that an edit was reverted.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="id">Identifier of the reverted edit.</param>
        /// <param name="revertedByEditId">Identifier of the edit that reverted it.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>A task.</returns>
        Task MarkRevertedAsync(string tenantId, string id, string revertedByEditId, CancellationToken token = default);

        /// <summary>Delete all of a subject's edits.</summary>
        /// <param name="tenantId">Tenant identifier.</param>
        /// <param name="subjectId">Subject identifier.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>A task.</returns>
        Task DeleteBySubjectAsync(string tenantId, string subjectId, CancellationToken token = default);
    }
}
