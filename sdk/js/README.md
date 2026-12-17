# Pneuma JavaScript SDK

A dependency-free JavaScript SDK for the [Pneuma REST API](../../REST_API.md).

Built on the Node.js built-in `fetch` — no runtime dependencies. Ships as an ES
module.

## Requirements

- Node.js 18.0.0 or higher (native `fetch`, ES modules)

## Install

This package has no runtime dependencies. Copy the `sdk/js` directory into your
project, or reference it locally:

```bash
npm install /path/to/Pneuma/sdk/js
```

Then import it:

```js
import { PneumaClient, PneumaError } from 'pneuma-sdk';
```

Or import directly from source without installing:

```js
import { PneumaClient, PneumaError } from './sdk/js/src/index.js';
```

## Usage

```js
import { PneumaClient, PneumaError } from 'pneuma-sdk';

// Loopback host names are normalized to 127.0.0.1 automatically.
const client = new PneumaClient('http://127.0.0.1:8080');

// Log in — the token is stored on the client and sent on subsequent calls.
await client.login('admin@pneuma', 'password');

// Health check (no auth required).
const health = await client.health();
console.log(health.status);

// Work with subjects and links.
const subject = await client.createSubject({
    displayName: 'Jane Doe',
    type: 'Person',
    description: 'Singer-songwriter'
});

// Pick ingestion endpoints (embedding + completion) to process the link.
const endpoints = await client.listIngestionEndpoints();
const embeddingEndpointId = endpoints.embedding[0].id;
const completionEndpointId = endpoints.completion[0].id;

await client.submitLink(subject.id, {
    url: 'https://example.com/article',
    title: 'Overview article',
    embeddingEndpointId,
    completionEndpointId,
    // Optional operator-supplied metadata that rides along with every chunk.
    labels: ['live', '1965'],
    tags: { source: 'official', rights: 'cleared' }
});

// Or submit several URLs at once.
const bulk = await client.submitLinks(subject.id, {
    urls: ['https://example.com/a', 'https://example.com/b'],
    embeddingEndpointId,
    completionEndpointId
});
console.log(`created ${bulk.created} links`);

// List endpoints return a paginated envelope — read `.objects` for the records.
const page = await client.listSubjects({ maxResults: 50, skip: 0, order: 'desc', search: 'jane' });
console.log(page.totalRecords, page.objects.length);
for (const c of page.objects) {
    console.log(c.displayName);
}

// Ingestion jobs (status filter first, then pagination options).
const jobs = await client.listJobs('Failed', { maxResults: 25 });
console.log(jobs.objects);

// Search and grounded ask.
const results = await client.search('acoustic guitar', 20);
const answer = await client.query({ question: 'Who plays guitar?', maxResults: 5 });
console.log(answer.answer);

// Grounded ask scoped to one subject and filtered by ingestion labels/tags.
const scoped = await client.query({
    question: 'What themes recur across the live recordings?',
    maxResults: 10,
    subjectId: subject.id,
    metadataFilter: {
        requiredLabels: ['live'],
        excludedLabels: ['bootleg'],
        requiredTags: [{ key: 'rights', condition: 'Equals', value: 'cleared' }]
    }
});
console.log(scoped.answer);
```

### Pagination

Every list (GET-all) method returns an `EnumerationResult` envelope rather than a
bare array:

```json
{
  "success": true,
  "maxResults": 100,
  "skip": 0,
  "totalRecords": 42,
  "recordsRemaining": 0,
  "endOfResults": true,
  "objects": [ /* records */ ]
}
```

The records live in `.objects`; `.totalRecords`, `.recordsRemaining`, and
`.endOfResults` support paging. Each list method accepts an optional options
object `{ maxResults, skip, order, search }`:

- `maxResults` — page size (default 100, clamped 1..1000 server-side)
- `skip` — number of records to skip (default 0)
- `order` — `'asc'` or `'desc'` (default `'desc'`)
- `search` — substring filter

