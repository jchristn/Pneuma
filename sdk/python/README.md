# Pneuma Python SDK

A lightweight Python client for the [Pneuma REST API](../../REST_API.md). It wraps
every documented endpoint with a small, predictable method surface: calls return
parsed JSON (a `dict` or `list`), or `None` for `204 No Content`, and raise
`PneumaError` on any non-2xx response.

## Requirements

- Python >= 3.9
- [`requests`](https://pypi.org/project/requests/) (installed automatically)

## Installation

From this directory (`sdk/python`):

```bash
pip install .
```

Or for development (editable install):

```bash
pip install -e .
```

You can also just add the `pneuma_sdk` package directory to your `PYTHONPATH`; the
only runtime dependency is `requests`.

## Usage

```python
from pneuma_sdk import PneumaClient, PneumaError

# Loopback base URLs are normalized to 127.0.0.1 automatically.
client = PneumaClient("http://127.0.0.1:8080")

# Authenticate. The session token is stored on the client and sent as
# `Authorization: Bearer <token>` for subsequent calls.
client.login("admin@pneuma", "password")

# System
print(client.health())

# Subjects + ingestion
subject = client.create_subject({
    "displayName": "Some Person",
    "type": "Person",
    "description": "An example subject.",
})
subject_id = subject["id"]

# Pick ingestion endpoints (embedding + completion) to process the link.
endpoints = client.list_ingestion_endpoints()
embedding_endpoint_id = endpoints["embedding"][0]["id"]
completion_endpoint_id = endpoints["completion"][0]["id"]

client.submit_link(
    subject_id,
    url="https://example.com/article",
    title="Overview article",
    # Optional operator-supplied metadata that rides along with every chunk.
    labels=["live", "1965"],
    tags={"source": "official", "rights": "cleared"},
    embedding_endpoint_id=embedding_endpoint_id,
    completion_endpoint_id=completion_endpoint_id,
)

# Or submit several URLs at once.
bulk = client.submit_links(
    subject_id,
    urls=["https://example.com/a", "https://example.com/b"],
    embedding_endpoint_id=embedding_endpoint_id,
    completion_endpoint_id=completion_endpoint_id,
)
print(f"created {bulk['created']} links")

# List (GET-all) endpoints return a paginated envelope; records are under
# the "objects" key.
jobs = client.list_jobs(status="Queued")
for job in jobs["objects"]:
    print(job)

# Search & ask
print(client.search("guitar solo", max=10))
print(client.query("What genres does this subject work in?", max_results=5))

# Grounded ask scoped to one subject and filtered by ingestion labels/tags.
print(client.query(
    "What themes recur across the live recordings?",
    max_results=10,
    subject_id=subject_id,
    metadata_filter={
        "requiredLabels": ["live"],
        "excludedLabels": ["bootleg"],
        "requiredTags": [{"key": "rights", "condition": "Equals", "value": "cleared"}],
    },
))

client.close()
```

### Pagination

Every list (GET-all) method returns an `EnumerationResult` envelope rather than a
bare list:

```python
{
    "success": True,
    "maxResults": 100,
    "skip": 0,
    "totalRecords": 42,
    "recordsRemaining": 0,
    "endOfResults": True,
    "objects": [ ... ],  # the actual records
}
```

Read records from `result["objects"]` and use the metadata to page. Each list
method accepts optional `max_results`, `skip`, `order` (`"asc"`/`"desc"`), and
`search` keyword arguments (mapped to the server's `maxResults`, `skip`, `order`,
and `search` query params):

```python
page = client.list_subjects(max_results=25, skip=0, order="asc", search="jazz")
subjects = page["objects"]
while not page["endOfResults"]:
    page = client.list_subjects(max_results=25, skip=page["skip"] + page["maxResults"])
    subjects.extend(page["objects"])
```

### Settings (system admin)

```python
current = client.get_settings()
print(current["settings"])   # secrets masked as "********"
print(current["meta"])       # sections, secretFields, secretMask

# Submitting a secret still equal to "********" preserves the stored value.
settings = current["settings"]
settings["somePlainOption"] = "new-value"
result = client.update_settings(settings)
print(result["restartRequired"], result["message"])
```

### Graph curation

Search a subject's graph, fix a node with a reason, delete a duplicate with a
suppression (so re-ingestion does not bring it back), and undo an edit. Every
change is recorded as a graph edit.

```python
nodes = client.list_subject_graph_nodes(subject_id, type="Person", q="lovelace", max_results=20)
node = nodes["objects"][0]

client.update_graph_node(node["id"], name="Ada Lovelace", canonical_name="ada lovelace",
                         reason="Use the full name")

# Delete a duplicate and suppress it; returns the delete edit.
duplicate = nodes["objects"][1]
edit = client.delete_graph_node(duplicate["id"], suppress=True, reason="Duplicate of Ada Lovelace")

# Review recent edits and revert the last one (409 if already reverted or superseded).
edits = client.list_graph_edits(subject_id, max_results=10)
for e in edits["objects"]:
    print(e["createdUtc"], e["operation"], e["entityKind"], e["entityId"], e["reason"])
client.revert_graph_edit(edits["objects"][0]["id"], reason="Deleted the wrong node")

# Suppressions can be listed and lifted.
for s in client.list_graph_suppressions(subject_id)["objects"]:
    print(s["entityKind"], s["nodeType"], s["canonicalName"])

# Merge a duplicate into the surviving node (edges, aliases and provenance move over); returns a "Merge" edit.
client.merge_graph_node(duplicate["id"], node["id"], reason="Same person")
```

### Entity resolution review queue

Ingestion resolves candidate nodes against existing entities. Close matches it
cannot decide on are queued with decision `Review`; a curator merges them or
marks them distinct.

```python
queue = client.list_entity_resolutions(subject_id, decision="Review", max_results=20)
for r in queue["objects"]:
    print(r["candidateName"], "~", r["matchedNodeName"], r["score"], r["method"])

client.merge_entity_resolution(queue["objects"][0]["id"], reason="Same person")
client.mark_entity_resolution_distinct(queue["objects"][1]["id"], reason="Different people")
```

### Provenance

```python
# Re-hash a page of the subject's ingested sources and compare with the recorded hashes.
result = client.verify_subject_provenance(subject_id, skip=0, max_results=50)
print(result["checked"], result["matched"], result["mismatched"], result["missing"])
for item in result["results"]:
    if item["status"] != "Match":
        print(item["status"], item["sourceUrl"], item["recordedSha256"], item["actualSha256"])

# Where did a node come from?
provenance = client.get_graph_node_provenance(node["id"])

# Verify the tamper-evident audit chain (system administrator).
audit = client.verify_audit_chain()
print(audit["valid"], audit["checked"], audit["anchorHash"], audit["unsealedCount"])
if not audit["valid"]:
    print("broken at", audit["brokenAtSequence"], audit["reason"])
```

### Error handling

```python
try:
    client.get_subject("does-not-exist")
except PneumaError as err:
    print(err.status)  # e.g. 404
    print(err.body)    # parsed { error, message, context } payload
```

### Constructing with an existing token

```python
client = PneumaClient("http://127.0.0.1:8080", token="an-existing-session-token")
print(client.validate_token())
```

## Method reference

Grouped by API area (all mirror `REST_API.md`). List (GET-all) methods return a
paginated envelope (read `["objects"]`) and accept optional
`max_results`, `skip`, `order`, `search` keyword arguments (omitted below for
brevity):

- **System**: `health()`, `health_live()`, `health_ready()` (a 503 returns its
  `{status, reason}` body instead of raising)
- **Tokens**: `login(email, password, tenant_id=None)`, `validate_token()`,
  `token_details()`, `logout()`
- **Tenants**: `list_tenants()`, `create_tenant(tenant)`, `get_tenant(id)`,
  `update_tenant(id, tenant)`, `delete_tenant(id)`
- **Users**: `list_users(tenant_id=None)`, `create_user(user)`, `get_user(id)`,
  `update_user(id, user)`, `delete_user(id)`
- **Credentials**: `create_credential(credential)`, `list_credentials()`,
  `get_credential(id)`, `delete_credential(id)`
- **RBAC**: `list_roles()`/`create_role()`/`get_role()`/`update_role()`/`delete_role()`,
  the same set for `*_permission`, plus `list_assignments(user_id)`,
  `create_assignment(assignment)`, `delete_assignment(id)`,
  `list_audit(tenant_id=None)` (records carry `sequence`, `previousHash`, `hash`,
  `sealedUtc`), and `verify_audit_chain(from_sequence=None, max_records=None)`
- **Subjects**: `list_subjects()`, `create_subject(subject)`, `get_subject(id)`,
  `update_subject(id, subject)`, `delete_subject(id)`
- **Links & ingestion**: `submit_link(subject_id, url, title=None, labels=None,
  tags=None, embedding_endpoint_id=None, completion_endpoint_id=None)`,
  `submit_links(subject_id, urls, labels=None, tags=None,
  embedding_endpoint_id=None, completion_endpoint_id=None)`,
  `list_ingestion_endpoints()`, `list_subject_links(subject_id)`,
  `list_links()`, `get_link(id)`, `delete_link(id)`
- **File upload**: `upload_file(subject_id, file, filename=None, content_type=None,
  title=None, external_key=None, labels=None, tags=None)` sends one file
  (`POST /v1.0/subjects/{id}/files`); `file` is a path, bytes, a binary file
  object, or an iterable of byte chunks (streamed chunked), and the content type
  is guessed from the name. Reusing `external_key`
  replaces the earlier file. `get_upload_settings()` returns the size limit and
  supported types; `download_link_source(link_id, dest=None)` returns
  `{data, contentType, fileName, path}` and can save the original to disk.

  ```python
  result = client.upload_file(subject["id"], "reports/q3.pdf", labels=["finance"])
  print(result["link"]["fileName"], result["jobId"])
  ```
  - `labels` — optional list of plain strings attached to every chunk the link
    produces (for `submit_links`, applied to every URL in the batch)
  - `tags` — optional `{key: value}` dict attached to every chunk (for
    `submit_links`, applied to every URL); both round-trip on the returned link
    and can later scope retrieval (see `query`)
- **Jobs**: `list_jobs(status=None)`, `get_job(id)`, `restart_job(id)`
- **Model runners**: `list_model_runners()`, `create_model_runner(runner)`,
  `get_model_runner(id)`, `update_model_runner(id, runner)`,
  `delete_model_runner(id)`
- **Crawl plans** (see `docs/CRAWLING.md`): `list_crawl_plan_types()`,
  `create_crawl_plan(subject_id, plan)`, `list_crawl_plans(subject_id=None)`,
  `get_crawl_plan(id)`, `update_crawl_plan(id, plan)`,
  `delete_crawl_plan(id, delete_links=False)`,
  `test_crawl_plan_draft(plan, from_plan_id=None)`, `test_crawl_plan(id)`,
  `preview_crawl_plan(id)`, `start_crawl_plan(id)`, `stop_crawl_plan(id)`,
  `list_crawl_operations(plan_id=None, status=None)`, `get_crawl_operation(id)`,
  `list_crawl_operation_objects(id)`, `confirm_crawl_deletions(id)`,
  `delete_crawl_operation(id)`. A plan's settings go under its type's name in
  camelCase: `{"name": "HR", "type": "SharePoint", "sharePoint": {"tenantId":
  ..., "clientId": ..., "clientSecret": ..., "sites": [...]}}`. Secrets are
  write-only; `secretsSet` names the ones stored
- **Prompts**: `list_prompts()`, `create_prompt(prompt)`, `get_prompt(id)`,
  `update_prompt(id, prompt)`, `delete_prompt(id)`
- **Subject prompts**: `list_subject_prompts(subject_id)`,
  `set_subject_prompt(subject_id, key, content, merge_mode="Append")`,
  `delete_subject_prompt(subject_id, key)` — list a subject's effective prompts
  (each with `key`, `name`, `effectiveContent`, `globalContent`,
  `overrideContent`, `source`, `mergeMode`), set a per-subject override
  (`merge_mode` is `"Append"` or `"Replace"`), or remove an override to revert
  to the global prompt
- **Ontologies** (see `docs/ONTOLOGY.md`): `list_ontology_templates()`,
  `list_ontologies()`, `create_ontology(name, description=None, template=None,
  copy_from_version_id=None)`, `get_ontology(id)`, `update_ontology(id, name,
  description)`, `delete_ontology(id)`, `list_ontology_versions(id)`,
  `create_ontology_draft(id, based_on_version_id=None)`,
  `propose_ontology(id, request)`, `get_ontology_version(id)`,
  `update_ontology_version(id, version)`, `delete_ontology_version(id)`,
  `approve_ontology_version(id, change_summary=None)`,
  `retire_ontology_version(id)`, `diff_ontology_version(id, against=None)`,
  `get_ontology_definition(id)`, `export_ontology_version(id, fmt="turtle")`,
  `import_taxonomy(id, document, fmt="turtle", mode="merge")`,
  `get_subject_ontology(subject_id)`, `set_subject_ontology(subject_id,
  ontology_version_id, retag=True)`, `list_ontology_violations(subject_id,
  status=None)`, `release_ontology_violation(id)`,
  `dismiss_ontology_violation(id)`, `list_ontology_operations(subject_id)`,
  `start_ontology_operation(subject_id, kind, sample_size=None)`,
  `get_ontology_operation(id)`, `export_subject_graph(subject_id, fmt="json")`,
  `clear_classification_cache(subject_id)`
- **Settings**: `get_settings()`, `update_settings(settings)`
- **Request history**: `list_request_history(**filters)`,
  `request_history_summary(**filters)`, `get_request_history(id)`,
  `delete_request_history(id)`
- **Knowledge graph**: `get_node(id)`, `get_neighbors(id)`, `get_edges(id)`
- **Graph explorer**: `list_subject_graph_nodes(subject_id, type=None, q=None,
  include_system=False)`, `get_subject_graph_types(subject_id)`,
  `get_graph_subgraph(node_id, depth=1, max_nodes=100, max_edges=300)`,
  `find_graph_path(from_node_id, to_node_id, max_depth=4)`,
  `get_graph_node_provenance(node_id)`
- **Graph curation**: `create_graph_node(subject_id, node_type, name,
  canonical_name=None, content=None, labels=None, tags=None, reason=None)`,
  `update_graph_node(node_id, ...)`, `delete_graph_node(node_id, suppress=False,
  reason=None)`, `create_graph_edge(from_node_id, to_node_id, edge_type,
  confidence=None, tags=None, reason=None)`, `update_graph_edge(edge_id, ...)`,
  `delete_graph_edge(edge_id, suppress=False, reason=None)`,
  `list_graph_edits(subject_id, entity_id=None)`, `get_graph_edit(id)`,
  `revert_graph_edit(id, reason=None)`, `list_graph_suppressions(subject_id)`,
  `delete_graph_suppression(id)`, `merge_graph_node(node_id, into_node_id,
  reason=None)`
- **Entity resolution**: `list_entity_resolutions(subject_id, decision=None,
  skip=None, max_results=None)` (`decision` is `"Merged"`, `"Distinct"`, or
  `"Review"`), `get_entity_resolution(id)`, `merge_entity_resolution(id,
  reason=None)`, `mark_entity_resolution_distinct(id, reason=None)`
- **Provenance**: `verify_subject_provenance(subject_id, skip=0, max_results=50)`
- **Search & ask**: `search(q, max=20)`, `query(question, max_results=8,
  subject_id=None, metadata_filter=None)`
  - `subject_id` — optional; scopes retrieval to a single subject
  - `metadata_filter` — optional facet filter of the shape
    `{"requiredLabels": [...], "excludedLabels": [...], "requiredTags":
    [{"key", "condition", "value"}], "excludedTags": [...]}` restricting
    retrieval to documents ingested with matching labels/tags. `condition` is
    one of `Equals` (default), `NotEquals`, `Contains`, `StartsWith`,
    `EndsWith`, `GreaterThan`, `LessThan`, `IsNull`, `IsNotNull` (`value` is
    ignored for `IsNull`/`IsNotNull`). Merged with the subject's default
    filter — it narrows, never widens.

## Test harness

`tests/test_harness.py` runs a small end-to-end smoke test (health, login,
listings, create subject, submit link, list jobs). It prints `PASS`/`FAIL` per
step, exits non-zero on failure, and exits `0` (SKIP) if the server is
unreachable.

Run directly:

```bash
python tests/test_harness.py                     # defaults to http://127.0.0.1:8080
python tests/test_harness.py http://127.0.0.1:8080
```

Or under pytest:

```bash
pytest tests/test_harness.py
```

`tests/test_upload.py` tests the upload and download helpers offline against a loopback HTTP
server (no Pneuma server needed): `python tests/test_upload.py` or `pytest tests/test_upload.py`.
`tests/test_graph.py` does the same for the graph explorer, graph curation, provenance, audit
verification, and health probe methods, and `tests/test_crawl.py` for the crawl plan methods.

Environment overrides: `PNEUMA_BASE_URL`, `PNEUMA_ADMIN_EMAIL`, `PNEUMA_ADMIN_PASSWORD`.

### PolyPrompt cloud providers

Model endpoint `provider` also accepts `OllamaCloud` and `XAI` (PolyPrompt 3.4.0). Both require `apiKey` and support completion and embedding endpoints. Supply `endpoint: "https://ollama.com:443"` for Ollama Cloud (fixed by the server) or `endpoint: "https://api.x.ai"` for xAI. Supply `model` explicitly, including an embedding model available to your account. Use the existing model-runner create/update methods; request and response shapes are unchanged. xAI uses native Responses internally and does not store responses at the provider by default.
