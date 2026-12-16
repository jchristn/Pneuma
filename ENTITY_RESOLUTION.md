# Entity resolution (v0.2.0)

Source plan: `ENTERPRISE_IMPROVEMENTS.md`, item E9 (also RI-S and ING-P15). Conventions: `CLAUDE.md`.
Branch: `feature/v0.2.0` (unreleased; ships with E11, E13, E15, and E16).

Ingestion resolves an extracted entity to an existing node only when the node type and canonical name match exactly, so
"Dr. M. Oster-Lind", "Margit Oster-Lind", and "Margit Oster-Lind (1922–2004)" become three nodes. This item adds an
explicit **entity resolution** ingestion step that recognizes name variants, asks the subject's model when a match is
plausible but not certain, queues the doubtful cases for a person, and remembers "not the same" decisions. It also adds
a manual **merge nodes** operation to the graph editor.

## Scope

In scope: a new hydration stage, node aliases, normalized-name similarity, a model verdict for the uncertain band, a
review queue, Distinct memory, serialized find-or-create, manual node merge with history and audit, the
`entityresolutions` table (all four providers), routes, MCP tools, settings, metrics, both operator dashboards, the
three SDKs, Postman, documentation, and Touchstone tests.

Out of scope:

- Embedding similarity of names plus context. Normalized-string similarity plus a model verdict covers the cases
  that matter for a small model; embeddings can be added as another candidate source later.
- Splitting a node (the inverse of a merge). A merge that folded relationships together cannot be undone faithfully
  (see M4); a person re-creates the node from the edit's snapshot instead.
- Cross-subject resolution. Entities are resolved within a subject, as before.
- Re-pointing graph suppressions that name a merged node (a suppressed relationship to the source node no longer
  matches anything once the source is gone; it is harmless and can be lifted).

## Design decisions

### Ingestion

- **R1. An explicit stage.** `EntityResolutionStage` (`IngestionStageEnum.EntityResolution`) runs between
  `OntologyCanonicalization` and `GraphMerge`, under the `GraphMerge` concurrency cap. It reads the canonicalized
  candidate subgraph and decides, for each candidate node with no exact `(nodeType, canonicalName)` match in the
  subject, whether it is an existing node. The decision is written onto the candidate (`CandidateNode.ResolvedNodeId`),
  and the graph merge honors it. The stage never fails a job: a graph or model error leaves the candidate unresolved
  (a new node is created, as before) and adds a warning.
- **R2. Normalization.** A name is normalized by: Unicode decomposition with diacritics removed; lower case; `&` read
  as "and"; trailing parentheticals and bracketed text removed ("(1922–2004)", "[ed.]"); punctuation turned into
  spaces; runs of single letters joined ("I.B.M." → `ibm`); a leading "the" removed; leading honorifics removed (dr,
  doctor, mr, mrs, ms, mx, miss, prof, professor, sir, dame, lord, lady, rev, reverend, hon); trailing degree
  suffixes removed (phd, md, esq); trailing corporate suffixes removed, repeatedly (inc, incorporated, ltd, limited,
  llc, llp, plc, co, corp, corporation, company, gmbh, ag, sa, nv, bv, pty, srl, spa). If removal would leave nothing,
  the unstripped tokens are kept.
- **R3. Aliases.** A node created or resolved by ingestion carries alias tags: `alias.<normalized form>` = `true` for
  its name, its canonical name, and every name later resolved to it, plus `aliases`, a JSON array of the display
  names. A key longer than 200 characters is cut to 180 and suffixed with `#` and 16 hex characters of its SHA-256,
  so it stays under LiteGraph's 256-character tag-key limit. Alias tags are reserved: the editor refuses them (prefix
  `alias.` and the key `aliases`), and they are kept when the editor replaces a node's user tags.
- **R4. Resolution order.** For each candidate without an exact match:
  1. **Alias.** A tag search for `subjectId`, `nodeType`, and `alias.<normalized candidate name>` (an exact LiteGraph
     match). A hit resolves the candidate (method `Alias`, score 1).
  2. **Similarity.** The subject's nodes of the same type are loaded once per job and type (at most
     `MaxComparisonNodes`) and scored against the candidate's name, the node's name, canonical name, and display
     aliases. The best `MaxCandidates` are kept, minus pairs remembered as Distinct (R7).
  3. **Decision by score.** At or above `AutoMergeThreshold` the candidate resolves (method `Similarity`). Between
     `ReviewThreshold` and `AutoMergeThreshold` the candidate is collected, with its best `MaxOptionsPerMention`
     matches, for the model (R6), which is asked once every candidate has been scored, when `UseModel` is on and the
     job has calls left (`MaxModelCallsPerJob`); otherwise the pair with the best match goes to review. Below
     `ReviewThreshold` a new node is created.
  4. **Within the job.** A still-unresolved candidate that scores at or above `AutoMergeThreshold` against an earlier
     unresolved candidate of the same job takes that candidate's canonical name, so both map to one new node.
