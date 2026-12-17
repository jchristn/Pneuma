# Changelog

All notable changes to Pneuma (Pneuma - information brought to life) are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/). Pneuma is in its `0.x` alpha series: anything may change
between releases, and the project will adopt semantic versioning at its stable 1.0 release.

## [Unreleased]

## [0.3.0] - 2026-12-16

Images are tagged `v0.3.0`; `docker/compose.yaml` and the Helm chart point at them. Upgrading runs migrations 40 and 41
on first start. See `archive/NEW_CRAWLERS_PLAN.md` for the design.

### New crawlers

- **SharePoint Online (C1).** A `SharePoint` crawl plan type reads the document libraries of SharePoint Online sites through Microsoft Graph, signing in as an Entra ID application with a client secret or a certificate. Delta queries mean later runs read only changes; a file is re-ingested when its `cTag` changes, and a rename or move only updates its link. An expired delta link (410) falls back to a full listing that is reconciled with what the plan holds. The connectivity test reports sign-in, Graph, each site, and each library. Base URLs are settings, for national clouds.
- **SQL databases (C2).** A `Sql` crawl plan type ingests the rows of a query or stored procedure against PostgreSQL, MySQL, SQL Server, or SQLite, read-only and in batches. The connection is given as separate settings (`hostname`, `port`, `databaseName`, `schema`, `username`, `password`, `encryption`, or `filename` for SQLite), and only the password is secret. With a version column later runs read only rows past the last (version, key) position; every run compares keys to find deleted rows. In Document mode a row becomes text through a `{{column}}` template. In Mapping mode it becomes graph nodes and dated relationships without a model, checked against the subject's approved ontology on save and at every run. Mappings are stored in their own tables (migration 41, all four databases). A stored procedure, or several statements, runs as written and is read in full on every run; the form shows query conventions for the chosen database.
- **Confluence, Jira, and ServiceNow (C3).** Three crawl plan types. `Confluence` reads the pages of spaces and, optionally, their attachments; `Jira` reads the issues of projects with their comments; `ServiceNow` reads tables, published knowledge articles by default, signing in as a user or with OAuth client credentials. Later runs read only changes, and a full listing at a configurable interval finds deletions. Page, issue, and category hierarchies become `HAS_PART` relationships and authors become `CREATED_BY`, following the subject's ontology and entity resolution. The connectivity test reports the API, the sign-in, and each space, project, or table.
- **Fix: label and tag buttons.** The add and remove buttons next to labels and tags in the admin dashboard showed a dot instead of their icon.
- **Fix: default collection size.** The collection created for a new tenant had 384 dimensions while the default embedding model (`nomic-embed-text`) produces 768, so ingesting with the defaults failed. `defaultCollectionDimensionality` is now 768 in the server default, `docker/pneuma.json`, and the Helm chart. Existing collections keep their size, which is fixed when they are created: for one with 384, create a collection with 768 and select it in the subject.
- **Fix: crawler secrets in request history.** The captured bodies of crawl plan requests stored some secret settings unmasked (`token`, `accessKey`, and `jsonCredentials`, and those of the new crawlers). Every setting that a crawler marks as secret is now masked. Entries captured before this fix keep what they stored; prune request history, and replace those credentials if others can read it.
- **Facts from structured sources.** Nodes can carry the keys of the records behind them, so a renamed record keeps its node and records that share a name stay apart. A changed record replaces what it said before, and a deleted one takes its contribution with it unless a document or another record supports it.
- **Incremental crawls.** A crawler can now list only what changed and keep state between runs (`crawlplanstates`, migration 40, all four databases), saved only when a run succeeds. Crawl operations record a new `Metadata` action for objects renamed or moved without a content change.
- **Throttling.** REST-based crawlers share a client that honors `Retry-After` on 429 and 503 with bounded, cancellable retries.
- **Crawl plan forms** offer a text area for multi-line settings such as certificates (`multiline` in `GET /v1.0/crawl-plan-types`), and show only the settings that apply to the choices made (`dependsOn`, `dependsOnValues`).
- **Live smoke tests.** `scripts/crawler-smoke.py` runs a crawler against the real service when its credentials are in the environment.

## [0.2.0] - 2026-12-15

Images are tagged `v0.2.0`; `docker/compose.yaml` and the Helm chart point at them. See `archive/GRAPH_CURATION_PROVENANCE_KUBERNETES.md` for the plans behind the graph editor, provenance, and Kubernetes sections, `archive/TEMPORAL_FACTS.md` for temporal facts, and `archive/ENTITY_RESOLUTION.md` for entity resolution.

### Graph explorer and editor (E16)

- **Explore and correct the knowledge graph by hand.** A new **Graph** view in the subject dashboard (sidebar) and the admin dashboard (Knowledge) draws a subject's graph on a pannable, zoomable canvas (hand-written SVG force layout): search nodes by name and type, expand neighborhoods, find the shortest path between two nodes, and read a node's properties, relationships, and provenance (the sources that asserted it and passages that mention it, with links). Admins, tenant admins, and anyone with a GraphNode role on the subject can add, change, and delete nodes and relationships; Edit history shows every change with its before and after state and can revert it; Suppressions lists deleted facts and can lift them. Search moves to a drawer at 1440px and below and the side panel to a bottom sheet at 768px and below.
- **REST.** `GET /v1.0/subjects/{id}/graph/nodes` and `/graph/types`, `GET /v1.0/graph/nodes/{id}/subgraph` and `/provenance`, `GET /v1.0/graph/path`; `POST`/`PUT`/`DELETE /v1.0/graph/nodes[/{id}]` and `/v1.0/graph/edges[/{id}]`; `GET /v1.0/subjects/{id}/graph/edits`, `GET /v1.0/graph/edits/{id}`, `POST /v1.0/graph/edits/{id}/revert`; `GET /v1.0/subjects/{id}/graph/suppressions`, `DELETE /v1.0/graph/suppressions/{id}`. Authorization is GraphNode Read, Write, or Delete with the subject as the resource id, so a role assigned for one subject covers that subject's graph only. See `REST_API.md#graph-explorer-and-editor`.
- **Curated elements and suppressions.** Hand-made or hand-changed nodes and edges are marked curated: deleting the ingestion job that first asserted them leaves them in place, and a re-asserted curated edge counts as corroboration without moving its confidence. Deleting with `suppress=true` (the default) records a suppression that later ingestion of the subject honours (node type and canonical name, matched without regard to case; edge ends and type). System nodes (Source, Cell, Chunk, CommunitySummary) and structural edges cannot be edited; Pneuma-managed tags are refused.
- **History and audit.** Every edit is stored (`graphedits`, id prefix `gedit_`) with before and after snapshots and written to the audit log as a `GraphEdit` event; reverts apply to the latest edit of an element. Deleting a subject or tenant deletes its edits and suppressions (`graphsuppressions`, `gsup_`).
- **MCP.** `pneuma_graph_search_nodes`, `pneuma_graph_subgraph`, `pneuma_graph_path`, `pneuma_graph_node_provenance`, `pneuma_graph_create_node`, `pneuma_graph_update_node`, `pneuma_graph_delete_node`, `pneuma_graph_create_edge`, `pneuma_graph_update_edge`, `pneuma_graph_delete_edge`, `pneuma_graph_list_edits`, `pneuma_graph_revert_edit`, each authorized per subject like REST.
- **Explorer layout.** One toolbar row (subject, Explore / History / Suppressions / Verify, search, filters, path, as-of, new node) above a full-height canvas. Clicking a node or relationship opens a details modal at 95% of the window with a grouped action bar; relationships show their direction with an arrow. Double-click, the +/− badge, or the modal expands and collapses a node (collapse removes only what that expansion brought in). Dragging moves only the dragged node and leaves it where it is dropped; "Re-run layout" releases moved nodes. "Remove from view" (also Delete or Backspace on the selection) takes nodes or relationships off the canvas without deleting them. Ids use the dashboards' fixed-width copyable id control.
- **Settings and metrics.** `Graph.MaxEnumerateNodes` (5000) and `Graph.MaxPathVisited` (500); `pneuma_graph_edits_total{operation,kind}` and `pneuma_graph_suppressed_candidates_total{kind}`.

### Temporal facts (E15)

