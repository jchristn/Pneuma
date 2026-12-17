# Pneuma C# SDK

A hand-rolled C# client for the [Pneuma REST API](../../REST_API.md). It wraps `HttpClient` with typed
request/response models and one async method per documented endpoint. Non-2xx responses are surfaced as
a typed `PneumaException` carrying the HTTP status code and response body.

- Targets `net8.0` and `net10.0`
- Nullable reference types enabled
- JSON is camelCase; enums are serialized as strings
- Loopback base URLs are normalized to `127.0.0.1`

## Install

Add a project reference to `Pneuma.Sdk`:

```xml
<ItemGroup>
  <ProjectReference Include="path/to/sdk/csharp/src/Pneuma.Sdk/Pneuma.Sdk.csproj" />
</ItemGroup>
```

Or build the solution directly:

```bash
dotnet build sdk/csharp/src/Pneuma.Sdk.sln
```

## Construction

```csharp
using Pneuma.Sdk;

// Base URL only; localhost is rewritten to 127.0.0.1 automatically.
PneumaClient client = new PneumaClient("http://127.0.0.1:8080");

// Or supply a token you already have:
PneumaClient authed = new PneumaClient("http://127.0.0.1:8080", "your-bearer-token");
```

The constructor is `PneumaClient(string baseUrl, string? token = null)`. An overload accepting a
caller-supplied `HttpClient` is also available for connection pooling scenarios.

## Authentication

Call `LoginAsync` to exchange email/password for a session token. The returned token is stored on the
client and sent as `Authorization: Bearer <token>` on every subsequent request.

```csharp
using Pneuma.Sdk.Responses;

TokenResponse login = await client.LoginAsync("admin@pneuma", "password");
// client.Token is now populated. Optionally pass a tenantId:
// await client.LoginAsync(email, password, tenantId: "ten_...");

// Validate or revoke the session:
TokenResponse principal = await client.ValidateTokenAsync();
await client.LogoutAsync(); // clears client.Token
```

You may also assign `client.Token` directly, or clear it by setting it to `null`.

## Usage example

```csharp
using System;
using System.Collections.Generic;
using Pneuma.Sdk;
using Pneuma.Sdk.Enums;
using Pneuma.Sdk.Models;
using Pneuma.Sdk.Requests;
using Pneuma.Sdk.Responses;

using PneumaClient client = new PneumaClient("http://127.0.0.1:8080");

// Health does not require auth.
HealthResponse health = await client.GetHealthAsync();
Console.WriteLine($"Pneuma {health.Version} is {health.Status}");

// Authenticate.
await client.LoginAsync("admin@pneuma", "password");

// Create a subject archive.
Subject subject = await client.CreateSubjectAsync(new Subject
{
    DisplayName = "Nina Simone",
    Type = SubjectTypeEnum.Person,
    Description = "High priestess of soul."
});

// Pick ingestion endpoints (embedding + completion) to process the link.
IngestionEndpointsResponse endpoints = await client.ListIngestionEndpointsAsync();
string embeddingEndpointId = endpoints.Embedding[0].Id;
string completionEndpointId = endpoints.Completion[0].Id;

// Submit a content link; this enqueues an ingestion job.
SubjectLink link = await client.SubmitLinkAsync(subject.Id, new SubmitLinkRequest
{
    Url = "https://example.com/article",
    Title = "Overview article",
    EmbeddingEndpointId = embeddingEndpointId,
    CompletionEndpointId = completionEndpointId
});

// Or submit several URLs at once.
BulkSubmitLinkResponse bulk = await client.SubmitLinksAsync(subject.Id, new BulkSubmitLinkRequest
{
    Urls = new List<string> { "https://example.com/a", "https://example.com/b" },
    EmbeddingEndpointId = embeddingEndpointId,
    CompletionEndpointId = completionEndpointId
});
Console.WriteLine($"created {bulk.Created} links");

// Watch ingestion jobs. List calls return a paginated EnumerationResult<T>; records are in .Objects.
EnumerationResult<IngestionJob> jobs = await client.ListJobsAsync();
foreach (IngestionJob job in jobs.Objects)
    Console.WriteLine($"{job.Id}: {job.Status} @ {job.Stage}");

// Search and ask grounded questions.
SearchResponse hits = await client.SearchAsync("protest songs", max: 10);
QueryResponse answer = await client.QueryAsync("What themes recur across the catalog?");
Console.WriteLine(answer.Answer);
```

## Uploading files

`UploadFileAsync` sends a file as the body of `POST /v1.0/subjects/{id}/files`; the server stores the original and
queues its ingestion. Reusing `ExternalKey` replaces the earlier file. `DownloadLinkSourceAsync` returns the original.

