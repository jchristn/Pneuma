# Crawling

A **crawl plan** keeps a subject in sync with a source: a web site, a sitemap, a GitHub repository, SharePoint Online document libraries, Confluence spaces, Jira projects, ServiceNow tables, an S3, Azure Blob, or Google Cloud Storage bucket, a CIFS or NFS share, a server folder, or the rows of a SQL query.
Each run of a plan is a **crawl operation**. An operation lists the source, compares the listing with what the plan
saw before, and ingests what is new or changed. It can also delete what disappeared, but only when you turn that
on. Every object a plan has seen is a **crawl object**, linked to the subject link that holds its content. Crawled
content is ingested like any other link, so search, chat, the graph, and link deletion work the same way.

## Concepts

| Term | What it is |
|------|------------|
| Crawl plan (`cpl_`) | The source, its settings, a filter, a schedule, and what to do with added, changed, and removed objects. |
| Crawl operation (`cop_`) | One run: when it ran, what triggered it, counts per action, and how it ended. |
| Crawl object (`cob_`) | One object the plan tracks: its key, version token, link, and status (Active, Missing, Failed, Excluded). |
| Operation object (`coo_`) | What one operation did with one object, and (once its job finishes) whether it succeeded. |

Crawled links have `sourceKind: Crawl`, the plan's id in `crawlPlanId`, and an `externalKey` of the form
`crawl:{planId}:{key}`. Content pushed with the same key is refused (409), so a push cannot overwrite a crawled link.

## Plan types

`GET /v1.0/crawl-plan-types` lists the types this server supports, each with its settings schema. The dashboards
build their forms from this schema. A type is only listed once its crawler is available.

| Type | Settings property | Change detection |
|------|-------------------|------------------|
| Web | `web` | ETag or Last-Modified of each page; pages without either are re-ingested and skipped by content hash. |
| Sitemap | `sitemap` | `lastmod` of each URL (when `useLastModified` is on). |
| S3 | `s3` | Object ETag. |
| Cifs | `cifs` | Size and last-write time (SMB 2 or 3, via Blobject.CIFS). |
| Nfs | `nfs` | Size and modification time (NFSv3, via Blobject.NFS). |
| GitHub | `gitHub` | None: GitHubCrawler reports no file SHAs, so each run re-reads every file and unchanged content ends early by content hash. |
| AzureBlob | `azureBlob` | Blob ETag. |
| GoogleCloud | `googleCloud` | Object ETag. |
| LocalFolder | `localFolder` | Size and modification time. Only offered when an administrator allows folders (see below). |
| SharePoint | `sharePoint` | Item `cTag`, read from Microsoft Graph delta queries, so later runs read only changes. |
| Sql | `sql` | The version column, or a hash of the row when there is none. Keys are compared on every run to find deleted rows. |
| Confluence | `confluence` | Page version number and parent. A periodic full listing finds deletions. |
| Jira | `jira` | The issue's `updated` time. A periodic full listing finds deletions. |
| ServiceNow | `serviceNow` | `sys_updated_on` and `sys_mod_count`. A periodic full listing finds deletions. |

## Connectors

### Web

Crawls a site with CrawlSharp from one or more `startUrls`:

- **Scope.** `scope` is `SameHost` (default), `SameRootDomain`, or `ChildPaths`. `maxDepth` (1 to 20) and `maxPages`
  (1 to 100000) bound the crawl. `followLinks` off crawls only the start URLs and, with `useSitemap`, the site's
  sitemap.
- **Politeness.** `respectRobotsTxt` is on by default. Turning it off requires a system or tenant administrator
  (403 otherwise) and is audited. `crawlDelayMs` is the pause between requests (default 500), and
  `maxParallelRequests` defaults to 4. `renderJavaScript` uses the headless browser.
- **Authentication.** `authentication` is `None`, `Basic` (`username`, `password`), `Bearer` (`bearerToken`), or
  `ApiKey` (`apiKeyHeader`, `apiKey`).
- **Keys.** Keys are normalized URLs: lower-case scheme and host, no fragment, no default port. Query parameters named
  in `dropQueryParameters` are removed (default `utm_*`, `fbclid`, `gclid`), so one page is not crawled twice.
- **Versions.** A page's version is the SHA-256 of its content (or its ETag or Last-Modified), so a page is
  re-ingested only when its content changes.
- **Safety.** Every start URL and discovered page must pass `Ingestion.FetchSafety`. A private address is refused
  unless its host is in `AllowedPrivateHosts`. Content is re-read for ingestion through the same policy with the
  plan's authentication.
- **Error pages and redirects.** Pages that return errors are not listed. Redirects are followed (at most 10 hops),
  and a redirected page is listed once, at the address its content came from; a redirect loop ends without looping.
- **Credential scope.** Credentials are sent only to the start URLs' origins, never to other sites a crawl links to.

### Sitemap

Reads `sitemapUrls`:

- **What it reads.** Plain or gzipped `urlset` sitemaps and `sitemapindex` files, nested up to 3 deep and at most
  1000 files per run. A `robots.txt` URL is read for its `Sitemap:` lines.
