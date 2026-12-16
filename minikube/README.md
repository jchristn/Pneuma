# minikube

Runs the Pneuma Helm chart (`k8s/helm/pneuma`) on a local minikube cluster with small resource requests.

## Requirements

- minikube, Helm 3.8 or later, and kubectl on `PATH`.
- About 8 GB of memory and 4 CPUs for the minikube VM or container (12 GB with Ollama).
- Free local ports for the forwards: 8080, 3010-3012, 3001, 8601, 8701, 8000, 8600, 8100, 15432. Stop the docker
  compose stack first; it uses the same ports.

## Start

```bash
minikube/start.sh            # Windows: minikube\start.bat
```

This starts (or reuses) the minikube profile `pneuma`, then runs
`helm upgrade --install pneuma k8s/helm/pneuma -n pneuma --create-namespace -f minikube/values-minikube.yaml --wait`.
The first run pulls every image and takes several minutes. Run it again after changing values; it upgrades the
release in place.

Options (environment variables):

| Variable | Default | Meaning |
|---|---|---|
| `MINIKUBE_PROFILE` | `pneuma` | minikube profile, also the kubectl context |
| `MINIKUBE_MEMORY` | `8192` | Memory in MB (applies when the profile is created) |
| `MINIKUBE_CPUS` | `4` | CPUs (applies when the profile is created) |
| `MINIKUBE_DISK` | `40g` | Disk size (applies when the profile is created) |
| `MINIKUBE_DRIVER` | minikube default | For example `docker` or `hyperkit` |
| `PNEUMA_NAMESPACE` | `pneuma` | Namespace |
| `PNEUMA_RELEASE` | `pneuma` | Helm release name |
| `HELM_TIMEOUT` | `20m` | `helm --timeout` |
| `OLLAMA` | unset | `1` also deploys Ollama |

Arguments are passed to Helm, for example `minikube/start.sh --set server.replicaCount=2`.

## Open the dashboards

```bash
minikube/port-forward.sh     # Windows: minikube\port-forward.bat
```

The script forwards every service in the release to the same localhost ports as `docker/PORTS.md`:

| Service | Local URL |
|---|---|
| Pneuma API | http://localhost:8080 |
| Admin dashboard | http://localhost:3010 |
| Subject dashboard | http://localhost:3011 |
| User dashboard | http://localhost:3012 |
| LiteGraph UI | http://localhost:3001 (token `litegraphadmin`) |
| RecallDB dashboard | http://localhost:8601 (token `recalldbadmin`) |
| LiteGraph | http://localhost:8701 |
| DocumentAtom | http://localhost:8000 |
| RecallDB | http://localhost:8600 |
| Less3 | http://localhost:8100 |
| Postgres | localhost:15432 (`pneuma` / `pneuma`) |
| Ollama (when enabled) | http://localhost:11434 |

Log in to the dashboards with `admin@pneuma` / `password`; keep the server URL `http://localhost:8080`. The
dashboards call the API from the browser, so the 8080 forward must be running.

On macOS and Linux the forwards run until Ctrl+C. On Windows each forward runs in a minimized window titled
`pneuma-pf-<service>`; `minikube\port-forward.bat stop` closes them. Forwards reconnect when a pod restarts.

Instead of port-forwarding you can use NodePorts (`--set server.service.type=NodePort` and
`--set dashboards.service.type=NodePort`, then `minikube service -n pneuma --url pneuma-server`); type the
server's URL on the dashboard login page.

## Stop

```bash
minikube/stop.sh               # stop the cluster; the release and data are kept
minikube/stop.sh --uninstall   # uninstall the release (volumes are kept), then stop
minikube/stop.sh --delete      # delete the profile and all of its data
```

Windows: `minikube\stop.bat` with the same options.

See [`docs/KUBERNETES.md`](../docs/KUBERNETES.md) for configuration, scaling, upgrades, and troubleshooting.
