# New crawlers plan

Source plan: `archive/ENTERPRISE_IMPROVEMENTS.md`, items E1, E10 (with E17 merged into it), and E12. Those items also
carry `archive/INGESTION_IMPROVEMENTS.md` IDs ING-A13, ING-A19, and ING-A15; tick them there too when done.
Conventions: `CLAUDE.md`.

## Why

The market scan behind `archive/ENTERPRISE_IMPROVEMENTS.md` scored Pneuma 3.0 on connectivity. It counts storage
crawlers (web, SMB, NFS, S3, and since then sitemaps, GitHub, Azure Blob, Google Cloud Storage, and server-local
folders; see `docs/CRAWLING.md`) but not application connectors. Enterprise content lives in M365, in databases, and
in Atlassian and ServiceNow. These three items close that gap.

## Conventions every item follows

- The existing crawl plan framework (`docs/CRAWLING.md`, `archive/ADDING_CRAWLERS.md`): a new crawl plan type, its
  settings, a connectivity test that reports each layer, incremental runs keyed on a version token, and deletes
  propagated to the subject.
- `CLAUDE.md` code style. Tenant-scoped entities in all four database providers with versioned migrations, write-only
  encrypted secrets, and OpenAPI-described routes.
- Surface parity: admin and subject dashboards, all three SDKs, MCP, Postman, docs, and Touchstone tests with positive
  and negative cases against loopback stubs (never a real tenant or service).
- Source permissions are not carried into the graph. The graph is its own data asset; access is governed by Pneuma's
  tenants, subjects, and RBAC.
- Extracted entities go through entity resolution (`docs/ENTITY_RESOLUTION.md`) like any other ingested content.

## Items

| Order | ID | Item | Simplicity | Value | Also |
|---:|---|---|:---:|:---:|---|
| 1 | C1 | SharePoint Online / M365 crawler | 6 | 10 | E1, ING-A13 |
| 2 | C2 | SQL database crawler with declarative graph mapping | 5 | 8 | E10 + E17, ING-A19 |
| 3 | C3 | Confluence, Jira, and ServiceNow crawlers | 6 | 7 | E12, ING-A15 |

### C1. SharePoint Online / M365 crawler

**Why.** SharePoint is the conspicuous gap the scan names, given the size of enterprise M365 estates. Only Graphwise and
Squirro among the tier-2 vendors ship a credible first-party M365 crawler.

**Design.** A `SharePoint` crawl plan type. It authenticates with an Entra ID app registration (client credentials; the
secret or certificate is write-only). It enumerates sites, drives, and folders through Microsoft Graph, and uses
`driveItem` delta queries so each run fetches only changes since the last delta token. The version token is the
item's `eTag`. Teams channel files live in SharePoint document libraries and come with no extra work; OneDrive is the
same API against a user's drive. The connectivity test reports each layer: token acquisition, Graph reachability, site
resolution, and drive read.

**Tests.** A loopback stub of the Graph endpoints (token, sites, drives, delta with `@odata.nextLink` and
`@odata.deltaLink`). Positive: first run, incremental delta, rename, delete. Negative: expired secret, throttling with
`Retry-After`, a site the app cannot read, and a delta token the server has expired (fall back to a full enumeration).

### C2. SQL database crawler with declarative graph mapping

**Why.** Much enterprise knowledge is already structured. Sending rows through an LLM as text is slow, costly, and
non-deterministic when the table already says which entity is which.

**Design.** A `Sql` crawl plan type for PostgreSQL, MySQL, SQL Server, and SQLite through the drivers Pneuma already
carries. Settings: a connection string (write-only), a query, a key column, and a version column (for example
`updated_at`) for incremental runs. Each plan chooses one of two modes:

- **Document mode.** A row-to-document template turns each row into text that goes through the normal pipeline
  (classification, entity resolution, graph merge, chunking, embedding).
- **Mapping mode** (formerly E17). An R2RML-style mapping from columns to node types, properties, and edges, checked
  against the subject's approved ontology. For example, rows of `employees` become `Person` nodes, and `dept_id`
  becomes `AFFILIATED_WITH` to an `Organization`. No LLM is called, so structured data enters the graph
  deterministically. Mapped entities still go through entity resolution so they meet the same entities extracted from
  documents, and dated columns can fill `validFrom`/`validTo`. Optionally, chosen text columns are also chunked and
  embedded for search.

A deleted or vanished row removes what that row contributed, as a deleted file does today.

**Tests.** SQLite fixtures in-process, plus the shared provider contract where it applies. Positive: first run,
incremental run on the version column, delete, a mapping producing nodes and edges, mapping plus entity resolution
meeting an extracted entity. Negative: bad connection string, a query that fails, a key column missing from the result,
a mapping naming a type or edge outside the ontology, and duplicate keys.

### C3. Confluence, Jira, and ServiceNow crawlers

**Design.** Crawl plan types on the same framework as C1, using each product's REST API with an API token
(write-only). Incremental sync uses the last-modified query each API supports. Page and issue hierarchy becomes
`HAS_PART` edges, and authors become `CREATED_BY`.

**Tests.** Loopback stubs of each API. Positive: first run, incremental run, hierarchy edges, delete. Negative: bad
token, rate limiting, a space or project the token cannot read, and pagination edge cases.

## Checklist

Tick an item when its server, dashboard, SDK, MCP, Postman, documentation, and test work are all done.

| Done | ID | Item |
|:---:|---|---|
| ☐ | C1 | SharePoint Online / M365 crawler |
| ☐ | C2 | SQL database crawler with declarative graph mapping |
| ☐ | C3 | Confluence, Jira, and ServiceNow crawlers |

## Progress log

- 2026-12-16: Plan created from the remaining crawler items of `archive/ENTERPRISE_IMPROVEMENTS.md`; E17 merged into C2.
