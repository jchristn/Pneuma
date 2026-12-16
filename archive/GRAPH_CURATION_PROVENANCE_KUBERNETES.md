# Graph curation, tamper-evident provenance, and Kubernetes (v0.2.0)

Source plan: `ENTERPRISE_IMPROVEMENTS.md`, items E11, E13, and E16. Requirements: `C:\Code\agents\requirements`.
Conventions: `archive/INGESTION_IMPROVEMENTS.md` ("Conventions every item follows") and `CLAUDE.md`.
Branch: `feature/v0.2.0`. Release: `v0.2.0` (server, Postgres image, and the three dashboards).

This is the working document for three items:

- **E16. Graph explorer and editor.** An interactive explorer for a subject's knowledge graph in the subject and admin
  dashboards. The explorer is also where operators correct the graph: create, edit, and delete nodes and edges,
  with an edit history, revert, and suppression so ingestion does not undo a correction.
- **E13. Tamper-evident provenance.** A SHA-256 of every ingested source is recorded on the job and on the graph
  Source node and can be verified against the stored copy. Audit records are sealed into a hash chain that a
  verification route walks.
- **E11. Kubernetes packaging.** A Helm chart (`k8s/`) and a minikube setup (`minikube/`), plus the server changes
  that make several replicas safe: a database lease table, a migration lease, and liveness and readiness probes.

## Scope

In scope: the items above with server, database (all four providers), routes, MCP, both operator dashboards, the
three SDKs, Postman, documentation, and Touchstone tests.

Out of scope: rewriting RecallDB chunks when a graph fact changes (answers may still cite a source passage that a
curator has contradicted; see "Known limitations"), bulk import of graph edits, a canvas-style ontology designer,
autoscaling policies, and a managed Postgres or object store in the chart (the chart can deploy a bundled Postgres for
evaluation; production should point at an external one).

## Design decisions

### E16. Graph explorer and editor

- **D1. Curated elements are protected.** Every node or edge created or changed by a person is tagged
  `curated=true`, `curatedBy` (user id), `curatedUtc`, and `lastEditId`. Deleting an ingestion job (or retiring a
  link version, or re-ingesting) does not delete curated elements. Edge consolidation during ingestion still counts a
  corroborating source on a curated edge but never changes its confidence or weight.
- **D2. Deletion suppresses by default.** Deleting a node or edge records a suppression for the subject: a node is
  suppressed by `(nodeType, canonicalName)`, an edge by `(fromNodeId, toNodeId, edgeType)`. The graph merge stage
  loads the subject's suppressions once per job and skips matching candidates, so the fact does not come back on the
  next ingestion. `suppress=false` deletes without suppressing. Suppressions are listed per subject and can be lifted.
- **D3. Every change is an edit record.** A `GraphEdit` (`gedit_`) stores the operation, the entity, a before and
  after snapshot, the reason, and the user. Snapshots are stored as `BeforeJson` / `AfterJson` because they hold the
  graph store's free-form tags. A node delete snapshot includes the node's edges so a revert can restore them.
  Each edit also writes an audit record (`GraphEdit` event type), so edits land in the E13 hash chain.
- **D4. Revert.** Reverting a create deletes the entity; reverting an update restores the before snapshot; reverting
  a delete recreates the node (a new id, since the graph store assigns ids) and those of its edges whose other end
  still exists, and lifts the suppression the delete created. An edit can be reverted once, and only while it is the
  latest unreverted edit for its entity (otherwise 409).
- **D5. System nodes are read-only.** `Source`, `Cell`, `Chunk`, and `CommunitySummary` nodes cannot be edited or
  deleted through the editor (409). Their structural edges (`DERIVED_FROM_SOURCE`, `HAS_CELL`, `HAS_CHUNK`) cannot be
  created, edited, or deleted either.
- **D6. Reserved tags.** The tag keys Pneuma manages (tenant, subject, node type, canonical name, asserting job,
  source, confidence, weight, corroboration count, rights, authority, the curation keys, and `sha256`) cannot be set
  through the editor's `tags` (400). Confidence is its own field on edges.
- **D7. Permissions.** Reads need `GraphNode` Read. Create, update, revert, and lifting a suppression need `GraphNode`
  Write; delete needs `GraphNode` Delete. The authorization resource id is the subject id, so a role assignment scoped
  to one subject lets a content owner curate that subject only. Built-in Editor (Read, Write) can create and edit but
  not delete; Graph Admin and tenant administrators can do everything.
- **D8. Every node in an edit belongs to the caller's tenant and the named subject.** A node whose `subjectId` tag
  does not match, or that is not found in the caller's tenant graph, returns 404. Edges must join two nodes of the
  same subject (400 otherwise).