- **Relationships carry valid time.** Edges gain `validFrom` and `validTo` (`YYYY`, `YYYY-MM`, or `YYYY-MM-DD`, at the precision the source gives; inclusive; missing means open), `observedUtc` (when Pneuma first recorded them), and `supersededBy`. They are LiteGraph edge tags, so no migration is needed. The classifier extracts the bounds only when the text states them; the `ontology.classify.format` prompt asks for them, and an unedited stored copy of the earlier format is upgraded on start. Odd values (free text, numbers, objects) never fail a document.
- **History instead of overwrite.** A re-asserted relationship consolidates only into an edge whose period overlaps, filling its missing bounds; separate periods stay separate edges. A new `OneAtATime` ontology rule type makes a newer dated relationship close the older open one of the same type from the same node (and closes a late-arriving older one at its successor's start); undated and curated edges are never closed. `MaxOutgoing` now counts relationships that hold at the same time, so a succession is not a violation.
- **`asOf`.** `GET /v1.0/graph/nodes/{id}/subgraph`, `/edges`, `/neighbors` and `GET /v1.0/graph/path` accept `asOf`, as do `pneuma_graph_subgraph`, `pneuma_graph_path`, and `pneuma_get_neighbors` (MCP and chat). Undated relationships always count.
- **Editor and dashboards.** Edge create and update take `validFrom`/`validTo` (an empty string clears; bad dates and reversed periods are 400; the same relationship may exist twice over separate periods). The graph explorer has an "As of" field, draws closed relationships dashed with their period, and shows the valid period, observed time, and superseding edge; the ontology rule editor offers `OneAtATime`. The SDKs take `asOf` and the bounds.
- **Metric.** `pneuma_graph_relationships_superseded_total`.
- **Fixed.** Edge lists (`/v1.0/graph/nodes/{id}/edges`), subgraphs, and the edge tag search used by job deletion read edges from LiteGraph without their tags, so edge provenance, confidence, and the `curated` flag were missing from those reads (and job deletion could remove a curated edge it should have kept).
- **Fixed.** The C# SDK's `IngestionStageEnum` was missing seven stages the server reports, so listing jobs failed once any job was in one of them.

### Entity resolution (E9)

- **A new `EntityResolution` ingestion stage** runs between ontology canonicalization and graph merge. An extracted entity with no exact name match is matched to the subject's existing nodes of the same type by alias, then by normalized-name similarity (Jaro-Winkler, ignoring titles, life dates, punctuation, and company suffixes, and matching initials and acronyms). At 0.95 or above it resolves; between 0.85 and 0.95 the subject's model decides with the `entity.resolve` prompt; below that a new node is created. A confident "no" is remembered so the pair is never suggested again; an unsure answer creates the node and queues the pair for review. Names that resolve to a node become its aliases (`aliases` and `alias.<name>` tags, reserved from manual edits). Concurrent jobs naming the same new entity create one node within a server process.
- **Merge nodes.** `POST /v1.0/graph/nodes/{id}/merge` moves a duplicate's relationships and provenance to the target, folds duplicate relationships together, adds the duplicate's names as aliases, and records a revertible `Merge` edit (`409 NotRevertible` when duplicates were folded).
- **Review queue.** `GET /v1.0/subjects/{id}/entity-resolutions`, `GET /v1.0/entity-resolutions/{id}`, and `POST /v1.0/entity-resolutions/{id}/merge` or `/distinct`. The dashboards' graph workspace gains a Resolution tab, "Merge into…" in node details, and an Aliases row.
- **Storage, settings, metrics, and surfaces.** New `entityresolutions` table (migration 39, all four databases); an `EntityResolution` settings section (thresholds, model use, candidate count); `pneuma_entity_resolutions_total{method,decision}`; MCP tools `pneuma_graph_merge_nodes`, `pneuma_entity_resolutions_list`, and `pneuma_entity_resolution_decide`; SDK methods in C#, JS, and Python; Postman requests; `docs/ENTITY_RESOLUTION.md`. See `archive/ENTITY_RESOLUTION.md` for the plan.

### Default model and model calls

- **qwen3.5:4b is the default completion model**, replacing gemma3:4b, for new installs (the seeded Ollama runner) and the benchmark harness. It extracts entities, relationship directions, and dates noticeably better while still running on a CPU. Existing installs keep their runners; change the model on the Model Endpoints page.
- **Thinking is off by default on Ollama.** Classification, summaries, entity resolution, titles, and the other background calls send `think: false`, because a small local reasoning model that thinks first is many times slower (36 s against 4 s on a sample extraction) and no more accurate. Chat thinks when the subject has thinking enabled. Other providers keep their own defaults.
- **Entity resolution asks in batches.** The doubtful names in a document go to the model together as multiple-choice questions (up to `entityResolution.maxMentionsPerCall`, default 8, names per call, each with its `maxOptionsPerMention`, default 3, best matches), so a typical document needs one call instead of one per pair. The model may pick any option shown, not only the best-scoring one; a confident "none" marks every option shown as distinct; an unreadable or unsure answer sends only that name to review. `maxModelCallsPerJob` now counts batched calls. The seeded `entity.resolve` prompt describes the new format, and an unedited copy of the earlier default is upgraded on boot (an edited prompt is left alone).
- **Summaries are batched.** Cell summarization sends up to `Ingestion.SummarizationBatchSize` (default 5, 1 to 20) cells per model call, at most 12,000 characters per call, and maps the numbered replies back to their cells. A cell the reply does not validly summarize, or a whole batch whose reply is unreadable or misnumbered, falls back to one call per cell; a summary is never assigned to the wrong cell. Set it to 1 for the previous behavior.
- **The stack downloads its default models.** `docker/compose.yaml` (and the factory compose) run one-shot `ollama-pull-embedding` and `ollama-pull-completion` containers that pull `nomic-embed-text` and `qwen3.5:4b` into the Ollama volume; the Helm chart runs a post-install and post-upgrade Job for `ollama.models`. Before this a fresh stack had no models and every ingestion job failed.

### Tamper-evident provenance (E13)

- **Source hashes.** Ingestion records the SHA-256 of each source's bytes on the job (`sourceSha256`) and on its Source node (tag `sha256`). `POST /v1.0/subjects/{id}/provenance/verify` (and MCP `pneuma_verify_sources`, and **Verify sources** in the Graph view) re-reads a page of completed jobs from the blob store and reports each as Match, Mismatch, MissingBlob, MissingNode, or NotRecorded. Metric `pneuma_provenance_verifications_total{status}`.
- **Audit hash chain.** Audit records gain `sequence`, `previousHash`, `hash`, and `sealedUtc`. A background sealer, run by one replica at a time under a database lease, links each new record to the one before it with SHA-256 (settings `Audit.SealerEnabled`, `Audit.SealIntervalSeconds`, `Audit.SealBatchSize`). `GET /v1.0/audit/verify` (system administrators; MCP `pneuma_verify_audit_chain`; **Verify chain** on the admin Audit view, which can also show the sequence and hash columns) walks the chain and names the first changed or missing record. Removing the newest records leaves no gap, so keep the reported `anchorHash` outside the database if that matters. Metrics `pneuma_audit_records_sealed_total` and `pneuma_audit_chain_verifications_total{result}`.

### Kubernetes (E11)

- **Helm chart** `k8s/helm/pneuma` (0.2.0) for the server and the three dashboards together with LiteGraph, RecallDB, DocumentAtom, and their UIs; a bundled Postgres (pgvector) or an external one; Less3 or an external S3 store for blobs; optional Ollama; a values schema; liveness and readiness probes; Ingress; an optional ServiceMonitor; and secrets for every credential. **Minikube** values and start, stop, and port-forward scripts (`.sh` and `.bat`) in `minikube/`. See `docs/KUBERNETES.md`.
- **Replica safety.** Several server replicas can share one database: schema migrations run under a database lease (`leases` table), the audit sealer holds its own lease, and the work queues already claim items atomically. Metric `pneuma_lease_acquisitions_total{lease,result}`.
- **Health probes.** `GET /v1.0/api/health/live` (200 while the process runs) and `GET /v1.0/api/health/ready` (200 once startup has finished and the database answers, otherwise 503 with the reason).

### Schema and platform

- Migration 38 on all four providers: `graphedits`, `graphsuppressions`, the audit chain columns (unique index on `sequence`), and `ingestionjobs.sourcesha256`; the `leases` table is created before migrations run.
- Query results load without the constraints a provider's schema implies, so a unique column holding several NULLs reads correctly.
- SDKs: C# 1.1.0, JavaScript 0.2.0, and Python 0.2.0 add the graph explorer, editor, provenance, audit verification, and health probe methods (graph deletes default to `suppress=true`, as on the server). Postman gains the Graph explorer, Graph curation, and Provenance folders and the health probes. Dashboards and the server report 0.2.0.

### PolyPrompt 3.4.0

- Upgraded PolyPrompt from 3.1.0 to 3.4.0 and aligned direct SyslogLogging references to 2.4.0.
- Added `OllamaCloud` and `XAI` model providers for embeddings and completions in the factory, REST enum/legacy format parsing, admin selector, C# SDK enum, and JavaScript/Python SDK documentation. Existing enum ordinals remain unchanged. Ollama Cloud requires bearer credentials and fixes its endpoint to `https://ollama.com:443`; xAI uses native Responses rather than OpenAI chat compatibility.
- Captured separate provider reasoning deltas in agentic chat's existing thinking output; endpoint validation accepts reasoning-only responses. Existing `ToAssistantMessage()` calls now preserve xAI encrypted continuation state during tool loops.
- Inherited library changes: AOT/trimming-compatible serialization and public generated JSON metadata (3.2), authenticated Ollama Cloud clients (3.3), xAI native clients and additional response IDs, finish reasons, reasoning, and usage metadata (3.4). Pneuma itself is not certified for Native AOT. Provider-specific raw multimodal, hosted-tool, stored-response, and compaction operations are not exposed through Pneuma.
- Added credential/model compatibility regressions and an opt-in Postman simulation suite for native xAI streaming, reasoning-state tool round trips, token usage, and batch embeddings. See `postman/README.md`.

### Added
- **Drag-and-drop file upload.** Drop files anywhere on the Links page of the admin or subject dashboard, use **Upload Files**, or use the new **Files** tab of the subject wizard to ingest PDF, Word, Excel, PowerPoint, text, Markdown, HTML, JSON, CSV, RTF, XML, and image files. The upload modal queues files (folders are expanded), uploads three at a time with per-file progress, pre-checks size and type against the server, reports each file's outcome with retry and remove, can replace earlier uploads with the same name, applies labels and tags, and links to each file's ingestion log. New `POST /v1.0/subjects/{id}/files` (raw file body; `filename`, `title`, `externalKey`, repeatable `labels`, and `tag.{key}` query parameters; 201/200 with `ContentSubmitResult`, 400, 404, 409, 413, 415) and `GET /v1.0/ingestion/upload-settings`. Uploads may be sent with a `Content-Length` or chunked; either way an oversized body is refused with 413 (a chunked one as soon as it passes the limit, without buffering it whole). Uploaded files are inline links stored unchanged in the blob store; the server checks the type with DocumentAtom before accepting a file (415 for a type it cannot extract; accepted when DocumentAtom is unreachable) and the job detects it again. New `Ingestion.MaxUploadBytes` (100 MB), `SubjectLink.fileName` (migration 37 on all four providers), and readable inline URIs `pneuma-inline://{linkId}/{file name}` so job logs, the live pipeline view, and citations show the file name. SDK methods `UploadFileAsync`/`UploadFileFromPathAsync`/`GetUploadSettingsAsync`/`DownloadLinkSourceAsync` (C#), `uploadFile`/`getUploadSettings`/`downloadLinkSource` (JS), and `upload_file`/`get_upload_settings`/`download_link_source` (Python); Postman requests in the Links folder.
- **S3 blob storage.** `Integrations.Blob.Provider` is now `Disk` or `S3` and decides where the whole blob store lives (uploaded files, pushed text, job source copies, and the classification cache). `S3` uses the `S3` section's connection and a new `S3.Buckets.Blobs` bucket (`pneuma-blobs`, created at startup, or on first write if it is missing), independent of `S3.Enabled`. The Docker configurations now use `S3` (Less3), so servers sharing one database no longer need a shared disk. There is no fallback between providers, and switching does not move existing objects. Metric integration name `blob-s3`.
- **Links show uploaded and pushed content by name.** The Links tables show a file name or title with a File or Text badge instead of a broken `pneuma-inline://` link, add optional Kind, Type, and Size columns, and offer **Download Original** for uploaded and pushed links (the link detail shows file name, type, size, and external key). Job lists, the live pipeline view, and the subject home page show file names too.
- **API Explorer file bodies.** For an operation whose body is a raw file (`application/octet-stream`), the API Explorer in the admin and subject dashboards shows a file picker and fills in the `filename` parameter.
- **Auto-refresh in detail modals.** The crawl operation modal and the ingestion log modal (admin and subject dashboards) have the same Auto-refresh selector as table toolbars (None, 15, 30, 60, 180, 300 seconds) next to Refresh. Automatic reloads happen in place, so rows, filters, and search stay put and a failed tick keeps the last good view. Each modal remembers its interval in the browser. Shared component: `components/AutoRefreshControl`.
- **Column picker on every table.** Every table in the admin, subject, and user dashboards has a Columns control in its toolbar (next to the pagination controls, or above hand-built tables) to choose which columns show; required columns (the row's identity and its actions) are locked on. Defaults fit without a horizontal scrollbar: wide tables hide their less-used columns (for example a link's crawl plan, next refresh, and last error; a crawl operation's trigger, listed count, and finish time), and tables without chosen defaults show their first five optional columns. Each viewer's choice is remembered per table in the browser; Reset returns to the defaults. Tables in chat answers show every column by default. Shared code: `components/columns` (`useColumnVisibility`, `ColumnPicker`, `PickableTable`) in each dashboard.
- **Delete crawl operations.** `DELETE /v1.0/crawl-operations/{id}` removes a finished operation and its per-object records (409 while Running or Ingesting; links and ingested content are untouched). The admin dashboard offers it per row, in bulk, and in the operation view; the subject dashboard per row and in the operation view. SDKs (`DeleteCrawlOperationAsync`, `deleteCrawlOperation`, `delete_crawl_operation`) and Postman updated.
- **Crawl operation and preview views reworked.** Counts are two rows of cards (found / changed) that filter the table when clicked. The object table loads every object (not only the first 1000) and has fuzzy search (`column:value`, `-exclude`), sortable columns, action/outcome/content-type filter chips with counts, CSV export, and incremental rendering. Only the table scrolls (sticky header); long keys and ids wrap, so there is no horizontal scroll, and narrow screens show each row as a card. The new subject wizard's ingestion progress uses the same grid (every link, not the first 50), and ingestion log timelines wrap long URLs and errors.
- **Subject wizard: batch links, retry, and model switching (v0.1.0).** Reference links are pasted as a batch into one box (one per line, or separated by spaces/commas); up to `Wizard.MaxGroundingUrls` (default now 10) are read. A failed drafting step shows Retry, Retry with another model, and (for the brief) Edit description and links, without losing the rest of the draft; a running step can switch models mid-draft. The dashboards show their release (v0.1.0) in the sidebar footer, on the sign-in page, and next to the user dashboard's logo.
- **New subject wizard.** Creating a subject starts from one sentence: a completion model drafts the brief, example questions, an ontology designed to answer them, and prompt additions, and the user edits, locks, or regenerates each step before the subject is created. The wizard then helps add content (links, text, or a crawl plan), shows ingestion progress, and runs a coverage check that asks the questions and saves confirmed answers as evaluation facts. The ontology can be saved as the subject's prompt, a draft tenant ontology, or an approved version pinned to the subject. New routes under `/v1.0/subject-wizard`, starter questions (`/v1.0/subjects/{id}/questions`, shown as suggestions on the ask page), bulk evaluation facts (`POST /v1.0/eval/facts/bulk`), MCP tools `pneuma_draft_subject` and `pneuma_create_subject_from_draft`, seeded `wizard.*` prompts, the `Wizard` settings section, metrics `pneuma_wizard_generation_*`, migration 36, SDK methods, and a Postman folder. See `archive/NEW_SUBJECT_WIZARD.md`.
- **Subject wizard: model choice, several reference links, and progress.** Each drafting step can use a different completion model (a drafting model is chosen on the first step and each step can override it; the model that answers for the subject is set separately). The first step takes up to five reference links (`groundingUrls`); an unreadable page is a warning. Drafting steps stream their progress (`/v1.0/subject-wizard/{step}/stream`): the dashboards show the phase, a live timer, how much the model has written, retries, the time the step took last time, each finished step's time in the step list, and the total model time. Streamed calls time out only after `Wizard.TimeoutSeconds` without output. `Wizard.MaxGroundingCharacters` now defaults to 6000 so small local models are not overrun.
- **Governed ontologies** (see `docs/ONTOLOGY.md`). Tenant ontologies with numbered versions (Draft, Approved, Retired),
  a diff, and an approval step; a subject pins one approved version (`PUT /v1.0/subjects/{id}/ontology`, audited)
  and classifies into its rendered definition. New `Ontology` permission resource (Read, Write, Delete, Execute):
  approving and retiring need Execute, so authoring and approval can be separated. The built-in Editor role gains
  Ontology Read and Write and the Viewer role Read; existing tenants' built-in roles are updated on the next start.
  Routes under `/v1.0/ontologies`, `/v1.0/ontology-versions`, and `/v1.0/ontology-templates`.
- **Constraint rules.** Edge endpoints, maximum outgoing edges, required fields, name patterns, and minimum
  confidence, each with an action (Warn, Drop, Quarantine, Reverse), plus an action for undeclared types. Violations
  are recorded per job (`completeness.ontologyViolations`) and listed per subject; quarantined elements can be
  released into the graph or dismissed.
- **Reproducible classification.** Per-subject `classificationTemperature` (default 0) and
  `classificationCacheEnabled` (default on); a tenant-scoped classification cache keyed by the whole request
  (`completeness.classificationCacheHits`); classification provenance names the ontology version; and a drift check.
- **Deterministic taxonomy tagging.** Concepts with preferred and alternative labels and a broader concept are
  matched in every passage without a model call, linked with `ABOUT` and `BROADER` edges
  (`completeness.taxonomyMatches`), and given to the classifier as hints.
- **Ontology operations.** Background Validate, Retag, and DriftCheck operations per subject
  (`/v1.0/subjects/{id}/ontology-operations`), run by a worker that survives restarts.
- **LLM-assisted authoring.** `POST /v1.0/ontologies/{id}/propose` drafts node types, edge types, endpoint rules, and
  guidance from a subject's content or sample text.
- **Export and import.** Subject graphs export as JSON, JSON-LD, Turtle, or GraphML; ontology versions as OWL and
  SKOS (Turtle or JSON-LD). SKOS taxonomies import into a draft (merge or replace).
- **New prompts**, all editable and resolved system → tenant → subject: `ontology.classify.format` (the classifier's
  output contract, previously fixed in code), `taxonomy.hint`, `ontology.propose`, and `ontology.propose.format`.
- **Ontology surfaces.** Admin dashboard Knowledge → Ontologies tab and a per-subject Ontology view (pin, settings,
  violations, operations, export, cache); the same in the subject dashboard (English and Spanish); six MCP tools
  (`pneuma_enumerate_ontologies`, `pneuma_get_ontology_version`, `pneuma_get_subject_ontology`,
  `pneuma_enumerate_ontology_violations`, `pneuma_start_ontology_operation`, `pneuma_get_ontology_operation`); C#,
  JavaScript, and Python SDK methods; a Postman folder; and metrics `pneuma_classification_cache_total{outcome}`,
  `pneuma_ontology_violations_total{rule_type,action}`, `pneuma_taxonomy_links_total{change}`, and
  `pneuma_ontology_operations_total{kind,outcome}`.
- **`Ontology` settings** in `pneuma.json` (worker, export node cap, violations kept per job, proposal and drift
  sample caps, cache retention), with safe defaults.
- **Benchmark suite** (`benchmarks/`, `src/Test.Benchmark`). A black-box harness modeled on the Isis suite:
  retrieval ranking per search mode against a built-in reference RAG (BM25, dense, RRF), grounded and agentic
  answering with an LLM judge, ingest fidelity, thematic (global) answers, Claude Code over MCP, closed-loop load,
  and a bootstrap-backed regression `compare`. Datasets: `pneuma-live` (Pneuma's own docs), `meridian` (synthetic,
  entity-rich), Isis's `atlas`, plus BEIR SciFact/NFCorpus and MultiHop-RAG converters. See `archive/BENCHMARKING.md`,
  `benchmarks/README.md`, and `benchmarks/RESULTS.md`.
- **Retrieval evidence on search hits.** `/v1.0/search` and `/v1.0/subjects/{id}/search` hits carry `fusedScore`
  (RRF normalized to 0..1, comparable across queries), `vectorScore`, `textScore`, `vectorRank`, `textRank`,
  `chunkKind`, and `position`; tenant search hits also carry `linkId` and `documentId`. Grounded-answer sources carry
  their originating link as a `linkId` tag, and `QueryResponse` serializes `insufficientSupport`.
- **`granularity=chunk`** on subject search returns ranked passages instead of one best hit per document.
- **Per-request retrieval overrides** for administrators (`overrides` on `/v1.0/query` and `/v1.0/query/stream`,
  same-named query parameters on the search routes): `rrfK`, `lexicalWeight`, `semanticWeight`, `diversityEnabled`,
  `diversityLambda`, `poolMultiplier`, `neighborExpansionEnabled`, `neighborExpansionMaxHops`,
  `neighborExpansionMaxNodes`.
- **Retrieval metrics.** `pneuma_retrieval_stage_duration_seconds{stage}` (text_leg, embed, vector_leg, mmr, select,
  neighbor_expand, rewrite, rerank, generate) and `pneuma_retrieval_leg_failures_total{leg}`, so a search that
  silently degraded to one channel is visible.
- **`chunkKind` chunk tag** (`content` or `summary`) on newly indexed chunks.
- **Ingestion failure categories and attempt history.** Failed jobs and links carry a `failureCategory` (Fetch,
  Blocked, TooLarge, UnsupportedType, Extraction, NoContent, ModelUnavailable, ModelRejected, Configuration, Storage,
  Timeout, PartialLoss, WorkerLost, Cancelled, Internal) that decides whether the job is retried. Every attempt is
  recorded, and job detail returns `attempts` and `remediation`. `GET /v1.0/jobs` filters by `failureCategory` and
  `hasWarnings`; so do the SDKs and the MCP `pneuma_enumerate_jobs` tool. New metrics
  `pneuma_ingestion_failures_total{category}` and `pneuma_ingestion_partial_total{stage,reason}`.
- **Ingestion completeness and warnings.** Each job records what every stage received and produced
  (`completeness`), and work it dropped but completed without (a failed classification batch, a failed summary, a
  cell node that could not be created) is listed in `warnings`; links carry `warningCount`. The dashboards show the
  category, warnings, counts, and attempts. `Ingestion.PartialLossPolicy` (`Warn` by default, or `Fail`) decides
  whether dropped work fails the job.
- **Chunk headers.** `chunkHeaders` on subjects (`None`, `Title`, `TitleAndHeadings`) embeds the document title and
  the section's heading path in front of each chunk, so a passage from the middle of a document still says what it is
  about. The stored text is unchanged and the header's tokens come out of the chunk budget. New subjects default to
  `TitleAndHeadings`; existing subjects keep `None`. Cells now carry their heading path from DocumentAtom.
- **Model-aware chunk budget.** Chunks are sized to the embedding model's input limit less a 1% margin (at least 2
  tokens); a runner's new `maxInputTokens` overrides the known limit. A chunk the model rejects as too long is
  re-chunked at 75%, 50%, then 30% of the size instead of failing the job. Metric `pneuma_ingestion_rechunk_total`.
- **Crawl plans.** A crawl plan keeps a subject in sync with a web site, sitemap, GitHub repository, S3, Azure Blob, or Google Cloud Storage bucket, CIFS or NFS share, or server folder
  (connectors arrive with their own entries). Each run lists the source and compares it with what the plan saw
  before. It ingests new and changed objects and retries failures. Deletions are opt-in, and a run that would
  delete more than `maxDeletionFraction` of the plan's links is held for confirmation. Plans run manually, on an
  interval, or on a cron schedule in a time zone. Two servers never run the same plan at once, and interrupted runs
  are recovered. Secrets are write-only and encrypted. Test and preview change nothing. New routes are under
  `/v1.0/crawl-plan-types`, `/v1.0/crawl-plans`, and `/v1.0/crawl-operations`. New MCP tools start with
  `pneuma_*_crawl_*`. The SDKs, Postman, and new metrics (`pneuma_crawl_*`) cover them too. See `docs/CRAWLING.md`.
- **Crawl plan connectors.** Five connectors are available:
  - **Web:** CrawlSharp, with scope, depth, page cap, robots.txt (turning it off is admin-only and audited), crawl
    delay, authentication, tracking-parameter removal, content-hash versions, and fetch-safety checks on every URL.
  - **Sitemap:** plain and gzipped sitemaps, nested indexes, and `robots.txt` discovery, with `lastmod` as the version
    and off-host URLs ignored.
  - **S3:** Amazon S3 or S3-compatible buckets, with ETag versions.
  - **CIFS:** SMB 2 or 3 through Blobject.CIFS (built on OpenCIFS), with a custom port, domain, size and time versions, and a skip list for
    system files.
  - **NFS:** NFSv3 through Blobject.NFS (built on OpenNFS), with custom NFS and mount ports (or portmapper discovery) and AUTH_SYS identity.

  - **GitHub:** a repository's default branch through GitHubCrawler, with an optional folder and access token.
  - **Azure Blob:** containers, with ETag versions and Azurite support.
  - **Google Cloud Storage:** buckets, with ETag versions and emulator support.
  - **Local folders:** folders on the server, only under roots an administrator allows in
    `Crawling.AllowedLocalRoots`.

  Each connector has a step-by-step connectivity test. See the connector sections of `docs/CRAWLING.md`.
- **Scheduled link refresh.** A URL link can be re-checked for changes hourly, daily, weekly, or on any interval from
  60 minutes to a year, per link or through the subject's new `defaultRefreshIntervalMinutes`. Checks are conditional
  GETs, so an unchanged page is not re-ingested; a changed page is re-ingested and the old version stays searchable
  until the new one is ready. Failed checks keep the current version and back off. New routes `PUT /v1.0/links/{id}`,
  `POST /v1.0/links/refresh-interval`, and `POST /v1.0/links/{id}/refresh`; `refreshIntervalMinutes` on link
  submission; MCP tool `pneuma_set_link_refresh`; metric `pneuma_link_refresh_total{outcome}`; the `LinkRefresh`
  settings section; and a "Next Refresh" column with schedule and check-now actions in the admin and subject
  dashboards. Ingestion jobs now record their `trigger` (Submit, Reingest, Refresh, or Crawl).
- **Request history masks secrets in request bodies.** Captured JSON bodies have the values of `password`,
  `apiKey`, `secretKey`, `bearerToken`, `sessionToken`, and similar properties replaced with `***redacted***`.
- **Content push API.** `POST /v1.0/subjects/{id}/content` and `/content/batch` (up to 100 items, a result per item)
  ingest text, Markdown, HTML, or JSON without a URL; the declared type replaces type detection. An `externalKey`
  upserts: pushing again with the same key replaces the content. The subject dashboard has an "Add Text" dialog with
  Markdown preview; the SDKs gain `submitContent`/`submitContentBatch`; MCP gains `pneuma_submit_content` so agents
  can add what they learn. Links carry `sourceKind` (`Url`, `Inline`, `Crawl`), `externalKey`, `contentType`, and
  `sizeBytes`.
- **`--suite` filter for `Test.Automated`** to run named suites only.
- **`build*.sh` scripts** alongside the `build*.bat` scripts, so images can be built and pushed from macOS and Linux.

### Changed
- `GET /v1.0/links/{id}/source` serves an uploaded file or pushed text from the blob store with its stored content type and a `Content-Disposition` file name (`download=true` for an attachment), so it no longer depends on S3 artifact storage for those links. The S3 source artifact records the link's content type.
- Request history records binary request and response bodies (file uploads, downloaded sources) as `[binary N bytes]` instead of decoding them as text.
- The admin dashboard's **View Source** downloads a non-text source (PDF, Office, image) instead of showing it as text.
- **S3 crawl plans require credentials.** Saving an S3 plan without both `accessKey` and `secretKey` is now refused (400) instead of failing when the plan runs. A bucket that allows anonymous reads must say so with the new `s3.publicBucket` (default false). Existing S3 plans without keys need `publicBucket` turned on.
- **PolyPrompt upgraded to 3.1.0.** PolyPrompt 3 splits each provider into one client per capability.
  `ModelClientFactory.Create` now returns a completion client, and the new `ModelClientFactory.CreateEmbedding` returns
  an embedding client that always uses the runner's embedding model (PolyPrompt 3's embedding clients otherwise default
  to their own model, such as `all-minilm` on Ollama). An Anthropic runner used for embeddings, or a Voyage AI runner
  used for completions, now fails when the client is built rather than on the first call. Sampling settings on tool
  chat requests move to `ToolChatRequest.Options`. Model calls send the same requests as before, except for
  PolyPrompt's own fixes (the Gemini API key moves from the URL to the `x-goog-api-key` header).
- NuGet updates: AngleSharp 1.8.3, AWSSDK.S3 4.0.104.1, Blobject.* 6.1.0, Caching 5.1.2, CrawlSharp 1.2.1,
  GitHubCrawler 1.2.0, Microsoft.Data.SqlClient 7.1.1, Padlock 1.2.0, SyslogLogging 2.3.1, Timestamps 1.0.13,
  Watson 7.2.2, and test tooling (coverlet.collector 10.1.0, NUnit 5.0.0, OpenNFS.Server 0.2.0, Touchstone.* 0.2.0).
- **Prompts are scoped system → tenant → subject.** `GET /v1.0/prompts` lists the prompt in effect for the tenant
  (its copy, else the system default) with a computed `isSystemDefault`; `scope=system|tenant` filters. A tenant
  user's `PUT` on a system prompt now saves a tenant copy instead of changing the shared system row, and deleting the
  copy resets the tenant. Only system administrators edit system defaults. The dashboards show each prompt's scope.
- **One retry policy for every model call.** Embeddings, classification, summarization, chat, and reranking now retry an
  endpoint's transient failures (408, 429, 502, 503, 504, or a 500 wrapping one) with jittered exponential backoff that
  honors `Retry-After`, up to the runner's new `maxRetries` (default 5). Previously only embeddings retried, by
  matching "429" in error text, so a rate-limited summary was silently dropped and a rate-limited classification cost
  the document its graph. Exhausted retries return 503 `ModelUnavailable` from the API and categorize an ingestion job
  as `ModelUnavailable`; a request the endpoint rejects returns 502 `ModelRejected`.
- **Model runners' `maxConcurrentRequests` is enforced** across ingestion and chat together (it was stored but not
  applied to ingestion). Requests beyond it wait for a slot. A runner left at the default of 2 now caps embedding
  concurrency at 2; raise it for endpoints that can take more.