Methods that also take a scope argument (e.g. `listUsers(tenantId, options)`,
`listAssignments(userId, options)`, `listJobs(status, options)`,
`listAudit(tenantId, options)`, `listSubjectLinks(subjectId, options)`) accept
it before the options object.

Request-history methods (`listRequestHistory`, `requestHistorySummary`) keep
their own paging shape, and graph `getNeighbors`/`getEdges` still return bare
arrays.

### Settings (system-admin only)

```js
// Read settings — secret fields come back masked as "********".
const { settings, meta } = await client.getSettings();
console.log(meta.sections, meta.secretFields);

// Update settings. Leaving a secret field as "********" preserves the stored value.
const result = await client.updateSettings({ ...settings, someFlag: true });
if (result.restartRequired) {
    console.log('Restart required:', result.message);
}
```

### Graph curation

Search a subject's graph, fix a node with a reason, delete a duplicate with a suppression (so re-ingestion does not
bring it back), and undo an edit. Every change is recorded as a graph edit.

```js
const nodes = await client.listSubjectGraphNodes(subjectId, { type: 'Person', q: 'lovelace', maxResults: 20 });
const node = nodes.objects[0];

await client.updateGraphNode(node.id, { name: 'Ada Lovelace', canonicalName: 'ada lovelace', reason: 'Use the full name' });

// Delete a duplicate and suppress it; returns the delete edit.
const duplicate = nodes.objects[1];
await client.deleteGraphNode(duplicate.id, { suppress: true, reason: 'Duplicate of Ada Lovelace' });

// Review recent edits and revert the last one (409 if already reverted or superseded).
const edits = await client.listGraphEdits(subjectId, { maxResults: 10 });
for (const e of edits.objects) console.log(e.createdUtc, e.operation, e.entityKind, e.entityId, e.reason);
await client.revertGraphEdit(edits.objects[0].id, 'Deleted the wrong node');

// Suppressions can be listed and lifted.
const { objects: suppressions } = await client.listGraphSuppressions(subjectId);

// Merge a duplicate into the surviving node (edges, aliases and provenance move over); returns a 'Merge' edit.
await client.mergeGraphNode(duplicate.id, node.id, 'Same person');
```

### Entity resolution review queue

Ingestion resolves candidate nodes against existing entities. Close matches it cannot decide on are queued with
decision `Review`; a curator merges them or marks them distinct.

```js
const queue = await client.listEntityResolutions(subjectId, { decision: 'Review', maxResults: 20 });
for (const r of queue.objects) console.log(r.candidateName, '~', r.matchedNodeName, r.score, r.method);

await client.mergeEntityResolution(queue.objects[0].id, 'Same person');
await client.markEntityResolutionDistinct(queue.objects[1].id, 'Different people');
```

### Provenance

```js
// Re-hash a page of the subject's ingested sources and compare with the recorded hashes.
const result = await client.verifySubjectProvenance(subjectId, { skip: 0, maxResults: 50 });
console.log(result.checked, result.matched, result.mismatched, result.missing);
for (const item of result.results.filter((r) => r.status !== 'Match')) {
    console.log(item.status, item.sourceUrl, item.recordedSha256, item.actualSha256);
}

// Where did a node come from?
const provenance = await client.getGraphNodeProvenance(node.id);

// Verify the tamper-evident audit chain (system administrator).
const audit = await client.verifyAuditChain();
console.log(audit.valid, audit.checked, audit.anchorHash, audit.unsealedCount);
if (!audit.valid) console.log('broken at', audit.brokenAtSequence, audit.reason);
```

### Error handling

Any non-2xx response throws an `PneumaError` carrying the HTTP `status` and the
parsed response `body`:

```js
try {
    await client.getSubject('does-not-exist');
} catch (err) {
    if (err instanceof PneumaError) {
        console.error(err.status, err.body);
    } else {
        throw err;
    }
}
```

Successful responses return the parsed JSON body, or `null` for `204 No Content`.

## Constructor

- `new PneumaClient(baseUrl = 'http://127.0.0.1:8080', token = null)`
  - `baseUrl` — server base URL; `localhost` is rewritten to `127.0.0.1`.
  - `token` — optional pre-existing session token.

