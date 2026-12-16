# Kubernetes

`helm/pneuma` is the Helm chart for Pneuma. It deploys the server, the admin, subject, and user dashboards,
DocumentAtom, RecallDB, and LiteGraph, with optional Postgres (pgvector), Less3, and Ollama. It mirrors
`docker/compose.yaml`.

Full guide: [`docs/KUBERNETES.md`](../docs/KUBERNETES.md). Local cluster: [`minikube/`](../minikube/README.md).

## Install

```bash
helm upgrade --install pneuma k8s/helm/pneuma -n pneuma --create-namespace -f my-values.yaml
```

The defaults are an evaluation stack with the credentials from `docker/PORTS.md`. Before exposing it, change every
value under `secrets`, and for production set `postgres.enabled=false` with `externalDatabase.*`.

## Layout

| Path | Contents |
|---|---|
| `helm/pneuma/Chart.yaml` | Chart 0.2.0, app 0.2.0 |
| `helm/pneuma/values.yaml` | Every value, commented |
| `helm/pneuma/values.schema.json` | Type and enum checks for the main values |
| `helm/pneuma/templates/server/` | Server Deployment, Service, `pneuma.json` Secret, PVCs, ServiceMonitor |
| `helm/pneuma/templates/dashboards/` | The three dashboards |
| `helm/pneuma/templates/{postgres,litegraph,documentatom,recalldb,less3,ollama}/` | Dependencies |
| `helm/pneuma/templates/uis/` | Optional third-party UIs |
| `helm/pneuma/templates/_validate.tpl` | Render-time checks (replicas, blob provider, S3 endpoint) |
| `helm/pneuma/files/documentatom.json` | Copy of `docker/documentatom/documentatom.json` |

## Checks

```bash
helm lint k8s/helm/pneuma
helm template pneuma k8s/helm/pneuma > /dev/null
helm template pneuma k8s/helm/pneuma -f minikube/values-minikube.yaml > /dev/null
helm template pneuma k8s/helm/pneuma --set server.replicaCount=2 > /dev/null
# Must fail: several replicas with the Disk blob provider on a ReadWriteOnce volume.
helm template pneuma k8s/helm/pneuma --set server.replicaCount=2 \
  --set server.config.integrations.blob.provider=Disk
```

When `docker/documentatom/documentatom.json` changes, copy it to `helm/pneuma/files/`. When `docker/pneuma.json`
gains settings, add them to `server.config` in `values.yaml` (the server also writes missing fields with their
defaults at startup).