- **A failed summary is a counted failure.** `SummarizeAsync` returned an empty summary when the model call failed, so
  the failure was invisible; it now throws and the job records a warning.

### Security
- Tenant users could previously change system prompts for every tenant; edits are now isolated to a tenant copy
  (see Changed).
- New dependency `dotNetRdf.Core` 3.5.2 (MIT) for Turtle and JSON-LD. Remote JSON-LD contexts are never fetched.
  Its transitive `AngleSharp` is pinned to 1.8.2 to clear advisory GHSA-pgww-w46g-26qg.
- **Fetch safety (SSRF guard).** Content fetching refuses URLs that resolve to loopback, private, link-local (including
  cloud metadata), carrier-grade NAT, unique-local IPv6, and multicast addresses unless the host is listed in
  `Ingestion.FetchSafety.AllowedPrivateHosts`. The address is checked when each connection opens, so redirects and DNS
  rebinding are covered; the headless browser checks every request a page makes. Only `http` and `https` are fetched,
  TLS certificates are validated (the browser previously ignored certificate errors), responses over
  `MaxDownloadBytes` (100 MB) are abandoned while streaming, and `MaxRequestsPerHost` (2) bounds concurrent requests to
  one host. Link submission rejects private IP literals, `localhost`, and other schemes with a 400 and a
  `FetchBlocked` audit record. Deployments that ingest intranet sites must add those hosts to the allow-list.

