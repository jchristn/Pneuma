namespace Pneuma.Server
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Pneuma.Core.Crawling;
    using Pneuma.Core.Crawling.Crawlers;
    using Pneuma.Core.Crawling.Crawlers.Rest;
    using Pneuma.Core.Database;
    using Pneuma.Core.Graph;
    using Pneuma.Core.Graph.Curation;
    using Pneuma.Core.Graph.Resolution;
    using Pneuma.Core.Ingestion.Deletion;
    using Pneuma.Core.Ingestion.Pipeline;
    using Pneuma.Core.Ingestion.Prompts;
    using Pneuma.Core.Ingestion.Refresh;
    using Pneuma.Core.Integrations;
    using Pneuma.Core.Integrations.Abstractions;
    using Pneuma.Core.Integrations.Implementations;
    using Pneuma.Core.Integrations.Interfaces;
    using Pneuma.Core.Observability;
    using Pneuma.Core.Ontologies;
    using Pneuma.Core.Provenance;
    using Pneuma.Core.Storage;
    using Pneuma.Core.Wizard;
    using Pneuma.Server.Mcp;
    using Pneuma.Server.Routes;
    using Pneuma.Server.Services;
    using Pneuma.Server.Settings;
    using SyslogLogging;
    using WatsonWebserver;
    using WatsonWebserver.Core;
    using WatsonWebserver.Core.OpenApi;

    /// <summary>
    /// Watson 7 server host for Pneuma. Wires the authentication hook, CORS preflight and post-routing
    /// (including request capture), OpenAPI exposure, and the feature route registrars.
    /// </summary>
    public class PneumaServer
    {
        #region Private-Members

        private readonly AppSettings _Settings;
        private readonly DatabaseDriverBase _Database;
        private readonly AuthenticationService _Authentication;
        private readonly AuthorizationService _Authorization;
        private readonly RequestHistoryCaptureService _Capture;
        private readonly IGraphRepositoryFactory _GraphFactory;
        private readonly IVectorRepository _Vectors;
        private readonly IInvertedIndex _Search;
        private readonly ICollectionStore _Collections;
        private readonly TenantProvisioningService _Provisioning;
        private readonly ModelHealthMonitor _ModelHealth;
        private readonly ModelRunnerGate _ModelRunnerGate;
        private readonly IArtifactStore _Artifacts;
        private readonly IBlobStore _Blobs;
        private readonly ConcurrencyManager _Concurrency;
        private readonly LoggingModule _Logging;
        private readonly TelemetryService _Telemetry;
        private readonly Webserver _Server;
        private readonly CancellationTokenSource _Lifetime = new CancellationTokenSource();
        private EvalWorkerService? _EvalWorker;
        private OntologyOperationWorker? _OntologyWorker;
        private readonly CrawlerFactory _Crawlers = new CrawlerFactory();
        private readonly CrawlPlanService _CrawlPlans;
        private readonly CrawlSyncService _CrawlSync;
        private readonly CrawlSchedulerService _CrawlScheduler;
        private readonly CrawlContentSource _CrawlContent;
        private readonly CrawlHttpClient _CrawlHttp;
        private readonly LinkRefreshService _LinkRefresh;
        private readonly AuditChainSealer _AuditSealer;
        private readonly GraphCurationService _GraphCuration;
        private readonly EntityResolutionReviewService _EntityResolutionReview;
        private readonly GraphExplorerService _GraphExplorer;
        private volatile bool _StartupComplete = false;
        private readonly string _Header = "[PneumaServer] ";

        #endregion

        #region Constructors-and-Factories

        /// <summary>Instantiate the server host.</summary>
        /// <param name="settings">Application settings.</param>
        /// <param name="database">Database driver.</param>
        /// <param name="authentication">Authentication service.</param>
        /// <param name="authorization">Authorization service.</param>
        /// <param name="capture">Request capture service.</param>
        /// <param name="graphFactory">Per-tenant graph repository factory.</param>
        /// <param name="search">Full-text search client (RecallDB).</param>
        /// <param name="collections">Collection store (RecallDB).</param>
        /// <param name="provisioning">Tenant provisioning service (subordinate-service resources on tenant creation).</param>
        /// <param name="artifacts">Per-stage S3 artifact store, used by the artifact-view endpoints.</param>
        /// <param name="blobs">Blob store, used for cascading deletion of a link's raw ingested blobs.</param>
        /// <param name="logging">Logging module.</param>
        /// <param name="telemetry">Shared telemetry service for request and pipeline spans.</param>
        public PneumaServer(
            AppSettings settings,
            DatabaseDriverBase database,
            AuthenticationService authentication,
            AuthorizationService authorization,
            RequestHistoryCaptureService capture,
            IGraphRepositoryFactory graphFactory,
            IVectorRepository vectors,
            IInvertedIndex search,
            ICollectionStore collections,
            TenantProvisioningService provisioning,
            ModelHealthMonitor modelHealth,
            IArtifactStore artifacts,
            IBlobStore blobs,
            ConcurrencyManager concurrency,
            LoggingModule logging,
            TelemetryService telemetry)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (database == null) throw new ArgumentNullException(nameof(database));
            if (authentication == null) throw new ArgumentNullException(nameof(authentication));
            if (authorization == null) throw new ArgumentNullException(nameof(authorization));
            if (capture == null) throw new ArgumentNullException(nameof(capture));
            if (graphFactory == null) throw new ArgumentNullException(nameof(graphFactory));
            if (vectors == null) throw new ArgumentNullException(nameof(vectors));
            if (search == null) throw new ArgumentNullException(nameof(search));
            if (collections == null) throw new ArgumentNullException(nameof(collections));
            if (provisioning == null) throw new ArgumentNullException(nameof(provisioning));
            if (modelHealth == null) throw new ArgumentNullException(nameof(modelHealth));
            if (artifacts == null) throw new ArgumentNullException(nameof(artifacts));
            if (blobs == null) throw new ArgumentNullException(nameof(blobs));
            if (concurrency == null) throw new ArgumentNullException(nameof(concurrency));
            if (logging == null) throw new ArgumentNullException(nameof(logging));
            if (telemetry == null) throw new ArgumentNullException(nameof(telemetry));

            _Settings = settings;
            _Database = database;
            _Authentication = authentication;
            _Authorization = authorization;
            _Capture = capture;
            _GraphFactory = graphFactory;
            _Vectors = vectors;
            _Search = search;
            _Collections = collections;
            _Provisioning = provisioning;
            _ModelHealth = modelHealth;
            _ModelRunnerGate = new ModelRunnerGate(_Settings.ModelRunner.MaxConcurrentRequests, _Settings.ModelRunner.MaxQueueDepth);
            _Artifacts = artifacts;
            _Blobs = blobs;
            _Concurrency = concurrency;
            _Logging = logging;
            _Telemetry = telemetry;

            // Built-in connectors. Web and sitemap fetches go through the fetch-safety policy; bucket and share reads
            // are capped at the same download limit.
            _CrawlHttp = new CrawlHttpClient(new FetchSafetyPolicy(_Settings.Ingestion.FetchSafety), _Settings.Ingestion.UserAgent);
            long maxDownload = _Settings.Ingestion.FetchSafety.MaxDownloadBytes;
            _Crawlers.Register(new WebSiteCrawler(_CrawlHttp, _Logging));
            _Crawlers.Register(new SitemapCrawler(_CrawlHttp));
            _Crawlers.Register(new S3Crawler(maxDownload));
            _Crawlers.Register(new CifsCrawler(maxDownload));
            _Crawlers.Register(new NfsCrawler(maxDownload));
            _Crawlers.Register(new GitHubRepositoryCrawler(_CrawlHttp.Policy));
            _Crawlers.Register(new AzureBlobCrawler(maxDownload));
            _Crawlers.Register(new GoogleCloudCrawler(maxDownload));
            CrawlRestClient crawlRest = new CrawlRestClient(_CrawlHttp);
            _Crawlers.Register(new SharePointCrawler(crawlRest));
            _Crawlers.Register(new ConfluenceCrawler(crawlRest));
            _Crawlers.Register(new JiraCrawler(crawlRest));
            _Crawlers.Register(new ServiceNowCrawler(crawlRest));
            _Crawlers.Register(new SqlCrawler(_Database, _Settings.Crawling.AllowedLocalRoots));
            // Local folders read the server's own disk, so the type exists only when an administrator allows roots.
            if (_Settings.Crawling.AllowedLocalRoots.Count > 0) _Crawlers.Register(new LocalFolderCrawler(_Settings.Crawling.AllowedLocalRoots, maxDownload));
            _CrawlPlans = new CrawlPlanService(_Database, _Authentication.Cipher, _Crawlers);
            _CrawlSync = new CrawlSyncService(_Database, _Crawlers, _Logging, _Telemetry);
            _CrawlScheduler = new CrawlSchedulerService(_Database, _CrawlPlans, _CrawlSync, _Settings.Crawling, _Logging);
            _CrawlContent = new CrawlContentSource(_Database, _CrawlPlans, _Crawlers);
            _LinkRefresh = new LinkRefreshService(_Database, _CrawlHttp, _Settings.LinkRefresh, _Logging);
            _AuditSealer = new AuditChainSealer(_Database, _Settings.Audit, _Logging);
            _GraphCuration = new GraphCurationService(_Database, _GraphFactory);
            _EntityResolutionReview = new EntityResolutionReviewService(_Database, _GraphCuration);
            _GraphExplorer = new GraphExplorerService(_Database, _GraphFactory, _Settings.Graph);

            WebserverSettings webserverSettings = new WebserverSettings(
                _Settings.Rest.Hostname,
                _Settings.Rest.Port,
                _Settings.Rest.Ssl);

            _Server = new Webserver(webserverSettings, DefaultRouteAsync);
        }

        #endregion

        #region Public-Members

        /// <summary>
        /// Type detector used to refuse an uploaded file DocumentAtom does not recognize before it is stored. Set it
        /// before <see cref="Start"/>; null (the default) leaves type detection to the ingestion job.
        /// </summary>
        public IAtomizer? Atomizer { get; set; } = null;

        /// <summary>The authorization service, exposed for route registrars.</summary>
        public AuthorizationService Authorization { get { return _Authorization; } }

        /// <summary>The registered crawlers; register a crawler here to make its plan type available.</summary>
        public CrawlerFactory Crawlers { get { return _Crawlers; } }

        /// <summary>Opens crawled links' content; set it on the ingestion processor's content resolver.</summary>
        public CrawlContentSource CrawlContent { get { return _CrawlContent; } }

        /// <summary>Scheduled link refresh (passes and "refresh now").</summary>
        public LinkRefreshService LinkRefresh { get { return _LinkRefresh; } }

        /// <summary>The audit hash chain sealer.</summary>
        public AuditChainSealer AuditSealer { get { return _AuditSealer; } }

        /// <summary>
        /// True once startup (provisioning, background workers) has finished; the readiness probe answers 503 until then.
        /// </summary>
        public bool StartupComplete
        {
            get { return _StartupComplete; }
            set { _StartupComplete = value; }
        }

        /// <summary>The crawl scheduler (start, stop, and scheduler passes).</summary>
        public CrawlSchedulerService CrawlScheduler { get { return _CrawlScheduler; } }

        #endregion

        #region Public-Methods

        /// <summary>Configure and start the server.</summary>
        public void Start()
        {
            ConfigureServer();
            ConfigureRoutes();
            _Server.Start();
            // Background eval worker: processes queued (Pending) evaluation runs off the request path.
            _EvalWorker?.Start(_Lifetime.Token);
            // Ontology worker: runs queued validate, retag, and drift-check operations and prunes the classification cache.
            _OntologyWorker?.Start(_Lifetime.Token);
            // Crawl scheduler: runs due plans, finishes operations whose jobs are done, and recovers interrupted runs.
            _CrawlScheduler.Start(_Lifetime.Token);
            // Scheduled link refresh: conditional checks of due URL links, re-ingesting only what changed.
            _LinkRefresh.Start(_Lifetime.Token);
            // Audit chain sealer: the instance holding the lease seals new audit records into the hash chain.
            _AuditSealer.Start(_Lifetime.Token);
            _Logging.Info(_Header + "listening on " + _Settings.Rest.Hostname + ":" + _Settings.Rest.Port);
        }

        /// <summary>Stop the server.</summary>
        public void Stop()
        {
            _Lifetime.Cancel();
            _CrawlScheduler.Dispose();
            _AuditSealer.Dispose();
            _CrawlHttp.Dispose();
            _Server.Stop();
            _ModelRunnerGate.Dispose();
            _Telemetry.Dispose();
            _Lifetime.Dispose();
        }

        #endregion

        #region Private-Methods

        private void ConfigureServer()
        {
            _Server.Routes.AuthenticateRequest = _Authentication.AuthenticateRequestAsync;
            _Server.Routes.Preflight = PreflightAsync;
            _Server.Routes.PostRouting = PostRoutingAsync;
            _Server.UseOpenApi();
        }

        private void ConfigureRoutes()
        {
            new HealthRoutes("0.2.0", _Database, () => _StartupComplete).Register(_Server);
            new AuthRoutes(_Database, _Authentication).Register(_Server);
            new TenantRoutes(_Database, _Authorization, _Authentication.Cipher, _Provisioning).Register(_Server);
            new UserRoutes(_Database, _Authorization).Register(_Server);
            new CredentialRoutes(_Database, _Authorization, _Authentication).Register(_Server);
            new RequestHistoryRoutes(_Database).Register(_Server);
            new ChatHistoryRoutes(_Database, _Authorization).Register(_Server);
            new AnalyticsRoutes(_Database, _Authorization).Register(_Server);
            new SettingsRoutes(_Settings, _Authorization).Register(_Server);
            new IngestionSettingsRoutes(_Database, _Authorization, _Concurrency).Register(_Server);
            new RoleRoutes(_Database, _Authorization).Register(_Server);
            new PermissionRoutes(_Database, _Authorization).Register(_Server);
            new AssignmentRoutes(_Database, _Authorization).Register(_Server);
            new AuditRoutes(_Database, _Authorization).Register(_Server);
            LiteGraphTenantAdmin cascadeLiteGraphAdmin = new LiteGraphTenantAdmin(_Settings.Integrations.LiteGraph.Endpoint, _Settings.Integrations.LiteGraph.BearerToken, _Logging);
            CascadeDeletionService cascade = new CascadeDeletionService(_Database, _Artifacts, _Vectors, _GraphFactory, _Blobs, _Collections, cascadeLiteGraphAdmin);
            new SubjectRoutes(_Database, _Authorization, cascade, _Concurrency).Register(_Server);
            new SubjectPromptRoutes(_Database, _Authorization).Register(_Server);
            new SubjectLinkRoutes(_Database, _Authorization, _Artifacts, _Collections, new FetchSafetyPolicy(_Settings.Ingestion.FetchSafety), _Blobs, _Settings.Ingestion, Atomizer).Register(_Server);
            new IngestionJobRoutes(_Database, _Authorization).Register(_Server);
            new LinkRefreshRoutes(_Database, _Authorization, _LinkRefresh).Register(_Server);
            new CrawlPlanRoutes(_Database, _Authorization, _Collections, _Crawlers, _CrawlPlans, _CrawlSync, _CrawlScheduler).Register(_Server);
            new CrawlOperationRoutes(_Database, _Authorization, _CrawlSync).Register(_Server);
            new IngestionEndpointRoutes(_Database, _Authorization).Register(_Server);
            new CollectionRoutes(_Authorization, _Collections).Register(_Server);
            HttpCrossEncoderReranker crossEncoderReranker = new HttpCrossEncoderReranker(
                _Settings.Retrieval.CrossEncoderRerankUrl, _Settings.Retrieval.CrossEncoderRerankModel, _Settings.Retrieval.CrossEncoderRerankApiKey, _Logging);
            NativeSemanticProcessor semanticProcessor = new NativeSemanticProcessor(_Database, _Authentication.Cipher, _Logging);
            GroundedQueryService groundedQuery = new GroundedQueryService(_Database, _Search, _Collections, _GraphFactory, _Vectors, semanticProcessor, _Settings.Retrieval, _Authentication.Cipher, _Logging, crossEncoderReranker);
            ModelRunnerValidationService modelValidation = new ModelRunnerValidationService(_Database, _Authentication.Cipher, _Logging);
            new ModelRunnerRoutes(_Database, _Authorization, _ModelHealth, modelValidation, _Authentication.Cipher).Register(_Server);
            new PromptRoutes(_Database, _Authorization).Register(_Server);
            new GraphRoutes(_Database, _Authorization, _GraphFactory).Register(_Server);
            new GraphEditRoutes(_Database, _Authorization, _GraphCuration, _GraphExplorer, _EntityResolutionReview).Register(_Server);
            SourceVerifier sourceVerifier = new SourceVerifier(_Database, _Blobs, _GraphFactory);
            AuditChainVerifier auditChainVerifier = new AuditChainVerifier(_Database);
            new ProvenanceRoutes(_Database, _Authorization, sourceVerifier, auditChainVerifier).Register(_Server);
            new SearchRoutes(_Database, _Authorization, groundedQuery).Register(_Server);
            new QueryRoutes(_Authorization, groundedQuery, _ModelRunnerGate, _Logging).Register(_Server);
            CommunityService communityService = new CommunityService(_Database, _GraphFactory, groundedQuery, _Settings.Retrieval, _Logging);
            new CommunityRoutes(_Database, _Authorization, communityService).Register(_Server);
            new EvalRoutes(_Database, _Authorization, groundedQuery, _Logging).Register(_Server);
            new FacetRoutes(_Database, _Authorization).Register(_Server);
            // Ontology governance: tenant ontologies and versions, subject pinning, violations, background operations
            // (validate, retag, drift check) claimed by the ontology worker, and graph and ontology export.
            ClassificationCache classificationCache = new ClassificationCache(_Database, _Blobs);
            OntologyService ontologyService = new OntologyService(_Database);
            new OntologyRoutes(_Database, _Authorization, ontologyService, new OntologyProposer(_Database, _GraphFactory, _Authentication.Cipher, _Settings.Ontology, _Logging)).Register(_Server);
            new OntologyVersionRoutes(_Database, _Authorization, ontologyService).Register(_Server);
            // New subject wizard: drafts a subject's brief, questions, ontology, and prompts with a model, then creates it.
            SubjectWizardService subjectWizard = new SubjectWizardService(_Database, _Authentication.Cipher, _CrawlHttp, _Settings.Wizard, _Logging);
            SubjectWizardCommitService subjectWizardCommit = new SubjectWizardCommitService(_Database, ontologyService, _Collections, _Settings.Retrieval.DefaultCollectionId, _Settings.Wizard, _Logging);
            new SubjectWizardRoutes(_Database, _Authorization, subjectWizard, subjectWizardCommit, _Settings.Wizard, true).Register(_Server);
            new SubjectOntologyRoutes(_Database, _Authorization, ontologyService, new OntologyViolationReviewer(_Database, _GraphFactory), classificationCache, _GraphFactory, _Settings.Ontology).Register(_Server);
            OntologyOperationProcessor ontologyProcessor = new OntologyOperationProcessor(_Database, _GraphFactory, _Authentication.Cipher, new PolyPromptClassifier(_Logging), _Settings.Ontology);
            _OntologyWorker = new OntologyOperationWorker(_Database, ontologyProcessor, classificationCache, _Settings.Ontology, _Logging);
            // The eval worker processes queued runs; its EvalService is gate-aware so background eval yields to
            // interactive query/chat traffic. Started from Start() with the server's lifetime token.
            _EvalWorker = new EvalWorkerService(_Database, new EvalService(_Database, groundedQuery, _Logging, _ModelRunnerGate), _Logging);
            new McpRoutes(_Database, _Authorization, _Search, _Collections, _Settings.Retrieval.DefaultCollectionId, _GraphFactory, groundedQuery, _ModelRunnerGate, _Logging, _Settings, _ModelHealth, _Concurrency, _Blobs, new McpCrawlTools(_Database, _Crawlers, _CrawlPlans, _CrawlSync, _CrawlScheduler), _LinkRefresh, new McpOntologyTools(_Database, classificationCache, _Settings.Ontology), new McpWizardTools(subjectWizard, subjectWizardCommit, _Authorization), new McpCurationTools(_Database, _Authorization, _GraphCuration, _GraphExplorer, sourceVerifier, auditChainVerifier, _EntityResolutionReview)).Register(_Server);
            PneumaToolExecutor toolExecutor = new PneumaToolExecutor(_Database, _Authorization, _Search, _Collections, _Settings.Retrieval.DefaultCollectionId, _GraphFactory, groundedQuery, _Concurrency);
            AgenticChatService agenticChat = new AgenticChatService(_Database, groundedQuery, toolExecutor, _Authentication.Cipher, _Settings.Retrieval.ChatMaxToolIterations, _Logging, _Telemetry);
            new ChatRoutes(_Authorization, agenticChat, _ModelRunnerGate, _Logging).Register(_Server);
        }

        private async Task PreflightAsync(HttpContextBase ctx)
        {
            ctx.Response.StatusCode = 200;
            AddCorsHeaders(ctx);
            ctx.Response.Headers.Add("Access-Control-Max-Age", _Settings.Cors.MaxAgeSeconds.ToString());
            await ctx.Response.Send().ConfigureAwait(false);
        }

        private async Task PostRoutingAsync(HttpContextBase ctx)
        {
            ctx.Timestamp.End = DateTime.UtcNow;
            AddCorsHeaders(ctx);

            string method = ctx.Request.Method.ToString();
            string path = ctx.Request.Url.RawWithoutQuery ?? ctx.Request.Url.RawWithQuery;
            int status = ctx.Response.StatusCode;
            double seconds = (ctx.Timestamp.TotalMs ?? 0) / 1000.0;

            PneumaMetrics.RecordHttpRequest(method, RouteNormalizer.Normalize(path), status, seconds);
            _Telemetry.RecordRequest(method, path, status);

            if (_Settings.RequestHistory.Enabled)
            {
                _Capture.Capture(ctx);
            }

            if (_Settings.Logging.LogHttpRequests)
            {
                double ms = ctx.Timestamp.TotalMs ?? 0;
                _Logging.Debug(_Header + ctx.Request.Method + " " + ctx.Request.Url.RawWithQuery + " " +
                    ctx.Response.StatusCode + " (" + ms.ToString("F2") + "ms)");
            }

            await Task.CompletedTask.ConfigureAwait(false);
        }

        private void AddCorsHeaders(HttpContextBase ctx)
        {
            ctx.Response.Headers.Add("Access-Control-Allow-Origin", _Settings.Cors.AllowOrigins);
            ctx.Response.Headers.Add("Access-Control-Allow-Methods", _Settings.Cors.AllowMethods);
            ctx.Response.Headers.Add("Access-Control-Allow-Headers", _Settings.Cors.AllowHeaders);
        }

        private async Task DefaultRouteAsync(HttpContextBase ctx)
        {
            ctx.Response.StatusCode = 404;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.Send("{\"error\":\"NotFound\",\"message\":\"No matching route.\"}").ConfigureAwait(false);
        }

        #endregion
    }
}