- **R5. Scoring.** Over normalized forms: equal forms score 1. Otherwise the best of Jaro-Winkler on the whole form,
  Jaro-Winkler on the token-sorted form, an **initials** match (same token count, the last tokens agree, and every
  other token pair is equal or an initial of the other: "m oster lind" ~ "margit oster lind") scored 0.92, and an
  **acronym** match (a single 2 to 8 letter token equal to the initials of the other's tokens, ignoring "of", "and",
  "the", "for": "ibm" ~ "international business machines") scored 0.9. Two guards cap the score: forms whose numbers
  or generation markers differ ("Windows 10" / "Windows 11", "Jr" / "Sr", "II" / "III") are capped at 0.8 (never
  merged), and any pair that differs by more than an initial or acronym is never above the plain Jaro-Winkler. With the
  default thresholds, initials and acronyms go to the model, not straight to a merge.
- **R6. Model verdict (batched, multiple choice).** The subject's completion runner (the classification runner, built
  through `ModelClientFactory` exactly as classification does) gets the seeded prompt `entity.resolve` (system) and up
  to `MaxMentionsPerCall` review-band candidates per call (user), numbered from 1. Candidates that share a node type and
  normalized name are asked about once and the verdict applies to each. Each candidate carries its name, type, and
  short context (its extracted description and the passage it came from) and its options, labeled A to E: the best
  `MaxOptionsPerMention` matches with name, type, and short context (aliases, content, up to five neighbors). The user
  message restates the answer format: a JSON array `[{ mention, choice: label | "none" | "unsure", confidence, reason }]`.
  Temperature 0; output budget 128 + 96 tokens per candidate, at most 4096. The answer is parsed per object: fences and
  `<think>` blocks are stripped, the innermost JSON objects are read by pattern, "Option B" and positions are read as
  labels. A candidate whose entry is missing, unreadable, repeated, or names a label it was not offered is **unsure**; a
  missing confidence reads as 0.5; below `ModelConfirmThreshold` is unsure. A chosen option → resolve to it (method
  `Model`). None → record Distinct (R7) for every option shown and create the new node. Unsure → create the new node and
  queue the pair with the best-scoring option for review. A failed call makes its whole batch unsure. Candidates left
  when `MaxModelCallsPerJob` calls are used up are queued (method `Similarity`). The seeder replaces a stored
  `entity.resolve` prompt only when it equals the previous pairwise default exactly.
- **R7. Distinct memory.** A pair decided Distinct, by the model or a person, is the candidate's normalized name, the
  node type, and the existing node id. The stage loads the subject's Distinct decisions once per job and never
  suggests such a pair again. (A person's decision on a queued pair also stops it recurring because the new node
  created for the candidate now matches that name exactly.)
- **R8. Serialized find-or-create.** The graph merge finds or creates each node under an in-process keyed lock on
  `(tenant, subject, node type, normalized canonical name)`, re-checking the exact canonical name and then the alias
  inside the lock, so concurrent jobs in one server that share an entity create one node. Alias additions to an
  existing node take a lock on the node id, so concurrent jobs do not lose each other's aliases. **Multi-replica
  limit:** the lock is per process. Two replicas ingesting the same new entity at the same moment can still create two
  nodes; the next ingestion resolves to one of them and a person merges the pair (the database lease table was
  considered and rejected: a database round trip per extracted entity is too costly for the benefit).
- **R9. Records.** Every non-exact outcome is a row in `entityresolutions` (id prefix `eres_`), written by the graph
  merge once node ids are known: tenant, subject, job, node type, candidate name, normalized name, the node created
  for the candidate (review rows), the matched node id and name, score, method (`Alias`, `Similarity`, `Model`,
  `Manual`), decision (`Merged`, `Distinct`, `Review`), reason, the graph edit of a merge, the deciding user, and
  timestamps. Alias hits are recorded only the first time a display name is folded into a node. A retried job first
  removes the rows its earlier attempt wrote that no person has decided. Deleting a job removes its rows except
  Distinct decisions made by a person; deleting a subject or tenant removes all of them.

### Manual merge

- **M1. Route.** `POST /v1.0/graph/nodes/{id}/merge` `{ intoNodeId, reason? }` merges node `{id}` (the source) into
  `intoNodeId` (the target) and returns the `GraphEdit` (operation `Merge`). It needs `GraphNode` **Delete** on the
  subject (a merge deletes the source), the same as deleting a node. Both nodes must exist in the caller's tenant and
  belong to the same subject (400 `CrossSubject`), be different (400), and not be system nodes (409 `SystemNode`).