- **Versions.** With `useLastModified` (default), each URL's `lastmod` is its version; without it, every URL is
  re-read and unchanged content completes early by content hash.
- **Limits and safety.** `maxUrls` (default 10000) caps a run. URLs on a host other than the sitemap's are ignored, as
  the sitemap protocol requires. DTDs are refused. Every fetch passes the fetch-safety policy.

### S3

Crawls a bucket on Amazon S3 or an S3-compatible store (for example Less3 or MinIO):

- **Connection.** `endpoint` is empty for AWS, or a host and port or URL for a compatible store. It uses path-style
  requests with `useSsl`. `region` and `bucket` are required.
- **What it lists.** Objects under `prefix`; `includeSubfolders` off skips keys under deeper prefixes.
- **Credentials.** `accessKey` and `secretKey` (secret) are required, and a plan without them is refused when it is
  saved (400). For a bucket that allows anonymous reads, turn on `publicBucket` (default false); then no credentials are
  sent.
- **Versions.** An object's version is its ETag. Objects larger than `Ingestion.FetchSafety.MaxDownloadBytes` fail with
  category `TooLarge`.

### CIFS (SMB)

Crawls a Windows or Samba share over SMB 2 or 3 with Blobject.CIFS (built on OpenCIFS):

- **Connection.** `host`, `port` (default 445), and `share`. `path` limits the crawl to a folder, and
  `includeSubfolders` off lists only that folder.
