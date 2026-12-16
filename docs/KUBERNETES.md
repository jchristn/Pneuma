# Running Pneuma on Kubernetes

Pneuma ships a Helm chart at `k8s/helm/pneuma` and a minikube setup in `minikube/`. The chart deploys the same
stack as `docker/compose.yaml`:

| Component | Image | Default |
|---|---|---|
| Pneuma server | `jchristn77/pneuma-server:v0.2.0` | on |
| Admin, subject, and user dashboards | `jchristn77/pneuma-{admin,subject,user}-ui:v0.2.0` | on |
| DocumentAtom | `jchristn77/documentatom:v3.0.0` | on |
| RecallDB server | `jchristn77/recalldb-server:v0.2.1` | on |
| LiteGraph | `jchristn77/litegraph:v9.0.0` | on |
| Postgres with pgvector | `jchristn77/pneuma-postgres:v0.2.0` | on (evaluation only) |
| Less3 (S3-compatible blob store) | `jchristn77/less3:v4.0.0` | on |
| RecallDB dashboard, LiteGraph UI | `jchristn77/recalldb-dashboard:v0.2.1`, `jchristn77/litegraph-ui:v9.0.0` | on |
| DocumentAtom UI, Less3 UI | `jchristn77/documentatom-ui:v3.0.0`, `jchristn77/less3-ui:v4.0.0` | off |
| Ollama | `ollama/ollama:0.31.2` | off |

Prometheus, Tempo, and Grafana are not deployed. The server exposes `/metrics` with Prometheus scrape annotations,
an optional ServiceMonitor, and OTLP trace export to a collector you name (see "Metrics and traces").

## Prerequisites

- Kubernetes 1.25 or later and `kubectl`.
- Helm 3.8 or later (Helm 4 works).
- A default StorageClass, or set `global.storageClass`. The bundled Postgres, Less3, and (when enabled) Ollama
  use PersistentVolumeClaims.
- Resources for the default values: about 3 CPUs and 6 GB of memory requested, more under ingestion load.
- For production: an external Postgres 15 or later with the `vector` (pgvector) and `pg_trgm` extensions
  available, and either an S3-compatible object store or Less3 with backed-up storage.

## Install

```bash
helm upgrade --install pneuma k8s/helm/pneuma \
  --namespace pneuma --create-namespace \
  -f my-values.yaml
```

Start `my-values.yaml` with at least new secrets:

```yaml
secrets:
  postgresPassword: "<random>"
  tokenSigningKey: "<random, 32+ characters>"
  adminApiKeys: ["<random>"]
  adminPassword: "<initial admin password>"
  liteGraphAdminToken: "<random>"
  liteGraphEncryptionKey: "<64 hex characters>"   # openssl rand -hex 32
  liteGraphEncryptionIv: "<32 hex characters>"    # openssl rand -hex 16
  recallDbAdminKey: "<random>"
  less3AdminApiKey: "<random>"
```

The defaults match `docker/PORTS.md` (`admin@pneuma` / `password`, admin key `pneumaadmin`, and so on). They are
for evaluation; NOTES.txt prints a warning while they are in use.

The server's init containers wait for Postgres, LiteGraph, RecallDB, DocumentAtom, and Less3 to accept
connections, then the server runs database migrations and seeds the first administrator. First boot takes a few
minutes, mostly image pulls.

```bash
kubectl -n pneuma get pods -w
```

### Reaching the dashboards

The dashboards are static single-page apps. They have no build-time API address: the login page asks for the
server URL, defaulting to `http://localhost:8080`, and the browser calls the API directly. The API therefore has to
be reachable from the browser:

- **Port-forward** (default, no Ingress): forward the server to local port 8080 and the dashboards to 3010, 3011,
  and 3012, as `minikube/port-forward.sh` does. The default server URL then works unchanged.
- **Ingress**: give the API and each dashboard a host (below) and type the API host on the login page.
- **NodePort or LoadBalancer**: set `server.service.type` and `dashboards.service.type`, and type the API's
  external address on the login page.

The server's CORS default allows any origin (`server.config.cors.allowOrigins: "*"`). Narrow it to the dashboard
hosts when you expose the API.