- **M2. What a merge does.** Every relationship of the source (entity relationships and `DERIVED_FROM_SOURCE`
  provenance) is re-pointed to the target in place, keeping its id (the edge is re-read, and if the store did not
  move it, it is re-created on the target and the old one deleted). A relationship between the source and the target
  is dropped. A relationship that now duplicates one on the target (same ends and type and an overlapping valid period;
  for provenance, the same source) is **consolidated**: corroborations add up, weight combines by noisy-OR, the higher
  confidence is kept, missing valid-time bounds are filled, and the duplicate is deleted; a curated target edge keeps its
  confidence and weight. The source's name, canonical name, and aliases become aliases of the target; the target keeps
  its own name and gains the source's content only when it has none. The target is marked curated, the source is
  deleted, and a `Manual`/`Merged` resolution row is written.
- **M3. History.** The edit's `entityId` is the target. `beforeJson` holds `{ source, sourceEdges, target }` (the
  target before the merge); `afterJson` holds `{ target, movedEdges: [{ originalId, id }], movedEdgeIds, consolidatedEdgeIds, droppedEdgeIds }`. The
  edit is audited (`GraphEdit` event) and counted in `pneuma_graph_edits_total{operation="Merge"}`.
- **M4. Revert.** Reverting a merge re-creates the source (with a new id), moves the moved relationships back,
  re-creates the dropped ones, and restores the target from the before snapshot. When the merge consolidated any
  relationship, the revert is refused with **409 `NotRevertible`** ("the merge folded N relationship(s) into existing
  ones; re-create the node by hand from the edit's before snapshot"), because the folded counts and weights cannot be
  separated again. The usual rules apply: only the latest open edit of the target can be reverted.
- **M5. Other stores.** RecallDB chunks carry `litegraphNodeId`, but it names the chunk's Cell node (or the Source
  node), never an entity node, and system nodes cannot be merged, so no chunk changes. `IngestionJob.GraphNodeIds`
  keeps the ids a job asserted (history only; deleting a job deletes by the `assertedByJob` tag). Graph edits and
  suppressions keep the old id (see Out of scope).

### Review queue

- **Q1. Routes.** `GET /v1.0/subjects/{id}/entity-resolutions?decision=&skip=&maxResults=` (GraphNode Read; newest
  first; `decision` is `Merged`, `Distinct`, or `Review`), `GET /v1.0/entity-resolutions/{id}` (Read),
  `POST /v1.0/entity-resolutions/{id}/merge` `{ reason? }` (GraphNode Delete: merges the node created for the
  candidate into the matched node through M1 and marks the row `Merged`, method `Manual`), and
  `POST /v1.0/entity-resolutions/{id}/distinct` `{ reason? }` (GraphNode Write: marks the row `Distinct`, method
  `Manual`). Deciding a row that is not `Review` is 409 `NotPending`; merging a row whose created node is gone is 409
  `Gone`. Each decision is audited. No new permission is needed: the queue uses the graph curation permissions.

### Settings, metrics, surfaces

- **S1. Settings** (`EntityResolution` section of `pneuma.json`, restart required): `Enabled` (true),
  `AutoMergeThreshold` (0.95), `ReviewThreshold` (0.85), `ModelConfirmThreshold` (0.7), `UseModel` (true),
  `MaxCandidates` (5, 1 to 50), `MaxComparisonNodes` (5000, 100 to 100000), `MaxModelCallsPerJob` (25, 0 to 1000;
  batched calls), `MaxOptionsPerMention` (3, 1 to 5), `MaxMentionsPerCall` (8, 1 to 25).
  Thresholds are clamped to 0 to 1, and a review threshold above the auto-merge threshold is treated as equal to it.
- **S2. Metrics.** `pneuma_entity_resolutions_total{method,decision}` (one per recorded outcome, plus exact-match
  resolutions are not counted); model calls are timed by the existing
  `pneuma_integration_*{service="polyprompt",operation="entity_resolve"}`.
- **S3. MCP tools.** `pneuma_graph_merge_nodes`, `pneuma_entity_resolutions_list`, `pneuma_entity_resolution_decide`
  (`decision`: `merge` or `distinct`). Same permissions as the routes.
- **S4. Dashboards.** A **Resolution** tab in the graph workspace lists the review queue (filter by decision) with
  **Merge** and **Not the same** actions behind a confirm modal. The node details modal gains **Merge into…** in its
  More menu, which picks the target with the node picker and confirms. Aliases show in the node details. Both
  dashboards (shared graph folder) and Spanish strings in the subject dashboard.

## Routes

