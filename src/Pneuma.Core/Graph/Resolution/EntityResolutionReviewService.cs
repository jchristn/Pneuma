namespace Pneuma.Core.Graph.Resolution
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Graph.Curation;
    using Pneuma.Core.Models;
    using Pneuma.Core.Observability;

    /// <summary>
    /// Applies a person's decision to an entity resolution outcome ingestion queued for review: merge the node ingestion created into
    /// the node it resembled, or mark the pair distinct so it is never suggested again. Callers authorize first.
    /// </summary>
    public class EntityResolutionReviewService
    {
        #region Private-Members

        private readonly DatabaseDriverBase _Db;
        private readonly GraphCurationService _Curation;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the service.</summary>
        /// <param name="db">Database driver.</param>
        /// <param name="curation">Graph curation service (performs the merge).</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public EntityResolutionReviewService(DatabaseDriverBase db, GraphCurationService curation)
        {
            _Db = db ?? throw new ArgumentNullException(nameof(db));
            _Curation = curation ?? throw new ArgumentNullException(nameof(curation));
        }

        #endregion

        #region Public-Methods

        /// <summary>Merge a queued pair: the node created for the mention is merged into the node it resembled.</summary>
        /// <param name="actor">Who is deciding.</param>
        /// <param name="id">Entity resolution identifier.</param>
        /// <param name="reason">Why, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The updated outcome.</returns>
        /// <exception cref="ArgumentNullException">Thrown when actor is null.</exception>
        /// <exception cref="GraphCurationException">Thrown for an unknown outcome (404), one already decided (409 NotPending), or a node that no longer exists (409 Gone).</exception>
        public async Task<EntityResolution> MergeAsync(GraphCurationActor actor, string id, string? reason, CancellationToken token = default)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            EntityResolution record = await RequirePendingAsync(actor.TenantId, id, token).ConfigureAwait(false);
            if (String.IsNullOrEmpty(record.CreatedNodeId) || String.IsNullOrEmpty(record.MatchedNodeId))
            {
                throw new GraphCurationException(409, "Gone", "The outcome does not name both nodes.");
            }

            GraphEdit edit;
            try
            {
                edit = await _Curation.MergeNodesAsync(actor, record.CreatedNodeId!, new GraphNodeMergeRequest
                {
                    IntoNodeId = record.MatchedNodeId,
                    Reason = String.IsNullOrWhiteSpace(reason) ? "Entity resolution review: same entity (" + record.Id + ")" : reason
                }, false, token).ConfigureAwait(false);
            }
            catch (GraphCurationException e) when (e.StatusCode == 404)
            {
                throw new GraphCurationException(409, "Gone", "One of the two nodes no longer exists; it may have been merged or deleted already.");
            }

            record.Decision = EntityResolutionDecisionEnum.Merged;
            record.EditId = edit.Id;
            return await DecideAsync(actor, record, reason, token).ConfigureAwait(false);
        }

        /// <summary>Mark a queued pair distinct: both nodes stay, and the pair is never suggested again.</summary>
        /// <param name="actor">Who is deciding.</param>
        /// <param name="id">Entity resolution identifier.</param>
        /// <param name="reason">Why, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The updated outcome.</returns>
        /// <exception cref="ArgumentNullException">Thrown when actor is null.</exception>
        /// <exception cref="GraphCurationException">Thrown for an unknown outcome (404) or one already decided (409 NotPending).</exception>
        public async Task<EntityResolution> DistinctAsync(GraphCurationActor actor, string id, string? reason, CancellationToken token = default)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            EntityResolution record = await RequirePendingAsync(actor.TenantId, id, token).ConfigureAwait(false);
            record.Decision = EntityResolutionDecisionEnum.Distinct;
            EntityResolution updated = await DecideAsync(actor, record, reason, token).ConfigureAwait(false);
            await AuditAsync(actor, updated, "Marked '" + updated.CandidateName + "' distinct from '" + updated.MatchedNodeName + "' (" + updated.MatchedNodeId + ")", token).ConfigureAwait(false);
            return updated;
        }

        #endregion

        #region Private-Methods

        private async Task<EntityResolution> RequirePendingAsync(string tenantId, string id, CancellationToken token)
        {
            if (String.IsNullOrWhiteSpace(id)) throw new GraphCurationException(404, "NotFound", "Entity resolution not found.");
            EntityResolution? record = await _Db.EntityResolutions.ReadAsync(tenantId, id, token).ConfigureAwait(false);
            if (record == null) throw new GraphCurationException(404, "NotFound", "Entity resolution not found.");
            if (record.Decision != EntityResolutionDecisionEnum.Review)
            {
                throw new GraphCurationException(409, "NotPending", "This outcome was already decided (" + record.Decision + ").");
            }
            return record;
        }

        private async Task<EntityResolution> DecideAsync(GraphCurationActor actor, EntityResolution record, string? reason, CancellationToken token)
        {
            DateTime now = DateTime.UtcNow;
            record.DecidedByUserId = actor.UserId;
            record.DecidedUtc = now;
            record.LastUpdateUtc = now;
            if (!String.IsNullOrWhiteSpace(reason))
            {
                string text = reason!.Trim();
                record.Reason = text.Length > 1000 ? text.Substring(0, 1000) : text;
            }
            EntityResolution updated = await _Db.EntityResolutions.UpdateDecisionAsync(record, token).ConfigureAwait(false);
            PneumaMetrics.RecordEntityResolution(EntityResolutionMethodEnum.Manual.ToString(), record.Decision.ToString());
            return updated;
        }

        private async Task AuditAsync(GraphCurationActor actor, EntityResolution record, string note, CancellationToken token)
        {
            try
            {
                await _Db.Audit.CreateAsync(new AuditRecord
                {
                    EventType = AuditEventTypeEnum.GraphEdit,
                    TenantId = actor.TenantId,
                    UserId = actor.UserId,
                    ResourceId = record.Id,
                    RequiredResourceType = ResourceTypeEnum.GraphNode,
                    RequiredOperation = OperationTypeEnum.Write,
                    HttpMethod = actor.HttpMethod,
                    UrlPath = actor.UrlPath,
                    SourceIp = actor.SourceIp,
                    DenialReason = note + " (entity resolution " + record.Id + ", subject " + record.SubjectId + ")" +
                        (String.IsNullOrEmpty(record.Reason) ? String.Empty : ": " + record.Reason)
                }, token).ConfigureAwait(false);
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                // Audit is best-effort; the outcome row records the decision.
            }
        }

        #endregion
    }
}