- **D9. The explorer is bounded.** Subject node enumeration reads at most `Graph.MaxEnumerateNodes` (default 5000)
  nodes and pages over them; the subgraph is limited to depth 3, 300 nodes, and 1000 edges; shortest path does a
  breadth-first search over at most 2000 visited nodes and depth 6.
- **D10. One shared front-end component set.** The explorer is written once in the subject dashboard
  (`src/components/graph/`) and copied verbatim into the admin dashboard (the Docker build context of each dashboard
  is its own folder, so a shared package would need a build change). The admin dashboard adds a subject picker.

### E13. Tamper-evident provenance

- **D11. Source hashes.** The graph merge stage records `sha256` (lowercase hex of the source bytes) on the Source
  node, and the job stores it as `SourceSha256` (new column). Verification reads the stored source copy (`BlobKey`),
  hashes it, and compares the three values: `Match`, `Mismatch`, `MissingBlob`, `MissingNode`, or `NotRecorded`
  (jobs ingested before v0.2.0).
- **D12. Audit hash chain by sealing.** Audit records are inserted unsealed, exactly as today. A background sealer
  that holds the `audit-chain-sealer` lease (D14) seals unsealed records in `(CreatedUtc, Id)` order: it assigns a
  global `Sequence`, the previous record's hash as `PreviousHash` (64 zeros for the first), and
  `Hash = SHA-256(canonical form)`. Hashing what was read back from the database keeps the hash stable across
  providers. Sealing in one place avoids forks when several replicas write audit records at the same time.
- **D13. Chain verification.** `GET /v1.0/audit/verify` (system administrators) walks the sealed records in sequence,
  recomputes each hash, and checks each link. Retention pruning removes the oldest records; the first remaining
  record's `PreviousHash` is reported as the anchor. A changed, deleted, or reordered sealed record breaks the chain at
  its sequence.

### E11. Kubernetes

- **D14. Leases.** A `leases` table (`name` primary key, `holder`, `expiresutc`, `updatedutc`) with an atomic
  acquire-or-renew in each provider. The holder is the instance id (`hostname:random`). Crawl plans, link refresh,
  ingestion, evaluation, and ontology operations already claim work per row, so they are safe with several replicas
  and do not change.
- **D15. Migrations under a lease.** The `leases` table is created with the same bootstrap as `schema_migrations`.
  Startup acquires the `schema-migrations` lease (waiting up to five minutes) before applying migrations, so two
  replicas starting together do not race.
- **D16. Probes.** `GET /v1.0/api/health/live` returns 200 while the process runs. `GET /v1.0/api/health/ready`
  returns 200 once startup has finished and the database answers, and 503 otherwise.
- **D17. Chart layout.** `k8s/helm/pneuma` deploys the server, the three dashboards, DocumentAtom, RecallDB, and
  LiteGraph, with optional Postgres, Less3 (S3-compatible blob store), and Ollama. Configuration comes from values
  (rendered into `pneuma.json` in a ConfigMap; secrets in a Secret). Several server replicas require the S3 blob
  provider (or a ReadWriteMany volume) and Postgres. `minikube/` holds a values file and start, stop, and port-forward
  scripts. `docs/KUBERNETES.md` covers install, upgrade, rollback, scaling, and probes.

## Routes

All JSON is camelCase; enums are strings. Errors are the usual `{ error, message }`.

### Graph explorer (reads, `GraphNode` Read)

| Method | Path | Description |
|---|---|---|
| GET | `/v1.0/subjects/{id}/graph/nodes?type=&q=&skip=0&maxResults=100&includeSystem=false` | `EnumerationResult<GraphNode>`, sorted by name. `type` filters by node type, `q` matches name or canonical name (case-insensitive contains). System node types are left out unless `includeSystem=true`. |
| GET | `/v1.0/subjects/{id}/graph/types` | `{ subjectId, nodeTypes: [{ type, count }], truncated }` over the bounded node set. |
| GET | `/v1.0/graph/nodes/{id}/subgraph?depth=1&maxNodes=100&maxEdges=300` | `{ nodes: [GraphNode], edges: [GraphEdge] }` around the node. |
| GET | `/v1.0/graph/path?from={nodeId}&to={nodeId}&maxDepth=4` | `{ found, nodes: [GraphNode], edges: [GraphEdge], visited }`, the shortest undirected path in order. |
| GET | `/v1.0/graph/nodes/{id}/provenance` | `{ nodeId, curated, sources: [{ nodeId, name, url, linkId, jobId, sha256 }], excerpts: [{ nodeId, sourceNodeId, text }] }`. Excerpts are up to five source cells that mention the node's name. |

### Graph editing