```csharp
ContentSubmitResult uploaded = await client.UploadFileFromPathAsync(subject.Id, "reports/q3.pdf", new UploadFileOptions
{
    ExternalKey = "q3-report",
    Labels = new List<string> { "finance" },
    Tags = new Dictionary<string, string> { ["quarter"] = "Q3" }
});
Console.WriteLine($"{uploaded.Link!.FileName} -> job {uploaded.JobId} (replaced: {uploaded.Replaced})");

// From memory or any stream (ContentType defaults to application/octet-stream; the server infers it from the name).
// A non-seekable stream (for example a network stream) is sent chunked.
await client.UploadFileAsync(subject.Id, File.ReadAllBytes("notes.md"), "notes.md", new UploadFileOptions { ContentType = "text/markdown" });

UploadSettings limits = await client.GetUploadSettingsAsync();          // MaxUploadBytes, SupportedTypes
LinkSourceFile original = await client.DownloadLinkSourceAsync(uploaded.Link.Id); // Data, ContentType, FileName
```

A file over the server's limit throws `PneumaException` with status 413; a type the server cannot extract, 415.

## Labels, tags & metadata filters

When submitting a link you can attach operator-supplied `Labels` (a list of plain strings) and
`Tags` (a key/value map) via `SubmitLinkRequest` (or `BulkSubmitLinkRequest`, where they apply to
every URL in the batch). Both are optional. They ride along with every chunk the link produces, and
they round-trip on the returned `SubjectLink`, so retrieval can later be scoped to them.

```csharp
using System.Collections.Generic;
using Pneuma.Sdk.Enums;
using Pneuma.Sdk.Models;
using Pneuma.Sdk.Requests;

// Submit a link with labels and tags.
SubjectLink tagged = await client.SubmitLinkAsync(subject.Id, new SubmitLinkRequest
{
    Url = "https://example.com/1965-live-at-newport",
    Title = "Live at Newport (1965)",
    Labels = new List<string> { "live", "1965" },
    Tags = new Dictionary<string, string>
    {
        ["source"] = "official",
        ["rights"] = "cleared"
    }
});
```

On a grounded query you can pass a `SubjectId` to scope retrieval to one subject, and a
`MetadataFilter` (a `RetrievalFilter`) to restrict retrieval to documents ingested with matching
labels/tags. A `RetrievalFilter` has four optional parts: `RequiredLabels`, `ExcludedLabels`,
`RequiredTags`, and `ExcludedTags`. Each tag entry is a `RetrievalTagCondition` — a `Key`, a
`Condition` (`TagConditionEnum`: `Equals` (default), `NotEquals`, `Contains`, `StartsWith`,
`EndsWith`, `GreaterThan`, `LessThan`, `IsNull`, `IsNotNull`), and a `Value` (ignored for
`IsNull`/`IsNotNull`). A chunk is eligible only when it carries every required label and satisfies
every required tag condition, and none of the excluded labels or tag conditions match. The filter is
merged with the subject's default filter (union of required and excluded) — it narrows, never widens.

```csharp
QueryResponse scoped = await client.QueryAsync(new QueryRequest
{
    Question = "What themes recur across the live recordings?",
    MaxResults = 10,
    SubjectId = subject.Id,
    MetadataFilter = new RetrievalFilter
    {
        RequiredLabels = new List<string> { "live" },
        ExcludedLabels = new List<string> { "bootleg" },
        RequiredTags = new List<RetrievalTagCondition>
        {
            new RetrievalTagCondition { Key = "rights", Condition = TagConditionEnum.Equals, Value = "cleared" }
        }
    }
});
Console.WriteLine(scoped.Answer);
```

## Pagination

Every list (GET-all) call returns a paginated `EnumerationResult<T>` envelope rather than a bare list.
The records are in `.Objects`; `.TotalRecords`, `.RecordsRemaining`, and `.EndOfResults` describe the
full result set. Pass an optional `EnumerationQuery` to page and filter:

```csharp
using Pneuma.Sdk.Requests;
using Pneuma.Sdk.Responses;

EnumerationQuery query = new EnumerationQuery
{
    MaxResults = 50,   // clamped server-side to 1..1000 (default 100)
    Skip = 0,
    Order = "desc",    // "asc" or "desc" (default "desc")
    Search = "nina"    // optional substring filter
};

EnumerationResult<Subject> page = await client.ListSubjectsAsync(query);
Console.WriteLine($"{page.Objects.Count} of {page.TotalRecords}, endOfResults={page.EndOfResults}");
```

## Ontologies

Governed, versioned ontologies (see `docs/ONTOLOGY.md`): create one from a template, edit the draft, approve it (needs
Ontology Execute), and pin it to a subject.