### Ingress

```yaml
ingress:
  enabled: true
  className: nginx
  annotations:
    nginx.ingress.kubernetes.io/proxy-body-size: "110m"     # at least server.config.ingestion.maxUploadBytes
    nginx.ingress.kubernetes.io/proxy-read-timeout: "600"   # long chat and wizard requests
    nginx.ingress.kubernetes.io/proxy-buffering: "off"      # streamed chat answers
  hosts:
    api: pneuma-api.example.com
    admin: pneuma-admin.example.com
    subject: pneuma.example.com
    user: pneuma-user.example.com
  tls:
    - secretName: pneuma-tls
      hosts: [pneuma-api.example.com, pneuma-admin.example.com, pneuma.example.com, pneuma-user.example.com]
```

A host left empty is not routed. The third-party UIs (LiteGraph UI, RecallDB dashboard) are not on the Ingress;
reach them with port-forward. Their `serverUrl` values are the backend URLs the browser uses and default to the
port-forward addresses.

## Configuration

### How the server gets its configuration

The server reads one file, `pneuma.json` (`--config /app/config/pneuma.json` in the image). The chart renders it
from `server.config` plus the values under `secrets`, and stores it in the Secret `<fullname>-server-config`
(`pneuma-server-config` for a release named `pneuma`). `<fullname>` is the release name when it contains
`pneuma`, otherwise `<release>-pneuma`; the examples in this guide assume a release named `pneuma`.

It is a Secret rather than a ConfigMap because the file contains credentials that the server only reads from the
file: the admin API keys, the LiteGraph and RecallDB bearer tokens, and the S3 keys. (Environment overrides exist
only for the database connection, the token signing key, the seed administrator, and the Ollama URL.)

An init container copies the file into an `emptyDir` mounted at `/app/config`, because the server rewrites its
settings file at startup to add new fields with their defaults. Two consequences:

- Changes made on the admin dashboard's Settings page are written to that pod's copy only. They do not reach
  other replicas and are lost when the pod restarts. Change `server.config` and run `helm upgrade` instead.
- Changing any value that feeds the file changes the pod template's `checksum/config` annotation, so
  `helm upgrade` restarts the server.

Fields the chart fills in when left empty in `server.config`:

| Field | Filled with |
|---|---|
| `database.hostname`, `port`, `databaseName`, `username`, `password` | Bundled Postgres or `externalDatabase.*` (only when `database.type` is `Postgresql`) |
| `integrations.documentAtom.endpoint` | `http://<fullname>-documentatom:8000/` |
| `integrations.recallDb.endpoint` | `http://<fullname>-recalldb:8600/` |
| `integrations.liteGraph.endpoint` | `http://<fullname>-litegraph:8701/` |
| `s3.endpoint` | `http://<fullname>-less3:8000` when `less3.enabled` |
| `seed.ollamaBaseUrl` | `http://<fullname>-ollama:11434` when `ollama.enabled`, else `http://ollama:11434` |

Fields always taken from `secrets`: `auth.tokenSigningKey`, `auth.adminApiKeys`, `seed.adminPassword`,
`integrations.recallDb.bearerToken`, `integrations.liteGraph.bearerToken`, `s3.accessKey`, `s3.secretKey`.

Any other key the server accepts can be added under `server.config`. To manage the whole file yourself (for
example from an external secret manager), create a Secret with a `pneuma.json` key and set
`server.existingConfigSecret`; the chart then renders neither the file nor the server's part of `secrets`.

LiteGraph (`litegraph.json`), RecallDB (`recalldb.json`), and Less3 (`system.json`) settings are rendered into
their own Secrets from the same database values and `secrets`, mirroring the files in `docker/`.

### Values

The main values. See `k8s/helm/pneuma/values.yaml` for every value and its comment.