### Fixed
- **Chat sources are deduplicated.** The Sources list under a chat answer could show the same address more than once when several ingested links pointed at it. Citations are now collapsed by normalized URL (ignoring scheme, leading `www.`, fragment, trailing slash, and case), keeping the most relevant entry: on the server when the turn is answered, and in the admin, subject, and user dashboards so turns saved before this fix also display without duplicates.
- **Jobs interrupted by a restart resume.** A job still `Processing` when the server stopped (for example on an image update) stayed stuck forever and its link never left `Submitted`/`Processing`. At startup such jobs are now queued again (open log entries closed as `Cancelled`, an "Interrupted ... queued again" entry added, link back to `Submitted`); a job interrupted more than `Ingestion.MaxInterruptedRequeues` (default 3) times is failed instead. `Ingestion.RequeueInterruptedJobs` (default true) controls it.
- **Links show Processing while their job runs.** A link stayed `Submitted` until its ingestion job finished, even while a worker was processing it; it now moves to `Processing` when a worker picks the job up (its last error, hash, and live version are kept until the job ends).
- **Unchanged content is skipped again on refresh and crawl re-runs.** The unchanged-content check required the link to be `Ingested`, but refreshes and crawls set it to `Submitted` before the job ran, so identical content was fully re-processed (including every model step). It now keys on the link having been ingested before and the content hash matching; a manual re-ingest still forces a full run.
- The CIFS crawler tests failed on macOS (`Algorithm 'AesCcm' is not supported on this platform`): SMB 3.0 sessions
  encrypt with AES-CCM, which .NET does not provide on macOS. Where AES-CCM is unavailable, the in-process test share
  now stops at SMB 2.1; elsewhere it still negotiates SMB 3 with encryption.
- C# SDK: `Subject.Id` and `Subject.TenantId` are now nullable and omitted when unset, so `CreateSubjectAsync` no
  longer sends empty ids the server rejects.
- **Re-ingesting a link left the old version searchable.** A re-ingest created new chunks and Source and Cell nodes
  but never removed the previous job's, so search returned stale text beside current text; retries within a job also
  duplicated nodes. Once a new job indexes a link, earlier jobs' chunks and Source and Cell nodes are now removed
  (entity nodes are kept), the link records `currentJobId`, and a retry first clears its failed attempt's output.
- **Partial ingests were reported as complete.** A failed classification call returned an empty graph without any
  record, failed summaries and cell nodes were only logged, and chunks without an embedding were dropped at indexing.
  Classification failures and dropped work are now counted and recorded as warnings, and a missing embedding fails
  the attempt so it is retried.
- **Deterministic failures were retried.** An unmapped document type (`NotSupportedException`) and a 404 from the
  source were retried up to `MaxAttempts`; they now fail on the first attempt.