- **Credentials.** `domain` (the account's domain or workgroup; some servers refuse a sign-in without it),
  `username`, and `password` (secret).
- **Versions.** A file's version is its size and last-write time.
- **Skipped files.** System and temporary files (Thumbs.db, desktop.ini, .DS_Store, `~$` lock files, `._` files,
  `.tmp`) and hidden or system folders (`.` folders, `$RECYCLE.BIN`, System Volume Information) are skipped.
- **Containers.** When Pneuma runs in a container, a `host` of `localhost` or `127.0.0.1` means the host machine
  (`host.docker.internal`).

### NFS

Crawls an NFSv3 export with Blobject.NFS (built on OpenNFS) using AUTH_SYS:

- **Connection.** `host`, `port` (default 2049), `mountPort` (default 20048, the usual fixed mountd port on Linux; 0 asks the server's portmapper on port 111),
  `export`, `path`, and `includeSubfolders`.
- **Identity.** `userId` and `groupId` are presented to the server.
- **Versions and skipped files.** The same rules as CIFS, including the container host mapping.
- **Version support.** Only NFSv3 is supported today.

### GitHub

Crawls the default branch of a github.com repository with GitHubCrawler (the GitHub contents API):

- **Settings.** `repositoryUrl` (`https://github.com/owner/repo`, with or without `.git`, or
  `git@github.com:owner/repo.git`), an optional `path` folder, and an optional `token` (secret). A token is needed for
  a private repository and raises the rate limit from 60 to 5000 requests an hour.
- **Links.** Each file's key is its raw download URL. The link points at the file on GitHub
  (`https://github.com/owner/repo/blob/branch/path`) for citations.
- **Limits.** Other branches, GitHub Enterprise hosts, and other Git servers are not supported by the library. It
  reports no file SHAs, so each run re-reads every file; unchanged files are skipped by content hash, but each still
  costs a request. Requests pass the fetch-safety connection checks and download limit.

### Azure Blob

Crawls an Azure Blob Storage container:

- **Settings.** `accountName`, `container`, an optional `prefix` and `includeSubfolders`, and `accessKey` (secret).
  `endpoint` is empty for `https://{account}.blob.core.windows.net/`; set it for sovereign clouds or the Azurite
  emulator (`http://127.0.0.1:10000/devstoreaccount1`).
- **Versions.** A blob's version is its ETag.

### Google Cloud Storage

Crawls a Google Cloud Storage bucket:

- **Settings.** `projectId`, `bucket`, an optional `prefix` and `includeSubfolders`, and `jsonCredentials`: the service
  account's JSON key file contents (secret). `endpoint` is empty for Google Cloud Storage; set it for an emulator (for
  example `http://127.0.0.1:4443/storage/v1/` for fake-gcs-server).
- **Versions.** An object's version is its ETag.

### Local folders

Crawls a folder on the Pneuma server itself, for example a volume mounted into the container:

- **Off by default.** Local folder plans are offered only when an administrator lists folders in
  `Crawling.AllowedLocalRoots` in `pneuma.json`. A plan's `folder` must be an absolute path inside one of them;
  anything else (including a path that climbs out with `..`) is refused when the plan is saved and when it runs. This
  keeps tenants from reading the server's own files.
- **Settings.** `folder` and `includeSubfolders`.
- **Versions and skipped files.** Size and modification time, with the same skip list as shares.
- **Links.** Links carry a `file://` URI. The roots do not follow symbolic links for the check, so do not place links
  to other folders inside an allowed root.

### SharePoint Online

Crawls the document libraries of SharePoint Online sites through Microsoft Graph. Files posted in a Teams channel live
in the team site's library, so add that site to crawl them.

**Set up the app registration** (Microsoft Entra admin center):

1. Create an app registration and note its application (client) ID and the directory (tenant) ID.
2. Add a Microsoft Graph **application** permission and grant admin consent. Choose one:
   - `Sites.Selected` (least privilege). The app can read nothing until a site is granted to it. For each site, an
     administrator sends `POST https://graph.microsoft.com/v1.0/sites/{siteId}/permissions` with
     `{ "roles": ["read"], "grantedToIdentities": [{ "application": { "id": "{clientId}", "displayName": "Pneuma" } }] }`.
   - `Sites.Read.All`. The app can read every site in the tenant.
3. Add a client secret, or upload a certificate's public part.

**Settings:**

- **Sign-in.** `tenantId`, `clientId`, and `authentication`: `ClientSecret` (default, with `clientSecret`) or
  `Certificate`. `certificate` is PEM text holding the certificate and its RSA private key, or a base64-encoded PFX;
  `certificatePassword` is its password, if any. The three credentials are secrets.
- **Scope.** `sites` lists site URLs (`https://contoso.sharepoint.com/sites/hr`) or Graph site IDs. `drives` limits the
  plan to libraries by name or drive ID; empty means every library. `folderPath` keeps only files under that folder of
  each library.
- **National clouds.** `authorityUrl` and `graphUrl` default to the worldwide service. For GCC High use
  `https://login.microsoftonline.us` and `https://graph.microsoft.us/v1.0`; for 21Vianet use
  `https://login.partner.microsoftonline.cn` and `https://microsoftgraph.chinacloudapi.cn/v1.0`.

**How runs work:**

- **Changes only.** The first run lists every file. Microsoft Graph then returns a delta link for each library, which
  Pneuma saves once the run succeeds; the next run reads only what changed since. A failed or stopped run leaves the
  saved link alone, so nothing is missed. Changing the plan's source settings or filter starts over with a full listing.
- **Versions.** A file's version is its `cTag`, which changes only when its content does. Renaming or moving a file, or
  renaming a folder above it, updates the link's title and address without re-ingesting. SharePoint leaves the cTag out
  of delta results, so Pneuma reads it for each changed file in scope.
- **Deletes.** Deleted files, and files moved out of `folderPath`, follow the plan's deletion settings.
- **Expired delta links.** When Graph answers `410 Gone`, the run lists the library in full and compares it with what the
  plan holds: new and changed files are ingested, and vanished files are treated as deleted.
- **Throttling.** `429` and `503` answers are retried up to five times, waiting as long as `Retry-After` asks. A wait of
  more than five minutes fails the run instead.
- **Unreadable sites.** A site or library the app cannot read fails the run, so its files are never mistaken for deleted.
- **Filter patterns** match `site name/library name/folder/file`.
- **Not carried over.** SharePoint permissions are not copied. Anyone who can read the subject can read what came from
  SharePoint, so crawl only sites whose content suits the subject's audience.

The connectivity test reports the settings, the sign-in (`token`), Microsoft Graph, each site, and each library.

### SQL databases

Runs one query or stored procedure against PostgreSQL, MySQL, SQL Server, or SQLite and ingests its rows. Each row is one object.

**Use a read-only database user.** Pneuma runs the query in a read-only transaction on PostgreSQL, MySQL, and SQLite, and
in a transaction it always rolls back on SQL Server. That is a safety net. A user who can only read the tables involved is
the real protection. Anyone who may create plans can run queries with the credentials they supply, and the server connects
to whatever host they name.

**Settings:**

- **Database.** `provider` is `PostgreSql`, `MySql`, `SqlServer`, or `Sqlite`.
- **Server.** For every kind but SQLite: `hostname`, `databaseName`, and `username` are required. `port` is optional and
  defaults to 5432, 3306, or 1433. A named SQL Server instance is `host\INSTANCE`.
- **Password.** `password` is a secret: stored encrypted, never returned, and never logged.
- **Schema.** `schema` (PostgreSQL only) is where table names without a schema are looked up. MySQL has no schemas apart
  from databases. SQL Server uses the user's default schema, so write `schema.table` for anything else.
- **Encryption.** `encryption` is `Preferred` (default: encrypt when the server can), `Required`, `VerifyCertificate`
  (also check the server's certificate and host name), or `Disabled`. Use `VerifyCertificate` over an untrusted network;
  the first two do not prove which server answered.
- **SQLite.** `filename` is an absolute path or a `file:` URI on the Pneuma server, and is the only connection setting. The
  file must be under a folder listed in `Crawling.AllowedLocalRoots` in `pneuma.json`, like local folder
  plans. Links that lead out of those folders are refused. With no folder listed, SQLite plans are refused.
- **Query.** `query` is a `SELECT`, a stored procedure call, or several statements that end in a result. Give every column
  its own name. See [Queries and stored procedures](#queries-and-stored-procedures).
- **Key.** `keyColumn` identifies a row. A null key, or a key in two rows, fails the run and the error names it.
- **Version.** `versionColumn` (optional) must grow whenever a row changes: `updated_at`, a row version, or the key itself
  for a table that is only appended to. Index it together with the key.
- **Limits.** `commandTimeoutSeconds` (default 60) applies to each statement, and `batchSize` (default 2000) is how many
  rows are read at a time.

#### Queries and stored procedures

| Database | Stored procedure | Notes |
|----------|------------------|-------|
| PostgreSQL | `CALL list_articles('c'); FETCH ALL FROM c` | A procedure returns rows only through a cursor. A function is simpler: `SELECT * FROM list_articles()`. |
| MySQL | `CALL list_articles('public', @total)` | Output parameters need a variable. Leave out `DELIMITER`. |
| SQL Server | `EXEC dbo.ListArticles @Category = 'public'` | `DECLARE` and temporary tables work. Leave out `GO`. |
| SQLite | None | One `SELECT`, which may start with `WITH`. |

- **A single `SELECT`** runs as a subquery, so Pneuma can add conditions and read only changed rows. `ORDER BY`, comments,
  and a final semicolon are fine. So is a leading `WITH`, except on SQL Server, where it counts as the next case.
- **Anything else** (a procedure, several statements) runs exactly as written, and its first result is used. It cannot be
  filtered, so every run reads the whole result. With a version column, a row is ingested again when its version differs;
  without one, when any value differs. A column that is different on every run, such as the current time, therefore
  ingests every row every time unless there is a version column.
- **Rows held in memory.** Rows are ingested one at a time, and a procedure cannot be asked for one row. Pneuma keeps up to
  64 MB of a procedure's rows in memory for ten minutes, and runs it again for rows it no longer holds. Ingesting a source
  again within ten minutes of a run may use the row as that run read it.
- **Nothing is saved.** On PostgreSQL and MySQL a procedure that writes fails, even to create a temporary table. On SQL
  Server changes are undone, unless the procedure itself defeats that, so use a user who cannot write. `COMMIT`,
  `ROLLBACK`, and statements that start a transaction are refused in the query.

#### How SQL runs work

- **With a version column** later runs of a `SELECT` read only rows past the last (version, key) pair, so rows that share a version are
  neither skipped nor repeated. The position is saved only when the run succeeds. Rows whose version is null are compared
  on every run.
- **Without one** every row is read and compared by a hash of its values.
- **Deletes.** A version column cannot show a deleted row, so every run also reads all keys. Vanished rows follow the
  plan's deletion settings: turn on `processDeletions` to remove what they contributed.
- **Late commits.** A transaction that commits after a run, with a version value from before it, is picked up if its key
  is new. An update to a row already known is missed until the row changes again. Run `updated_at` from a trigger or use
  a row version column if long transactions are common.
- **Editing** the query, key, version, title, template, mode, or mapping re-ingests every row.

**Document mode** (`mode: "Document"`) turns each row into text that goes through the normal pipeline. `template` uses
`{{column}}` placeholders, for example `{{title}}\n\n{{body}}`, filled in once per row. The names must be columns the query
returns; case does not matter, and an empty value leaves its place blank. Without a template, the text is a `column: value`
line for each column that has a value. `titleColumn` names the link.

**Mapping mode** (`mode: "Mapping"`) turns each row into graph nodes and relationships. No model is called. The subject must
use an approved ontology version, and the mapping is checked against it when the plan is saved, when it is tested, and at
the start of every run, because the ontology may have changed since.

```json
{
  "name": "Staff",
  "type": "Sql",
  "processDeletions": true,
  "sql": {
    "provider": "PostgreSql",
    "hostname": "db.example.com",
    "port": 5432,
    "databaseName": "hr",
    "schema": "public",
    "username": "reader",
    "password": "...",
    "query": "SELECT e.id, e.name, e.title, e.dept_id, d.name AS dept, e.manager_id, e.hired, e.bio, e.updated_at FROM employees e JOIN departments d ON d.id = e.dept_id",
    "keyColumn": "id",
    "versionColumn": "updated_at",
    "mode": "Mapping",
    "mapping": {
      "nodeType": "Person",
      "nameColumn": "name",
      "properties": [ { "column": "title", "name": "jobTitle" } ],
      "edges": [
        { "edgeType": "AFFILIATED_WITH", "targetNodeType": "Organization", "targetKeyColumn": "dept_id", "targetNameColumn": "dept", "validFromColumn": "hired" },
        { "edgeType": "REPORTS_TO", "targetNodeType": "Person", "targetKeyColumn": "manager_id" }
      ],
      "textColumns": [ "bio" ]
    }
  }
}
```

- **The node.** `nodeType` and `nameColumn` are required. `properties` copies columns onto the node (tags named
  `prop.<name>`).
- **Relationships.** Each edge needs an `edgeType`, a `targetNodeType`, and a `targetKeyColumn`, a `targetNameColumn`, or
  both. A row with neither value gets no relationship. `incoming: true` points the relationship at the row's node.
  `validFromColumn` and `validToColumn` fill its validity period.
- **Keys.** A node remembers the keys of the rows behind it, so a renamed row keeps its node and two people with one name
  stay two people. A relationship may point at a row that has not been read yet; the node is filled in when it is. Keys
  are private to the plan unless you name them: give two plans the same `keySpace` (or a relationship a `targetKeySpace`)
  when their keys identify the same things.
- **Documents.** Mapped entities go through entity resolution by name, so they join the entities your documents mention.
  Without a model, only names that match after normalization or score high enough are merged; close calls go to the
  review queue.
- **Text columns** (`textColumns`) are chunked and embedded so search finds the row. Without any, the row is only in the
  graph.
- **Provenance.** Nodes and relationships carry `crawlPlanId`, `sourceObject` (the query), and `sourceKey` (the row key).
- **Changes and deletes.** A changed row replaces its own properties and relationships. A deleted row takes them with it;
  its node stays if a document or another row still supports it.

The connectivity test reports the settings, the connection, the query, the columns, the key, and in Mapping mode the
mapping against the ontology.

### Confluence, Jira, and ServiceNow

These three read an application through its REST API and share most of their behavior:

- **Changes only.** The first run lists everything. Later runs ask only for what changed since the last change seen,
  looking back a little further than needed; an object already held at the same version is not ingested again. The
  position is saved only when a run succeeds.
- **Deletes.** None of the three reports deletions. Every `reconcileHours` (default 24) a run lists everything again
  and compares it with what the plan holds. `0` does this on every run, which is the safest choice for small sources.
  What is found missing then follows the plan's deletion settings, so turn on `processDeletions` to remove it. A full
  listing also finds objects that the account was newly allowed to read, which a change query does not show.
- **Graph.** The hierarchy becomes `HAS_PART` relationships and authors become `CREATED_BY` relationships to `Person`
  nodes. Pages, issues, and articles are `Work` nodes; spaces, folders, projects, knowledge bases, and categories are
  `Collection` nodes. These facts follow the subject's approved ontology like any others. An ontology that does not
  declare those types and relationships applies its undeclared-type action to them, so declare them if you want the
  hierarchy. People are matched by account ID first, then go through entity resolution, so an author joins the same
  person found in a document. An author whose name the service hides gets no relationship.
  These facts are kept out of the ingested text, where a model would state them a second time.
- **Unreadable sources.** A space, project, or table that the account cannot read fails the run and is named in the
  error, so its content is never mistaken for deleted.
- **Throttling.** `429` and `503` answers are retried as described under SharePoint Online.
- **Not carried over.** Permissions in the application are not copied. Anyone who can read the subject can read what came
  from it. Use an account that sees only what the subject's audience may see.

The connectivity test reports the settings, the service (`api`), the sign-in (`auth`), and each space, project, or table.

#### Confluence

```json
{
  "name": "HR wiki",
  "type": "Confluence",
  "confluence": {
    "baseUrl": "https://example.atlassian.net",
    "email": "reader@example.com",
    "apiToken": "...",
    "spaces": ["HR"],
    "includeAttachments": true
  }
}
```

- **Sign-in.** Create an API token at id.atlassian.com (Security, API tokens) for an account that can read the spaces.
  A token with scopes needs `https://api.atlassian.com/ex/confluence/{cloudId}` as the base URL, and read access to
  spaces, pages, folders, attachments, and users.
- **Pages.** Published pages only: no drafts, blog posts, archived pages, or comments. Macro output that Confluence builds
  when a page is shown (a table of contents, an included page) is not part of the stored page, so it is not ingested.
- **Moves.** A page moved under another parent is re-ingested so that its place in the graph follows. Confluence does not
  always list a move as a change; the next full listing catches it.
- **Attachments.** Off by default. With `includeAttachments`, a full listing makes one more request per page. Later runs
  read the site's latest attachments. Downloads are redirected to Atlassian's file host, which is not sent the token.
- **Filter patterns** match `SPACE/page title`, and `attachments/file name`.

#### Jira

Settings: `baseUrl`, `email`, `apiToken` (as for Confluence, with the site address), `projects`, `includeComments` (on by default), and
`overlapMinutes`.

- **Text.** An issue becomes its summary, main fields, description, and comments. Its project, parent, and reporter are in
  the graph, not the text. **Comments restricted to a role or
  group are included when the account can read them**; turn off `includeComments` or use an account without that access
  if the subject's audience should not see them.
- **Overlap.** Jira compares times to the minute, in the account's time zone, and can list a change a moment late. Each
  run converts to that time zone and looks back `overlapMinutes` (default 5).
- **Hierarchy.** An epic has its issues as parts and an issue its sub-tasks; issues without a parent belong to the project.
- **Moves.** Issues are tracked by ID, so one moved to another crawled project keeps its link and gets its new key.
- **Filter patterns** match `PROJECT/KEY`, such as `HR/HR-12`.

#### ServiceNow

```json
{
  "name": "IT knowledge",
  "type": "ServiceNow",
  "serviceNow": {
    "baseUrl": "https://example.service-now.com",
    "authentication": "OAuth",
    "clientId": "...",
    "clientSecret": "...",
    "tables": ["kb_knowledge"]
  }
}
```

- **Sign-in.** ServiceNow has no plain API token. `Basic` uses `username` and `password`. `OAuth` uses the client
  credentials grant: in Application Registry, create an OAuth API endpoint for external clients, set its OAuth
  application user, and make sure the instance allows the grant (`glide.oauth.inbound.client.credential.grant_type.enabled`).
- **Access.** The user needs read access to each table through the Table API, and to `kb_knowledge_base` and
  `kb_category` for the hierarchy. **ServiceNow silently leaves out records the user may not read**, so a user who loses
  access to some records looks the same as those records being deleted.
- **Tables.** `kb_knowledge` is the default, published articles only unless `publishedOnly` is off. An article that is
  retired counts as deleted, which the next full listing finds. Records of any other table are read field by field, without
  system fields.
- **Time zones.** Depending on the instance, a time in a query is read as UTC or in the user's time zone. Runs
  therefore look back 12 hours; records already held are not ingested again.
- **Paging.** Pages overlap, so a record deleted while the table is listed does not hide another one. `pageSize`
  (default 500) sets the number of records per request.
- **Filter patterns** match `table/number`, such as `kb_knowledge/KB0010001`.

### Testing the connectors

The `Crawlers` suite tests each connector against a local server:

- **Web and sitemap:** a loopback stub site.
- **CIFS and NFS:** in-process OpenCIFS and OpenNFS servers on free ports.
- **S3:** a local directory standing in for a bucket.
- **GitHub:** a stub contents API (the tests route api.github.com and raw.githubusercontent.com to a loopback site).
- **Local folders:** temporary folders, including roots enforcement. With `PNEUMA_TEST_S3_ENDPOINT` set (plus optionally `_BUCKET`,
  `_REGION`, `_ACCESS_KEY`, `_SECRET_KEY`, `_SSL`), the S3 case also runs against a live server. For a temporary Less3,
  run `docker run -d --name less3-test -p 127.0.0.1:38810:8000 jchristn77/less3:v4.0.0`, then set
  `PNEUMA_TEST_S3_ENDPOINT=http://127.0.0.1:38810/`. The default account is `default` / `default` with bucket
  `default`.
- **Azure Blob (live):** set `PNEUMA_TEST_AZURE_ENDPOINT` (Azurite:
  `docker run -d -p 127.0.0.1:38820:10000 mcr.microsoft.com/azure-storage/azurite azurite-blob --blobHost 0.0.0.0`,
  endpoint `http://127.0.0.1:38820/devstoreaccount1`; the test creates its container).
- **SharePoint:** the `SharePointCrawler` suite runs against loopback stand-ins for Entra ID, Graph, and the download host.
- **Confluence, Jira, and ServiceNow:** the `ConfluenceCrawler`, `JiraCrawler`, and `ServiceNowCrawler` suites run against
  loopback stand-ins for each API.
- **SQL:** the `SqlCrawler` and `SqlMapping` suites use SQLite files. The `SqlDialect` suite runs the crawler against the
  database the tests run on, so `--type Postgresql`, `Mysql`, or `SqlServer` checks that provider's statements.
- **Google Cloud (live):** set `PNEUMA_TEST_GCS_ENDPOINT` and `PNEUMA_TEST_GCS_KEY_FILE` (plus optionally
  `_PROJECT`, `_BUCKET`). With `fsouza/fake-gcs-server -scheme http`, create the bucket first and use a service
  account key whose `token_uri` points at a local endpoint that returns an access token.

### Live smoke tests

`scripts/crawler-smoke.py` checks a crawler against the real service through a running Pneuma server. It is manual and
never part of CI. For each crawler whose environment variables are set, it creates a plan, tests the connection, runs the
plan, prints a summary, and deletes the plan with its links (set `PNEUMA_KEEP=1` to keep them). Crawlers without
variables are skipped.

```bash
export PNEUMA_URL=http://127.0.0.1:8080
export PNEUMA_TOKEN=...          # a session token or an API secret key
export PNEUMA_SUBJECT=sub_...    # a subject with models and a collection
python3 scripts/crawler-smoke.py [type ...]
```

- **SharePoint.** Set `SMOKE_SHAREPOINT_TENANT_ID`, `SMOKE_SHAREPOINT_CLIENT_ID`, `SMOKE_SHAREPOINT_CLIENT_SECRET`, and
  `SMOKE_SHAREPOINT_SITES` (comma-separated), plus optionally `SMOKE_SHAREPOINT_FOLDER` and, for national clouds,
  `SMOKE_SHAREPOINT_AUTHORITY_URL` and `SMOKE_SHAREPOINT_GRAPH_URL`. Microsoft 365 has no free public
  tenant; a Microsoft 365 Business Basic trial works. Create the app registration as described under "SharePoint
  Online", and put a few small files in a test site.
- **SQL.** Set `SMOKE_SQL_PROVIDER` and `SMOKE_SQL_QUERY`, then `SMOKE_SQL_HOSTNAME`, `SMOKE_SQL_PORT`,
  `SMOKE_SQL_DATABASE`, `SMOKE_SQL_SCHEMA`, `SMOKE_SQL_USERNAME`, `SMOKE_SQL_PASSWORD`, and `SMOKE_SQL_ENCRYPTION` as the
  server needs, or `SMOKE_SQL_FILENAME` for SQLite. Optional:
  `SMOKE_SQL_KEY_COLUMN` (default `id`), `SMOKE_SQL_VERSION_COLUMN`, and `SMOKE_SQL_TEMPLATE`. A local container is enough:
  `docker run -d --name smoke-pg -p 127.0.0.1:38901:5432 -e POSTGRES_PASSWORD=postgres postgres:16`, then create a table
  with a few rows. The Pneuma server, not your shell, opens the connection, so a server in a container needs
  `host.docker.internal` instead of `127.0.0.1` (and the port published beyond loopback).
- **Confluence and Jira.** Set `SMOKE_ATLASSIAN_URL`, `SMOKE_ATLASSIAN_EMAIL`, and `SMOKE_ATLASSIAN_TOKEN`, then
  `SMOKE_CONFLUENCE_SPACES` and `SMOKE_JIRA_PROJECTS` (comma-separated keys); `SMOKE_CONFLUENCE_ATTACHMENTS=1` adds
  attachments. The Atlassian Cloud free plan is enough: create a site with both products, make a space with a page under
  another page and a project with an epic, an issue, and a sub-task, then create an API token at id.atlassian.com.
- **ServiceNow.** Set `SMOKE_SERVICENOW_URL`, then `SMOKE_SERVICENOW_USERNAME` and `SMOKE_SERVICENOW_PASSWORD`, or
  `SMOKE_SERVICENOW_CLIENT_ID` and `SMOKE_SERVICENOW_CLIENT_SECRET` for OAuth; `SMOKE_SERVICENOW_TABLES` overrides the
  table. A Personal Developer Instance from developer.servicenow.com is free and comes with sample knowledge articles. It
  hibernates when idle, so open it in a browser first.

## Settings, filter, and schedule

Only the settings object matching `type` is used. Fields are validated against the schema: required fields, numeric
ranges, and choice values. Invalid plans are rejected with 400 and every problem is listed.

**Secrets** (passwords, keys, tokens) are write-only:

- They are stored encrypted, never returned, and redacted from request history.
- `secretsSet` names the secrets that are stored.
- On a replace (`PUT`), a secret you leave out keeps its stored value, and a name in `clearSecrets` is removed.
- Setting or clearing a secret is recorded in the audit log (by name only). So is turning off `respectRobotsTxt`.

The **filter** decides which enumerated objects are kept:

- `includePatterns` and `excludePatterns` are globs matched against the object key (a URL, or a key or path).
  `*` matches any run of characters and `?` matches one character.
- `allowedContentTypes` lists the content types to keep.
- `minSizeBytes` and `maxSizeBytes` bound the object size.
- `maxObjects` caps the objects one run keeps.

Filtered-out objects are counted as skipped. A tracked object that is now filtered out keeps its link and is marked
Excluded.

The **schedule** is one of three types:

- `Manual`, the default.
- `Interval`, which runs every `intervalMinutes` (5 to 525600).
- `Cron`, which takes a five-field `cronExpression` evaluated in `timeZone` (IANA or Windows id; default UTC).

Cron times stay at the same local time across daylight saving changes. A disabled plan does not run on its schedule,
but a manual start still works.

## What a run does

1. The plan is claimed atomically in the database, so two servers never run it at once. A second start returns 409.
2. The crawler lists the source. If listing fails, the operation fails and nothing is deleted.
   A crawler that can ask its source for changes (SharePoint, Confluence, Jira, ServiceNow) lists only those after the first run. What it remembers
   between runs is saved only when the run succeeds.
3. The listing is compared with the plan's crawl objects:
   - **Add**: a new object gets a link and an ingestion job (when `processAdditions` is on).
   - **Update**: an object whose version token changed is re-ingested into its existing link (when `processUpdates` is on).
   - **Retry**: an unchanged object whose last ingestion failed is re-ingested (when `retryFailedObjects` is on).
   - **Unchanged**: the object is counted and not recorded per object.
   - **Metadata**: the object was renamed or moved but its content did not change. Its link's title and address are
     updated without re-ingesting (when `processUpdates` is on), and it counts as unchanged.
   - **Delete** or **Missing**: an object that is gone from the source has its link deleted when `processDeletions`
     is on. Otherwise it is marked Missing and its link is kept. Deletions are off by default.
4. If the deletions would exceed `maxDeletionFraction` (default 0.2) of the plan's links, they are **held**. The
   operation ends `Held` and nothing is deleted until someone calls
   `POST /v1.0/crawl-operations/{id}/confirm-deletions`.
5. The operation stays `Ingesting` until its jobs finish. It then ends `Succeeded`, `PartiallySucceeded` (some
   objects failed), `Failed`, `Cancelled`, or `Held`. The plan stays claimed until then, so the next run never
   overlaps.

Stopping a plan (`POST /v1.0/crawl-plans/{id}/stop`) cancels the listing if it is running. If the operation is
already waiting on ingestion, the stop cancels the jobs that have not started. If a server stops mid-run, its claim
lapses (`Crawling.ClaimMinutes`, default 30). Recovery then marks the operation Failed and releases the plan.
Finished operations older than the plan's `operationRetentionDays` (default 30) are pruned after each run.
`DELETE /v1.0/crawl-operations/{id}` removes one finished operation and its per-object records sooner (409 while it is
Running or Ingesting); the dashboards offer it on the operation list and in the operation's detail view. It does not
touch links or ingested content.

Labels and tags on the plan are stamped on every link it creates, and from there on every chunk.

## Before you run a plan

- `POST /v1.0/crawl-plans/test` tests a draft's connection without saving it. Add `?fromPlanId=` to reuse a stored
  plan's secrets while editing it.
- `POST /v1.0/crawl-plans/{id}/test` tests a stored plan. Each step (settings, DNS, TCP, authentication, root
  access) reports what was checked and what to fix.
- `POST /v1.0/crawl-plans/{id}/preview` lists the source and shows what a run would add, update, retry, delete, and
  skip. It changes nothing.

## Deleting a plan

`DELETE /v1.0/crawl-plans/{id}` removes the plan with its settings, secrets, objects, and operations. You must stop a
running plan first (409 otherwise).

- With `?deleteLinks=true`, its links are deleted in the background.
- Without it, the links are kept and detached. A kept link with a web address becomes an ordinary URL link. A kept
  link from a bucket or share cannot be re-read without its plan.

Deleting a subject or tenant deletes its crawl plans.

## Permissions

Crawl plans use the `CrawlPlan` resource type and operations use `CrawlOperation`:

- Reads need Read.
- Create and replace need Write, and delete (of a plan or an operation) needs Delete.
- Test, preview, start, stop, and confirming deletions need Execute.

The built-in Editor role has all of these. Denials and admin bypasses are audited like every other route.

## Refreshing single links

A link submitted on its own (not by a crawl plan) can be kept current without a plan. Set its refresh interval
(0 off, or 60 to 525600 minutes) when submitting it, from the Links views, with `PUT /v1.0/links/{id}`, or with
the MCP tool `pneuma_set_link_refresh`. A link with no interval of its own follows the subject's
`defaultRefreshIntervalMinutes` (off by default). Each check is a conditional GET; only a changed page is
re-ingested. Checks go through the same fetch-safety policy as web crawls. See "Scheduled link refresh" in
`REST_API.md`.

The `LinkRefresh` section of `pneuma.json` (`linkRefresh` in camelCase configs):

| Setting | Default | Meaning |
|---------|---------|---------|
| `Enabled` | true | Check due links on this server ("check now" works either way). |
| `IntervalSeconds` | 60 | Seconds between passes. |
| `BatchSize` | 50 | Most links checked per pass. |

## Server settings

The `Crawling` section of `pneuma.json` (`crawling` in camelCase configs):

| Setting | Default | Meaning |
|---------|---------|---------|
| `SchedulerEnabled` | true | Run scheduled plans on this server (manual starts work either way). |
| `SchedulerIntervalSeconds` | 15 | Seconds between scheduler passes. |
| `MaxConcurrentOperations` | 2 | Operations this server lists and dispatches at once. |
| `ClaimMinutes` | 30 | How long a claim lasts without renewal. |
| `AllowedLocalRoots` | empty | Folders local folder plans may read. Empty turns local folder plans off. |

## Observability

The server exports these metrics:

- `pneuma_crawl_operations_total{type,outcome}`
- `pneuma_crawl_objects_total{type,action}`
- `pneuma_crawl_operation_duration_seconds{type}`
- `pneuma_crawl_bytes_total{type}`
- `pneuma_crawl_running`
- `pneuma_link_refresh_total{outcome}` (single-link refresh checks)

Each operation has a root span `crawl <type>` with `stage:Enumerate` and `stage:Dispatch` children. See
`TELEMETRY.md` and the "Pneuma Crawling" Grafana dashboard.

## API, SDKs, and MCP

The routes are in `REST_API.md` under "Crawl plans". The C#, JavaScript, and Python SDKs have a method per route.
MCP has `pneuma_enumerate_crawl_plans`, `pneuma_get_crawl_plan`, `pneuma_create_crawl_plan`,
`pneuma_update_crawl_plan`, `pneuma_test_crawl_plan`, `pneuma_preview_crawl_plan`, `pneuma_start_crawl_plan`,
`pneuma_stop_crawl_plan`, `pneuma_enumerate_crawl_operations`, and `pneuma_get_crawl_operation` (see `MCP_API.md`).
The Postman collection has "Crawl plans" and "Crawl operations" folders.