```csharp
OntologyDetail created = await client.CreateOntologyAsync(new OntologyCreateRequest { Name = "Research", Template = "Default" });
OntologyVersion draft = await client.GetOntologyVersionAsync(created.Versions[0].Id);
draft.Rules.Add(new OntologyRule { RuleType = OntologyRuleTypeEnum.EdgeEndpoints, EdgeType = "WORKS_FOR", FromNodeType = "Person", ToNodeType = "Organization", Action = OntologyRuleActionEnum.Reverse });
draft = await client.UpdateOntologyVersionAsync(draft.Id, draft);          // draft.Problems lists what blocks approval
await client.ImportTaxonomyAsync(draft.Id, File.ReadAllText("taxonomy.ttl"));  // SKOS Turtle, merged by key
await client.ApproveOntologyVersionAsync(draft.Id, "Initial version");
await client.SetSubjectOntologyAsync(subjectId, draft.Id);                   // queues a Retag when the taxonomy changes

EnumerationResult<OntologyViolation> held = await client.ListOntologyViolationsAsync(subjectId, OntologyViolationStatusEnum.Quarantined);
OntologyOperation drift = await client.StartOntologyOperationAsync(subjectId, new OntologyOperationRequest { Kind = OntologyOperationKindEnum.DriftCheck, SampleSize = 10 });
string turtle = await client.ExportSubjectGraphAsync(subjectId, "turtle");
```

Other methods: `ListOntologyTemplatesAsync`, `ListOntologiesAsync`, `GetOntologyAsync`, `UpdateOntologyAsync`,
`DeleteOntologyAsync`, `ListOntologyVersionsAsync`, `CreateOntologyDraftAsync`, `ProposeOntologyAsync`,
`DeleteOntologyVersionAsync`, `RetireOntologyVersionAsync`, `DiffOntologyVersionAsync`, `GetOntologyDefinitionAsync`,
`ExportOntologyVersionAsync`, `GetSubjectOntologyAsync`, `ReleaseOntologyViolationAsync`,
`DismissOntologyViolationAsync`, `ListOntologyOperationsAsync`, `GetOntologyOperationAsync`, and
`ClearClassificationCacheAsync`. A failed call's `PneumaException.Error.Problems` lists every problem found.

## Graph curation

Search a subject's graph, fix a node with a reason, delete a duplicate with a suppression (so re-ingestion does not
bring it back), and undo an edit. Every change is recorded as a `GraphEdit`.

```csharp
EnumerationResult<GraphNode> nodes = await client.ListSubjectGraphNodesAsync(subjectId, type: "Person", q: "lovelace", query: new EnumerationQuery { MaxResults = 20 });
GraphNode node = nodes.Objects[0];

await client.UpdateGraphNodeAsync(node.Id, new GraphNodeUpdateRequest
{
    Name = "Ada Lovelace",
    CanonicalName = "ada lovelace",
    Reason = "Use the full name"
});

// Delete a duplicate and suppress it; returns the delete edit.
GraphNode duplicate = nodes.Objects[1];
GraphEdit deleted = await client.DeleteGraphNodeAsync(duplicate.Id, suppress: true, reason: "Duplicate of Ada Lovelace");

// Review recent edits and revert the last one (409 if already reverted or superseded).
EnumerationResult<GraphEdit> edits = await client.ListGraphEditsAsync(subjectId, query: new EnumerationQuery { MaxResults = 10 });
foreach (GraphEdit e in edits.Objects)
    Console.WriteLine(e.CreatedUtc + " " + e.Operation + " " + e.EntityKind + " " + e.EntityId + " " + e.Reason);
GraphEdit revert = await client.RevertGraphEditAsync(edits.Objects[0].Id, "Deleted the wrong node");

// Suppressions can be listed and lifted.
EnumerationResult<GraphSuppression> suppressions = await client.ListGraphSuppressionsAsync(subjectId);

// Merge a duplicate into the surviving node (edges, aliases and provenance move over); returns a Merge edit.
GraphEdit merge = await client.MergeGraphNodeAsync(duplicate.Id, node.Id, "Same person");
```

### Entity resolution review queue

Ingestion resolves candidate nodes against existing entities. Close matches it cannot decide on are queued with
decision `Review`; a curator merges them or marks them distinct.

```csharp
EnumerationResult<EntityResolution> queue = await client.ListEntityResolutionsAsync(subjectId, EntityResolutionDecisionEnum.Review, new EnumerationQuery { MaxResults = 20 });
foreach (EntityResolution r in queue.Objects)
    Console.WriteLine(r.CandidateName + " ~ " + r.MatchedNodeName + " (" + r.Score.ToString("0.00") + ", " + r.Method + ")");

EntityResolution merged = await client.MergeEntityResolutionAsync(queue.Objects[0].Id, "Same person");
EntityResolution distinct = await client.MarkEntityResolutionDistinctAsync(queue.Objects[1].Id, "Different people");
```