- **Tests no longer reach a local model server.** The test database seeded model runners at `127.0.0.1:11434`, so a
  running Ollama made ingestion tests non-deterministic; runners are now seeded at an address nothing listens on.
- **Documentation.** `REST_API.md` listed six of the eleven ingestion stages; `MCP_API.md` listed a
  `maxConcurrentTasks` subject override that does not exist.
- **Hybrid subject search now follows the fused ranking.** Documents were re-sorted by their best raw channel score,
  mixing cosine similarity (about 0.3 to 0.9) with TsRank (usually under 0.1), so hybrid results were effectively the
  vector ranking. Benchmarks showed hybrid equal to vector-only on every dataset.
- **Query-string values are URL-decoded.** Routes read query parameters still percent-encoded, so `q=two%20words`
  searched for the literal `two%20words`, `+` separators reached the embedding model verbatim, and a URL-encoded
  search `filter` failed to parse and was silently ignored.
- **Slow local completions are no longer cut off at 120 s.** PolyPrompt's own per-request timeout (120 s by default)
  still applied after the endpoint cap was removed, cancelling ontology classification on modest hardware. Model
  clients now get at least 30 minutes (or the endpoint's longer `MaximumTimeoutMs`), bounded by the caller's token.
- **A request timeout inside an ingestion stage is reported as such.** Any cancellation was reported as
  "Stage timed out after 1800 seconds"; a cancellation that came from inside the stage now names the request timeout.
- **Embedding retries a rate-limited or briefly unavailable model endpoint.** A 429 ("at capacity") or 5xx from
  the embedding endpoint is retried with exponential backoff (1 to 16 s) instead of failing the ingestion stage on the
  first response; hosted and shared model gateways answer 429 routinely under load.
- **Valid UTF-8 text that the type detector calls Unknown is ingested as Text** (for example markdown with
  box-drawing characters) instead of failing the job.
- **`/v1.0/query/stream` answers from the same sources as `/v1.0/query`**: it now applies the subject's prompt
  rewrite and reranker and uses the subject's answering model.
- `RerankerTypeEnum` and `RetrievalModeEnum` serialize as strings, like every other enum.

### Changed
- **Chunking now uses the TextChunker 0.3.1 library** in place of the in-house `Pneuma.Chunking` port. Chunks are
  sized in the subject's embedding model's own tokens (WordPiece for `nomic-embed-text`, `all-minilm`, and other
  BERT-family models; cl100k_base otherwise), slices never split a multi-byte character, fixed-token chunking with
  overlap no longer emits redundant tail chunks, and small trailing fragments are merged. A `Recursive` strategy is
  available per subject. Chunk boundaries change: existing subjects keep their chunks until re-ingested.

### Removed
- The unused `Retrieval.VectorTopK` setting.
- The `Pneuma.Chunking` library and its Partio golden-parity suite (superseded by TextChunker).

### Changed
- NuGet updates: Watson 7.2.0, AWSSDK.S3 4.0.103.4, Blobject.Core 5.1.0, Microsoft.Data.SqlClient 7.1.0,
  Microsoft.Data.Sqlite 10.0.12, Microsoft.Playwright 1.63.0, RestWrapper 3.3.0, SyslogLogging 2.2.2, and test
  tooling (Microsoft.NET.Test.Sdk 18.10.1, NUnit.Analyzers 4.15.0, NUnit3TestAdapter 6.3.0).

### Added
- **Ingestion Live view.** A real-time pipeline view (admin dashboard) and endpoint
  `GET /v1.0/jobs/live` → `IngestionLiveSnapshot` `{ running, waitingForSlot, queued }`. Each entry
  carries the document (`sourceUrl`), the current step (`stage`), and `stateSinceUtc` so the view
  ticks the time-in-state live: which documents are running which step now, which steps are waiting
  for a per-stage concurrency slot, and what is queued to start.

### Fixed
- **Ingestion no longer wedges on leaked concurrency permits.** Jobs could get stuck "waiting for a
  slot" when a contended stage's acquire was abandoned (the "waiting" event was written before the
  acquire was awaited, so a failure there orphaned the about-to-be-granted permit — fatal at a
  per-stage cap of 1). The stage runner now always awaits and releases the permit; the third-party
  Padlock limiter was replaced with a self-contained `SemaphoreSlim`-based gate (cancelled waits
  provably hold no permit; releasing is idempotent); and the worker no longer passes the cancellation
  token to `Task.Run`, which could skip the `finally` that returns a job-pool slot.
- **Classification no longer times out on large documents.** Completion calls are no longer hard-capped at the
  model endpoint's `MaximumTimeoutMs` (default 60s), which was cancelling slow ontology-classification calls
  mid-flight and failing the job after its retries; ingestion model calls are bounded by the per-stage timeout
  instead, and query calls by the request lifecycle.

### Added
- **Classification batching (per-subject and system-default tunables).** A document with more than
  `classificationBatchSize` cells is now classified in independent, bounded batches instead of one enormous
  model call — each batch reads `classificationBatchOverlap` context cells on **both** sides so a relationship
  spanning a batch boundary is still detected, and the partial subgraphs are merged (duplicates deduped) by the
  graph-merge stage. `classificationBatchConcurrency` bounds how many batches from one document run at once. All
  three are exposed on `IngestionTuning` (`GET|PUT /v1.0/settings/ingestion`) and per-subject
  `concurrencyOverrides`, editable live from the admin and subject dashboards. Schema migration 27 applies
  automatically on startup.

### Removed
- **Removed Partio; embedding, chunking, summarization, and model-endpoint management are now native.** The
  external Partio service (`:8400`, chunking/embedding/summarization) has been dropped from the stack
  entirely. Chunking now runs in-process in the new **`Pneuma.Chunking`** library (cl100k_base and BERT
  tokenizers), and embedding and summarization run in-process via **PolyPrompt**. Pneuma manages model
  endpoints natively (the `modelrunners` store and the unchanged `/v1.0/model-runners` routes) instead of
  proxying them to Partio. The `partio-server` / `partio-dashboard` containers and the Partio integration
  endpoint in `pneuma.json` are gone.

### Added
- **All nine PolyPrompt providers for embeddings and completions.** Model endpoints support **OpenAI,
  OpenAICompatible, Gemini, Ollama, AzureOpenAI, Anthropic (completions only), Bedrock, VoyageAI (embeddings
  only), and VertexAI**. Model-endpoint create/update now takes a `provider` plus provider-specific fields
  (`deployment`, `apiVersion`, `region`, `project`, `accessKeyId`) and write-only secrets (`apiKey`,
  `secretAccessKey`, `sessionToken`, never returned on read).
- **Per-subject prompt system with operator-selectable merge.** New routes `GET /v1.0/subjects/{id}/prompts`,
  `PUT /v1.0/subjects/{id}/prompts/{key}`, and `DELETE /v1.0/subjects/{id}/prompts/{key}` let an operator
  override any keyed prompt per subject with an **Append** or **Replace** merge mode over the global default;
  a subject with no override falls back to the global prompt.
- **Provider dropdown in the admin dashboard Model Endpoints UI**, with the provider-specific fields and
  write-only secret inputs surfaced per selected provider.
- **New `Pneuma.Chunking` library** — in-process document chunking with cl100k_base and BERT tokenizers,
  replacing Partio's chunking stage.

### Changed
- **Schema migrations 19 (model-runner provider fields) and 20 (`subjectprompts`)** apply automatically on
  startup.
- **PolyPrompt upgraded to 2.6.0.**

### Added
- **Broader MCP write/management surface + facet discovery.** New MCP tools make the platform fully operable by
  an agent, each RBAC-mapped exactly like its REST twin: conversation threads `pneuma_get_thread` /
  `pneuma_delete_thread`; the eval harness `pneuma_enumerate_eval_facts` / `pneuma_create_eval_fact` /
  `pneuma_delete_eval_fact` / `pneuma_start_eval_run` / `pneuma_cancel_eval_run` / `pneuma_delete_eval_run`;
  retrieval-facet discovery `pneuma_distinct_labels` / `pneuma_distinct_tags`; and the admin/observability
  surfaces `pneuma_enumerate_request_history` / `pneuma_get_request_history` / `pneuma_request_history_summary`,
  `pneuma_get_settings` (secrets redacted), and `pneuma_enumerate_model_runner_health` /
  `pneuma_get_model_runner_health` (the last four system-administrator only). Facet discovery is also exposed
  over REST: `GET /v1.0/subjects/{id}/retrieval/labels` and `.../tags` return the distinct labels and tag
  key/values an operator has applied to a subject's content (a bounded aggregate over its links), so the Ask
  **Scope** filter and an agent's `metadataFilter` can pick real values.
- **Conversations management view.** Every dashboard gains a dedicated **Conversations** page listing every
  conversation, separate from the in-Ask switcher. On the admin and creator dashboards it is a first-class
  table like every other: **Subject** and **User** filter dropdowns, sortable/paginated columns (title,
  subject, user, id, last activity), a per-row **context menu** (Open / Rename / Delete), and the standard
  table chrome (page-size, first/prev/next, jump-to-page, total count, refresh). The user dashboard gets the
  same list reachable from a top-bar **Conversations** button, and every dashboard's in-Ask switcher links to
  the full list ("View all conversations →"). Opening a row rehydrates that conversation in Ask
  (`?thread=<id>` deep link).
- **Ask-page model warm-up + summarized chat titles + composer refinements.** Opening an Ask/chat page (or
  selecting a subject) now fires a best-effort `POST /v1.0/warmup` that issues a minimal completion to the
  subject's answering model, so the first question isn't slow to first token (Ollama cold-load). A new
  conversation is now re-titled by the model: once a turn's prompt + response exceeds 500 characters, the
  answering model summarizes it into a short chat title shown in the Conversations list (otherwise the
  first-question title stands). The Conversations list shows rename/delete on every row (no longer hover-only)
  so deleting a conversation is always discoverable. The **Scope** control moved into the composer's input row
  as a filter icon (same size as send/stop, positioned between them) instead of a separate row.
- **Conversation thread switcher.** All three dashboards' Ask/chat surfaces gain a conversation switcher: a
  dropdown listing the subject's recent threads (title + last-activity) with select-to-rehydrate (a past
  conversation's turns — answers, citations, thinking, and per-turn stats — are reloaded into the chat),
  "New conversation", inline rename, and inline delete-with-confirm. The admin + creator **History** views add
  a Conversation column and filter (turns grouped by thread). Backed by the existing `/v1.0/threads` CRUD and
  `threadId`-on-turn plumbing; the switcher is a shared self-contained component so it drops into each
  dashboard's chrome. (Completes the deferred UI half of the conversation-threads feature.)
