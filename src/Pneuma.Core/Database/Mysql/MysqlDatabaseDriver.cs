namespace Pneuma.Core.Database.Mysql
{
    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database.Mysql.Implementations;
    using Pneuma.Core.Database.Mysql.Queries;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Ingestion.Enums;
    using MySqlConnector;

    /// <summary>
    /// MySQL database driver. Serializes access with a semaphore to keep parity with the MySQL
    /// driver's execution model.
    /// </summary>
    public class MysqlDatabaseDriver : DatabaseDriverBase
    {
        #region Public-Members

        /// <inheritdoc />
        public override DatabaseTypeEnum DatabaseType { get { return DatabaseTypeEnum.Mysql; } }

        #endregion

        #region Private-Members

        private readonly DatabaseSettings _Settings;
        private readonly string _ConnectionString;
        private bool _Disposed = false;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate the MySQL driver.
        /// </summary>
        /// <param name="settings">Database settings.</param>
        /// <exception cref="ArgumentNullException">Thrown when settings is null.</exception>
        public MysqlDatabaseDriver(DatabaseSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            _Settings = settings;

            MySqlConnectionStringBuilder builder = new MySqlConnectionStringBuilder
            {
                Server = settings.Hostname,
                Port = (uint)settings.Port,
                Database = settings.DatabaseName,
                UserID = settings.Username,
                Password = settings.Password,
                AllowPublicKeyRetrieval = true,
                SslMode = MySqlSslMode.None
            };
            _ConnectionString = builder.ToString();

            Accounts = new AccountMethods(this);
            Tenants = new TenantMethods(this);
            Administrators = new AdministratorMethods(this);
            Users = new UserMethods(this);
            Credentials = new CredentialMethods(this);
            Sessions = new AuthSessionMethods(this);
            Roles = new RoleMethods(this);
            Permissions = new PermissionMethods(this);
            RolePermissionMaps = new RolePermissionMapMethods(this);
            UserRoleAssignments = new UserRoleAssignmentMethods(this);
            UserRoleMaps = new UserRoleMapMethods(this);
            CredentialScopeAssignments = new CredentialScopeAssignmentMethods(this);
            Audit = new AuditMethods(this);
            RequestHistory = new RequestHistoryMethods(this);
            Subjects = new SubjectMethods(this);
            SubjectLinks = new SubjectLinkMethods(this);
            IngestionJobs = new IngestionJobMethods(this);
            IngestionJobEvents = new IngestionJobEventMethods(this);
            ModelRunners = new ModelRunnerMethods(this);
            Prompts = new PromptMethods(this);
            SubjectPrompts = new SubjectPromptMethods(this);
            ChatTurns = new ChatTurnMethods(this);
            ChatFeedback = new ChatFeedbackMethods(this);
            ChatTurnPerfEvents = new ChatTurnPerfEventMethods(this);
            ChatThreads = new ChatThreadMethods(this);
            ChatToolCalls = new ChatToolCallMethods(this);
            EvalFacts = new EvalFactMethods(this);
            SubjectQuestions = new SubjectQuestionMethods(this);
            GraphEdits = new GraphEditMethods(this);
            GraphSuppressions = new GraphSuppressionMethods(this);
            EntityResolutions = new EntityResolutionMethods(this);
            Leases = new LeaseMethods(this);
            CrawlPlans = new CrawlPlanMethods(this);
            CrawlObjects = new CrawlObjectMethods(this);
            CrawlPlanStates = new CrawlPlanStateMethods(this);
            CrawlOperations = new CrawlOperationMethods(this);
            IngestionJobAttempts = new IngestionJobAttemptMethods(this);
            EvalRuns = new EvalRunMethods(this);
            EvalResults = new EvalResultMethods(this);
            IngestionTuning = new IngestionTuningMethods(this);
            Ontologies = new OntologyMethods(this);
            OntologyVersions = new OntologyVersionMethods(this);
            OntologyViolations = new OntologyViolationMethods(this);
            OntologyOperations = new OntologyOperationMethods(this);
            ClassificationCache = new ClassificationCacheMethods(this);
        }

        #endregion

        #region Public-Methods

        /// <inheritdoc />
        public override async Task InitializeAsync(CancellationToken token = default)
        {
            await ApplyMigrationsAsync(token).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public override async Task<DataTable> ExecuteQueryAsync(string query, bool isTransaction = false, CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(query)) throw new ArgumentNullException(nameof(query));

            // Server-grade providers use native connection pooling and open a fresh connection per call,
            // so outbound queries are not serialized here. Only SQLite (single-writer) serializes writes.
            DataTable table = new DataTable();
            using (MySqlConnection connection = new MySqlConnection(_ConnectionString))
            {
                await connection.OpenAsync(token).ConfigureAwait(false);
                using (MySqlCommand command = connection.CreateCommand())
                {
                    command.CommandText = query;
                    command.CommandTimeout = _Settings.CommandTimeoutSeconds;
                    using (MySqlDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
                    {
                        table = LoadResultTable(reader);
                    }
                }
            }
            return table;
        }

        /// <inheritdoc />
        public override async Task<DataTable> ExecuteQueriesAsync(IEnumerable<string> queries, bool isTransaction = false, CancellationToken token = default)
        {
            if (queries == null) throw new ArgumentNullException(nameof(queries));

            DataTable table = new DataTable();
            using (MySqlConnection connection = new MySqlConnection(_ConnectionString))
            {
                await connection.OpenAsync(token).ConfigureAwait(false);
                using (MySqlTransaction transaction = isTransaction ? connection.BeginTransaction() : null!)
                {
                    foreach (string query in queries)
                    {
                        if (String.IsNullOrEmpty(query)) continue;
                        using (MySqlCommand command = connection.CreateCommand())
                        {
                            if (transaction != null) command.Transaction = transaction;
                            command.CommandText = query;
                            command.CommandTimeout = _Settings.CommandTimeoutSeconds;
                            using (MySqlDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
                            {
                                table = LoadResultTable(reader);
                            }
                        }
                    }
                    if (transaction != null) await transaction.CommitAsync(token).ConfigureAwait(false);
                }
            }
            return table;
        }

        /// <inheritdoc />
        public override Task CloseAsync(CancellationToken token = default)
        {
            ReleasePool();
            return Task.CompletedTask;
        }

        #endregion

        #region Protected-Methods

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (_Disposed) return;
            _Disposed = true;
            if (disposing) ReleasePool();
            base.Dispose(disposing);
        }

        #endregion

        #region Private-Methods

        private void ReleasePool()
        {
            // Close this driver's idle pooled connections. The pool outlives the driver otherwise, and a process that
            // opens many short-lived drivers (one database per test case, for example) runs the server out of connections.
            try
            {
                using (MySqlConnection connection = new MySqlConnection(_ConnectionString))
                {
                    MySqlConnection.ClearPool(connection);
                }
            }
            catch (Exception)
            {
                // Best effort: the pool is released at process exit regardless.
            }
        }

        private async Task ApplyMigrationsAsync(CancellationToken token)
        {
            await ExecuteQueryAsync(
                "CREATE TABLE IF NOT EXISTS schema_migrations (version INT PRIMARY KEY, description TEXT, appliedutc VARCHAR(32) NOT NULL) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;",
                false, token).ConfigureAwait(false);

            await ExecuteQueryAsync(MysqlSchema.LeasesTable, false, token).ConfigureAwait(false);
            await RunUnderMigrationLeaseAsync(() => ApplyPendingMigrationsAsync(token), token).ConfigureAwait(false);
        }

        private async Task ApplyPendingMigrationsAsync(CancellationToken token)
        {
            DataTable applied = await ExecuteQueryAsync("SELECT version FROM schema_migrations;", false, token).ConfigureAwait(false);
            HashSet<int> appliedVersions = new HashSet<int>();
            foreach (DataRow row in applied.Rows)
            {
                appliedVersions.Add(RowReader.GetInt(row, "version"));
            }

            foreach (SchemaMigration migration in MysqlSchema.Migrations)
            {
                if (appliedVersions.Contains(migration.Version)) continue;

                await ExecuteQueriesAsync(migration.Statements, true, token).ConfigureAwait(false);

                string record =
                    "INSERT INTO schema_migrations (version, description, appliedutc) VALUES (" +
                    migration.Version + ", " + Sanitizer.Str(migration.Description) + ", " +
                    Sanitizer.Ts(DateTime.UtcNow) + ");";
                await ExecuteQueryAsync(record, false, token).ConfigureAwait(false);
            }
        }

        #endregion
    }
}
