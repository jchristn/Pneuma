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
item's `cTag`, which changes only with the content, so a rename or move updates the link without re-ingesting. Teams channel files live in SharePoint document libraries and come with no extra work; OneDrive is the
same API against a user's drive. The connectivity test reports each layer: token acquisition, Graph reachability, site
resolution, and drive read.

**Tests.** A loopback stub of the Graph endpoints (token, sites, drives, delta with `@odata.nextLink` and
`@odata.deltaLink`). Positive: first run, incremental delta, rename, delete. Negative: expired secret, throttling with
`Retry-After`, a site the app cannot read, and a delta token the server has expired (fall back to a full enumeration).

**As built (2026-12-16).** Refinements made while implementing:

- The authority and Graph base URLs are settings. Sites are resolved by address (`/sites/{hostname}:/{path}`) or ID, never
  by search, so `Sites.Selected` is enough; `Sites.Read.All` also works.
- Delta works only on a library's root, so folder scoping is applied by Pneuma. SharePoint's delta leaves out `cTag` and
  the parent path, so in-scope changed files are read once more for the cTag (a full listing reads them a folder at a
  time), and the folder tree is kept between runs to work out paths and to find the files under a renamed folder.
- Delta links and the folder tree live in `crawlplanstates` (migration 40) and are committed only when a run succeeds. A
  change to the plan's source settings or filter discards them.
- 410 Gone follows the `Location` Graph gives, else starts over, and reconciles the full listing with the plan's objects.
- Downloads use `@microsoft.graph.downloadUrl` without credentials; the address never appears in errors or logs.
- `CrawlRestClient` (`Crawling/Crawlers/Rest/`) holds bearer and basic credentials, paging, and `Retry-After` handling for
  C3 to reuse.

### C2. SQL database crawler with declarative graph mapping

**Why.** Much enterprise knowledge is already structured. Sending rows through an LLM as text is slow, costly, and
non-deterministic when the table already says which entity is which.

**Design.** A `Sql` crawl plan type for PostgreSQL, MySQL, SQL Server, and SQLite through the drivers Pneuma already
carries. Settings: the server, database, schema, and user with a write-only password (or a SQLite file), a query, a key column, and a version column (for example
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
meeting an extracted entity. Negative: bad connection settings, a query that fails, a key column missing from the result,
a mapping naming a type or edge outside the ontology, and duplicate keys.

**As built (2026-12-16).** Refinements made while implementing:

- A stored procedure or several statements run as written, and every run reads the whole result.
- A single SELECT runs as a subquery; Pneuma adds the watermark, the ordering on (version, key), and the row limit in each
  provider's dialect, with parameters. The watermark is kept in `crawlplanstates` and committed only when a run succeeds.
- Every run scans the keys, which finds deleted rows and also rows committed late with an old version value.
- PostgreSQL, MySQL, and SQLite use read-only transactions. SQL Server has none, so its transaction is always rolled back.
- The mapping is stored in `crawlsqlmappings`, `crawlsqlcolumns`, and `crawlsqledges` (migration 41), and is part of the
  plan's scope: changing it re-ingests every row.
- Mapped nodes carry their row keys as tags (`externalId.<space>:<key>`). The key finds the node first; entity resolution
  by name runs only when no node has the key, and never joins two nodes whose keys in one space differ. A relationship to
  a row not read yet makes a placeholder node that the row later fills in.
- Each mapped relationship has an assertion key, so a changed row replaces its own relationships instead of adding
  evidence to them. Deleting a row removes its facts; a node that something else supports stays.
- Mapping mode calls no model, so entity resolution's close calls go to the review queue instead of the judge.
- `keySpace` lets two plans say that their keys identify the same things.

### C3. Confluence, Jira, and ServiceNow crawlers

**Design.** Crawl plan types on the same framework as C1, using each product's REST API. Confluence and
Jira use an account email and API token; ServiceNow has no plain API token, so it uses basic authentication or OAuth
client credentials (all write-only). Incremental sync uses the last-modified query each API supports. Page and issue hierarchy becomes
`HAS_PART` edges, and authors become `CREATED_BY`.

**Tests.** Loopback stubs of each API. Positive: first run, incremental run, hierarchy edges, delete. Negative: bad
token, rate limiting, a space or project the token cannot read, and pagination edge cases.

**As built (2026-12-16).** Refinements made while implementing:

- A full listing runs first and then every `reconcileHours` (default 24; 0 for every run). It is how deletions are found.
  Runs in between read only changes and never delete.
- Confluence uses the v2 API: `sort=-modified-date`, stopping a little past the last change seen. The version token is the
  version number plus the parent, so a moved page is re-ingested and its graph relationship follows.
- Jira uses `/rest/api/3/search/jql`, because Atlassian removed `/search`. Issues are keyed on their immutable ID, not on
  the key, so a move between projects keeps the link. Query times are converted to the account's time zone.
- ServiceNow query times may be read as UTC or in the user's time zone, so runs look back 12 hours. Pages overlap, and
  a short page is not taken as the last one, because records the user cannot read are removed after a page is cut.
- `HAS_PART` and `CREATED_BY` are ordinary domain relationships: they go through the approved ontology's rules and entity
  resolution like extracted facts. Nodes are keyed on the application's IDs, so renames keep their nodes.
- A relationship between containers (space and folder, category and knowledge base) is asserted by every item below it. It is
  kept once and goes when the last of those items does.
- The project, parent, category, and author are not repeated in the ingested text. With a real model they came back as a
  second, sometimes reversed, set of relationships.

## Checklist

Tick an item when its server, dashboard, SDK, MCP, Postman, documentation, and test work are all done.

| Done | ID | Item |
|:---:|---|---|
| ☑ | C1 | SharePoint Online / M365 crawler |
| ☑ | C2 | SQL database crawler with declarative graph mapping |
| ☑ | C3 | Confluence, Jira, and ServiceNow crawlers |

## Progress log

- 2026-12-16: Plan created from the remaining crawler items of `archive/ENTERPRISE_IMPROVEMENTS.md`; E17 merged into C2.
- 2026-12-16: C1 done: SharePoint crawler, incremental crawl state (migration 40), shared REST client, all surfaces, and the `SharePointCrawler` suite (13 cases).
- 2026-12-16: C2 done: SQL crawler with Document and Mapping modes, mapping tables (migration 41), facts with record keys in the graph merge, a mapping editor in both dashboards, all other surfaces, and the `SqlCrawler` (9 cases), `SqlMapping` (7), and `SqlDialect` (5) suites, run on all four databases.
- 2026-12-16: C3 done: Confluence, Jira, and ServiceNow crawlers on the C1 REST client, relationships shared by several objects in the graph merge, all surfaces, and the `ConfluenceCrawler` (8 cases), `JiraCrawler` (7), and `ServiceNowCrawler` (7) suites.
- 2026-12-16: End-to-end check on a temporary Docker stack (Pneuma, LiteGraph, RecallDB, DocumentAtom, Less3, PostgreSQL, local models). SQL crawls ran against real PostgreSQL, MySQL, and SQL Server databases. Confluence, Jira, ServiceNow, and SharePoint ran against the test stand-ins, with Confluence and Jira traffic checked by Prism against Atlassian's published OpenAPI documents (no violations). Not yet run against the live cloud services. Fixed on the way: container and author lines removed from the ingested text, and the default collection size (768).