- **Async, cancellable eval runs with live progress.** RAG evaluation runs are no longer synchronous:
  `POST /v1.0/eval/runs` now **queues** a `Pending` run and returns immediately; a background
  `EvalWorkerService` claims it (`EvalRuns.ClaimNextQueuedAsync`, all four providers), answers + LLM-judges each
  fact, and persists per-fact tallies as it goes — each fact admitted through the shared model-runner gate so
  eval yields to interactive query/chat traffic. New `GET /v1.0/eval/runs/{id}/stream` streams live progress
  over SSE (metadata → per-fact `result` → `progress` → `complete`), and `POST /v1.0/eval/runs/{id}/cancel`
  stops a queued/running run (observed between facts; progress writes are guarded so a cancel is never
  clobbered). The Eval dashboards (admin + creator) gain a **live progress modal** (progress bar + streaming
  per-fact pass/fail + pass/partial/fail tallies) with cancel, a results view filterable by
  category/verdict/failure-mode with an aggregate pass rate, run **status pills**, per-row cancel, and
  bulk-delete. (Completes the deferred async/SSE half of the eval-harness feature.)
- **Ingestion labels & tags (scoped retrieval).** Content links can now carry operator-supplied **labels**
  (plain strings) and **tags** (key/value) at submission — single (`POST /v1.0/subjects/{id}/links`) and bulk
  (`.../links/bulk`, applied to every URL). They are persisted on the link and its ingestion job (schema v15,
  `labelsjson`/`tagsjson` on `subjectlinks` + `ingestionjobs`, all four providers) and stamped onto **every
  chunk** the link produces (RecallDB) and its **source graph node** (LiteGraph). Each label `L` becomes a
  distinct `label:L` chunk tag (so a chunk carries several labels at once) and the document type is exposed the
  same way; reserved provenance keys are never overwritten. Retrieval can then be scoped to these facets: the
  existing `metadataFilter` on `/v1.0/query` + `/v1.0/query/stream` now targets them, `/v1.0/chat/stream` gains
  a per-request `metadataFilter` threaded through the agentic search tool (merged with the subject default and
  recorded on the turn), and the search routes (`/v1.0/search`, `/v1.0/subjects/{id}/search`) accept an optional
  URL-encoded `filter` and apply the subject's default filter. The ingestion labels/tags UX mirrors the Create
  Subject facet editor: a shared labels+tags editor in the creator/admin link-submit modals, a link-detail
  chips view, and a collapsible **Scope** control on every dashboard's Ask/chat page. Mirrored across the C#,
  JS, and Python SDKs (request models + `RetrievalFilter`/`metadataFilter`) and documented in `REST_API.md`.
- **Retrieval/answer metrics + Grafana section + TELEMETRY.md.** New Prometheus metrics cover the answer path
  (`pneuma_chat_answers_total`, `pneuma_chat_answer_duration_seconds`, `pneuma_chat_stage_duration_seconds` by
  stage), complementing the existing HTTP/ingestion/integration metrics and the ingestion + integration
  traces. The Grafana observability dashboard gains a **Retrieval & Answer** domain section (answer rate,
  answer p95, per-stage p95) alongside Overview/HTTP/Ingestion/Integrations. A new **TELEMETRY.md** walks an
  operator through the full metrics/traces inventory, exposure (`/metrics`, OTLP), collection
  (Prometheus/Tempo), Grafana access, and how to use each dashboard section and traces.
- **Broadened MCP surface.** Six new read tools make the new data operable by an agent:
  `pneuma_get_history_turn` (turn + feedback + tool-call trace + telemetry), `pneuma_enumerate_threads`,
  `pneuma_enumerate_feedback`, `pneuma_analytics`, `pneuma_enumerate_eval_runs`, and `pneuma_get_eval_run` —
  each RBAC-mapped (Subject / Read) exactly like the REST twins and advertised in `tools/list`.
- **Chat slash commands.** All three dashboards' chat composers handle `/help`, `/clear` / `/new` (start a
  new conversation), `/context` (context usage), and `/compact` (informational) client-side without sending
  them to the model.
- **RAG evaluation harness.** Ground-truth facts per subject (`evalfacts`), LLM-judged runs (`evalruns`) that
  answer each fact through the real grounded pipeline and grade the result against the expected answer with a
  seeded `eval.judge` prompt, and per-fact results (`evalresults`) with verdict (Pass/Partial/Fail), 0–10
  score, reason, and failure mode (schema v14). REST at `/v1.0/eval/facts` (list/create/delete) and
  `/v1.0/eval/runs` (list/start/get-with-results/delete); an **Evaluation** view (admin + creator) manages
  facts, starts runs, and reviews results. Eval data is removed on subject cascade. (Runs execute
  synchronously; SSE live progress is a planned enhancement.)
- **Per-subject chat analytics.** `GET /v1.0/analytics?subjectId=&days=` returns a windowed report — turn
  volume, latency percentiles (p50/p95/p99 generation), avg TTFT/tokens/throughput, per-stage average+p95
  latency (from the v11 performance events), a daily time series, and feedback tallies — computed in-process
  (provider-neutral percentiles). A new **Analytics** view (admin + creator dashboards) renders it with
  hand-rolled SVG charts (volume-per-day bars, per-stage latency bars) and metric tiles.
- **Conversation threads + persisted tool-call trace.** Chat turns are now grouped into named conversation
  threads (schema v13): every agentic turn creates or continues a thread (id returned on the `complete` SSE
  event), and the three dashboards thread the `threadId` through so a conversation stays together. New
  `chatthreads` table + thread CRUD at `/v1.0/threads` (list/create/get-with-turns/rename/delete, cascading
  its turns + tool calls); `GET /v1.0/history?threadId=` filters by thread. The agentic tool-call trace
  (tool, args, output, success, duration) is persisted to a new `chattoolcalls` table and returned on
  `GET /v1.0/history/{id}`, rendered as a "Tool activity" table in the History detail modal. Threads, turns,
  and tool calls are pruned with the subject's retention window and removed on subject cascade.
- **Metadata / facet retrieval filters.** A subject can carry a default retrieval facet filter
  (`retrievalFilterJson`, schema v12) and `/v1.0/query` accepts a per-request `metadataFilter`; both are
  chunk-tag predicates (`required`/`excluded` with conditions Equals/NotEquals/Contains/StartsWith/EndsWith/
  GreaterThan/LessThan/IsNull/IsNotNull) pushed down natively to RecallDB's tag filter. The per-request filter
  is merged with the subject default (union — narrows, never widens). Applied on both the grounded and agentic
  search paths; the effective filter is recorded on the chat turn and shown in the History detail modal, and a
  subject's default filter is editable in the admin/creator subject forms.
- **Per-stage chat telemetry.** Every answered agentic turn now records structured, provider-agnostic
  performance telemetry (schema v11): a serialized `TurnPerformance` on the turn's `performanceJson` (ordered
  stages — prompt rewrite, compaction, each tool call, final inference — with duration, time-to-first-token,
  tokens, provider/model) **and** one queryable `chatturnperfevents` row per stage for analytics. Surfaced on
  `GET /v1.0/history/{id}`; the admin and creator History detail modals render a stage-details table and drive
  their timing bars from real per-stage data. Perf events are pruned with their subject's retention window and
  removed on subject cascade.
- **Subject-scoped chat controls (thinking, prompts, slug, retention).** Subjects (schema v6) gained
  `urlSlug`, `thinkingEnabled`, `systemPrompt`, `ontologyClassifyPrompt`, `ontologyDefinitionPrompt`,
  `historyRetentionDays` (clamped ≥ 1), and a `deletionStatus`, all editable via REST (`PUT
  /v1.0/subjects/{id}`) and the admin/creator dashboards. Model **thinking** (`<think>…</think>`) is now
  stripped from chat answers server-side and streamed separately; per subject it is either hidden or shown
  in a collapsed section with a *Thinking time* statistic. A subject's **system prompt** is appended after
  the global one for its chats, and its **ontology prompts** are appended after the global
  `ontology.classify` / `ontology.definition` during ingestion (global base + subject appended). Each
  subject has a unique **URL slug** (`GET /v1.0/subjects/by-slug/{slug}`; explicit clashes → 409); the user
  dashboard now shows a card per subject and opens `/{slug}` as that subject's chat.
- **Chat history + feedback.** Every completed chat turn is persisted (question, answer, thinking, model,
  tokens, timing, citations) with per-subject retention pruning (schema v7). Users can rate any answer
  (👍/👎 + optional comment) inline. New endpoints: `GET /v1.0/history`, `GET /v1.0/history/{id}`,
  `GET /v1.0/feedback`, `POST /v1.0/feedback`. Admin and creator dashboards gained **History** and
  **Feedback** views with full-detail modals.
- **Background subject deletion.** Deleting a subject now returns `202` immediately and runs the heavy
  cascade (links, jobs, events, artifacts, graph, index, history, feedback) in a background worker; the
  subject is marked *Deleting* (greyed in the UI) until removed, and interrupted deletions resume on
  startup. The dashboards show a dismissible "deleting in the background — you may close this window" notice.
