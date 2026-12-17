namespace Pneuma.Server.Mcp
{
    using System.Collections.Generic;
    using PolyPrompt.Models;

    /// <summary>
    /// Static catalog of MCP protocol metadata for the Pneuma endpoint: the <c>initialize</c> result, the
    /// capabilities description, and the <c>tools/list</c> schema. Kept separate from request handling so
    /// the tool contract is defined in one place and the dispatcher stays small.
    /// </summary>
    public static class McpToolCatalog
    {
        #region Public-Methods

        /// <summary>Build the <c>initialize</c> result (protocol version, server info, capabilities).</summary>
        /// <returns>The initialize result payload.</returns>
        public static object BuildInitializeResult()
        {
            return new
            {
                protocolVersion = "2024-11-05",
                serverInfo = new { name = "Pneuma", version = "1.0.0" },
                capabilities = new { tools = new { } }
            };
        }

        /// <summary>Build the <c>pneuma_capabilities</c> tool payload describing the platform and paging protocol.</summary>
        /// <returns>The capabilities payload.</returns>
        public static object BuildCapabilities()
        {
            return new
            {
                platform = "Pneuma",
                description = "Generalized knowledge-graph hydration platform.",
                tools = new[] { "pneuma_capabilities", "pneuma_enumerate_subjects", "pneuma_get_subject", "pneuma_create_subject", "pneuma_update_subject", "pneuma_draft_subject", "pneuma_create_subject_from_draft", "pneuma_enumerate_jobs", "pneuma_get_job", "pneuma_ingestion_summary", "pneuma_enumerate_links", "pneuma_get_link", "pneuma_set_link_refresh", "pneuma_submit_content", "pneuma_enumerate_crawl_plans", "pneuma_get_crawl_plan", "pneuma_create_crawl_plan", "pneuma_update_crawl_plan", "pneuma_test_crawl_plan", "pneuma_preview_crawl_plan", "pneuma_start_crawl_plan", "pneuma_stop_crawl_plan", "pneuma_enumerate_crawl_operations", "pneuma_get_crawl_operation", "pneuma_enumerate_ontologies", "pneuma_get_ontology_version", "pneuma_get_subject_ontology", "pneuma_enumerate_ontology_violations", "pneuma_start_ontology_operation", "pneuma_get_ontology_operation", "pneuma_search", "pneuma_get_node", "pneuma_get_neighbors", "pneuma_query", "pneuma_get_history_turn", "pneuma_enumerate_threads", "pneuma_get_thread", "pneuma_delete_thread", "pneuma_enumerate_feedback", "pneuma_analytics", "pneuma_enumerate_eval_runs", "pneuma_get_eval_run", "pneuma_enumerate_eval_facts", "pneuma_create_eval_fact", "pneuma_delete_eval_fact", "pneuma_start_eval_run", "pneuma_cancel_eval_run", "pneuma_delete_eval_run", "pneuma_distinct_labels", "pneuma_distinct_tags", "pneuma_enumerate_request_history", "pneuma_get_request_history", "pneuma_request_history_summary", "pneuma_get_settings", "pneuma_enumerate_model_runner_health", "pneuma_get_model_runner_health", "pneuma_graph_search_nodes", "pneuma_graph_subgraph", "pneuma_graph_path", "pneuma_graph_node_provenance", "pneuma_graph_create_node", "pneuma_graph_update_node", "pneuma_graph_delete_node", "pneuma_graph_create_edge", "pneuma_graph_update_edge", "pneuma_graph_delete_edge", "pneuma_graph_merge_nodes", "pneuma_entity_resolutions_list", "pneuma_entity_resolution_decide", "pneuma_graph_list_edits", "pneuma_graph_revert_edit", "pneuma_verify_sources", "pneuma_verify_audit_chain" },
                enumeration = "Collections are paged. Call an pneuma_enumerate_* tool with skip=0; the first result's totalRecords is the exact count. Advance skip by the page size and repeat until endOfResults is true (equivalently recordsRemaining reaches 0). Enumeration objects are small summaries — fetch a full object individually with the matching pneuma_get_* tool."
            };
        }

        /// <summary>Build the <c>tools/list</c> tool descriptors with their JSON-Schema input contracts.</summary>
        /// <returns>The list of tool descriptors.</returns>
        public static List<object> BuildToolList()
        {
            return new List<object>
            {
                new
                {
                    name = "pneuma_capabilities",
                    description = "Describe the Pneuma platform and how to enumerate objects. Returns the tool list and the paging protocol.",
                    inputSchema = new { type = "object", properties = new { } }
                },
                new
                {
                    name = "pneuma_enumerate_subjects",
                    description = "Enumerate subjects as small summaries, paged. Start with skip=0; the first result's totalRecords is the exact total. Advance skip by maxResults and call again until endOfResults is true. Use pneuma_get_subject to fetch a full subject by id. Example: {\"maxResults\":50,\"skip\":0} then {\"maxResults\":50,\"skip\":50}.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            maxResults = new { type = "integer", description = "Page size (clamped by the server)." },
                            skip = new { type = "integer", description = "Number of records to skip." },
                            order = new { type = "string", description = "asc or desc by creation time." },
                            search = new { type = "string", description = "Optional case-insensitive name filter." }
                        }
                    }
                },
                new
                {
                    name = "pneuma_get_subject",
                    description = "Fetch a single full subject by id. Use this to retrieve the complete object after locating it via pneuma_enumerate_subjects.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Subject id." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_create_subject",
                    description = "Create a subject. Only displayName is required; a unique urlSlug is auto-generated from the name when omitted (an explicit slug that is already taken is rejected). systemPrompt/ontologyClassifyPrompt/ontologyDefinitionPrompt are appended after the corresponding global prompts.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            displayName = new { type = "string", description = "The subject's display name (required)." },
                            type = new { type = "string", description = "Free-form kind (Person, Product, Topic…). Default Person." },
                            description = new { type = "string", description = "Optional description." },
                            tagline = new { type = "string", description = "Subtitle shown under the subject's name on its ask page in the user dashboard. Defaults to the built-in ask-page label when omitted." },
                            embeddingModel = new { type = "string", description = "embedding endpoint id used to vectorize this subject's content and queries. Required before links can be ingested or questions answered." },
                            inferenceModel = new { type = "string", description = "completion endpoint id used for this subject's ingestion inference and answer generation. Required before links can be ingested or questions answered." },
                            rerankingModel = new { type = "string", description = "Optional completion endpoint id used to re-rank retrieved passages before answering. Null/omitted disables reranking." },
                            promptRewriteModel = new { type = "string", description = "Optional completion endpoint id used to rewrite the question into a retrieval query. Null/omitted disables prompt rewrite." },
                            collection = new { type = "string", description = "RecallDB collection id where this subject's chunks are stored and searched (dimensionality must match the embedding model). Required before links can be ingested." },
                            rerankingPrompt = new { type = "string", description = "Optional subject reranking prompt, appended after the global reranking prompt. Defaults to a sensible value when omitted." },
                            promptRewritePrompt = new { type = "string", description = "Optional subject prompt-rewrite prompt, appended after the global prompt-rewrite prompt. Defaults to a sensible value when omitted." },
                            urlSlug = new { type = "string", description = "URL-safe slug (unique per tenant). Auto-generated from displayName when omitted." },
                            thinkingEnabled = new { type = "boolean", description = "Whether model thinking is shown for this subject's chats." },
                            systemPrompt = new { type = "string", description = "Subject system prompt, appended after the global one." },
                            ontologyClassifyPrompt = new { type = "string", description = "Subject ontology classification prompt, appended after the global one." },
                            ontologyDefinitionPrompt = new { type = "string", description = "Subject ontology definition, appended after the global one." },
                            historyRetentionDays = new { type = "integer", description = "Chat-history retention in days (minimum 1). Default 90." },
                            concurrencyOverrides = new { type = "object", description = "Optional per-subject ingestion concurrency overrides; each field is an integer and null/absent inherits the system default (effective = override ?? system default). Keys: contentRetrieval, typeDetection, cellExtraction, classification, graphMerge, summarization, chunking, embedding, indexing, summarizationConcurrency, summarizationMinCellLength, classificationBatchSize, classificationBatchOverlap, classificationBatchConcurrency, stageTimeoutSeconds." }
                        },
                        required = new[] { "displayName" }
                    }
                },
                new
                {
                    name = "pneuma_draft_subject",
                    description = "Draft a new subject with a model, the way the dashboards' new subject wizard does: from a description of the subject and who will ask about it, write a brief (name, type, description, tagline, audience, tone), example questions, an ontology built to answer them (node and relationship types with the questions each serves), and prompt additions. Nothing is saved. Show the draft to the user, apply their edits, then call pneuma_create_subject_from_draft. Takes tens of seconds (four model calls).",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            description = new { type = "string", description = "What the subject is and who will ask about it (required)." },
                            groundingText = new { type = "string", description = "Optional reference text about the subject." },
                            groundingUrls = new { type = "array", items = new { type = "string" }, description = "Optional web pages about the subject to read first (subject to the server's fetch-safety policy; at most Wizard.MaxGroundingUrls)." },
                            groundingUrl = new { type = "string", description = "A single reference web page (same as one entry of groundingUrls)." },
                            modelRunnerId = new { type = "string", description = "Completion model endpoint to draft with; defaults to the tenant's first active one." },
                            questionCount = new { type = "integer", description = "How many example questions to draft (default 12)." },
                            guidance = new { type = "string", description = "Optional guidance for the model." }
                        },
                        required = new[] { "description" }
                    }
                },
                new
                {
                    name = "pneuma_create_subject_from_draft",
                    description = "Create a subject from a draft returned by pneuma_draft_subject (edited or not): the subject with its brief and prompt additions, its starter questions, and its ontology. ontologyMode Approve (default) creates a tenant ontology, approves it, and pins it to the subject; Draft leaves it for an approver; Prompt stores it as the subject's ontology prompt. The mode is lowered to what the caller may do. Only create subjects the user asked for.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            draft = new { type = "object", description = "The draft object from pneuma_draft_subject." },
                            inferenceModel = new { type = "string", description = "Completion model endpoint for the subject; defaults to the first active one." },
                            embeddingModel = new { type = "string", description = "Embedding model endpoint; defaults to the first active one." },
                            collection = new { type = "string", description = "RecallDB collection; defaults to the default collection." },
                            ontologyMode = new { type = "string", description = "Prompt, Draft, or Approve (default)." }
                        },
                        required = new[] { "draft" }
                    }
                },
                new
                {
                    name = "pneuma_update_subject",
                    description = "Update an existing subject. 'id' is required; only the fields you supply are changed. A changed urlSlug must remain unique within the tenant.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            id = new { type = "string", description = "Subject id (required)." },
                            displayName = new { type = "string", description = "New display name." },
                            type = new { type = "string", description = "New type." },
                            description = new { type = "string", description = "New description." },
                            tagline = new { type = "string", description = "New ask-page subtitle shown in the user dashboard." },
                            embeddingModel = new { type = "string", description = "embedding endpoint id for this subject." },
                            inferenceModel = new { type = "string", description = "completion endpoint id for this subject's inference/answering." },
                            rerankingModel = new { type = "string", description = "completion endpoint id for reranking (empty string clears it)." },
                            promptRewriteModel = new { type = "string", description = "completion endpoint id for prompt rewrite (empty string clears it)." },
                            collection = new { type = "string", description = "RecallDB collection id for this subject's chunks." },
                            rerankingPrompt = new { type = "string", description = "Subject reranking prompt (appended after the global one)." },
                            promptRewritePrompt = new { type = "string", description = "Subject prompt-rewrite prompt (appended after the global one)." },
                            urlSlug = new { type = "string", description = "New URL slug (must be unique per tenant)." },
                            thinkingEnabled = new { type = "boolean", description = "Whether model thinking is shown for this subject's chats." },
                            systemPrompt = new { type = "string", description = "Subject system prompt." },
                            ontologyClassifyPrompt = new { type = "string", description = "Subject ontology classification prompt." },
                            ontologyDefinitionPrompt = new { type = "string", description = "Subject ontology definition." },
                            historyRetentionDays = new { type = "integer", description = "Chat-history retention in days (minimum 1)." },
                            active = new { type = "boolean", description = "Whether the subject is active." },
                            concurrencyOverrides = new { type = "object", description = "Optional per-subject ingestion concurrency overrides; each field is an integer and null/absent inherits the system default (effective = override ?? system default). A JSON null clears the subject's overrides. Keys: contentRetrieval, typeDetection, cellExtraction, classification, graphMerge, summarization, chunking, embedding, indexing, summarizationConcurrency, summarizationMinCellLength, classificationBatchSize, classificationBatchOverlap, classificationBatchConcurrency, stageTimeoutSeconds." }
                        },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_enumerate_jobs",
                    description = "Enumerate ingestion jobs as small summaries, paged. Same paging protocol as pneuma_enumerate_subjects: start skip=0, read totalRecords, advance skip until endOfResults. Use pneuma_get_job for the full record. Optional filters: \"status\" (Queued, Processing, Completed, Failed, Cancelled), \"failureCategory\" (why a job failed, for example Fetch, ModelUnavailable, UnsupportedType), and \"hasWarnings\" (true for jobs that completed but dropped work). Each summary carries its failureCategory and warningCount.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            maxResults = new { type = "integer", description = "Page size (clamped by the server)." },
                            skip = new { type = "integer", description = "Number of records to skip." },
                            order = new { type = "string", description = "asc or desc by creation time." },
                            status = new { type = "string", description = "Optional job status filter." },
                            failureCategory = new { type = "string", description = "Optional failure-category filter: Fetch, Blocked, TooLarge, UnsupportedType, Extraction, NoContent, ModelUnavailable, ModelRejected, Configuration, Storage, Timeout, PartialLoss, WorkerLost, Cancelled, Internal." },
                            hasWarnings = new { type = "boolean", description = "Optional: true for jobs with warnings (work they dropped), false for jobs without." }
                        }
                    }
                },
                new
                {
                    name = "pneuma_get_job",
                    description = "Fetch a single full ingestion job by id, including its stage, status, error, failureCategory, warnings (work it dropped but completed without), completeness counters, and graph/index ids.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Ingestion job id." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_ingestion_summary",
                    description = "Summarize ingestion activity over time, broken down by pipeline stage (ContentRetrieval, TypeDetection, CellExtraction, Classification, Categorization, Hydration, GraphMerge, Summarization, Chunking, Embedding, Indexing, Done, …). Returns fixed-width time buckets, each with per-stage event counts, plus overall per-stage totals. Optionally scope by subjectId and a fromUtc/toUtc window; bucketMinutes sets the bucket width (default 15).",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Optional subject id to scope the summary to a single subject." },
                            fromUtc = new { type = "string", description = "Inclusive UTC lower bound (ISO 8601). Defaults to 24h before toUtc." },
                            toUtc = new { type = "string", description = "Inclusive UTC upper bound (ISO 8601). Defaults to now." },
                            bucketMinutes = new { type = "integer", description = "Bucket width in minutes, clamped 1..1440. Default 15." }
                        }
                    }
                },
                new
                {
                    name = "pneuma_enumerate_links",
                    description = "Enumerate content links (ingestion sources) as small summaries, paged. Same paging protocol as the other enumerate tools. Use pneuma_get_link for the full record.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            maxResults = new { type = "integer", description = "Page size (clamped by the server)." },
                            skip = new { type = "integer", description = "Number of records to skip." },
                            order = new { type = "string", description = "asc or desc by creation time." }
                        }
                    }
                },
                new
                {
                    name = "pneuma_get_link",
                    description = "Fetch a single full content link by id, including its url, title, status, and last error.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Content link id." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_set_link_refresh",
                    description = "Keep a URL link current: set how often Pneuma re-checks it for changes (refreshIntervalMinutes: 0 for off, or 60 to 525600), or useSubjectDefault to follow the subject's default. A check is a conditional GET; the page is re-ingested only when it changed. refreshNow also checks it immediately. Links a crawl plan manages and pushed content cannot be refreshed this way.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            id = new { type = "string", description = "Link id (lnk_...)." },
                            refreshIntervalMinutes = new { type = "integer", description = "Minutes between checks: 0 (off) or 60 to 525600." },
                            useSubjectDefault = new { type = "boolean", description = "Follow the subject's default interval instead." },
                            refreshNow = new { type = "boolean", description = "Also check the link now." }
                        },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_submit_content",
                    description = "Add text you already have (notes, a transcript, a generated report, a record from another system) to a subject's knowledge so it can be searched and cited. The content is stored and ingested asynchronously: the result returns the link and job ids, and pneuma_get_job shows progress (usually seconds to a few minutes). Pass an externalKey you can reuse: pushing again with the same key replaces that content rather than adding a duplicate, so use it whenever you update something you wrote before. Never submit credentials, secrets, or personal data. Content types: text/plain, text/markdown, text/html, application/json; at most 10 MB.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Subject id to add the content to." },
                            content = new { type = "string", description = "The content text." },
                            contentType = new { type = "string", description = "text/plain, text/markdown, text/html, or application/json." },
                            title = new { type = "string", description = "Optional title (also used as the document title in chunk headers)." },
                            externalKey = new { type = "string", description = "Optional stable key; a later push with the same key replaces this content." },
                            labels = new { type = "array", items = new { type = "string" }, description = "Optional labels stamped on every chunk." },
                            tags = new { type = "object", description = "Optional key/value tags stamped on every chunk." }
                        },
                        required = new[] { "subjectId", "content", "contentType" }
                    }
                },
                new
                {
                    name = "pneuma_enumerate_crawl_plans",
                    description = "Enumerate crawl plans (sources a subject is kept in sync with: a web site, a sitemap, a GitHub repository, SharePoint Online libraries, Confluence spaces, Jira projects, ServiceNow tables, an S3, Azure Blob, or Google Cloud Storage bucket, a CIFS or NFS share, a server folder, or a SQL query) as small summaries, paged. Optionally pass subjectId. Use pneuma_get_crawl_plan for the full plan.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Only this subject's plans." },
                            maxResults = new { type = "integer", description = "Page size (clamped by the server)." },
                            skip = new { type = "integer", description = "Number of records to skip." }
                        }
                    }
                },
                new
                {
                    name = "pneuma_get_crawl_plan",
                    description = "Fetch one crawl plan by id: its settings, filter, schedule, flags, last and next run, and which secrets are set (secret values are never returned).",
                    inputSchema = new { type = "object", properties = new { id = new { type = "string", description = "Crawl plan id (cpl_...)." } }, required = new[] { "id" } }
                },
                new
                {
                    name = "pneuma_create_crawl_plan",
                    description = "Create a crawl plan that keeps a subject in sync with a source. 'plan' has name, type (Web, Sitemap, S3, Cifs, Nfs, GitHub, AzureBlob, GoogleCloud, LocalFolder, SharePoint, Sql, Confluence, Jira, ServiceNow), the settings object named after the type in camelCase (for example web: { startUrls: [...] }), and optional filter, schedule ({ type: Manual|Interval|Cron, intervalMinutes, cronExpression, timeZone }), processAdditions, processUpdates, processDeletions (default false), maxDeletionFraction, labels, and tags. Only create plans the user asked for; a plan can ingest many documents. Test it with pneuma_test_crawl_plan and pneuma_preview_crawl_plan before starting it.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Subject the plan fills." },
                            plan = new { type = "object", description = "The crawl plan (see the description)." }
                        },
                        required = new[] { "subjectId", "plan" }
                    }
                },
                new
                {
                    name = "pneuma_update_crawl_plan",
                    description = "Replace a crawl plan's configuration. 'plan' has the same shape as for creation and replaces every configurable field; the type cannot change. Secrets left empty keep their stored values; list names in plan.clearSecrets to remove them.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            id = new { type = "string", description = "Crawl plan id." },
                            plan = new { type = "object", description = "The full configuration." }
                        },
                        required = new[] { "id", "plan" }
                    }
                },
                new
                {
                    name = "pneuma_test_crawl_plan",
                    description = "Test a crawl plan's connection step by step (settings, DNS, TCP, authentication, listing the root). Returns each step with success and a message saying what to fix.",
                    inputSchema = new { type = "object", properties = new { id = new { type = "string", description = "Crawl plan id." } }, required = new[] { "id" } }
                },
                new
                {
                    name = "pneuma_preview_crawl_plan",
                    description = "Preview what a crawl plan would add, update, retry, delete, and skip if it ran now, without changing anything. Returns counts and up to 500 objects.",
                    inputSchema = new { type = "object", properties = new { id = new { type = "string", description = "Crawl plan id." } }, required = new[] { "id" } }
                },
                new
                {
                    name = "pneuma_start_crawl_plan",
                    description = "Start a crawl operation now. Returns the operation; it runs in the background (poll pneuma_get_crawl_operation). Fails if the plan is already running.",
                    inputSchema = new { type = "object", properties = new { id = new { type = "string", description = "Crawl plan id." } }, required = new[] { "id" } }
                },
                new
                {
                    name = "pneuma_stop_crawl_plan",
                    description = "Stop a crawl plan's running operation; ingestion jobs that have not started are cancelled.",
                    inputSchema = new { type = "object", properties = new { id = new { type = "string", description = "Crawl plan id." } }, required = new[] { "id" } }
                },
                new
                {
                    name = "pneuma_enumerate_crawl_operations",
                    description = "Enumerate crawl operations (runs) as small summaries, newest first, paged. Optionally pass planId.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            planId = new { type = "string", description = "Only this plan's operations." },
                            maxResults = new { type = "integer", description = "Page size (clamped by the server)." },
                            skip = new { type = "integer", description = "Number of records to skip." }
                        }
                    }
                },
                new
                {
                    name = "pneuma_enumerate_ontologies",
                    description = "Enumerate the tenant's governed ontologies as summaries, paged, each with its versions (id, number, status: Draft, Approved, or Retired). A subject pins one approved version; use pneuma_get_ontology_version for a version's node types, edge types, rules, and taxonomy concepts.",
                    inputSchema = new { type = "object", properties = PagingProperties(null) }
                },
                new
                {
                    name = "pneuma_get_ontology_version",
                    description = "Fetch one ontology version: node types and edge types with descriptions, constraint rules (edge endpoints, cardinality, required fields, name patterns, minimum confidence) with their actions, taxonomy concepts with labels, and, for a draft, the problems that block approval.",
                    inputSchema = new { type = "object", properties = new { id = new { type = "string", description = "Ontology version id (onv_...)." } }, required = new[] { "id" } }
                },
                new
                {
                    name = "pneuma_get_subject_ontology",
                    description = "Show how a subject classifies content into its graph: the pinned ontology version (or that it uses the ontology.definition prompt), the exact definition text the classifier sees, the classification temperature and cache setting, cached results, and how many quarantined elements await review.",
                    inputSchema = new { type = "object", properties = new { subjectId = new { type = "string", description = "Subject id." } }, required = new[] { "subjectId" } }
                },
                new
                {
                    name = "pneuma_enumerate_ontology_violations",
                    description = "Enumerate a subject's ontology rule violations as summaries, paged: elements that broke a rule of the pinned version (or used an undeclared type), what was done (Warn, Drop, Quarantine, Reverse), and the review status. Filter with status (Recorded, Quarantined, Released, Dismissed).",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Subject id." },
                            status = new { type = "string", description = "Only this status." },
                            maxResults = new { type = "integer", description = "Page size (clamped by the server)." },
                            skip = new { type = "integer", description = "Number of records to skip." }
                        },
                        required = new[] { "subjectId" }
                    }
                },
                new
                {
                    name = "pneuma_start_ontology_operation",
                    description = "Queue a background ontology operation on a subject: Validate (check the stored graph against the pinned version's rules), Retag (re-link stored cells to the pinned version's taxonomy), or DriftCheck (classify sampleSize cells twice and report how often the result changes; costs two model calls per cell). Returns immediately; poll pneuma_get_ontology_operation until status is Succeeded or Failed. Only one operation of a kind runs per subject.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Subject id." },
                            kind = new { type = "string", description = "Validate, Retag, or DriftCheck." },
                            sampleSize = new { type = "integer", description = "Cells to sample for a drift check (default 10)." }
                        },
                        required = new[] { "subjectId", "kind" }
                    }
                },
                new
                {
                    name = "pneuma_get_ontology_operation",
                    description = "Fetch one ontology operation: status, progress (total, processed), findings (violations found, taxonomy links added and removed, or cells whose classification changed and the drift rate), the error if it failed, and its items.",
                    inputSchema = new { type = "object", properties = new { id = new { type = "string", description = "Operation id (oop_...)." } }, required = new[] { "id" } }
                },
                new
                {
                    name = "pneuma_get_crawl_operation",
                    description = "Fetch one crawl operation: status (Running, Ingesting, Succeeded, PartiallySucceeded, Failed, Cancelled, Held), counts of added, updated, retried, unchanged, deleted, missing, skipped, and failed objects, and the error or held-deletion count.",
                    inputSchema = new { type = "object", properties = new { id = new { type = "string", description = "Crawl operation id (cop_...)." } }, required = new[] { "id" } }
                },
                new
                {
                    name = "pneuma_search",
                    description = "Search the ingested corpus with hybrid retrieval (keyword + semantic, fused), returning a bounded, ranked set of graph-node summaries (id, name, type, score 0..1, snippet). Paraphrased questions work; set mode to 'text' for exact identifiers or 'vector' for meaning only. This is a top-N query, not a full enumeration; raise 'max' to widen it. Pass an optional metadataFilter to scope retrieval to specific labels/tags (discover valid values with pneuma_distinct_labels / pneuma_distinct_tags).",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            query = new { type = "string", description = "Search query text." },
                            max = new { type = "integer", description = "Maximum hits (clamped 1..100)." },
                            mode = new { type = "string", description = "hybrid (default), text, or vector." },
                            metadataFilter = MetadataFilterSchema()
                        },
                        required = new[] { "query" }
                    }
                },
                new
                {
                    name = "pneuma_get_node",
                    description = "Fetch a single knowledge-graph node by id, including its type, content, labels, and tags.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Graph node id." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_get_neighbors",
                    description = "Fetch the adjacent nodes of a graph node by id, as a bounded set of small summaries (id, name, type). Use pneuma_get_node for a neighbor's full record. Pass asOf to keep only neighbors joined by a relationship valid at that date.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Graph node id." }, asOf = new { type = "string", description = "Optional date (YYYY, YYYY-MM, or YYYY-MM-DD): keep only relationships valid then. Undated relationships always count." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_query",
                    description = "Ask a grounded natural-language question of the corpus. Returns a cited answer, the supporting source-node summaries, whether the answer is grounded, and whether the corpus lacked enough support (insufficientSupport). Pass stream:true to receive the answer as a Server-Sent Events stream (delta events, the final event being the JSON-RPC result). Pass an optional metadataFilter to scope retrieval to specific labels/tags (discover valid values with pneuma_distinct_labels / pneuma_distinct_tags).",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            question = new { type = "string", description = "The natural-language question." },
                            max = new { type = "integer", description = "Maximum supporting sources (clamped 1..20)." },
                            stream = new { type = "boolean", description = "When true, respond as an SSE stream of delta events ending with the JSON-RPC result." },
                            metadataFilter = MetadataFilterSchema()
                        },
                        required = new[] { "question" }
                    }
                },
                new
                {
                    name = "pneuma_get_history_turn",
                    description = "Fetch one persisted chat turn with its feedback, agentic tool-call trace, and per-stage performance telemetry (performanceJson).",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Chat turn id." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_enumerate_threads",
                    description = "Enumerate conversation threads as small summaries (most-recently-active first), paged. Start with skip=0; the first result's totalRecords is the exact total. Advance skip by maxResults and call again until endOfResults is true. Use pneuma_get_thread for a thread's full turns. Optionally scope by subjectId.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Optional subject id to scope to." },
                            maxResults = new { type = "integer", description = "Page size (clamped by the server)." },
                            skip = new { type = "integer", description = "Number of records to skip." },
                            order = new { type = "string", description = "asc or desc by last activity." }
                        }
                    }
                },
                new
                {
                    name = "pneuma_enumerate_feedback",
                    description = "Enumerate chat feedback (thumbs up/down + comments) as small summaries, paged. Start with skip=0; the first result's totalRecords is the exact total. Advance skip by maxResults and call again until endOfResults is true. Optionally scope by subjectId.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Optional subject id to scope to." },
                            maxResults = new { type = "integer", description = "Page size (clamped by the server)." },
                            skip = new { type = "integer", description = "Number of records to skip." },
                            order = new { type = "string", description = "asc or desc by creation time." }
                        }
                    }
                },
                new
                {
                    name = "pneuma_analytics",
                    description = "Per-subject chat analytics over a window: turn volume, latency percentiles, per-stage timing, and feedback. Optional subjectId and days (default 30).",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Optional subject id to scope to." },
                            days = new { type = "integer", description = "Window size in days (1..365, default 30)." }
                        }
                    }
                },
                new
                {
                    name = "pneuma_enumerate_eval_runs",
                    description = "Enumerate RAG evaluation runs as small summaries (newest first), paged. Start with skip=0; the first result's totalRecords is the exact total. Advance skip by maxResults and call again until endOfResults is true. Use pneuma_get_eval_run for a run's full results. Optionally scope by subjectId.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Optional subject id to scope to." },
                            maxResults = new { type = "integer", description = "Page size (clamped by the server)." },
                            skip = new { type = "integer", description = "Number of records to skip." },
                            order = new { type = "string", description = "asc or desc by creation time." }
                        }
                    }
                },
                new
                {
                    name = "pneuma_get_eval_run",
                    description = "Fetch one evaluation run with its per-fact results (verdict, score, reason, failure mode).",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Evaluation run id." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_get_thread",
                    description = "Fetch one conversation thread with its ordered turns.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Conversation thread id." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_delete_thread",
                    description = "Delete a conversation thread and cascade its turns and tool-call trace. Irreversible.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Conversation thread id." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_enumerate_eval_facts",
                    description = "Enumerate a subject's evaluation facts as small summaries, paged. Start with skip=0; the first result's totalRecords is the exact total. Advance skip by maxResults and call again until endOfResults is true. Requires subjectId.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Subject id to enumerate facts for (required)." },
                            maxResults = new { type = "integer", description = "Page size (clamped by the server)." },
                            skip = new { type = "integer", description = "Number of records to skip." },
                            order = new { type = "string", description = "asc or desc by creation time." }
                        },
                        required = new[] { "subjectId" }
                    }
                },
                new
                {
                    name = "pneuma_create_eval_fact",
                    description = "Create a ground-truth evaluation fact (question + expected answer) for a subject.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Subject id (required)." },
                            question = new { type = "string", description = "The question to ask (required)." },
                            expectedAnswer = new { type = "string", description = "The expected correct answer (required)." },
                            category = new { type = "string", description = "Optional category label for filtering runs." }
                        },
                        required = new[] { "subjectId", "question", "expectedAnswer" }
                    }
                },
                new
                {
                    name = "pneuma_delete_eval_fact",
                    description = "Delete an evaluation fact by id.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Evaluation fact id." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_start_eval_run",
                    description = "Queue an evaluation run for a subject; a background worker answers each fact through the real grounded pipeline and LLM-judges it. Returns the Pending run immediately — poll pneuma_get_eval_run for progress and results.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Subject id to evaluate (required)." },
                            category = new { type = "string", description = "Optional category to restrict the run to matching facts." }
                        },
                        required = new[] { "subjectId" }
                    }
                },
                new
                {
                    name = "pneuma_cancel_eval_run",
                    description = "Cancel a queued or running evaluation run. Idempotent — cancelling a finished run returns its current state.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Evaluation run id." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_delete_eval_run",
                    description = "Delete an evaluation run and its per-fact results. Irreversible.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Evaluation run id." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_distinct_labels",
                    description = "Return the distinct retrieval labels an operator has applied to a subject's content (a bounded aggregate, not an enumeration). Use these to build a metadataFilter for pneuma_search / pneuma_query.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { subjectId = new { type = "string", description = "Subject id (required)." } },
                        required = new[] { "subjectId" }
                    }
                },
                new
                {
                    name = "pneuma_distinct_tags",
                    description = "Return the distinct retrieval tag keys and their values applied to a subject's content (a bounded aggregate, not an enumeration). Use these to build a metadataFilter for pneuma_search / pneuma_query.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { subjectId = new { type = "string", description = "Subject id (required)." } },
                        required = new[] { "subjectId" }
                    }
                },
                new
                {
                    name = "pneuma_enumerate_request_history",
                    description = "Enumerate captured request-history entries as small summaries, paged (system administrator only). Start with skip=0; the first result's totalRecords is the exact total. Advance skip by maxResults and call again until endOfResults is true. Use pneuma_get_request_history for a full entry.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            maxResults = new { type = "integer", description = "Page size (clamped by the server)." },
                            skip = new { type = "integer", description = "Number of records to skip." },
                            tenantId = new { type = "string", description = "Optional tenant id to scope to (null = all tenants)." },
                            userId = new { type = "string", description = "Optional user id to scope to." },
                            method = new { type = "string", description = "Optional exact HTTP method filter." },
                            pathContains = new { type = "string", description = "Optional path substring filter." },
                            statusCode = new { type = "integer", description = "Optional exact response status-code filter." }
                        }
                    }
                },
                new
                {
                    name = "pneuma_get_request_history",
                    description = "Fetch a single captured request-history entry with its full detail (system administrator only). Secrets are redacted at capture time.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Request-history entry id." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_request_history_summary",
                    description = "Summarize request history over an optional filter — totals, status-code breakdown, and latency (system administrator only).",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            tenantId = new { type = "string", description = "Optional tenant id to scope to (null = all tenants)." },
                            method = new { type = "string", description = "Optional exact HTTP method filter." },
                            pathContains = new { type = "string", description = "Optional path substring filter." },
                            statusCode = new { type = "integer", description = "Optional exact response status-code filter." }
                        }
                    }
                },
                new
                {
                    name = "pneuma_get_settings",
                    description = "Return the server settings with every secret field redacted (system administrator only).",
                    inputSchema = new { type = "object", properties = new { } }
                },
                new
                {
                    name = "pneuma_enumerate_model_runner_health",
                    description = "Enumerate model-endpoint health (embedding + completion), paged. Start with skip=0; the first result's totalRecords is the exact total. Advance skip by maxResults and call again until endOfResults is true.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            maxResults = new { type = "integer", description = "Page size (clamped by the server)." },
                            skip = new { type = "integer", description = "Number of records to skip." }
                        }
                    }
                },
                new
                {
                    name = "pneuma_get_model_runner_health",
                    description = "Fetch the health of a single model endpoint by id (uptime, latency, last status).",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { id = new { type = "string", description = "Model endpoint id." } },
                        required = new[] { "id" }
                    }
                },
                new
                {
                    name = "pneuma_graph_search_nodes",
                    description = "List a subject's graph nodes, optionally filtered by node type and a name search. System nodes (Source, Cell, Chunk, CommunitySummary) are hidden unless includeSystem is true. Paged.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Subject id (required)." },
                            type = new { type = "string", description = "Optional node type." },
                            q = new { type = "string", description = "Optional case-insensitive search of name and canonical name." },
                            includeSystem = new { type = "boolean", description = "Include system nodes (default false)." },
                            skip = new { type = "integer", description = "Records to skip." },
                            maxResults = new { type = "integer", description = "Page size (default 25)." }
                        },
                        required = new[] { "subjectId" }
                    }
                },
                new
                {
                    name = "pneuma_graph_subgraph",
                    description = "Load the neighborhood around a node: nodes and edges within depth hops (1-3), bounded by maxNodes and maxEdges, kept to the node's subject. Edge tags carry validFrom/validTo when the source says when a relationship held; pass asOf to see the graph at a date.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            nodeId = new { type = "string", description = "Starting node id (required)." },
                            depth = new { type = "integer", description = "Hops (1-3, default 1)." },
                            maxNodes = new { type = "integer", description = "Node cap (default 50)." },
                            maxEdges = new { type = "integer", description = "Edge cap (default 150)." },
                            asOf = new { type = "string", description = "Optional date (YYYY, YYYY-MM, or YYYY-MM-DD): keep only relationships valid then. Undated relationships always count." }
                        },
                        required = new[] { "nodeId" }
                    }
                },
                new
                {
                    name = "pneuma_graph_path",
                    description = "Find the shortest path between two nodes of the same subject, ignoring edge direction.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            fromNodeId = new { type = "string", description = "Start node id (required)." },
                            toNodeId = new { type = "string", description = "End node id (required)." },
                            maxDepth = new { type = "integer", description = "Longest path to look for (1-6, default 4)." },
                            asOf = new { type = "string", description = "Optional date (YYYY, YYYY-MM, or YYYY-MM-DD): keep only relationships valid then. Undated relationships always count." }
                        },
                        required = new[] { "fromNodeId", "toNodeId" }
                    }
                },
                new
                {
                    name = "pneuma_graph_node_provenance",
                    description = "Where a node came from: the sources (documents, URLs, ingestion jobs) that asserted it and a few passages that mention it. Use it to check a fact before changing it.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            nodeId = new { type = "string", description = "Node id (required)." }
                        },
                        required = new[] { "nodeId" }
                    }
                },
                new
                {
                    name = "pneuma_graph_create_node",
                    description = "Add a node to a subject's graph by hand. The node is marked curated, so re-ingestion and job deletion leave it alone. Only make changes the user asked for.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Subject id (required)." },
                            nodeType = new { type = "string", description = "Node type (required); system types are refused." },
                            name = new { type = "string", description = "Display name (required)." },
                            canonicalName = new { type = "string", description = "Optional canonical name (defaults to the name)." },
                            content = new { type = "string", description = "Optional description." },
                            labels = new { type = "array", items = new { type = "string" }, description = "Optional labels." },
                            tags = new { type = "object", description = "Optional string tags; Pneuma-managed keys are refused." },
                            reason = new { type = "string", description = "Why, for the edit history." }
                        },
                        required = new[] { "subjectId", "nodeType", "name" }
                    }
                },
                new
                {
                    name = "pneuma_graph_update_node",
                    description = "Change a node; omitted fields keep their value. The node becomes curated. Only make changes the user asked for.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            nodeId = new { type = "string", description = "Node id (required)." },
                            nodeType = new { type = "string", description = "New node type." },
                            name = new { type = "string", description = "New name." },
                            canonicalName = new { type = "string", description = "New canonical name." },
                            content = new { type = "string", description = "New description." },
                            labels = new { type = "array", items = new { type = "string" }, description = "Replacement labels." },
                            tags = new { type = "object", description = "Replacement user tags." },
                            reason = new { type = "string", description = "Why, for the edit history." }
                        },
                        required = new[] { "nodeId" }
                    }
                },
                new
                {
                    name = "pneuma_graph_delete_node",
                    description = "Delete a node and its edges. With suppress (default true) ingestion will not re-create the same node later. Reversible with pneuma_graph_revert_edit. Only delete what the user asked for.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            nodeId = new { type = "string", description = "Node id (required)." },
                            suppress = new { type = "boolean", description = "Keep ingestion from re-creating it (default true)." },
                            reason = new { type = "string", description = "Why, for the edit history." }
                        },
                        required = new[] { "nodeId" }
                    }
                },
                new
                {
                    name = "pneuma_graph_create_edge",
                    description = "Add a relationship between two nodes of the same subject. The edge is curated, so re-ingestion keeps its confidence. Only make changes the user asked for.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            fromNodeId = new { type = "string", description = "Source node id (required)." },
                            toNodeId = new { type = "string", description = "Target node id (required)." },
                            edgeType = new { type = "string", description = "Relationship type (required); structural types are refused." },
                            confidence = new { type = "number", description = "Optional confidence 0-1." },
                            validFrom = new { type = "string", description = "Optional date the relationship began (YYYY, YYYY-MM, or YYYY-MM-DD)." },
                            validTo = new { type = "string", description = "Optional date the relationship ended (inclusive, same format)." },
                            tags = new { type = "object", description = "Optional string tags." },
                            reason = new { type = "string", description = "Why, for the edit history." }
                        },
                        required = new[] { "fromNodeId", "toNodeId", "edgeType" }
                    }
                },
                new
                {
                    name = "pneuma_graph_update_edge",
                    description = "Change a relationship's type, confidence, valid period, or tags; omitted fields keep their value. Only make changes the user asked for.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            edgeId = new { type = "string", description = "Edge id (required)." },
                            edgeType = new { type = "string", description = "New relationship type." },
                            confidence = new { type = "number", description = "New confidence 0-1." },
                            validFrom = new { type = "string", description = "New start date (YYYY, YYYY-MM, or YYYY-MM-DD); an empty string clears it." },
                            validTo = new { type = "string", description = "New end date (inclusive, same format); an empty string clears it." },
                            tags = new { type = "object", description = "Replacement user tags." },
                            reason = new { type = "string", description = "Why, for the edit history." }
                        },
                        required = new[] { "edgeId" }
                    }
                },
                new
                {
                    name = "pneuma_graph_delete_edge",
                    description = "Delete a relationship. With suppress (default true) ingestion will not re-assert it. Reversible with pneuma_graph_revert_edit. Only delete what the user asked for.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            edgeId = new { type = "string", description = "Edge id (required)." },
                            suppress = new { type = "boolean", description = "Keep ingestion from re-asserting it (default true)." },
                            reason = new { type = "string", description = "Why, for the edit history." }
                        },
                        required = new[] { "edgeId" }
                    }
                },
                new
                {
                    name = "pneuma_graph_merge_nodes",
                    description = "Merge a duplicate node into another node of the same subject: its relationships and provenance move to the remaining node, its names become aliases (so ingestion resolves them there), and it is deleted. Recorded as a Merge edit on the remaining node. Only merge what the user asked for.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            nodeId = new { type = "string", description = "The duplicate node to merge away (required)." },
                            intoNodeId = new { type = "string", description = "The node that remains (required)." },
                            reason = new { type = "string", description = "Why, for the edit history." }
                        },
                        required = new[] { "nodeId", "intoNodeId" }
                    }
                },
                new
                {
                    name = "pneuma_entity_resolutions_list",
                    description = "List a subject's entity resolution outcomes, newest first: by default the review queue (possible duplicates ingestion created as new entities). Each names the extracted entity, the node it resembled, the score, and the model's reason. Paged.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Subject id (required)." },
                            decision = new { type = "string", description = "Review (default), Merged, Distinct, or all." },
                            skip = new { type = "integer", description = "Records to skip." },
                            maxResults = new { type = "integer", description = "Page size (default 25)." }
                        },
                        required = new[] { "subjectId" }
                    }
                },
                new
                {
                    name = "pneuma_entity_resolution_decide",
                    description = "Decide a queued entity resolution: merge (the new node is merged into the existing one) or distinct (both stay, and the pair is never suggested again). Only decide what the user asked for.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            resolutionId = new { type = "string", description = "Entity resolution id (required)." },
                            decision = new { type = "string", description = "merge or distinct (required)." },
                            reason = new { type = "string", description = "Why, for the history." }
                        },
                        required = new[] { "resolutionId", "decision" }
                    }
                },
                new
                {
                    name = "pneuma_graph_list_edits",
                    description = "List a subject's graph edits, newest first, each with the before and after state. Paged.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Subject id (required)." },
                            entityId = new { type = "string", description = "Only edits of this node or edge." },
                            skip = new { type = "integer", description = "Records to skip." },
                            maxResults = new { type = "integer", description = "Page size (default 25)." }
                        },
                        required = new[] { "subjectId" }
                    }
                },
                new
                {
                    name = "pneuma_graph_revert_edit",
                    description = "Revert a graph edit, restoring the element's previous state. Only the latest edit of an element can be reverted.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            editId = new { type = "string", description = "Edit id (required)." },
                            reason = new { type = "string", description = "Why, for the edit history." }
                        },
                        required = new[] { "editId" }
                    }
                },
                new
                {
                    name = "pneuma_verify_sources",
                    description = "Re-hash a page of a subject's ingested source documents and compare each with the SHA-256 recorded at ingestion (match, mismatch, missingBlob, missingNode, notRecorded).",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            subjectId = new { type = "string", description = "Subject id (required)." },
                            skip = new { type = "integer", description = "Jobs to skip." },
                            maxResults = new { type = "integer", description = "Jobs to check (default 50, at most 500)." }
                        },
                        required = new[] { "subjectId" }
                    }
                },
                new
                {
                    name = "pneuma_verify_audit_chain",
                    description = "Walk the audit hash chain and report whether it is intact and, if not, the first broken record. System administrators only.",
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            fromSequence = new { type = "integer", description = "First sequence to check (default: the start)." },
                            maxRecords = new { type = "integer", description = "Records to check (default 10000)." }
                        }
                    }
                }
            };
        }

        /// <summary>The JSON-Schema fragment describing an optional retrieval <c>metadataFilter</c> (labels + tag conditions).</summary>
        /// <returns>The metadataFilter input-schema object.</returns>
        private static object MetadataFilterSchema()
        {
            return new
            {
                type = "object",
                description = "Optional retrieval scope. A chunk is eligible only when it carries every required label and satisfies every required tag condition, and none of the excluded labels/tag conditions match.",
                properties = new
                {
                    requiredLabels = new { type = "array", items = new { type = "string" }, description = "Labels a chunk must all carry." },
                    excludedLabels = new { type = "array", items = new { type = "string" }, description = "Labels that, if present, exclude a chunk." },
                    requiredTags = new { type = "array", items = TagConditionSchema(), description = "Tag conditions a chunk must all satisfy." },
                    excludedTags = new { type = "array", items = TagConditionSchema(), description = "Tag conditions that, if any matches, exclude a chunk." }
                }
            };
        }

        /// <summary>The JSON-Schema fragment for a single tag condition (key + operator + value).</summary>
        /// <returns>The tag-condition input-schema object.</returns>
        private static object TagConditionSchema()
        {
            return new
            {
                type = "object",
                properties = new
                {
                    key = new { type = "string", description = "Tag key." },
                    condition = new { type = "string", description = "One of Equals, NotEquals, Contains, StartsWith, EndsWith, GreaterThan, LessThan, IsNull, IsNotNull." },
                    value = new { type = "string", description = "Comparison value (ignored for IsNull/IsNotNull)." }
                },
                required = new[] { "key", "condition" }
            };
        }

        /// <summary>
        /// Build the read tools as PolyPrompt <see cref="ToolDefinition"/> objects for native function
        /// calling by the agentic chat assistant. These mirror <see cref="BuildToolList"/> but in the
        /// provider-neutral tool-definition shape. The grounded-answer tool (<c>pneuma_query</c>) is
        /// intentionally excluded: the assistant is itself the answering layer and should gather context
        /// with search/get tools rather than invoke a nested model call.
        /// </summary>
        /// <returns>The assistant's callable tool definitions.</returns>
        public static List<ToolDefinition> BuildAssistantToolDefinitions()
        {
            List<ToolDefinition> tools = new List<ToolDefinition>();

            tools.Add(ToolDefinition.Function("pneuma_search",
                "Full-text search the ingested corpus. Returns a bounded, ranked set of graph-node summaries (id, name, type, score). Use this first to locate relevant nodes, then pneuma_get_node for full content.",
                ObjectSchema(
                    new Dictionary<string, object>
                    {
                        ["query"] = StringProp("Search query text."),
                        ["max"] = IntProp("Maximum hits (clamped 1..100).")
                    },
                    new[] { "query" })));

            tools.Add(ToolDefinition.Function("pneuma_get_node",
                "Fetch a single knowledge-graph node by id, including its type, content, labels, and tags.",
                ObjectSchema(new Dictionary<string, object> { ["id"] = StringProp("Graph node id.") }, new[] { "id" })));

            tools.Add(ToolDefinition.Function("pneuma_get_neighbors",
                "Fetch the adjacent nodes of a graph node by id, as a bounded set of summaries (id, name, type). Use pneuma_get_node for a neighbor's full record. Pass asOf to keep only neighbors joined by a relationship valid at that date.",
                ObjectSchema(new Dictionary<string, object>
                {
                    ["id"] = StringProp("Graph node id."),
                    ["asOf"] = StringProp("Optional date (YYYY, YYYY-MM, or YYYY-MM-DD): keep only neighbors joined by a relationship valid then.")
                }, new[] { "id" })));

            tools.Add(ToolDefinition.Function("pneuma_enumerate_subjects",
                "Enumerate subjects as small summaries, paged. Start with skip=0; the first result's totalRecords is the exact total. Advance skip by maxResults until endOfResults is true. Use pneuma_get_subject for a full subject.",
                ObjectSchema(PagingProperties("Optional case-insensitive name filter."), null)));

            tools.Add(ToolDefinition.Function("pneuma_get_subject",
                "Fetch a single full subject by id.",
                ObjectSchema(new Dictionary<string, object> { ["id"] = StringProp("Subject id.") }, new[] { "id" })));

            Dictionary<string, object> jobProperties = PagingProperties(null);
            jobProperties["status"] = StringProp("Optional job status filter.");
            jobProperties["failureCategory"] = StringProp("Optional failure-category filter (for example Fetch, ModelUnavailable, UnsupportedType).");
            jobProperties["hasWarnings"] = new Dictionary<string, object> { ["type"] = "boolean", ["description"] = "Optional: true for jobs with warnings, false for jobs without." };
            tools.Add(ToolDefinition.Function("pneuma_enumerate_jobs",
                "Enumerate ingestion jobs as small summaries, paged. Same paging protocol as pneuma_enumerate_subjects. Optional status, failureCategory, and hasWarnings filters. Use pneuma_get_job for the full record.",
                ObjectSchema(jobProperties, null)));

            tools.Add(ToolDefinition.Function("pneuma_get_job",
                "Fetch a single full ingestion job by id, including its stage, status, error, failureCategory, warnings, and completeness counters.",
                ObjectSchema(new Dictionary<string, object> { ["id"] = StringProp("Ingestion job id.") }, new[] { "id" })));

            tools.Add(ToolDefinition.Function("pneuma_ingestion_summary",
                "Summarize ingestion activity over time, broken down by pipeline stage. Returns fixed-width time buckets with per-stage event counts plus overall per-stage totals. Optional subjectId and fromUtc/toUtc window; bucketMinutes sets bucket width (default 15).",
                ObjectSchema(new Dictionary<string, object>
                {
                    ["subjectId"] = StringProp("Optional subject id to scope the summary."),
                    ["fromUtc"] = StringProp("Inclusive UTC lower bound (ISO 8601). Defaults to 24h before toUtc."),
                    ["toUtc"] = StringProp("Inclusive UTC upper bound (ISO 8601). Defaults to now."),
                    ["bucketMinutes"] = IntProp("Bucket width in minutes, clamped 1..1440. Default 15.")
                }, null)));

            tools.Add(ToolDefinition.Function("pneuma_enumerate_links",
                "Enumerate content links (ingestion sources) as small summaries, paged. Same paging protocol. Use pneuma_get_link for the full record.",
                ObjectSchema(PagingProperties(null), null)));

            tools.Add(ToolDefinition.Function("pneuma_get_link",
                "Fetch a single full content link by id, including its url, title, status, and last error.",
                ObjectSchema(new Dictionary<string, object> { ["id"] = StringProp("Content link id.") }, new[] { "id" })));

            tools.Add(ToolDefinition.Function("pneuma_capabilities",
                "Describe the Pneuma platform and how to enumerate objects. Returns the tool list and the paging protocol.",
                ObjectSchema(new Dictionary<string, object>(), null)));

            return tools;
        }

        #endregion

        #region Private-Methods

        private static Dictionary<string, object> ObjectSchema(Dictionary<string, object> properties, string[]? required)
        {
            Dictionary<string, object> schema = new Dictionary<string, object>
            {
                ["type"] = "object",
                ["properties"] = properties
            };
            if (required != null && required.Length > 0) schema["required"] = required;
            return schema;
        }

        private static Dictionary<string, object> StringProp(string description)
        {
            return new Dictionary<string, object> { ["type"] = "string", ["description"] = description };
        }

        private static Dictionary<string, object> IntProp(string description)
        {
            return new Dictionary<string, object> { ["type"] = "integer", ["description"] = description };
        }

        private static Dictionary<string, object> PagingProperties(string? searchDescription)
        {
            Dictionary<string, object> properties = new Dictionary<string, object>
            {
                ["maxResults"] = IntProp("Page size (clamped by the server)."),
                ["skip"] = IntProp("Number of records to skip."),
                ["order"] = StringProp("asc or desc by creation time.")
            };
            if (searchDescription != null) properties["search"] = StringProp(searchDescription);
            return properties;
        }

        #endregion
    }
}