Other methods: `GetSubjectGraphTypesAsync`, `GetGraphSubgraphAsync`, `FindGraphPathAsync`, `CreateGraphNodeAsync`,
`CreateGraphEdgeAsync`, `UpdateGraphEdgeAsync`, `DeleteGraphEdgeAsync`, `GetGraphEditAsync`, and
`DeleteGraphSuppressionAsync`. `GetEntityResolutionAsync` reads one entity resolution.

## Provenance

```csharp
// Re-hash a page of the subject's ingested sources and compare with the recorded hashes.
ProvenanceVerifyResult result = await client.VerifySubjectProvenanceAsync(subjectId, skip: 0, maxResults: 50);
Console.WriteLine(result.Checked + " checked, " + result.Matched + " matched, " + result.Mismatched + " mismatched");
foreach (ProvenanceVerifyItem item in result.Results)
{
    if (item.Status != ProvenanceStatusEnum.Match)
        Console.WriteLine(item.Status + " " + item.SourceUrl + " recorded=" + item.RecordedSha256 + " actual=" + item.ActualSha256);
}

// Where did a node come from?
GraphNodeProvenance provenance = await client.GetGraphNodeProvenanceAsync(node.Id);

// Verify the tamper-evident audit chain (system administrator). AuditRecord carries Sequence, PreviousHash, Hash,
// and SealedUtc.
AuditVerifyResult audit = await client.VerifyAuditChainAsync();
if (!audit.Valid) Console.WriteLine("Broken at " + audit.BrokenAtSequence + ": " + audit.Reason);
```

Probes: `GetHealthLiveAsync` and `GetHealthReadyAsync`. A 503 from the readiness probe is returned (with
`StatusCode` 503 and a `Status` of `starting` or `unavailable`) rather than thrown.

## Settings (system admin)

Read and update the server settings object. Secret fields are masked with `********` on read; the
`Meta` describes sections and which secret fields exist.

```csharp
SettingsEnvelope current = await client.GetSettingsAsync();
// current.Settings is a JsonElement? with secrets masked; current.Meta describes the sections.

SettingsEnvelope result = await client.UpdateSettingsAsync(updatedSettingsObject);
if (result.RestartRequired) Console.WriteLine("A restart is required: " + result.Message);
```

## Error handling

Any non-2xx response throws `PneumaException`:

```csharp
try
{
    await client.GetSubjectAsync("sub_does_not_exist");
}
catch (PneumaException ex)
{
    Console.WriteLine($"HTTP {ex.StatusCode}: {ex.Error?.Message ?? ex.ResponseBody}");
}
```

## Surface coverage

The client exposes methods for: health; token validate/details/logout; tenants CRUD; users CRUD;
credentials create/list/get/delete; roles, permissions, assignments, and audit; subjects CRUD;
crawl plans and crawl operations for every source type (SharePoint Online, Confluence, Jira, ServiceNow, and SQL databases included);
content links (submit/list/get/delete) and ingestion jobs (list/detail/restart); model runners CRUD;
prompts CRUD; per-subject prompt overrides (list/set/delete); request history
(list/summary/get/delete/bulk-delete); knowledge-graph node/neighbors/edges; full-text search;
grounded query; ontologies (versions, approval, rules, taxonomy import, subject pinning, violations,
operations, and graph and ontology export); the graph explorer (node search, types, subgraph, path,
node provenance); graph curation (node and edge create/update/delete/merge, edits and revert, suppressions);
entity resolution (list/get, merge, mark distinct);
provenance and audit-chain verification; liveness and readiness probes; and server settings (get/update).

## Test harness

`src/Test.Automated` is a console app that runs a smoke test against a live server at
`http://127.0.0.1:8080` (logging in as `admin@pneuma` / `password`). It prints PASS/FAIL per step
and exits non-zero on failure. It first runs offline steps that check request building and response
deserialization (crawl plans, graph explorer, graph curation, entity resolution, provenance, audit verification, health probes) against an
in-memory HTTP handler. When the server is unreachable it prints SKIPPED for each live step and exits zero
(unless an offline step failed), so it is safe to run in environments without a server.

```bash
dotnet run --project sdk/csharp/src/Test.Automated
```

### PolyPrompt cloud providers

Model endpoint `provider` also accepts `OllamaCloud` and `XAI` (PolyPrompt 3.4.0). Both require `apiKey` and support completion and embedding endpoints. Supply `endpoint: "https://ollama.com:443"` for Ollama Cloud (fixed by the server) or `endpoint: "https://api.x.ai"` for xAI. Supply `model` explicitly, including an embedding model available to your account. Use the existing model-runner create/update methods; request and response shapes are unchanged. xAI uses native Responses internally and does not store responses at the provider by default.