| Value | Default | Description |
|---|---|---|
| `server.replicaCount` | `1` | Server replicas. More than one needs Postgres and a shared blob store (see "Scaling"). |
| `server.image.tag` | `v0.2.0` | Server image tag. The dashboards and Postgres have their own `image.tag`. |
| `server.resources` | 500m / 1Gi requested, 2 / 4Gi limit | Server CPU and memory. |
| `server.config` | mirrors `docker/pneuma.json` | Rendered into `pneuma.json`. |
| `server.config.database.type` | `Postgresql` | `Sqlite` is possible for one replica with a volume, but not recommended here. |
| `server.config.integrations.blob.provider` | `S3` | `S3` or `Disk`. |
| `server.persistence.blobs.*` | enabled, 20Gi, ReadWriteOnce | Volume at `/app/blobs`, created only for the Disk provider. |
| `server.persistence.logs.enabled` | `false` | Volume at `/app/logs`; an emptyDir otherwise. Logs also go to stdout. |
| `server.startupProbe`, `livenessProbe`, `readinessProbe` | see "Probes" | Server probes. |
| `server.waitForDependencies` | `true` | Init containers that wait for in-cluster dependencies. |
| `server.existingConfigSecret` | `""` | Use your own `pneuma.json` Secret. |
| `secrets.*` | compose defaults | Credentials; change all of them. |
| `postgres.enabled` | `true` | Bundled Postgres. Set `false` and fill `externalDatabase.*` for production. |
| `postgres.persistence.size` | `20Gi` | Bundled Postgres volume. |
| `externalDatabase.host`, `port`, `username`, `password` | `""`, `5432`, `pneuma`, `""` | External Postgres used by the server, LiteGraph, RecallDB, and Less3. |
| `databases.pneuma`, `litegraph`, `recalldb`, `less3` | same names | Database names on the bundled or external Postgres. |
| `less3.enabled` | `true` | Bundled S3-compatible blob store. |
| `less3.persistence.size` | `50Gi` | Less3 object storage volume. |
| `ollama.enabled` | `false` | Bundled Ollama. |
| `ollama.models` | `[nomic-embed-text, qwen3.5:4b]` | Models a post-install and post-upgrade Job pulls into the bundled Ollama (the server's seeded defaults). Empty to skip. |
| `litegraph.ui.enabled`, `recalldb.dashboard.enabled` | `true` | Third-party UIs. |
| `documentatom.ui.enabled`, `less3.ui.enabled` | `false` | Third-party UIs. |
| `dashboards.{admin,subject,user}.enabled` | `true` | Pneuma dashboards. |
| `ingress.enabled` | `false` | Host-based Ingress for the API and dashboards. |
| `metrics.serviceMonitor.enabled` | `false` | Prometheus Operator ServiceMonitor for `/metrics`. |
| `keepPersistentVolumeClaims` | `true` | Adds `helm.sh/resource-policy: keep` to chart-created PVCs. |
| `global.storageClass` | `""` | Storage class for PVCs that do not set their own. |
| `initImage` | `busybox:1.37` | Image for the wait and config-copy init containers. |

### External Postgres

Pneuma, LiteGraph, RecallDB, and Less3 each use their own database on the same Postgres server. Prepare it once:

```sql
CREATE DATABASE pneuma;
CREATE DATABASE litegraph;
CREATE DATABASE recalldb;
CREATE DATABASE less3;
\connect recalldb
CREATE EXTENSION IF NOT EXISTS vector;
CREATE EXTENSION IF NOT EXISTS pg_trgm;
```

The user in `externalDatabase.username` needs to create tables in all four databases. Then:

```yaml
postgres:
  enabled: false
externalDatabase:
  host: pneuma-db.example.internal
  port: 5432
  username: pneuma
  password: "<password>"
```

The chart does not configure TLS to the database. Managed Postgres services that require TLS need the
corresponding settings in each component; for Pneuma, add them under `server.config.database`.

### External S3

```yaml
less3:
  enabled: false
secrets:
  s3AccessKey: "<access key>"
  s3SecretKey: "<secret key>"
server:
  config:
    s3:
      endpoint: "https://s3.us-west-2.amazonaws.com"
      region: "us-west-2"
      forcePathStyle: false
      buckets:
        blobs: "my-org-pneuma-blobs"
        # source, atoms, chunks, embeddings, subgraph likewise
```

The server creates missing buckets at startup, so the credentials need permission to create them, or create the
buckets first. Bucket names on AWS are global; prefix them.

With the bundled Less3, Pneuma uses Less3's seeded credentials (`default` / `default`). Changing
`secrets.s3AccessKey` and `s3SecretKey` alone does not change them in Less3; create the new credential in Less3
first.

### Metrics and traces

The server pod carries `prometheus.io/scrape`, `port`, and `path` annotations for `/metrics`. With the Prometheus
Operator, set `metrics.serviceMonitor.enabled=true` (add `metrics.serviceMonitor.labels` to match your
Prometheus selector). For traces, point the server at an OTLP collector:

```yaml
server:
  config:
    telemetry:
      enabled: true
      otlpEndpoint: "http://tempo.observability:4317"
      otlpProtocol: "grpc"
```

The Grafana dashboards in `assets/grafana` work against this Prometheus and Tempo data.

## Scaling to several replicas

Set `server.replicaCount` above 1. The chart refuses to render unless:

- `server.config.database.type` is `Postgresql`, and
- the blob store is shared: `server.config.integrations.blob.provider` is `S3` (the default), or it is `Disk` with
  `server.persistence.blobs.enabled=true` and `accessMode: ReadWriteMany` on a storage class that supports it.

What makes several replicas safe:

- **Work claims.** Ingestion jobs, crawl plans, link refresh, evaluation, and ontology operations are claimed per
  row in the database, so each item runs on one replica.
- **Leases (D14).** Singleton background work, such as sealing the audit hash chain, runs only on the replica that
  holds a database lease. A lease row has a holder (`hostname:random`) and an expiry; the holder renews it, and
  another replica takes it over after it expires, for example when the holder's pod is deleted.
- **Migrations under a lease (D15).** At startup each replica acquires the `schema-migrations` lease (waiting up
  to five minutes) before applying migrations, so replicas starting together do not race. The startup probe
  allows ten minutes for this.

The dashboards are stateless and can be scaled with `dashboards.replicaCount`. DocumentAtom, RecallDB,
LiteGraph, Less3, Postgres, and Ollama run one replica each in this chart.

Sessions are stored in the database, so a client can hit any replica; no session affinity is needed.

## Probes

| Probe | Request | Default timing |
|---|---|---|
| Startup | `GET /v1.0/api/health/live` | every 5 s, 120 failures (10 minutes) |
| Liveness | `GET /v1.0/api/health/live` | every 15 s, 4 failures |
| Readiness | `GET /v1.0/api/health/ready` | every 10 s, 3 failures |

`/live` returns 200 while the process runs. `/ready` returns 200 `{ "status": "ready" }` once startup has
finished and the database answers, and 503 `{ "status": "starting" | "unavailable", "reason": "..." }`
otherwise, so a replica that loses its database leaves the Service endpoints without being restarted. Override any
probe under `server.*Probe`.

The other components use `GET /` (Postgres uses `pg_isready` over TCP), and the dashboards use `/health`.

## Upgrade

```bash
helm upgrade pneuma k8s/helm/pneuma -n pneuma -f my-values.yaml
```

Back up the databases first (see "Backups"). The server applies pending migrations at startup under the
`schema-migrations` lease. With a shared blob store the server uses a rolling update (`maxUnavailable: 0`), so old
pods keep serving while the new pod migrates and becomes ready; with a ReadWriteOnce Disk volume it uses
`Recreate`. If the release notes say a migration is not compatible with the previous server version, set
`server.strategy.type=Recreate` for that upgrade so old and new servers do not run against the new schema
together.

Secrets that are only applied on first boot do not change on upgrade:

- `secrets.postgresPassword` is used by the bundled Postgres only when it initializes an empty volume. To change
  it later, run `ALTER USER` in Postgres first, then update the value.
- `secrets.adminPassword` seeds the first administrator only; change the password on the dashboard afterwards.
- Changing `secrets.liteGraphEncryptionKey` or `liteGraphEncryptionIv` after data exists makes LiteGraph's
  encrypted data unreadable.

## Rollback

```bash
helm history pneuma -n pneuma
helm rollback pneuma <revision> -n pneuma
```

`helm rollback` restores the Kubernetes objects and image tags, not the database. Migrations are forward-only: an
older server does not undo a newer schema and may fail against it. To roll back across a release that applied a
migration:

1. Scale the server to zero: `kubectl -n pneuma scale deploy/pneuma-server --replicas=0`.
2. Restore the database backup taken before the upgrade.
3. Run `helm rollback`, which also restores the replica count.

Rolling back a change that did not include a migration (configuration, resources, an image with no schema change)
needs only `helm rollback`.

## Backups

With the bundled Postgres:

```bash
kubectl -n pneuma exec deploy/pneuma-postgres -- pg_dumpall -U pneuma > pneuma-backup.sql
```

This covers Pneuma, LiteGraph, RecallDB, and Less3 metadata. Less3 object data lives on its volume
(`pneuma-less3-data`); back it up with your volume snapshot tooling, or use an external S3 store with its own
durability. Restore by piping the dump into `psql -U pneuma -d postgres` against an empty database server.

## Uninstall

```bash
helm uninstall pneuma -n pneuma
```

Chart-created PersistentVolumeClaims are kept (`keepPersistentVolumeClaims: true`). Reinstalling with the same
release name and namespace reuses them. To delete the data:

```bash
kubectl -n pneuma delete pvc -l app.kubernetes.io/instance=pneuma
kubectl delete namespace pneuma
```

## minikube quick start

```bash
minikube/start.sh          # Windows: minikube\start.bat
minikube/port-forward.sh   # Windows: minikube\port-forward.bat
```

`start.sh` starts a minikube profile named `pneuma` (8 GB memory, 4 CPUs, 40 GB disk; override with
`MINIKUBE_MEMORY`, `MINIKUBE_CPUS`, `MINIKUBE_DISK`) and installs the chart with `minikube/values-minikube.yaml`.
Extra arguments go to `helm upgrade --install`. `OLLAMA=1` also deploys Ollama (start minikube with 12 GB or more).
`port-forward.sh` forwards every service in the release to the ports in `docker/PORTS.md`. Then open
http://localhost:3010 and log in with `admin@pneuma` / `password`.

`minikube/stop.sh` stops the cluster and keeps its data; `--uninstall` removes the release first; `--delete`
deletes the profile and everything in it. See `minikube/README.md`.

## Troubleshooting

| Symptom | Check |
|---|---|
| `helm install` fails with "server.replicaCount > 1 requires ..." | See "Scaling". The chart refuses an unsafe combination. |
| Server pod stuck in `Init:` | `kubectl -n pneuma logs <pod> -c wait-for-database` (or `-c wait-for-litegraph`, ...). The named dependency is not accepting connections; check its pod. |
| `ImagePullBackOff` | The tag does not exist or the registry needs credentials (`global.imagePullSecrets`). |
| PVC `Pending` | No default StorageClass. Set `global.storageClass` or `*.persistence.storageClass`. |
| Server restarts during first boot | `kubectl -n pneuma logs <pod> --previous`. If migrations are slow, raise `server.startupProbe.failureThreshold`. |
| Server running but not ready | `kubectl -n pneuma port-forward svc/pneuma-server 8080:8080` and `curl http://127.0.0.1:8080/v1.0/api/health/ready`; the `reason` field says what is missing. |
| Dashboard login fails with a network error | The browser cannot reach the API URL on the login page. Port-forward the server to 8080, or type the Ingress API host. |
| Settings page changes disappear | Expected: they are pod-local. Put them in `server.config` and run `helm upgrade`. |
| Uploads over 1 MB fail through the Ingress | Set the controller's body-size limit (`nginx.ingress.kubernetes.io/proxy-body-size`). |
| Crawler pages fail to render | Raise `server.shmSize` (Chromium's shared memory) and `server.resources.limits.memory`. |
| LiteGraph or RecallDB fail to start against external Postgres | The `litegraph` and `recalldb` databases must exist, and `vector` must be installed in `recalldb`. |
| `port-forward` reports the address is in use | Another process, often the docker compose stack, holds the port. Stop it first. |
