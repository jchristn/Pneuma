# Pneuma MCP API

Pneuma exposes a Model Context Protocol (MCP) endpoint so agents can drive the platform with the same credentials, permissions, and audit trail as the REST API. The endpoint is served **in-process by the Pneuma host** — there is no separate MCP process, no second auth model, and no separate port. It speaks JSON-RPC 2.0 over `POST /mcp`.

## Authentication

MCP calls authenticate exactly like REST calls. Present a bearer session token or an `access_`/`secret_` API-key credential in the standard headers; the request passes through Pneuma's `AuthenticateRequest` hook, and each tool authorizes against `AuthorizationService` for the resource and operation it touches. A call without a valid principal is rejected with `401` before any tool runs, and denials and system-admin bypasses are audited the same way REST denials are.

## Methods

The endpoint implements the core MCP method set:

- `initialize` — returns the protocol version, server info, and the `tools` capability.
- `tools/list` — returns the available tools with their JSON-Schema input contracts.
- `tools/call` — invokes a tool by name with an `arguments` object.
- `ping` / `notifications/initialized` — liveness and the post-initialize notification.

A `tools/call` result wraps the tool's output as MCP content: `{ "content": [ { "type": "text", "text": "<JSON>" } ], "isError": false }`, where the text is the tool's JSON payload.

## Enumerating objects

This is the one rule an agent must internalize before reading data: **Pneuma never returns an unbounded collection.** There is no "list everything" tool. Every collection is retrieved through paired tools — an `pneuma_enumerate_*` tool that returns small summaries a page at a time, and an `pneuma_get_*` tool that returns one full object by id.

An enumeration tool takes an `EnumerationQuery` — `maxResults`, `skip`, `order` (`asc`/`desc`), and an optional `search` — and returns an `EnumerationResult`:

```json
{
  "success": true,
  "maxResults": 50,
  "skip": 0,
  "totalRecords": 214,
  "recordsRemaining": 164,
  "endOfResults": false,
  "objects": [ { "id": "sub_...", "displayName": "...", "type": "...", "active": true } ]
}
```

To read a full collection, page it to completion:

1. Call the enumerate tool with `skip: 0`. The **first** result's `totalRecords` is the exact number of records that exist — read it once and you know how far you have to go.
2. Advance `skip` by your page size and call again.
3. Stop when `endOfResults` is `true` (equivalently, when `recordsRemaining` reaches `0`).

The objects in an enumeration are deliberately small — an id, a name, a type, a status flag. They are enough to decide what you want, not to work with. When you need the whole object — a subject's full record, a node's content, a job's log, the raw source bytes, atoms, chunks, vectors, or a subgraph — fetch it individually with the matching `pneuma_get_*` tool. Keeping enumeration payloads small is what lets an agent scan thousands of records without drowning a context window.

A worked example, reading every subject in pages of 50:

```
tools/call pneuma_enumerate_subjects { "maxResults": 50, "skip": 0 }   → totalRecords 214, endOfResults false
tools/call pneuma_enumerate_subjects { "maxResults": 50, "skip": 50 }  → endOfResults false
tools/call pneuma_enumerate_subjects { "maxResults": 50, "skip": 100 } → endOfResults false
tools/call pneuma_enumerate_subjects { "maxResults": 50, "skip": 150 } → endOfResults false
tools/call pneuma_enumerate_subjects { "maxResults": 50, "skip": 200 } → endOfResults true
tools/call pneuma_get_subject { "id": "sub_abc123" }                   → the full subject
```

Every `pneuma_enumerate_*` tool follows this exact protocol — `pneuma_enumerate_subjects`, `pneuma_enumerate_jobs`, `pneuma_enumerate_links`, `pneuma_enumerate_threads`, `pneuma_enumerate_feedback`, `pneuma_enumerate_eval_runs`, `pneuma_enumerate_eval_facts`, `pneuma_enumerate_request_history`, `pneuma_enumerate_ontologies`, `pneuma_enumerate_ontology_violations`, and `pneuma_enumerate_model_runner_health` all take `maxResults`/`skip`/`order`, return the `EnumerationResult` envelope (`totalRecords`/`recordsRemaining`/`endOfResults`) with small summaries, and pair with a matching `pneuma_get_*` tool for the full object. Start at `skip: 0` and advance `skip` by your page size until `endOfResults` is `true`.

## Tools

The current tool set is small and growing; `pneuma_capabilities` and `tools/list` are always the source of truth for what is available.