| Method | Path | Permission | Description |
|---|---|---|---|
| POST | `/v1.0/graph/nodes` | Write | Body `{ subjectId, nodeType, name, canonicalName?, content?, labels?, tags?, reason? }` → 201 `GraphNode`. |
| PUT | `/v1.0/graph/nodes/{id}` | Write | Body `{ nodeType?, name?, canonicalName?, content?, labels?, tags?, reason? }` (omitted fields keep their value; `tags` replaces the non-reserved tags) → 200 `GraphNode`. |
| DELETE | `/v1.0/graph/nodes/{id}?suppress=true&reason=` | Delete | Deletes the node and its edges → 200 `GraphEdit`. |
| POST | `/v1.0/graph/edges` | Write | Body `{ fromNodeId, toNodeId, edgeType, confidence?, tags?, reason? }` → 201 `GraphEdge`. |
| PUT | `/v1.0/graph/edges/{id}` | Write | Body `{ edgeType?, confidence?, tags?, reason? }` → 200 `GraphEdge`. |
| DELETE | `/v1.0/graph/edges/{id}?suppress=true&reason=` | Delete | → 200 `GraphEdit`. |
| GET | `/v1.0/subjects/{id}/graph/edits?skip=0&maxResults=100&entityId=` | Read | `EnumerationResult<GraphEdit>`, newest first. |
| GET | `/v1.0/graph/edits/{id}` | Read | One `GraphEdit`. |
| POST | `/v1.0/graph/edits/{id}/revert` | Write | Body `{ reason? }` → 200 `GraphEdit` (the revert). 409 when already reverted or superseded. |
| GET | `/v1.0/subjects/{id}/graph/suppressions?skip=0&maxResults=100` | Read | `EnumerationResult<GraphSuppression>`. |
| DELETE | `/v1.0/graph/suppressions/{id}` | Write | Lifts a suppression → 204. |

`GraphEdit`: `{ id, tenantId, subjectId, entityKind: Node|Edge, entityId, operation: Create|Update|Delete,
beforeJson, afterJson, reason, userId, revertsEditId, revertedByEditId, createdUtc }`.

`GraphSuppression`: `{ id, tenantId, subjectId, entityKind, nodeType, canonicalName, fromNodeId, toNodeId, edgeType,
editId, createdByUserId, createdUtc }`.

### Provenance

| Method | Path | Permission | Description |
|---|---|---|---|
| POST | `/v1.0/subjects/{id}/provenance/verify?skip=0&maxResults=50` | Subject Read | `{ subjectId, checked, matched, mismatched, missing, notRecorded, skip, maxResults, endOfResults, results: [{ jobId, linkId, sourceUrl, sourceNodeId, recordedSha256, graphSha256, actualSha256, status }] }` over the subject's completed jobs, newest first. |
| GET | `/v1.0/audit/verify?fromSequence=&maxRecords=10000` | System administrator | `{ valid, checked, firstSequence, lastSequence, anchorHash, brokenAtSequence, reason, unsealedCount }`. |

Audit records gain `sequence`, `previousHash`, `hash`, and `sealedUtc`.

### Health

| Method | Path | Description |
|---|---|---|
| GET | `/v1.0/api/health/live` | 200 `{ status: "live" }`. |
| GET | `/v1.0/api/health/ready` | 200 `{ status: "ready" }` or 503 `{ status: "starting" | "unavailable", reason }`. |

## MCP tools

`pneuma_graph_search_nodes`, `pneuma_graph_subgraph`, `pneuma_graph_path`, `pneuma_graph_node_provenance`,
`pneuma_graph_create_node`, `pneuma_graph_update_node`, `pneuma_graph_delete_node`, `pneuma_graph_create_edge`,
`pneuma_graph_update_edge`, `pneuma_graph_delete_edge`, `pneuma_graph_list_edits`, `pneuma_graph_revert_edit`,
`pneuma_verify_sources`, `pneuma_verify_audit_chain`. Write tools require the same permission as the REST route.

## Settings

- `Graph.MaxEnumerateNodes` (default 5000, 100 to 50000).
- `Audit.SealIntervalSeconds` (default 5, 1 to 300) and `Audit.SealBatchSize` (default 500, 10 to 10000).

## Metrics

- `pneuma_graph_edits_total{operation, kind}` and `pneuma_graph_suppressed_candidates_total{kind}`.
- `pneuma_audit_records_sealed_total`, `pneuma_audit_chain_verifications_total{result}`.
- `pneuma_provenance_verifications_total{status}`.
- `pneuma_lease_acquisitions_total{lease, result}`.

## Known limitations

- Correcting a fact in the graph does not change RecallDB chunks, so grounded answers can still quote a source
  passage that says otherwise. The explorer shows the source excerpts so a curator can see this.
- Reverting a node delete gives the node a new id; edits that referenced the old id keep it.
- The chain proves the sealed audit history was not changed after sealing. Records in the few seconds before
  sealing are not yet covered, and someone with write access to both the database and the sealer could rebuild the
  chain. Export the latest hash elsewhere for an external anchor.