| Method | Path | Permission | Result |
|---|---|---|---|
| POST | `/v1.0/graph/nodes/{id}/merge` | GraphNode Delete | Body `{ intoNodeId, reason? }` → 200 `GraphEdit` (operation `Merge`) |
| GET | `/v1.0/subjects/{id}/entity-resolutions?decision=&skip=&maxResults=` | GraphNode Read | `EnumerationResult<EntityResolution>`, newest first |
| GET | `/v1.0/entity-resolutions/{id}` | GraphNode Read | `EntityResolution` |
| POST | `/v1.0/entity-resolutions/{id}/merge` | GraphNode Delete | Body `{ reason? }` → 200 `EntityResolution` (decision `Merged`) |
| POST | `/v1.0/entity-resolutions/{id}/distinct` | GraphNode Write | Body `{ reason? }` → 200 `EntityResolution` (decision `Distinct`) |

`EntityResolution`: `{ id, tenantId, subjectId, jobId, nodeType, candidateName, normalizedName, createdNodeId,
matchedNodeId, matchedNodeName, score, method: Alias|Similarity|Model|Manual, decision: Merged|Distinct|Review, reason,
editId, decidedByUserId, decidedUtc, createdUtc, lastUpdateUtc }`.

## Work items

- [x] Plan.
- [x] Core: normalizer, similarity, aliases, keyed lock, settings, enums, model judge and verdict parser, resolver.
- [x] Storage: `EntityResolution` model, `IEntityResolutionMethods`, four providers, migration 39, tenant and subject
  and job cascades.
- [x] Pipeline: stage enum (server and C# SDK), stage, merger honors `ResolvedNodeId`, aliases, keyed lock, records.
- [x] Curation: reserved alias tags, `MergeNodesAsync`, merge revert, review service.
- [x] Routes, OpenAPI, MCP tools, settings wiring, `entity.resolve` prompt seed, metrics.
- [x] Dashboards (both), i18n (English, Spanish).
- [x] SDKs (C#, JS, Python) with offline tests; Postman.
- [x] Tests: `EntityResolution` suite and database contract case.
- [x] Docs: `REST_API.md`, `MCP_API.md`, `TELEMETRY.md`, `docs/ENTITY_RESOLUTION.md`, `ENTERPRISE_IMPROVEMENTS.md`,
  `docker/pneuma.json`, Helm values.

## Known limitations

- The keyed lock serializes find-or-create within one server process only (R8).
- A 4B model's verdicts are uneven. Low-confidence and unreadable answers go to review rather than merging, so the cost
  of a weak model is a longer queue, not wrong merges.
- Similarity reads at most `MaxComparisonNodes` nodes of a type per job; a subject with more nodes of one type than
  that compares against the first ones the graph returns (alias and exact matches still find any node).

## Progress log

- 2026-12-16: Wrote this plan.
- 2026-12-16: Implemented everything above. Notes from the build:
  - The database contract case lives in the `EntityResolution` suite (`Database_CrudFilterAndCascade`) and uses
    `TestDatabase`, so it runs on whichever provider `PNEUMA_TEST_DB_TYPE` selects; it was run on SQLite only.
  - `FakeLiteGraphClient` is now thread-safe and takes an `OperationDelay`; the concurrency case fails without the
    keyed lock (checked by removing the lock) and passes with it.
  - A merge's `afterJson` also carries `movedEdges` (`originalId` → `id`) so a revert can move each relationship back
    even when the graph store had to re-create it rather than re-point it.
  - Verification: `dotnet build src/Pneuma.sln` (no new warnings; only the existing NU1902/NU1903 package advisories);
    `dotnet run --project src/Test.Automated --framework net10.0` 397 cases, 394 passed, 0 failed, 3 skipped (the
    `EntityResolution` suite's 12 cases all pass); both dashboards lint, test, and build, and their graph folders are
    identical; the SDKs' offline tests pass.
- 2026-12-16: Batched the model verdict (R6). Measured on a 110-document corpus with qwen3.5:4b, the pairwise judge made
  about 175 calls (median 40 s of entity resolution per document, p90 260 s, more than extraction), queued behind the
  runner's two-request limit. Resolution now scores every candidate first and asks about the review band in
  multiple-choice batches (default 8 candidates per call, 3 options each), so a typical document makes one call.
  Notes:
  - `IEntityJudge.JudgeAsync` (pairwise) is replaced by `JudgeBatchAsync`; `EntityJudgeRequest` is replaced by
    `EntityJudgeBatchRequest`, `EntityJudgeMention`, and `EntityJudgeOption`; `EntityJudgeVerdict` gains `Option`.
  - A confident "none" now records Distinct for every option shown, where the pairwise judge recorded one pair and moved
    on to the next match.
  - Identical names extracted more than once in a job (overlapping classification batches) are asked about once.
  - The seeded prompt changed; an unedited copy of the previous default is healed on boot (`HealExactPromptAsync`).
  - New settings `MaxOptionsPerMention` and `MaxMentionsPerCall` are in `docker/pneuma.json` and the Helm values.