## Methods

### System
- `health()`
- `healthLive()`, `healthReady()` — readiness returns the `{ status, reason }` body on 503 instead of throwing

### Tokens / auth
- `login(email, password, tenantId?)` — POSTs `/v1.0/token`, stores the token
- `validateToken()`
- `tokenDetails()`
- `logout()` — revokes and clears the stored token

List methods (below) return an `EnumerationResult` envelope — read `.objects`.
See [Pagination](#pagination). Each accepts an optional `{ maxResults, skip,
order, search }` options object as its last argument.

### Tenants
- `listTenants(options?)`, `createTenant(tenant)`, `getTenant(id)`, `updateTenant(id, tenant)`, `deleteTenant(id)`

### Users
- `listUsers(tenantId?, options?)`, `createUser(user)`, `getUser(id)`, `updateUser(id, user)`, `deleteUser(id)`

### Credentials
- `listCredentials(options?)`, `createCredential(credential)`, `getCredential(id)`, `deleteCredential(id)`

### Roles / Permissions / Assignments (RBAC)
- `listRoles(options?)`, `createRole(role)`, `getRole(id)`, `updateRole(id, role)`, `deleteRole(id)`
- `listPermissions(options?)`, `createPermission(p)`, `getPermission(id)`, `updatePermission(id, p)`, `deletePermission(id)`
- `listAssignments(userId, options?)`, `createAssignment(a)`, `deleteAssignment(id)`

### Audit
- `listAudit(tenantId?, options?)` — records carry `sequence`, `previousHash`, `hash`, `sealedUtc`
- `verifyAuditChain({ fromSequence?, maxRecords? }?)`

### Subjects
- `listSubjects(options?)`, `createSubject(subject)`, `getSubject(id)`, `updateSubject(id, subject)`, `deleteSubject(id)`

### Content links & ingestion
- `submitLink(subjectId, { url, title?, labels?, tags? })`
  - `labels` — optional array of plain strings attached to every chunk this link produces
  - `tags` — optional `{ key: value }` map attached to every chunk this link produces
  - both round-trip on the returned link and can later scope retrieval (see `query`)
- `submitLinks(subjectId, { urls, labels?, tags? })` — `labels`/`tags` apply to every URL in the batch
- `uploadFile(subjectId, data, { filename?, contentType?, title?, externalKey?, labels?, tags? })` — upload one file
  (`POST /v1.0/subjects/{id}/files`). `data` is a `File`/`Blob` (browser) or a `Buffer`/`Uint8Array`/`ArrayBuffer`
  (Node), or a `ReadableStream`, Node `Readable`, or async iterable, which is streamed chunked; `filename` is
  required unless `data` is a `File`. Reusing `externalKey` replaces the earlier file. Throws
  `PneumaError` with 413 (too large) or 415 (a type the server cannot extract).
  ```js
  import { readFile } from 'node:fs/promises';
  const { link, jobId } = await client.uploadFile(subject.id, await readFile('q3.pdf'), { filename: 'q3.pdf', labels: ['finance'] });
  ```
- `getUploadSettings()` — `{ maxUploadBytes, maxFileNameLength, supportedTypes }`
- `downloadLinkSource(linkId)` — the original upload or source as `{ data: Uint8Array, contentType, fileName }`
- `listIngestionEndpoints()`
- `listSubjectLinks(subjectId, options?)`
- `listLinks(options?)`, `getLink(id)`, `deleteLink(id)`

### Crawl plans
- `listCrawlPlanTypes()` — the source types this server supports, each with its settings schema
- `createCrawlPlan(subjectId, plan)`, `listCrawlPlans({ subjectId? })`, `getCrawlPlan(id)`, `updateCrawlPlan(id, plan)`, `deleteCrawlPlan(id, deleteLinks?)`
- `testCrawlPlanDraft(plan, fromPlanId?)`, `testCrawlPlan(id)`, `previewCrawlPlan(id)`, `startCrawlPlan(id)`, `stopCrawlPlan(id)`
- `listCrawlOperations({ planId?, status? })`, `getCrawlOperation(id)`, `listCrawlOperationObjects(id, options?)`, `confirmCrawlDeletions(id)`, `deleteCrawlOperation(id)`

Settings go under the type's name in camelCase. Secrets are write-only: `secretsSet` names the ones stored.

```js
const plan = await client.createCrawlPlan(subject.id, {
    name: 'HR policies',
    type: 'SharePoint',
    sharePoint: { tenantId, clientId, clientSecret, sites: ['https://contoso.sharepoint.com/sites/hr'] }
});
const test = await client.testCrawlPlan(plan.id);
if (test.success) await client.startCrawlPlan(plan.id);
```

### Jobs
- `listJobs(status?, options?)`, `getJob(id)`, `restartJob(id)`

### Model runners
- `listModelRunners(options?)`, `createModelRunner(runner)`, `getModelRunner(id)`, `updateModelRunner(id, runner)`, `deleteModelRunner(id)`

### Prompts
- `listPrompts(options?)`, `createPrompt(p)`, `getPrompt(id)`, `updatePrompt(id, p)`, `deletePrompt(id)`

### Subject prompts
- `listSubjectPrompts(subjectId)` — a subject's effective prompts, each with `key`, `name`, `effectiveContent`, `globalContent`, `overrideContent`, `source` (`"Global"` | `"SubjectOverride"`), and `mergeMode` (`"Append"` | `"Replace"`)
- `setSubjectPrompt(subjectId, key, { content, mergeMode? })` — set a per-subject override; `mergeMode` defaults to `'Append'`
- `deleteSubjectPrompt(subjectId, key)` — remove an override, reverting the key to the global prompt

### Ontologies
- `listOntologyTemplates()`, `listOntologies(options?)`, `createOntology({ name, description?, template?, copyFromVersionId? })`, `getOntology(id)`, `updateOntology(id, update)`, `deleteOntology(id)`
- `listOntologyVersions(id, options?)`, `createOntologyDraft(id, basedOnVersionId?)`, `proposeOntology(id, request)`
- `getOntologyVersion(versionId)`, `updateOntologyVersion(versionId, version)`, `deleteOntologyVersion(versionId)`, `approveOntologyVersion(versionId, changeSummary?)`, `retireOntologyVersion(versionId)`, `diffOntologyVersion(versionId, against?)`, `getOntologyDefinition(versionId)`
- `exportOntologyVersion(versionId, format?, baseIri?)` (Turtle text or parsed JSON-LD), `importTaxonomy(versionId, document, { format, mode })` (SKOS Turtle or JSON-LD)
- `getSubjectOntology(subjectId)`, `setSubjectOntology(subjectId, ontologyVersionId, retag?)`
- `listOntologyViolations(subjectId, { status, jobId, operationId })`, `releaseOntologyViolation(id)`, `dismissOntologyViolation(id)`
- `listOntologyOperations(subjectId)`, `startOntologyOperation(subjectId, { kind, sampleSize? })`, `getOntologyOperation(id)`
- `exportSubjectGraph(subjectId, format?, baseIri?)`, `clearClassificationCache(subjectId)`

```js
const { ontology, versions } = await client.createOntology({ name: 'Research', template: 'Default' });
const draft = await client.getOntologyVersion(versions[0].id);
draft.rules.push({ ruleType: 'EdgeEndpoints', edgeType: 'WORKS_FOR', fromNodeType: 'Person', toNodeType: 'Organization', action: 'Reverse' });
await client.updateOntologyVersion(draft.id, draft);
await client.approveOntologyVersion(draft.id, 'Initial version');
await client.setSubjectOntology(subjectId, draft.id);
```

### Settings (system-admin only)
- `getSettings()` — GET `/v1.0/settings`; secrets masked as `"********"`
- `updateSettings(settings)` — PUT `/v1.0/settings`; unchanged masked secrets are preserved

### Request history
- `listRequestHistory(filters?)`, `requestHistorySummary(params?)`, `getRequestHistory(id)`, `deleteRequestHistory(id)`, `deleteRequestHistoryBulk(filters?)`

### Knowledge graph
- `getNode(id)`, `getNeighbors(id)`, `getEdges(id)`

### Graph explorer
- `listSubjectGraphNodes(subjectId, { type?, q?, includeSystem?, skip?, maxResults? }?)`, `getSubjectGraphTypes(subjectId)`
- `getGraphSubgraph(id, { depth?, maxNodes?, maxEdges? }?)`, `findGraphPath(from, to, maxDepth = 4)`, `getGraphNodeProvenance(id)`

### Graph curation
- `createGraphNode({ subjectId, nodeType, name, canonicalName?, content?, labels?, tags?, reason? })`
- `updateGraphNode(id, { nodeType?, name?, canonicalName?, content?, labels?, tags?, reason? })`
- `deleteGraphNode(id, { suppress?, reason? }?)`
- `createGraphEdge({ fromNodeId, toNodeId, edgeType, confidence?, tags?, reason? })`, `updateGraphEdge(id, update)`, `deleteGraphEdge(id, { suppress?, reason? }?)`
- `listGraphEdits(subjectId, { entityId?, skip?, maxResults? }?)`, `getGraphEdit(id)`, `revertGraphEdit(id, reason?)`
- `listGraphSuppressions(subjectId, options?)`, `deleteGraphSuppression(id)`
- `mergeGraphNode(nodeId, intoNodeId, reason?)`

### Entity resolution
- `listEntityResolutions(subjectId, { decision?, skip?, maxResults? }?)` (`decision`: `Merged`, `Distinct`, or `Review`), `getEntityResolution(id)`
- `mergeEntityResolution(id, reason?)`, `markEntityResolutionDistinct(id, reason?)`

### Provenance
- `verifySubjectProvenance(subjectId, { skip?, maxResults? }?)`

### Search & ask
- `search(q, max = 20)`
- `query({ question, maxResults?, subjectId?, metadataFilter? })`
  - `subjectId` — optional; scopes retrieval to a single subject
  - `metadataFilter` — optional facet filter restricting retrieval to documents ingested with
    matching labels/tags, of shape `{ requiredLabels?, excludedLabels?, requiredTags?, excludedTags? }`.
    Each tag entry is `{ key, condition, value }` where `condition` is one of `Equals` (default),
    `NotEquals`, `Contains`, `StartsWith`, `EndsWith`, `GreaterThan`, `LessThan`, `IsNull`,
    `IsNotNull` (`value` is ignored for `IsNull`/`IsNotNull`). A chunk is eligible only when it
    carries every required label and satisfies every required tag condition, and no excluded label
    or tag condition matches. Merged with the subject's default filter — it narrows, never widens.

## Test harness

The harness runs a live smoke test against a server. It prints `PASS`/`FAIL`
per step and exits non-zero on failure. If the server is unreachable it prints
`SKIPPED` and exits 0.

```bash
npm test
# or
node test/harness.mjs [baseUrl] [email] [password]
```

Defaults: `http://127.0.0.1:8080`, `admin@pneuma`, `password`.

`npm test` first runs `test/upload.test.mjs`, which tests the upload and download helpers offline against a loopback
HTTP server (`npm run test:upload` runs it alone), then `test/graph.test.mjs`, which does the same for the graph
explorer, graph curation, provenance, audit verification, and health probe methods (`npm run test:graph`), and `test/crawl.test.mjs`
for the crawl plan methods (`npm run test:crawl`).

## License

MIT

### PolyPrompt cloud providers

Model endpoint `provider` also accepts `OllamaCloud` and `XAI` (PolyPrompt 3.4.0). Both require `apiKey` and support completion and embedding endpoints. Supply `endpoint: "https://ollama.com:443"` for Ollama Cloud (fixed by the server) or `endpoint: "https://api.x.ai"` for xAI. Supply `model` explicitly, including an embedding model available to your account. Use the existing model-runner create/update methods; request and response shapes are unchanged. xAI uses native Responses internally and does not store responses at the provider by default.