## Phases

### Phase 0: Plan
- [x] Write this plan.

### Phase 1: Storage and leases (E11, E13, E16)
- [x] Models and enums: `GraphEdit`, `GraphSuppression`, `GraphEntityKindEnum`, `GraphEditOperationEnum`, `Lease`,
  audit chain fields, `IngestionJob.SourceSha256`, `AuditEventTypeEnum.GraphEdit`; id prefixes `gedit_`, `gsup_`.
- [x] `IGraphEditMethods`, `IGraphSuppressionMethods`, `ILeaseMethods`, audit chain methods, in all four providers
  with a versioned migration; `leases` bootstrap; migrations under the `schema-migrations` lease.

### Phase 2: Server (E16, E13, E11)
- [x] Graph repository: `UpdateNodeAsync`, `ReadEdgeAsync`; curated elements survive job deletion and retirement.
- [x] `GraphCurationService` (create, update, delete, revert, suppressions) and `GraphExplorerService` (enumerate,
  types, subgraph, path, provenance).
- [x] Merge stage honors suppressions and curated edges; Source node and job record `sha256`.
- [x] `AuditChainSealer` (lease-held background loop) and `AuditChainVerifier`; `ProvenanceVerifier`.
- [x] Routes (`GraphRoutes`, `GraphEditRoutes`, `ProvenanceRoutes`, audit verify, health live/ready), OpenAPI.
- [x] MCP tools; settings; metrics.

### Phase 3: Kubernetes (E11)
- [x] `k8s/helm/pneuma` chart, `k8s/README.md`, `minikube/` values and scripts, `docs/KUBERNETES.md`.

### Phase 4: Surfaces
- [x] Subject dashboard: Graph view (explorer, node panel with provenance and editor, edge editor, edit history with
  revert, suppressions) and Verify sources; English and Spanish strings.
- [x] Admin dashboard: Graph view with a subject picker, Verify sources, and Verify audit chain on the Audit view.
- [x] SDKs (C#, JavaScript, Python) and README examples; Postman folders "Graph curation" and "Provenance".
- [x] Docs: `REST_API.md`, `MCP_API.md`, `TELEMETRY.md`, `README.md`, `CHANGELOG.md`, `docs/KUBERNETES.md`;
  `ENTERPRISE_IMPROVEMENTS.md` checklist.

### Phase 5: Tests and close-out
- [x] Suites: `GraphCuration` (create, update, delete, suppress, revert, reserved tags, system nodes, permissions,
  cross-subject), `GraphExplorer` (enumerate, types, subgraph, path, provenance), `Provenance` (hashes, verify
  statuses, audit chain seal, verify, tamper detection), `Leases` (acquire, renew, contention, expiry) in the database
  contract suite, health probes.
- [x] Full build with zero warnings, full test run, dashboards lint and build, `helm lint` and `helm template`.
- [x] Version 0.2.0, image tags in compose files, `build-all v0.2.0`, stack up for review.

## Progress log

- **2026-12-15.** Wrote this plan.
- 2026-12-15: Phases 1 to 4 done. Server: migration 38 on all four providers, `leases` table, migration and sealer
  leases, curation, explorer, provenance, audit chain, routes, 14 MCP tools, settings, metrics, health probes.
  Dashboards (subject and admin Graph view, Verify sources, Verify chain), SDKs, Postman, Helm chart, and docs done.
- 2026-12-15: Tests: new suites `GraphCuration` (9 cases) and `Provenance` (7 cases). Full run 377 cases, all pass
  but the 3 that skip by design; the database contract suites (Database, OpsDb, AuthDb, RbacDb, Provenance; 51 cases)
  also pass on Postgres 16, MySQL 8.4, and SQL Server 2022. Dashboards lint, build, and test (27 each). `helm lint`
  passes with default and Minikube values.
- 2026-12-15: Findings fixed along the way: query results were loaded into DataTables that enforced the provider's
  unique indexes, so the audit `sequence` index (many NULLs) failed the load; results now load without constraints.
  Edge suppressions now match the edge type regardless of case. `Write` is shorthand for Create + Update + Delete in
  the permission evaluator, so the built-in Editor role can delete graph elements (documented; a custom role can
  grant Create and Update only). The SDKs now default graph deletes to `suppress=true`, like the server.
- 2026-12-15: Known limitation: deleting the newest audit records leaves no gap in the chain; keep the reported
  `anchorHash` outside the database to detect that.
- 2026-12-15: `build-all.sh v0.2.0` pushed all five images (amd64 and arm64). The `docker/compose.yaml` stack is up on
  v0.2.0: migration 38 applied on Postgres, the audit chain seals and verifies, and the dashboards answer. The compose
  server healthcheck now uses `/v1.0/api/health/ready`.
