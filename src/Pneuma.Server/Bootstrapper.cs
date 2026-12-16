namespace Pneuma.Server
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Database;
    using Pneuma.Core.Enums;
    using Pneuma.Core.Ingestion.Enums;
    using Pneuma.Core.Integrations.Abstractions;
    using Pneuma.Core.Integrations.Implementations;
    using Pneuma.Core.Integrations.Interfaces;
    using Pneuma.Core.Serialization;
    using Pneuma.Core.Storage;
    using Pneuma.Server.Services;
    using Pneuma.Core.Ingestion.Pipeline;
    using Pneuma.Core.Ingestion.Deletion;
    using Pneuma.Core.Ingestion.Prompts;
    using Pneuma.Core.Observability;
    using Pneuma.Server.Settings;
    using SyslogLogging;

    /// <summary>
    /// Composition root: loads settings, wires services, starts the server, runs maintenance, and
    /// handles graceful shutdown.
    /// </summary>
    public static class Bootstrapper
    {
        #region Public-Methods

        /// <summary>Run the application.</summary>
        /// <param name="args">Command-line arguments.</param>
        public static void Run(string[] args)
        {
            RunAsync(args).GetAwaiter().GetResult();
        }

        #endregion

        #region Private-Methods

        private static async Task RunAsync(string[] args)
        {
            AppSettings settings = LoadSettings(args);
            LoggingModule logging = BuildLogging(settings);
            logging.Info("[Bootstrapper] starting Pneuma server (database: " + settings.Database.Type + ")");

            DatabaseDriverBase database = await DatabaseDriverFactory.CreateAndInitializeAsync(settings.Database).ConfigureAwait(false);
            AuthenticationService authentication = new AuthenticationService(database, settings.Auth, logging);
            logging.Info("[Bootstrapper] database initialized; applying first-boot seed");
            Pneuma.Core.Database.TenantProvisionResult? seedAdmin = await FirstBootSeeder.SeedAsync(database, settings.Seed, authentication.Cipher).ConfigureAwait(false);
            if (seedAdmin != null && seedAdmin.CredentialCreated)
            {
                logging.Info("[Bootstrapper] default API key created for " + seedAdmin.User.Email
                    + " (accessKey=" + seedAdmin.AccessKey + ", secretKey=" + seedAdmin.SecretKey + "); this secret is shown once — store it now.");
            }

            AuthorizationService authorization = new AuthorizationService(database, logging);
            RequestHistoryCaptureService capture = new RequestHistoryCaptureService(database, settings.RequestHistory, logging);
            TelemetryService telemetry = new TelemetryService(settings.Telemetry, logging);

            IntegrationClients clients = BuildIntegrationClients(settings, logging);
            IArtifactStore artifactStore = BuildArtifactStore(settings, logging);
            ModelHealthMonitor modelHealth = new ModelHealthMonitor(database, authentication.Cipher, logging);

            if (settings.Diagnostics.RunStartupProbes)
            {
                List<IServiceProbe> probes = new List<IServiceProbe>();
                if (clients.DocumentAtom is IServiceProbe documentAtomProbe) probes.Add(documentAtomProbe);
                if (clients.Search is IServiceProbe searchProbe) probes.Add(searchProbe);
                if (clients.Graph is IServiceProbe graphProbe) probes.Add(graphProbe);

                ExternalServiceDiagnosticsService diagnostics = new ExternalServiceDiagnosticsService(probes, logging);
                await diagnostics.RunAsync(settings.Diagnostics.FailFastOnStartupProbe).ConfigureAwait(false);
            }

            // Per-tenant graph routing: each Pneuma tenant's graph lives in its own LiteGraph tenant, so graph
            // operations are resolved through a factory keyed by tenant (falling back to the default graph for
            // unprovisioned tenants).
            IntegrationResilienceSettings graphResilience = settings.Integrations.Resilience;
            LiteGraphRepositoryFactory graphFactory = new LiteGraphRepositoryFactory(
                settings.Integrations.LiteGraph.Endpoint,
                settings.Integrations.LiteGraph.BearerToken,
                graphResilience.TimeoutMilliseconds,
                graphResilience.MaxConcurrentRequests,
                graphResilience.RetryCount,
                graphResilience.RetryDelayMilliseconds,
                database,
                clients.Graph);

            // Provisioners create per-tenant resources on subordinate services when a Pneuma tenant is created:
            // a RecallDB tenant + default collection, and an isolated LiteGraph tenant + graph. The list is the
            // extension point for other subordinate services.
            LiteGraphTenantAdmin liteGraphAdmin = new LiteGraphTenantAdmin(settings.Integrations.LiteGraph.Endpoint, settings.Integrations.LiteGraph.BearerToken, logging);
            List<ITenantProvisioner> provisioners = new List<ITenantProvisioner>
            {
                new RecallDbTenantProvisioner(clients.Collections, settings.Integrations.RecallDb.DefaultCollectionName, settings.Integrations.RecallDb.DefaultCollectionDimensionality),
                new LiteGraphTenantProvisioner(database, liteGraphAdmin)
            };
            TenantProvisioningService provisioning = new TenantProvisioningService(provisioners, logging);

            // Runtime-adjustable ingestion concurrency: system defaults come from pneuma.json on first run and are
            // persisted (an ingestiontuning singleton) so later edits via the dashboard survive restarts; per-subject
            // overrides layer on top. The manager backs every stage gate + the job pool with a Padlock so changes
            // apply live. Seed the singleton from the configured settings if it does not yet exist.
            Pneuma.Core.Ingestion.Models.IngestionTuning ingestionTuningDefaults = new Pneuma.Core.Ingestion.Models.IngestionTuning
            {
                ContentRetrieval = settings.Ingestion.StageConcurrency.ContentRetrieval,
                TypeDetection = settings.Ingestion.StageConcurrency.TypeDetection,
                CellExtraction = settings.Ingestion.StageConcurrency.CellExtraction,
                Classification = settings.Ingestion.StageConcurrency.Classification,
                GraphMerge = settings.Ingestion.StageConcurrency.GraphMerge,
                Summarization = settings.Ingestion.StageConcurrency.Summarization,
                Chunking = settings.Ingestion.StageConcurrency.Chunking,
                Embedding = settings.Ingestion.StageConcurrency.Embedding,
                Indexing = settings.Ingestion.StageConcurrency.Indexing,
                MaxConcurrentTasks = settings.Ingestion.MaxConcurrentTasks,
                SummarizationConcurrency = settings.Ingestion.SummarizationConcurrency,
                SummarizationMinCellLength = settings.Ingestion.SummarizationMinCellLength,
                ClassificationBatchSize = settings.Ingestion.ClassificationBatchSize,
                ClassificationBatchOverlap = settings.Ingestion.ClassificationBatchOverlap,
                ClassificationBatchConcurrency = settings.Ingestion.ClassificationBatchConcurrency,
                StageTimeoutSeconds = settings.Ingestion.StageTimeoutSeconds
            };
            ConcurrencyManager concurrency = new ConcurrencyManager(ingestionTuningDefaults);
            await concurrency.InitializeAsync(database, CancellationToken.None).ConfigureAwait(false);

            PneumaServer server = new PneumaServer(settings, database, authentication, authorization, capture, graphFactory, clients.Vectors, clients.Search, clients.Collections, provisioning, modelHealth, artifactStore, clients.Blobs, concurrency, logging, telemetry);
            server.Atomizer = clients.DocumentAtom;
            server.Start();

            if (settings.S3.Enabled)
            {
                try
                {
                    await artifactStore.EnsureBucketsAsync().ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    logging.Warn("[Bootstrapper] S3 bucket initialization failed (continuing): " + e.Message);
                }
            }

            if (clients.Blobs is S3BlobStore s3Blobs)
            {
                try
                {
                    await s3Blobs.EnsureBucketAsync().ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    logging.Warn("[Bootstrapper] blob bucket '" + s3Blobs.Bucket + "' initialization failed (continuing; blob writes fail until it exists): " + e.Message);
                }
            }

            try
            {
                LiteGraphInitializer liteGraphInit = new LiteGraphInitializer(
                    settings.Integrations.LiteGraph.Endpoint,
                    settings.Integrations.LiteGraph.BearerToken,
                    settings.Integrations.LiteGraph.TenantGuid ?? String.Empty,
                    clients.Graph,
                    logging);
                await liteGraphInit.InitializeAsync().ConfigureAwait(false);
            }
            catch (Exception e)
            {
                logging.Warn("[Bootstrapper] LiteGraph initialization failed (continuing): " + e.Message);
            }

            try
            {
                // Provision subordinate-service resources (RecallDB tenant + default collection) for the
                // configured system tenant and every existing Pneuma tenant. Idempotent and best-effort, so a
                // subordinate service that is still starting up does not block boot.
                await provisioning.ProvisionAsync(settings.Integrations.RecallDb.TenantId, settings.Integrations.RecallDb.TenantName, CancellationToken.None).ConfigureAwait(false);
                List<Pneuma.Core.Models.Tenant> existingTenants = await database.Tenants.EnumerateAsync(CancellationToken.None).ConfigureAwait(false);
                foreach (Pneuma.Core.Models.Tenant existingTenant in existingTenants)
                {
                    await provisioning.ProvisionAsync(existingTenant.Id, existingTenant.Name, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception e)
            {
                logging.Warn("[Bootstrapper] tenant provisioning failed (continuing): " + e.Message);
            }

            // One fetch-safety policy (and so one per-host limiter) is shared by every fetcher and crawler.
            FetchSafetyPolicy fetchPolicy = new FetchSafetyPolicy(settings.Ingestion.FetchSafety);
            if (settings.Ingestion.FetchSafety.AllowInvalidCertificates)
            {
                logging.Warn("[Bootstrapper] Ingestion.FetchSafety.AllowInvalidCertificates is on: content fetches accept invalid TLS certificates and are open to interception.");
            }
            if (!settings.Ingestion.FetchSafety.BlockPrivateAddresses)
            {
                logging.Warn("[Bootstrapper] Ingestion.FetchSafety.BlockPrivateAddresses is off: submitted URLs may reach private and internal addresses.");
            }
            IContentFetcher fetcher = settings.Ingestion.UseHeadlessBrowser
                ? new PlaywrightContentFetcher(new HttpContentFetcher(settings.Ingestion.UserAgent, fetchPolicy), settings.Ingestion.BrowserNavigationTimeoutMs, settings.Ingestion.UserAgent, fetchPolicy)
                : new HttpContentFetcher(settings.Ingestion.UserAgent, fetchPolicy);
            NativeSemanticProcessor semanticProcessor = new NativeSemanticProcessor(database, authentication.Cipher, logging);
            IngestionProcessor processor = new IngestionProcessor(
                database, clients.DocumentAtom, semanticProcessor, graphFactory, clients.Vectors, clients.Blobs,
                artifactStore, fetcher, authentication.Cipher, settings.Ingestion, concurrency, logging, telemetry);
            // Crawled links are opened through the crawler of the plan that created them.
            processor.Resolver.CrawlSource = server.CrawlContent;
            // Ontology limits (violations recorded per job) come from the server's Ontology settings.
            processor.Ontology = settings.Ontology;

            // Entity resolution thresholds and model use come from the server's EntityResolution settings.
            processor.EntityResolution = settings.EntityResolution;
            IngestionWorkerService worker = new IngestionWorkerService(database, processor, settings.Ingestion, concurrency, logging);

            using (CancellationTokenSource shutdown = new CancellationTokenSource())
            {
                worker.Start(shutdown.Token);
                modelHealth.Start(shutdown.Token);

                // Background subject cascade-deletion: subjects marked for deletion are removed asynchronously
                // (and interrupted deletions resumed) so a large cascade never blocks the request that started it.
                CascadeDeletionService cascade = new CascadeDeletionService(database, artifactStore, clients.Vectors, graphFactory, clients.Blobs, clients.Collections, liteGraphAdmin);
                SubjectDeletionWorker deletionWorker = new SubjectDeletionWorker(database, cascade, logging);
                deletionWorker.Start(shutdown.Token);
                // Background link cascade-deletion mirrors the subject worker: links marked for deletion are
                // removed asynchronously (and interrupted deletions resumed) so a link's heavy cascade never
                // blocks the request that started it, and bulk deletes never fan out one request per link.
                LinkDeletionWorker linkDeletionWorker = new LinkDeletionWorker(database, cascade, logging);
                linkDeletionWorker.Start(shutdown.Token);
                // Background tenant cascade-deletion: a tenant marked for deletion is torn down asynchronously
                // (every subject and all tenant-scoped rows, plus its RecallDB collections and LiteGraph tenant),
                // so a tenant's very large cascade never blocks the request that started it.
                TenantDeletionWorker tenantDeletionWorker = new TenantDeletionWorker(database, cascade, logging);
                tenantDeletionWorker.Start(shutdown.Token);
                // Background ingestion-job cascade-deletion mirrors the link worker: a job marked for deletion
                // (and Cancelled so any in-flight processing stops) is torn down asynchronously — the single and
                // bulk job-delete requests only mark status and return immediately, never blocking the caller.
                JobDeletionWorker jobDeletionWorker = new JobDeletionWorker(database, cascade, logging);
                jobDeletionWorker.Start(shutdown.Token);
                // Default model runners are seeded synchronously into the native store by FirstBootSeeder
                // (create-only, so operator edits persist across restarts).
                Task maintenance = MaintenanceLoopAsync(database, settings, logging, shutdown.Token);

                ManualResetEventSlim quit = new ManualResetEventSlim(false);
                Console.CancelKeyPress += (sender, e) =>
                {
                    e.Cancel = true;
                    quit.Set();
                };
                AppDomain.CurrentDomain.ProcessExit += (sender, e) => quit.Set();

                server.StartupComplete = true;
                logging.Info("[Bootstrapper] running; press Ctrl+C to stop");
                quit.Wait();

                logging.Info("[Bootstrapper] shutting down");
                shutdown.Cancel();
                server.Stop();
                try { await maintenance.ConfigureAwait(false); } catch (OperationCanceledException) { }
                await database.DisposeAsync().ConfigureAwait(false);
                if (artifactStore is IDisposable disposableStore) disposableStore.Dispose();
                if (clients.Blobs is IDisposable disposableBlobs) disposableBlobs.Dispose();
            }
        }

        private static IArtifactStore BuildArtifactStore(AppSettings settings, LoggingModule logging)
        {
            if (!settings.S3.Enabled)
            {
                logging.Info("[Bootstrapper] S3 artifact storage disabled; using no-op artifact store");
                return new NullArtifactStore();
            }

            logging.Info("[Bootstrapper] S3 artifact storage enabled (endpoint: " + settings.S3.Endpoint + ")");
            return new S3ArtifactStore(
                settings.S3.Endpoint,
                settings.S3.Region,
                settings.S3.AccessKey,
                settings.S3.SecretKey,
                settings.S3.ForcePathStyle,
                settings.S3.Buckets.Source,
                settings.S3.Buckets.Atoms,
                settings.S3.Buckets.Chunks,
                settings.S3.Buckets.Embeddings,
                settings.S3.Buckets.Subgraph,
                logging);
        }

        private static IntegrationClients BuildIntegrationClients(AppSettings settings, LoggingModule logging)
        {
            IntegrationsSettings integrations = settings.Integrations;
            IntegrationResilienceSettings resilience = integrations.Resilience;

            LiteGraphClient graphClient = new LiteGraphClient(
                integrations.LiteGraph.Endpoint,
                integrations.LiteGraph.BearerToken,
                integrations.LiteGraph.TenantGuid ?? String.Empty,
                integrations.LiteGraph.GraphGuid,
                resilience.TimeoutMilliseconds,
                resilience.MaxConcurrentRequests,
                resilience.RetryCount,
                resilience.RetryDelayMilliseconds);

            // One RecallDB client backs all three retrieval roles (full-text search, vector store, and
            // collection administration) against a single tenant/collection model.
            RecallDbClient recallDb = new RecallDbClient(
                integrations.RecallDb.Endpoint,
                integrations.RecallDb.BearerToken ?? String.Empty,
                integrations.RecallDb.TenantId,
                resilience.TimeoutMilliseconds,
                resilience.MaxConcurrentRequests,
                resilience.RetryCount,
                resilience.RetryDelayMilliseconds);

            return new IntegrationClients
            {
                DocumentAtom = new DocumentAtomClient(
                    integrations.DocumentAtom.Endpoint,
                    resilience.TimeoutMilliseconds,
                    resilience.MaxConcurrentRequests,
                    resilience.RetryCount,
                    resilience.RetryDelayMilliseconds),
                Search = recallDb,
                Graph = graphClient,
                Vectors = recallDb,
                Collections = recallDb,
                Blobs = BlobStoreFactory.Create(settings, logging)
            };
        }

        private static async Task MaintenanceLoopAsync(DatabaseDriverBase database, AppSettings settings, LoggingModule logging, CancellationToken token)
        {
            TimeSpan interval = TimeSpan.FromMinutes(settings.RequestHistory.PruneIntervalMinutes);
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(interval, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                try
                {
                    DateTime cutoff = DateTime.UtcNow.AddDays(-settings.RequestHistory.RetentionDays);
                    await database.RequestHistory.PruneAsync(cutoff, token).ConfigureAwait(false);
                    await database.Sessions.DeleteExpiredAsync(DateTime.UtcNow, token).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    logging.Warn("[Bootstrapper] maintenance error: " + e.Message);
                }
            }
        }

        private static AppSettings LoadSettings(string[] args)
        {
            string path = Environment.GetEnvironmentVariable("PNEUMA_SETTINGS_FILE") ?? "pneuma.json";
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--config" || args[i] == "--settings") path = args[i + 1];
            }

            AppSettings settings;
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                settings = Json.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
            else
            {
                settings = new AppSettings();
            }

            settings.SourceFilePath = path;

            // Re-write the settings file so any newly-introduced fields are persisted with their defaults (and
            // out-of-range values are normalized by the clamping setters that ran during deserialization). Done
            // before env overrides so runtime-only overrides are never baked into the on-disk config.
            PersistSettings(settings, path);

            ApplyEnvironmentOverrides(settings);
            return settings;
        }

        /// <summary>
        /// Serialize the loaded settings back to their source file (best-effort). Adds fields introduced since
        /// the file was written and normalizes clamped values. A read-only or unwritable config never fails
        /// startup — the failure is reported to stderr since logging is not yet configured at this point.
        /// </summary>
        private static void PersistSettings(AppSettings settings, string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return;
            try
            {
                JsonSerializerOptions options = new JsonSerializerOptions(Json.Options) { WriteIndented = true };
                string json = JsonSerializer.Serialize(settings, options);
                File.WriteAllText(path, json);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("[Bootstrapper] could not re-write settings file '" + path + "': " + e.Message);
            }
        }

        private static void ApplyEnvironmentOverrides(AppSettings settings)
        {
            string? dbType = Environment.GetEnvironmentVariable("PNEUMA_DB_TYPE");
            if (!String.IsNullOrWhiteSpace(dbType) && Enum.TryParse<DatabaseTypeEnum>(dbType, true, out DatabaseTypeEnum parsed))
                settings.Database.Type = parsed;

            string? host = Environment.GetEnvironmentVariable("PNEUMA_DB_HOST");
            if (!String.IsNullOrWhiteSpace(host)) settings.Database.Hostname = host;

            string? port = Environment.GetEnvironmentVariable("PNEUMA_DB_PORT");
            if (!String.IsNullOrWhiteSpace(port) && Int32.TryParse(port, out int p)) settings.Database.Port = p;

            string? name = Environment.GetEnvironmentVariable("PNEUMA_DB_DATABASE");
            if (!String.IsNullOrWhiteSpace(name)) settings.Database.DatabaseName = name;

            string? user = Environment.GetEnvironmentVariable("PNEUMA_DB_USERNAME");
            if (!String.IsNullOrWhiteSpace(user)) settings.Database.Username = user;

            string? password = Environment.GetEnvironmentVariable("PNEUMA_DB_PASSWORD");
            if (!String.IsNullOrWhiteSpace(password)) settings.Database.Password = password;

            string? schema = Environment.GetEnvironmentVariable("PNEUMA_DB_SCHEMA");
            if (!String.IsNullOrWhiteSpace(schema)) settings.Database.Schema = schema;

            string? signingKey = Environment.GetEnvironmentVariable("PNEUMA_AUTH_SIGNING_KEY");
            if (!String.IsNullOrWhiteSpace(signingKey)) settings.Auth.TokenSigningKey = signingKey;

            string? adminEmail = Environment.GetEnvironmentVariable("PNEUMA_ADMIN_EMAIL");
            if (!String.IsNullOrWhiteSpace(adminEmail)) settings.Seed.AdminEmail = adminEmail;

            string? adminPassword = Environment.GetEnvironmentVariable("PNEUMA_ADMIN_PASSWORD");
            if (!String.IsNullOrWhiteSpace(adminPassword)) settings.Seed.AdminPassword = adminPassword;

            string? ollamaBaseUrl = Environment.GetEnvironmentVariable("PNEUMA_OLLAMA_BASE_URL");
            if (!String.IsNullOrWhiteSpace(ollamaBaseUrl)) settings.Seed.OllamaBaseUrl = ollamaBaseUrl;
        }

        private static LoggingModule BuildLogging(AppSettings settings)
        {
            LoggingModule logging = new LoggingModule();
            logging.Settings.MinimumSeverity = (Severity)settings.Logging.MinimumSeverity;
            logging.Settings.EnableConsole = settings.Logging.ConsoleLogging;

            if (settings.Logging.FileLogging)
            {
                Directory.CreateDirectory(settings.Logging.LogDirectory);
                logging.Settings.FileLogging = FileLoggingMode.FileWithDate;
                logging.Settings.LogFilename = Path.Combine(settings.Logging.LogDirectory, settings.Logging.LogFilename);
            }

            return logging;
        }

        #endregion
    }
}