- **Duplicate row action.** Config-heavy admin tables (Model Runners, Subjects, Collections, Roles, Prompts)
  gain a **Duplicate** action that opens the create form pre-filled from the selected record (name/key/slug
  auto-suffixed so it doesn't collide) — copy a definition, tweak one field, save.
- **Ingestion "View Performance".** The admin Ingestion Jobs action menu gains **View Performance**, a
  per-stage bar chart sized by each stage's duration with discrete timings and share-of-total; the creator
  dashboard's ingestion detail modal shows the same "Time per stage" bars.
- **Ingestion Queue / Jobs subject filter.** Both admin pages gained a subject dropdown (`?subjectId=` on
  `GET /v1.0/jobs`).
- **Richer table-atom ingestion.** DocumentAtom tables are now flattened to one valid markdown cell per
  data row (header + separator + row) so column context travels with every value; all atom types are
  ingested except binary.
- **MCP + SDK coverage for subjects/history/feedback.** New MCP tools `pneuma_create_subject` /
  `pneuma_update_subject` (mirroring the REST create/update, including slug uniqueness). The C# SDK
  (`sdk/csharp`) gained the new subject fields, `GetSubjectBySlugAsync`, and history/feedback models +
  `ListHistoryAsync` / `GetHistoryTurnAsync` / `ListFeedbackAsync` / `SubmitFeedbackAsync`. Positive and
  negative tests were added for the DB layer, the MCP tools, and the SDK smoke harness.
- **Per-tenant LiteGraph isolation.** Each Pneuma tenant now gets its own isolated LiteGraph tenant and
  graph, created and hydrated when the tenant is provisioned; the LiteGraph tenant/graph GUIDs are recorded
  on the Pneuma tenant record (`LiteGraphTenantGuid`/`LiteGraphGraphGuid`, schema v4). All graph operations
  (ingestion writes, search/query reads, cascade deletes, MCP graph tools) route through a per-tenant
  `IGraphRepositoryFactory`, so one tenant can never read or write another's graph — with a fallback to the
  configured default graph for tenants not yet provisioned. Postgres now installs pgvector (via the postgres
  image build) with the `recalldb` database + extensions created in init.
- **Per-tenant collections + automatic provisioning.** Each Pneuma tenant maps to a RecallDB tenant of the
  same id; collection administration and retrieval (ingestion store, vector/full-text search, cascade
  delete) are all tenant-scoped. RecallDB is the authority for tenants and collections — Pneuma relays and
  assigns no ids of its own. Creating a Pneuma tenant (and first-boot seeding) now provisions the tenant on
  RecallDB and creates a **default collection** for it, via a best-effort, idempotent, extensible
  `TenantProvisioningService` (`ITenantProvisioner`). Configurable default collection name/dimensionality.
- **User-managed vector collections.** Operators define collections in the Pneuma dashboard
  (`GET/PUT/DELETE /v1.0/collections`, proxied to RecallDB); a collection's `dimensionality` is fixed at
  creation. Ingestion now **requires** a collection: link submission takes a `collectionId`, persisted on
  the ingestion job and used as the store/search target. The admin dashboard gains a Collections page and
  a collection selector on link submission (single + bulk); the subject dashboard gains the selector.
- **Collection-scoped search.** `GET /v1.0/search` and `GET /v1.0/subjects/{id}/search` accept an optional
  `collection` query parameter; grounded query/chat and MCP search resolve a default collection when none
  is specified.

### Changed
- **`metadataFilter` on the MCP retrieval tools, paged MCP enumerations, and answer-stage traces.** The MCP
  `pneuma_search` and `pneuma_query` tools now accept an optional `metadataFilter` (required/excluded labels +
  tag conditions), matching the REST `/v1.0/query` contract, so an agent can scope retrieval. The
  `pneuma_enumerate_threads`, `pneuma_enumerate_feedback`, and `pneuma_enumerate_eval_runs` tools are now
  properly **paged** (they return the `EnumerationResult` envelope with `totalRecords`/`endOfResults` and small
  summaries) instead of returning the full set, and every enumerate tool's description spells out the paging
  protocol. The agentic answer path now emits an **OTLP span per stage** (prompt rewrite, compaction, each model
  inference, each tool call) when telemetry is enabled, complementing the per-stage metrics.
- **Default ontology and prompts are now domain-neutral (horizontal).** The built-in ontology and default
  prompts, as well as example subjects in the docs/SDKs/Postman collection and tests, were previously tied to a
  single vertical; they are replaced with a generic, cross-domain set that fits any kind of subject —
  Subject/Person/Organization/Work/Collection/Event/Place/Topic/Source/Media nodes and HAS_PART/CREATED_BY/
  CONTRIBUTED_TO/PUBLISHED_BY/AFFILIATED_WITH/COLLABORATED_WITH/LOCATED_AT/OCCURRED_ON/ABOUT/INFLUENCED_BY
  edges — and the grounded-answer prompt now answers a general user's question about the subject. Existing
  deployments self-heal the `ontology.definition` and `user.answer` prompts on next boot (sentinel-guarded,
  admin edits preserved); the change ships in the server image, so `docker/` deployments pick it up on rebuild.
  The runtime graph merge already accepts whatever types the ontology defines, so no data migration is required.
- **Cells are the graph's unit of source content; chunks live only in RecallDB.** Ingestion no longer
  creates a `Chunk` node per chunk. Instead the graph-merge stage materializes a `Cell` node per extracted
  semantic cell (carrying its text, linked to its `Source` via `HAS_CELL`), and each chunk is stored only as
  a RecallDB document whose `litegraphNodeId` points back at its originating cell node (falling back to the
  source). Retrieval hits still resolve to a graph node for structure and neighbor expansion, but the graph
  is no longer inflated with one node per chunk. Legacy `Chunk`/`HAS_CHUNK` types are retained so any
  pre-existing chunk nodes still resolve; cascade deletion removes cell nodes by the job's `assertedByJob`
  tag as before.
- **Retrieval store migrated from Verbex to RecallDB.** Verbex is removed entirely. RecallDB (Postgres +
  pgvector, `:8600`) is now the retrieval store for both vector and full-text search, hidden behind the
  same `IVectorRepository` / `IInvertedIndex` interfaces plus a new `ICollectionStore`. Vectors are no
  longer stored on LiteGraph nodes — each chunk is stored in RecallDB as one document carrying its content,
  embedding, and provenance tags (`litegraphNodeId` round-trips on hits so retrieval still resolves to the
  chunk's graph node). Cascade deletion removes a job's documents by its `jobId` tag. Pneuma operates under
  a dedicated RecallDB tenant (`pneuma`), ensured at startup.
- **Structured retrieval-filter editor (labels + tags).** The subject's default retrieval filter — previously
  a raw-JSON textbox on the create/edit subject form in both the admin and creator dashboards — is now a
  structured editor: labels (`List<string>`) render as one textbox per row with a delete icon and an add
  icon on the last row; tags (`Dictionary<string,string>`) render as side-by-side key/value textboxes with
  the same delete/add affordances. `RetrievalFilter` gained `requiredLabels`/`excludedLabels` (matched
  against each chunk's `label` tag, populated at ingestion from the source document type) alongside the
  existing `requiredTags`/`excludedTags`, and the per-request `metadataFilter` shares the shape.
- **Chat-turn detail: timing KPIs as horizontal bars.** The history-turn detail modal (admin + creator) now
  renders the duration KPIs (TTFT, thinking, generation, time-to-last-token, pipeline wall) and the recorded
  pipeline stages as horizontal bars, AssistantHub-style, keeping only the scalar metrics (throughput, tokens,
  context) as compact cards.
- **Richer chat-turn measurements.** The history-turn detail modal (admin + creator) now reports
  time-to-last-token, pipeline wall time, and both generation-only and overall throughput, matching the depth
  of AssistantHub's turn instrumentation.
- **Analytics readability + per-stage latency-over-time.** The Analytics view now humanizes stage names
  (snake_case → Title Case, `tool:` prefixes surfaced), adds a timeframe selector, and renders a stacked bar
  chart of per-stage latency per day (bucketed) in addition to the existing per-stage averages.
- **`/context` renders a formatted table.** The in-chat `/context` command (all three dashboards) now shows a
  Markdown table — model (where surfaced), context window, context used with percentage, prompt/completion
  tokens, and turn count — matching how `/help` renders.
- **`/help` and `/?` render an in-chat command menu.** The slash-command help now renders as a Markdown table
  inside the conversation window rather than a single "Commands" line.
- **Feedback modal focus.** Clicking thumbs-up/down in Ask (all three dashboards) now moves focus straight to
  the "Share more feedback" textbox.
- **Grafana dashboards split by domain.** The single "Pneuma Observability" dashboard is replaced by five
  per-domain dashboards (Overview, HTTP, Ingestion, Chat & Retrieval, Integrations), provisioned by default.

### Fixed
- **Ask answers no longer invent a placeholder subject name.** A vague follow-up ("Tell me more about the
  side effects") could be rewritten by the query-rewrite step into a question about a hypothetical
  "medication X", which the model then answered as if real. The rewrite step is now grounded in the subject's
  display name and explicitly forbidden from introducing a placeholder or hypothetical name, so vague and
  pronoun references resolve to the actual subject.
- **Answers no longer leak internal object kinds (e.g. "(source: Cell)").** The grounded-answer context that
  is sent to the model previously prefixed each source with its internal graph node type and name
  (`[1] (Cell) cell_9f3a…: …`), which the model would echo back to readers as "(source: Cell)". Sources are now
  presented as bare numbered excerpts (`[1] …`), and the system-level answering prompts (`user.answer`,
  `assistant.system`) plus the default subject system prompt (admin + creator create-subject forms) explicitly
  forbid naming internal object kinds/storage labels. Existing deployments self-heal the two prompts on next
  boot (sentinel-guarded), and the change ships to `docker/` and `docker/factory/` on image rebuild.
- **Row action menus stay on-screen.** The row `⋯` action menu (every table in the admin and creator
  dashboards) dropped straight down from the trigger and ran off the bottom of the viewport for the last rows;
  it now flips above the trigger (or clamps and scrolls) so it is always fully visible.
- **Admin dashboard nav labels.** The Analytics and Evaluation nav entries showed raw i18n keys
  (`nav.analytics`, `nav.eval`); the missing translations are added.
- **Fresh-install migration for the queue-duration column.** The `ingestionjobevents.queuedurationms`
  column (and the new subject columns) were being created in both the baseline schema and a migration,
  which failed on a fresh SQLite/MySQL database with a duplicate-column error. Baseline `CREATE` statements
  are now the original v1 shape and the versioned migrations are the sole source of later columns.

## [0.1.0] - 2026-08-18

### Added
- **Discrete Summarization, Chunking, and Embedding ingestion steps.** These now call Partio's separate
  `/v1.0/summarize`, `/v1.0/chunk`, and `/v1.0/embed` endpoints (Partio 0.4.0) and run as three distinct,
  independently-timed pipeline stages, each with its own duration recorded in the job log (the Follow Logs
  modal shows per-step and total runtime). Embedding is done in bounded batches.
- **One Verbex document per source.** Ingestion indexes a source's full text as a single lexical document
  (tagged with `linkId`/`tenantId`/`subjectId`/`jobId`/`sourceUrl`/`documentType`) rather than one document
  per chunk, so a search returns one hit per ingested source. Chunk-level graph nodes and vectors are still
  created for semantic retrieval.
- **Subject search grouped per source.** `GET /v1.0/subjects/{id}/search` rolls hits up to one result per
  source link (best score + `matchCount`), and the admin Search table shows Score, Matches, Title, URL,
  Link ID, and the top passage.
- **Answering model falls back to the Partio completion endpoint** when no explicit Pneuma model runner is
  configured, so grounded query / chat works out of the box with the configured completion model.
- **Parallelized cascade deletion.** Verbex document deletes and LiteGraph node/edge deletes run with bounded
  concurrency, so deleting a link/subject with many indexed documents is dramatically faster.
- **Clearer ingestion event log.** The Categorization phase is recorded as a single `Completed` event (with
  prompt provenance folded in), and Hydration emits a matching `Completed` event, so no phase lingers as
  `Processing`.
- Admin dashboard: health histogram capped to 10 bars in the table / 50 in the modal; the Follow Logs modal
  shows total runtime across all stages at the top.
- Docker compose pins Partio to `v0.4.0` (adds `/v1.0/chunk` and `/v1.0/embed`).
- **Integrated MCP server.** The Pneuma host now serves a Model Context Protocol endpoint at `POST /mcp`
  (JSON-RPC 2.0) in-process, so agents drive the platform through the *same* `AuthenticateRequest` hook,
  `AuthorizationService`, and audit trail as the REST API — the same bearer/API-key credentials apply and
  every decision is audited identically. Collections are never returned unbounded: `pneuma_enumerate_*` tools
  page through the `EnumerationQuery`/`EnumerationResult` envelope with small summary projections (the
  first page carries `totalRecords`), and full objects are fetched one at a time with `pneuma_get_*`. Ships
  `pneuma_capabilities`, `pneuma_enumerate_subjects`/`pneuma_get_subject`, and `pneuma_enumerate_jobs`/`pneuma_get_job`,
  plus discovery via `tools/list`. Documented in `MCP_API.md`.
- **Streaming grounded chat.** A new `POST /v1.0/query/stream` streams the grounded answer over
  server-sent events (`metadata` / `delta` / `complete` / `error`, with an `insufficientSupport` refusal).
  All three dashboards (admin, subject, user) now have a live "Ask" surface that renders the answer as it
  arrives, backed by a dependency-free `sse.js` client.
- **Provider-neutral integration interfaces.** Ingestion and retrieval now depend on role interfaces —
  `IGraphRepository`, `IVectorRepository`, `IAtomizer`, `ISemanticProcessor`, `IInvertedIndex`,
  `IServiceProbe` — rather than vendor client names, so a backend can be swapped without touching
  orchestration.
- **Resilient outbound HTTP.** All integration clients (DocumentAtom, Partio, Verbex, LiteGraph) extend a
  shared `IntegrationClientBase` with transient-failure retry, per-attempt timeout, a per-service
  concurrency bulkhead, uniform structured failures, and per-call telemetry. Writes never retry, so a
  non-idempotent create is never duplicated. Configurable via `Integrations.Resilience`.
- **Startup connectivity diagnostics.** On boot Pneuma probes every external dependency concurrently and logs
  a secret-safe reachable / erroring / unreachable report; an optional `Diagnostics.FailFastOnStartupProbe`
  aborts startup on an unreachable required service.
- **Automated two-stage ingestion.** Ingestion runs as an explicit `Categorize` phase (fetch → atomize →
  classify into a candidate plan) followed by a `Hydrate` phase (commit to the graph, embeddings, and
  index), visible as phase events in "Follow Logs". Each run also records **prompt provenance** — the
  version and content-hash of the prompts that shaped it — so a past run stays reproducible even after
  prompts are edited.
- **Chunks are first-class graph nodes.** Each semantic chunk becomes a `Chunk` node linked to its source,
  carrying its text and (when embedded) its vector, so semantic search resolves to chunk-level content.
- **Session refresh.** `POST /v1.0/token/refresh` rotates the session — issuing a fresh token and revoking
  the prior one, so a leaked earlier token stops working — and records it in the audit stream.
- **Grounded question answering** blends lexical (inverted-index) and semantic (graph vector) retrieval
  with optional graph-neighbor expansion, exposed over REST (`/v1.0/query` + SSE stream) and the MCP
  `pneuma_query` tool from one shared service.
- **Continuous integration.** A `.github/workflows/ci.yaml` builds the solution, runs the automated/xUnit/
  NUnit suites (each Touchstone case now reported individually) and a live-PostgreSQL job, and builds and
  tests the three dashboards (vitest). Root `build.bat`/`test.bat` mirror it locally.
- **Search page (Content).** A new admin **Search** view lets an operator pick an subject and full-text
  search that subject's ingested documents (Verbex), with results paginated and ranked by score and each
  hit linked back to the content link it came from. Backed by
  `GET /v1.0/subjects/{subjectId}/search?q=&maxResults=&skip=` (Verbex search filtered by `subjectId`,
  resolving each document's job back to its link).
- **Fuller web-page capture for ingestion.** The headless-browser (Playwright/Chromium) content fetcher
  now renders at a real 1920×1080 desktop viewport, auto-scrolls (bounded) to trigger lazy/infinite-scroll
  content, waits for the network to settle, and force-opens collapsible `<details>` regions before
  capturing the DOM — so DocumentAtom's cell extraction sees the complete page instead of only the
  above-the-fold/initial content. All steps are best-effort and time-boxed.
- **Subject delete now cascades** through every subordinate object — all of the subject's links (each
  with its full link cascade: jobs, processing logs, S3 pipeline artifacts + raw blobs, and Verbex
  index documents) and the subject's entire LiteGraph subgraph (matched on the `subjectId` tag). The
  link, job, and subject cascades are now centralized in a single `CascadeDeletionService`.

### Fixed
- **Administrator bypasses are now audited.** System-admin and tenant-admin authorization bypasses were
  recorded only in memory; they are now persisted as `AuthorizationBypass` audit records, matching the
  documented "all denials and bypasses are audited" contract.
- **Server-grade databases are no longer globally serialized.** The SQLite single-writer semaphore was
  also throttling PostgreSQL, MySQL, and SQL Server (which open pooled connections per call); it is now
  scoped to SQLite only, removing an unnecessary bottleneck on the deployed database.
- **Model endpoint edits no longer reset on restart.** Partio reconciles its `id="default"` embedding
  endpoint back to `partio.json`'s `DefaultEmbeddingEndpoints` on every boot, which silently reverted
  dashboard edits (new URL/model) to the seeded values. `DefaultEmbeddingEndpoints` and
  `DefaultInferenceEndpoints` are now empty in `partio.json` (disabling the reconcile), and Pneuma instead
  seeds a default embedding + completion endpoint on startup **only when none exist** (create-only, never
  overwriting), so operator edits persist across server and stack restarts.

### Added
- **Model endpoint health monitoring:** a background monitor probes each model endpoint's base URL,
  **deduplicated by base URL** (a host shared by multiple endpoints is checked once and the result
  fanned out), with two-check healthy/unhealthy hysteresis and an in-memory rolling 24h history,
  uptime %, latency, and last HTTP status code. Exposed as `GET /v1.0/model-runners/health` (all
  endpoints) and `GET /v1.0/model-runners/{id}/health`. The admin **Model Runners** page shows a
  per-row health pill + history sparkline (polled every 15s) that opens a health-details modal;
  the health cell does not trigger the row's edit modal. REST_API.md and the Postman collection updated.
- Initial repository scaffold: solution, core library, Watson 7.1 server, four-provider data layer,
  three dashboards (admin, subject, user), SDKs (C#, JS, Python), and Docker Compose stack.
- Knowledge-graph ontology for subject archives (subject-neutral) backed by LiteGraph.
- Ingestion pipeline: DocumentAtom type detection + cell extraction, PolyPrompt ontology
  classification, LiteGraph subgraph merge, Partio chunk/embed/summarize, Verbex indexing.
- Full RBAC (tenants, users, credentials, roles, permissions, assignments, sessions, audit).
- Observability via Radiant traces, Prometheus metrics, Grafana dashboards, and Tempo.
- Admin-editable prompts for every model interaction, and a **natural-language ontology** (the
  `ontology.definition` prompt) that drives classification and can be rewritten without code changes;
  the graph merge accepts whatever node/edge types the admin's ontology defines.
- Test suite (Touchstone, runnable via console/xUnit/NUnit): 33 cases spanning crypto, RBAC,
  token codec, four-provider database contracts, graph merge/entity-resolution, the ingestion state
  machine (fakes), and end-to-end HTTP auth/RBAC/request-history/metrics against an in-process server —
  including list pagination, subject slug derivation, settings read/write masking, and job stop/log.
- **Paginated list APIs:** every collection `GET` now returns an `EnumerationResult<T>` envelope
  (`success`, `maxResults`, `skip`, `totalRecords`, `recordsRemaining`, `endOfResults`, `objects`) and
  honors `maxResults`, `skip`, `order` (asc/desc), and `search` query parameters. REST_API.md, the
  Postman collection, all three SDKs (C#/JS/Python), and the dashboards consume the new shape.
- **Server settings API:** `GET /v1.0/settings` (secrets masked) and `PUT /v1.0/settings` (overwrites
  the settings file; a masked secret submitted unchanged preserves the stored value), with metadata
  annotating which sections require a server restart. Backed by a styled admin settings form.
- **Subject graph root node id** is derived from the display name as a slug (e.g. "The Example Project" →
  `the-example-project`) when not supplied.
- **Ingestion job control:** `POST /v1.0/jobs/{id}/stop` cancels a queued or in-flight job (mid-flight
  cancellation is honored between pipeline stages) and `GET /v1.0/jobs/{id}/log` returns the live
  per-stage log for a follow-logs view.
- **Per-link model selection:** submitting a link now requires an embedding and completion endpoint id
  (`GET /v1.0/ingestion/endpoints` lists the available Partio-backed models); `POST /v1.0/subjects/{subjectId}/links/bulk`
  submits many URLs at once. The chosen ids are stored on the ingestion job (new columns; schema migration v2)
  and passed through to Partio. Surfaced in the admin/subject dashboards (required dropdowns + "Add Multiple").
- **Headless-browser crawling:** the ingestion content fetcher renders pages with headless Chromium
  (Playwright) so JavaScript-heavy sites are captured, falling back to a plain HTTP fetch; the server image
  installs Chromium at build time (`Ingestion.UseHeadlessBrowser`, `BrowserNavigationTimeoutMs`).
- **Custom themed 404 page** in all three dashboards (catch-all routes and unknown sections).
- **Job detail / follow-logs modals** gained a copy-to-clipboard control that copies the processing log as JSON.

- **Object storage (Less3 / S3):** added single-node `less3` + `less3-ui` (v4.0.0) to the stack. Pipeline
  artifacts are persisted to five S3 buckets — source (on crawl), atoms (DocumentAtom), chunks and
  embeddings (Partio), and subgraph JSON (model) — each keyed by the originating link id. S3 endpoint,
  credentials, region, and bucket names live in server settings; buckets are auto-created at startup.
  New `GET /v1.0/links/{id}/{source|atoms|chunks|vectors|subgraph}` endpoints plus Links action-menu
  items (View Source Document / View Atoms / View Chunks / View Vectors / View Subgraph).
- **LiteGraph startup initialization:** the server ensures the LiteGraph tenant, user, credential, and
  "Pneuma" graph exist on boot (idempotent), so the knowledge graph is ready without manual setup.

### Changed
- Audit list endpoint dropped its bespoke `?max=` parameter in favor of the standard pagination params.
- **Identifiers** are now 32 characters total (`{prefix}{ksortable}_{random}`).
- **All subordinate data services use the shared PostgreSQL** instance (each with its own database:
  `less3`, `litegraph`, `partio`, `verbex`) instead of SQLite; the databases are created on first boot.
- Dashboard "server URL" env vars now point at browser-reachable host ports for the DocumentAtom,
  Verbex, Partio, LiteGraph, and Less3 UIs.
- `Ingestion.StageTimeoutSeconds` default raised to 1800s to accommodate slow local LLM inference.

### Fixed
- Integration clients (DocumentAtom, LiteGraph, Partio, Verbex) bind all interfaces (`*`) in the Docker
  settings so they are reachable across the compose network (they shipped bound to container loopback).
- Partio and Verbex request bodies are serialized in PascalCase to match those services' case-sensitive
  deserializers (previously camelCase produced `"… is required"` 400s).
- Partio embedding/completion endpoints point at the `ollama` service (was container `localhost`).
- Compose image tags pinned to known-good versions (Tempo `2.6.1`, Prometheus `v3.5.4`, Grafana `13.0.2`,
  Ollama `0.31.2`, Partio images by digest) after `grafana/tempo:latest` broke on a v3.0.0 dev build.
