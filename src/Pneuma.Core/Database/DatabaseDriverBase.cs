namespace Pneuma.Core.Database
{
    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database.Interfaces;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Helpers;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Observability;

    /// <summary>
    /// Abstract base class for provider-specific database drivers. Exposes domain-specific
    /// method interfaces and low-level query execution.
    /// </summary>
    public abstract class DatabaseDriverBase : IDisposable, IAsyncDisposable
    {
        #region Public-Members

        /// <summary>Database provider type.</summary>
        public abstract DatabaseTypeEnum DatabaseType { get; }

        /// <summary>Account methods.</summary>
        public IAccountMethods Accounts { get; protected set; } = null!;

        /// <summary>Tenant methods.</summary>
        public ITenantMethods Tenants { get; protected set; } = null!;

        /// <summary>Administrator methods.</summary>
        public IAdministratorMethods Administrators { get; protected set; } = null!;

        /// <summary>User methods.</summary>
        public IUserMethods Users { get; protected set; } = null!;

        /// <summary>Credential methods.</summary>
        public ICredentialMethods Credentials { get; protected set; } = null!;

        /// <summary>Authentication session methods.</summary>
        public IAuthSessionMethods Sessions { get; protected set; } = null!;

        /// <summary>Role methods.</summary>
        public IRoleMethods Roles { get; protected set; } = null!;

        /// <summary>Permission methods.</summary>
        public IPermissionMethods Permissions { get; protected set; } = null!;

        /// <summary>Role-permission map methods.</summary>
        public IRolePermissionMapMethods RolePermissionMaps { get; protected set; } = null!;

        /// <summary>User role assignment methods.</summary>
        public IUserRoleAssignmentMethods UserRoleAssignments { get; protected set; } = null!;

        /// <summary>Legacy user role map methods.</summary>
        public IUserRoleMapMethods UserRoleMaps { get; protected set; } = null!;

        /// <summary>Credential scope assignment methods.</summary>
        public ICredentialScopeAssignmentMethods CredentialScopeAssignments { get; protected set; } = null!;

        /// <summary>Audit methods.</summary>
        public IAuditMethods Audit { get; protected set; } = null!;

        /// <summary>Request history methods.</summary>
        public IRequestHistoryMethods RequestHistory { get; protected set; } = null!;

        /// <summary>Subject methods.</summary>
        public ISubjectMethods Subjects { get; protected set; } = null!;

        /// <summary>Subject link methods.</summary>
        public ISubjectLinkMethods SubjectLinks { get; protected set; } = null!;

        /// <summary>Ingestion job methods.</summary>
        public IIngestionJobMethods IngestionJobs { get; protected set; } = null!;

        /// <summary>Ingestion job event methods.</summary>
        public IIngestionJobEventMethods IngestionJobEvents { get; protected set; } = null!;


        /// <summary>IngestionJobAttemptMethods data access.</summary>
        public IIngestionJobAttemptMethods IngestionJobAttempts { get; protected set; } = null!;



        /// <summary>Crawl plan data access (plans, settings, secrets).</summary>
        public ICrawlPlanMethods CrawlPlans { get; protected set; } = null!;

        /// <summary>Crawl object data access (the per-plan delta baseline).</summary>
        public ICrawlObjectMethods CrawlObjects { get; protected set; } = null!;

        /// <summary>What crawl plans remember about their sources between runs.</summary>
        public ICrawlPlanStateMethods CrawlPlanStates { get; protected set; } = null!;

        /// <summary>Crawl operation and operation object data access.</summary>
        public ICrawlOperationMethods CrawlOperations { get; protected set; } = null!;

        /// <summary>Model runner methods.</summary>
        public IModelRunnerMethods ModelRunners { get; protected set; } = null!;

        /// <summary>Prompt methods.</summary>
        public IPromptMethods Prompts { get; protected set; } = null!;

        /// <summary>Per-subject prompt override methods.</summary>
        public ISubjectPromptMethods SubjectPrompts { get; protected set; } = null!;

        /// <summary>Persisted chat-turn (history) methods.</summary>
        public IChatTurnMethods ChatTurns { get; protected set; } = null!;

        /// <summary>Chat feedback methods.</summary>
        public IChatFeedbackMethods ChatFeedback { get; protected set; } = null!;

        /// <summary>Chat-turn performance-event methods.</summary>
        public IChatTurnPerfEventMethods ChatTurnPerfEvents { get; protected set; } = null!;

        /// <summary>Conversation-thread methods.</summary>
        public IChatThreadMethods ChatThreads { get; protected set; } = null!;

        /// <summary>Chat tool-call methods.</summary>
        public IChatToolCallMethods ChatToolCalls { get; protected set; } = null!;

        /// <summary>Evaluation ground-truth fact methods.</summary>
        public IEvalFactMethods EvalFacts { get; protected set; } = null!;

        /// <summary>Subject starter question methods.</summary>
        public ISubjectQuestionMethods SubjectQuestions { get; protected set; } = null!;

        /// <summary>Evaluation run methods.</summary>
        public IEvalRunMethods EvalRuns { get; protected set; } = null!;

        /// <summary>Evaluation result methods.</summary>
        public IEvalResultMethods EvalResults { get; protected set; } = null!;

        /// <summary>Ingestion tuning (singleton concurrency defaults) methods.</summary>
        public IIngestionTuningMethods IngestionTuning { get; protected set; } = null!;

        /// <summary>Tenant ontology methods.</summary>
        public IOntologyMethods Ontologies { get; protected set; } = null!;

        /// <summary>Ontology version methods (versions with their types, rules, and taxonomy concepts).</summary>
        public IOntologyVersionMethods OntologyVersions { get; protected set; } = null!;

        /// <summary>Ontology rule violation methods.</summary>
        public IOntologyViolationMethods OntologyViolations { get; protected set; } = null!;

        /// <summary>Background ontology operation methods.</summary>
        public IOntologyOperationMethods OntologyOperations { get; protected set; } = null!;

        /// <summary>Classification cache index methods.</summary>
        public IClassificationCacheMethods ClassificationCache { get; protected set; } = null!;

        /// <summary>Graph curation edit methods.</summary>
        public IGraphEditMethods GraphEdits { get; protected set; } = null!;

        /// <summary>Graph suppression methods.</summary>
        public IGraphSuppressionMethods GraphSuppressions { get; protected set; } = null!;

        /// <summary>Entity resolution outcome methods (the review queue and remembered decisions).</summary>
        public IEntityResolutionMethods EntityResolutions { get; protected set; } = null!;

        /// <summary>Named lease methods for singleton work across server instances.</summary>
        public ILeaseMethods Leases { get; protected set; } = null!;

        /// <summary>Name of the lease held while schema migrations are applied.</summary>
        public const string MigrationLeaseName = "schema-migrations";

        #endregion

        #region Public-Methods

        /// <summary>
        /// Initialize the driver: open connectivity, run migrations, and seed first-boot data.
        /// </summary>
        /// <param name="token">Cancellation token.</param>
        public abstract Task InitializeAsync(CancellationToken token = default);

        /// <summary>
        /// Execute a single query and return the resulting table.
        /// </summary>
        /// <param name="query">Query text.</param>
        /// <param name="isTransaction">Whether to run within a transaction.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Result table.</returns>
        public abstract Task<DataTable> ExecuteQueryAsync(string query, bool isTransaction = false, CancellationToken token = default);

        /// <summary>
        /// Execute multiple queries, optionally within a single transaction.
        /// </summary>
        /// <param name="queries">Query batch.</param>
        /// <param name="isTransaction">Whether to run within a transaction.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Result table of the final query.</returns>
        public abstract Task<DataTable> ExecuteQueriesAsync(IEnumerable<string> queries, bool isTransaction = false, CancellationToken token = default);

        /// <summary>
        /// Close the driver and release resources.
        /// </summary>
        /// <param name="token">Cancellation token.</param>
        public abstract Task CloseAsync(CancellationToken token = default);

        /// <summary>Dispose the driver.</summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>Dispose the driver asynchronously.</summary>
        /// <returns>A task.</returns>
        public async ValueTask DisposeAsync()
        {
            await CloseAsync().ConfigureAwait(false);
            Dispose(false);
            GC.SuppressFinalize(this);
        }

        #endregion

        #region Protected-Methods

        /// <summary>
        /// Dispose managed resources.
        /// </summary>
        /// <param name="disposing">True when called from Dispose.</param>
        protected virtual void Dispose(bool disposing)
        {
        }

        /// <summary>
        /// Run work (applying migrations) while holding the schema-migrations lease, so that several server instances
        /// starting together apply migrations one at a time. Waits up to five minutes for another instance to finish.
        /// </summary>
        /// <param name="work">The work to run.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>A task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when work is null.</exception>
        /// <exception cref="TimeoutException">Thrown when the lease is not acquired within five minutes.</exception>
        protected async Task RunUnderMigrationLeaseAsync(Func<Task> work, CancellationToken token)
        {
            if (work == null) throw new ArgumentNullException(nameof(work));
            string holder = InstanceIdentity.Id;
            DateTime deadline = DateTime.UtcNow.AddMinutes(5);
            while (true)
            {
                bool acquired = await Leases.TryAcquireAsync(MigrationLeaseName, holder, DateTime.UtcNow.AddMinutes(10), token).ConfigureAwait(false);
                PneumaMetrics.RecordLeaseAcquisition(MigrationLeaseName, acquired ? "acquired" : "busy");
                if (acquired) break;
                if (DateTime.UtcNow > deadline) throw new TimeoutException("Another server instance has held the schema-migrations lease for more than five minutes.");
                await Task.Delay(1000, token).ConfigureAwait(false);
            }

            try
            {
                await work().ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    await Leases.ReleaseAsync(MigrationLeaseName, holder, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // The lease lapses on its own if it cannot be released.
                }
            }
        }

        /// <summary>
        /// Load a query result into a table without the constraints the provider's schema implies. A result is read-only, and
        /// a unique index whose column holds several NULLs (for example the audit chain sequence of unsealed records) would
        /// otherwise fail the load.
        /// </summary>
        /// <param name="reader">The open reader.</param>
        /// <returns>The loaded table.</returns>
        /// <exception cref="ArgumentNullException">Thrown when reader is null.</exception>
        protected static DataTable LoadResultTable(IDataReader reader)
        {
            if (reader == null) throw new ArgumentNullException(nameof(reader));
            DataTable table = new DataTable();
            using (DataSet holder = new DataSet())
            {
                holder.EnforceConstraints = false;
                holder.Tables.Add(table);
                table.Load(reader);
                holder.Tables.Remove(table);
            }
            table.Constraints.Clear();
            return table;
        }

        #endregion
    }
}