| Tool | Purpose | Auth |
|------|---------|------|
| `pneuma_capabilities` | Describe the platform and restate the paging protocol. | Any authenticated principal |
| `pneuma_enumerate_subjects` | Page subject summaries (`EnumerationQuery` in, `EnumerationResult` out). | Subject / Read |
| `pneuma_get_subject` | Fetch one full subject by id. | Subject / Read |
| `pneuma_draft_subject` | Draft a new subject the way the dashboards' wizard does: from `description` (and optional `groundingText`, `groundingUrls`, `modelRunnerId`, `questionCount`, `guidance`), run the brief, questions, ontology, and prompts steps and return `{ draft, renderedOntology, model, elapsedMs, warnings }`. Nothing is saved. | Subject / Create |
| `pneuma_create_subject_from_draft` | Create a subject from a (possibly edited) draft: `draft` required; `inferenceModel`, `embeddingModel`, `collection`, and `ontologyMode` (Prompt, Draft, or Approve; lowered to what the caller may do) optional. Returns what was created. | Subject / Create |
| `pneuma_create_subject` | Create a subject (`displayName` required; `type`, `description`, `tagline`, `urlSlug`, `thinkingEnabled`, `systemPrompt`, `ontologyClassifyPrompt`, `ontologyDefinitionPrompt`, `historyRetentionDays`, `embeddingModel`, `inferenceModel`, `collection`, `rerankingModel`, `promptRewriteModel`, `rerankingPrompt`, `promptRewritePrompt`, `concurrencyOverrides` optional). `embeddingModel`/`inferenceModel`/`collection` are required before the subject can ingest or answer; `rerankingModel`/`promptRewriteModel` are optional (steps skipped when null). Prompt fields default sensibly. `concurrencyOverrides` is an object of optional integer per-subject ingestion concurrency caps (see note below). A unique slug is auto-generated when omitted; an explicit slug clash is rejected. | Subject / Create |
| `pneuma_update_subject` | Update a subject (`id` required; only supplied fields change — including the models, collection, rerank/rewrite prompts, and `concurrencyOverrides`; a changed `urlSlug` must stay unique). | Subject / Update |
| `pneuma_enumerate_jobs` | Page ingestion-job summaries (id, status, stage, source url, `failureCategory`, `warningCount`). Optional filters: `status`, `failureCategory`, `hasWarnings`. | IngestionJob / Read |
| `pneuma_get_job` | Fetch one full ingestion job by id, including `failureCategory`, `warnings`, and `completeness` counters. | IngestionJob / Read |
| `pneuma_ingestion_summary` | Summarize ingestion activity over time, broken down by pipeline stage: fixed-width time buckets with per-stage event counts plus overall per-stage totals. Optional `subjectId`, `fromUtc`/`toUtc` window, and `bucketMinutes` (1–1440, default 15). | IngestionJob / Read |
| `pneuma_enumerate_links` | Page content-link summaries (id, url, title, status). | Subject / Read |
| `pneuma_get_link` | Fetch one full content link by id. | Subject / Read |
| `pneuma_set_link_refresh` | Keep a URL link current: `id` plus `refreshIntervalMinutes` (0 off, or 60 to 525600) or `useSubjectDefault`; `refreshNow` also checks it immediately. Returns the interval, the effective interval, the next check, and the check's outcome. Crawled links and pushed content are refused. | Subject / Write |
| `pneuma_submit_content` | Add text the agent already has (notes, a transcript, a report) to a subject: `subjectId`, `content`, `contentType` (`text/plain`, `text/markdown`, `text/html`, `application/json`) required; `title`, `externalKey`, `labels`, `tags` optional. Returns `{ linkId, jobId, replaced, status }`; ingestion is asynchronous (poll `pneuma_get_job`). Reusing `externalKey` replaces earlier content instead of adding a duplicate. At most 10 MB. | Subject / Write |
| `pneuma_enumerate_crawl_plans` | Crawl plans as summaries, paged; optional `subjectId`. | CrawlPlan / Read |
| `pneuma_get_crawl_plan` | One plan by `id` (secret values are never returned; `secretsSet` names them). | CrawlPlan / Read |
| `pneuma_create_crawl_plan` | Create a plan: `subjectId` and `plan` (the REST `CrawlPlanRequest` body; `type` is Web, Sitemap, S3, Cifs, Nfs, GitHub, AzureBlob, GoogleCloud, LocalFolder, SharePoint, Sql, Confluence, Jira, or ServiceNow, with its settings under the type's name in camelCase). The description tells agents to create plans only when asked and to test and preview first. | CrawlPlan / Write |
| `pneuma_update_crawl_plan` | Replace a plan's configuration: `id` and `plan`; omitted secrets are kept, `plan.clearSecrets` removes them; the type cannot change. | CrawlPlan / Write |
| `pneuma_test_crawl_plan` | Test a plan's connection step by step (`id`). | CrawlPlan / Execute |
| `pneuma_preview_crawl_plan` | What a run would do now, changing nothing (`id`). | CrawlPlan / Execute |
| `pneuma_start_crawl_plan` | Start an operation now (`id`); an error when already running. | CrawlPlan / Execute |
| `pneuma_stop_crawl_plan` | Stop the running operation (`id`). | CrawlPlan / Execute |
| `pneuma_enumerate_crawl_operations` | Operations as summaries, newest first, paged; optional `planId`. | CrawlOperation / Read |
| `pneuma_get_crawl_operation` | One operation by `id` with its counts, status, and error. | CrawlOperation / Read |
| `pneuma_search` | Full-text search the corpus (RecallDB) against the resolved default collection; bounded, ranked node summaries (a top-N query, not an enumeration). Accepts an optional `metadataFilter` to scope retrieval to specific labels/tags. | GraphNode / Read |
| `pneuma_get_node` | Fetch one full knowledge-graph node by id. | GraphNode / Read |
| `pneuma_get_neighbors` | Fetch a node's adjacent nodes as a bounded set of summaries (`asOf?` keeps neighbors joined by a relationship valid then). | GraphNode / Read |
| `pneuma_query` | Ask a grounded question; returns a cited answer, supporting sources, and an `insufficientSupport` flag. Accepts an optional `metadataFilter` to scope retrieval to specific labels/tags. | GraphNode / Read |
| `pneuma_get_history_turn` | Fetch one chat turn with its feedback, tool-call trace, and per-stage performance telemetry (`id` required). | Subject / Read |
| `pneuma_enumerate_threads` | Enumerate conversation thread summaries (paged; `EnumerationResult` out), optional `subjectId`. Use `pneuma_get_thread` for a thread's full turns. | Subject / Read |
| `pneuma_get_thread` | Fetch one conversation thread with its ordered turns (`id` required). | Subject / Read |
| `pneuma_delete_thread` | Delete a conversation thread and cascade its turns + tool-call trace (`id` required). Irreversible. | Subject / Delete |
| `pneuma_enumerate_feedback` | Enumerate chat-feedback summaries (paged; `EnumerationResult` out), optional `subjectId`. | Subject / Read |
| `pneuma_analytics` | Per-subject chat analytics over a window (`subjectId?`, `days?` default 30): volume, latency percentiles, per-stage timing, feedback. | Subject / Read |
| `pneuma_enumerate_eval_runs` | Enumerate RAG evaluation-run summaries (paged; `EnumerationResult` out), optional `subjectId`. Use `pneuma_get_eval_run` for a run's full results. | Subject / Read |
| `pneuma_get_eval_run` | Fetch one evaluation run with its per-fact results (`id` required). | Subject / Read |
| `pneuma_enumerate_eval_facts` | Enumerate a subject's ground-truth evaluation facts (paged; `EnumerationResult` out; `subjectId` required). | Subject / Read |
| `pneuma_create_eval_fact` | Create a ground-truth fact (`subjectId`, `question`, `expectedAnswer` required; `category?`). | Subject / Update |
| `pneuma_delete_eval_fact` | Delete an evaluation fact by id (`id` required). | Subject / Delete |
| `pneuma_start_eval_run` | Queue an evaluation run for a subject (`subjectId` required; `category?`). Returns the `Pending` run immediately; poll `pneuma_get_eval_run` for progress. | Subject / Update |
| `pneuma_cancel_eval_run` | Cancel a queued or running evaluation run (`id` required). Idempotent on a finished run. | Subject / Update |
| `pneuma_delete_eval_run` | Delete an evaluation run and its per-fact results (`id` required). Irreversible. | Subject / Delete |
| `pneuma_distinct_labels` | Return a subject's distinct retrieval labels (`subjectId` required) — a bounded aggregate for building a `metadataFilter`, not an enumeration. | Subject / Read |
| `pneuma_distinct_tags` | Return a subject's distinct retrieval tag keys and values (`subjectId` required) — a bounded aggregate for building a `metadataFilter`, not an enumeration. | Subject / Read |
| `pneuma_enumerate_request_history` | Enumerate captured request-history summaries (paged; `EnumerationResult` out). Optional `tenantId`, `userId`, `method`, `pathContains`, `statusCode` filters. Use `pneuma_get_request_history` for a full entry. | System administrator only |
| `pneuma_get_request_history` | Fetch one captured request-history entry with full detail (`id` required; secrets redacted at capture). | System administrator only |
| `pneuma_request_history_summary` | Summarize request history over an optional filter (`tenantId?`, `method?`, `pathContains?`, `statusCode?`): totals, status-code breakdown, latency. | System administrator only |
| `pneuma_get_settings` | Return the server settings with every secret field redacted. | System administrator only |
| `pneuma_enumerate_model_runner_health` | Enumerate model-endpoint health summaries (embedding + completion; paged; `EnumerationResult` out). | ModelRunner / Read |
| `pneuma_enumerate_ontologies` | Enumerate the tenant's governed ontologies (paged; `EnumerationResult` out), each with its versions (id, number, status). See [`docs/ONTOLOGY.md`](docs/ONTOLOGY.md). | Ontology / Read |
| `pneuma_get_ontology_version` | Fetch one ontology version: node and edge types, constraint rules and their actions, taxonomy concepts, and a draft's approval problems (`id` required). | Ontology / Read |
| `pneuma_get_subject_ontology` | Show how a subject classifies (`subjectId` required): the pinned version or the prompt definition, the exact definition text the classifier sees, temperature, cache setting and entries, and quarantined count. | Subject / Read |
| `pneuma_enumerate_ontology_violations` | Enumerate a subject's ontology rule violations (paged; `EnumerationResult` out; `subjectId` required; `status?` Recorded, Quarantined, Released, or Dismissed). | Subject / Read |
| `pneuma_start_ontology_operation` | Queue `Validate`, `Retag`, or `DriftCheck` on a subject (`subjectId`, `kind` required; `sampleSize?` for a drift check). Returns the queued operation; poll `pneuma_get_ontology_operation`. | Subject / Update |
| `pneuma_get_ontology_operation` | Fetch one ontology operation with its progress, findings, and items (`id` required). | Subject / Read |
| `pneuma_get_model_runner_health` | Fetch the health of one model endpoint by id (uptime, latency, last status; `id` required). | ModelRunner / Read |
| `pneuma_graph_search_nodes` | Page a subject's graph nodes (`subjectId` required; `type?`, `q?`, `includeSystem?`, `skip?`, `maxResults?` default 25). System nodes are hidden unless `includeSystem`. | GraphNode / Read on the subject |
| `pneuma_graph_subgraph` | The neighborhood of a node (`nodeId` required; `depth?` 1–3, `maxNodes?` default 50, `maxEdges?` default 150, `asOf?` a date that keeps only relationships valid then), kept to the node's subject. | GraphNode / Read on the subject |
| `pneuma_graph_path` | Shortest path between two nodes of one subject, ignoring direction (`fromNodeId`, `toNodeId` required; `maxDepth?` default 4; `asOf?` follows only relationships valid then). | GraphNode / Read on the subject |
| `pneuma_graph_node_provenance` | The sources and passages behind a node (`nodeId` required). Use it to check a fact before changing it. | GraphNode / Read on the subject |
| `pneuma_graph_create_node` | Add a curated node (`subjectId`, `nodeType`, `name` required; `canonicalName?`, `content?`, `labels?`, `tags?`, `reason?`). | GraphNode / Write on the subject |
| `pneuma_graph_update_node` | Change a node; omitted fields keep their value (`nodeId` required; `nodeType?`, `name?`, `canonicalName?`, `content?`, `labels?`, `tags?`, `reason?`). | GraphNode / Write on the subject |
| `pneuma_graph_delete_node` | Delete a node and its edges (`nodeId` required; `suppress?` default true keeps ingestion from re-creating it; `reason?`). Returns the delete edit. | GraphNode / Delete on the subject |
| `pneuma_graph_create_edge` | Add a curated relationship between two nodes of one subject (`fromNodeId`, `toNodeId`, `edgeType` required; `confidence?`, `validFrom?`, `validTo?`, `tags?`, `reason?`). | GraphNode / Write on the subject |
| `pneuma_graph_update_edge` | Change a relationship's type, confidence, valid period (`validFrom?`, `validTo?`; an empty string clears), or tags (`edgeId` required). | GraphNode / Write on the subject |
| `pneuma_graph_delete_edge` | Delete a relationship (`edgeId` required; `suppress?` default true; `reason?`). | GraphNode / Delete on the subject |
| `pneuma_graph_merge_nodes` | Merge a duplicate node into another node of the same subject (`nodeId`, `intoNodeId` required; `reason?`): relationships and provenance move, names become aliases, the node is deleted. Returns the `Merge` edit. | GraphNode / Delete on the subject |
| `pneuma_entity_resolutions_list` | Page a subject's entity resolution outcomes newest first (`subjectId` required; `decision?` `Review` (default), `Merged`, `Distinct`, or `all`; `skip?`, `maxResults?`). | GraphNode / Read on the subject |
| `pneuma_entity_resolution_decide` | Decide a queued outcome (`resolutionId`, `decision` = `merge` or `distinct` required; `reason?`). `merge` merges the new node into the existing one; `distinct` keeps both and never suggests the pair again. | GraphNode / Delete (merge) or Write (distinct) on the subject |
| `pneuma_graph_list_edits` | Page a subject's graph edits newest first, with before and after state (`subjectId` required; `entityId?`, `skip?`, `maxResults?`). | GraphNode / Read on the subject |
| `pneuma_graph_revert_edit` | Revert the latest edit of an element (`editId` required; `reason?`). | GraphNode / Write on the subject |
| `pneuma_verify_sources` | Re-hash a page of a subject's ingested sources against the SHA-256 recorded at ingestion (`subjectId` required; `skip?`, `maxResults?` default 50). | Subject / Read on the subject |
| `pneuma_verify_audit_chain` | Walk the audit hash chain and report the first broken record (`fromSequence?`, `maxRecords?` default 10000). | System administrators |

The graph tools authorize per subject once the element's subject is known (the subject of a node is its `subjectId` tag; of an edge, its source node's), exactly like the REST routes, so a role assigned for one subject works here too. Rule violations come back as JSON-RPC errors: `-32602` bad input (for example a reserved tag or a system node type), `-32004` not found, `-32009` conflict (a duplicate, a system element, an edit that was already reverted or superseded, or an entity resolution that was already decided), `-32000` not permitted; the message starts with the REST error code (`Duplicate: ...`). See [REST_API.md](REST_API.md#graph-explorer-and-editor) for the rules.

Further tools (ingest a link) follow the same contract as they land. The grounded-answer logic is shared with the REST `/v1.0/query` endpoint, so the two surfaces cannot drift.

**Per-subject ingestion concurrency (`concurrencyOverrides`).** `pneuma_create_subject` and `pneuma_update_subject` accept an optional `concurrencyOverrides` object that overrides the system-wide ingestion tuning (`/v1.0/settings/ingestion`) for this subject's jobs. Every field is an optional integer; a set value replaces the system default and a `null`/absent field inherits it (effective value = override ?? system default), matching the REST subject `concurrencyOverrides` field. On update, passing `concurrencyOverrides: null` clears the subject's overrides. Keys: `contentRetrieval`, `typeDetection`, `cellExtraction`, `classification`, `graphMerge`, `summarization`, `chunking`, `embedding`, `indexing`, `summarizationConcurrency`, `summarizationMinCellLength`, `classificationBatchSize` (cells classified per model call; larger documents are split into batches), `classificationBatchOverlap` (context cells per side so boundary relationships are still seen), `classificationBatchConcurrency` (batches per document run concurrently), `stageTimeoutSeconds`. Changes apply live to subsequent ingestion work (no restart).

## Retrieval scoping (`metadataFilter`)

`pneuma_search` and `pneuma_query` accept an optional `metadataFilter` object that narrows retrieval to chunks carrying specific labels and tags:

```json
{
  "requiredLabels": ["string"],
  "excludedLabels": ["string"],
  "requiredTags": [ { "key": "string", "condition": "Equals", "value": "string" } ],
  "excludedTags": [ { "key": "string", "condition": "Contains", "value": "string" } ]
}
```

A chunk is eligible only when it carries **every** required label and satisfies **every** required tag condition, and **none** of the excluded labels or tag conditions match. `condition` is one of `Equals`, `NotEquals`, `Contains`, `StartsWith`, `EndsWith`, `GreaterThan`, `LessThan`, `IsNull`, `IsNotNull` (`value` is ignored for `IsNull`/`IsNotNull`). Discover the valid label and tag values for a subject with `pneuma_distinct_labels` and `pneuma_distinct_tags` before building a filter.

## Streaming

`pneuma_query` accepts `stream: true`. When set, the `tools/call` responds as a **Server-Sent Events** stream (Streamable-HTTP style): `metadata` and `delta` events carry the answer as it is generated, and the **final** SSE event is the JSON-RPC result message. Without `stream`, the same call returns a single JSON response.

## Transport note

MCP shares the Pneuma host and its port; it does not run as a separate container or on a distinct port. Point your MCP client at the Pneuma base URL with the path `/mcp`.
