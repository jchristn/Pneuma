#!/usr/bin/env bash
# Forward the Pneuma services to the same localhost ports docker compose publishes (docker/PORTS.md).
# Only services the release has are forwarded. Each forward restarts if its pod restarts. Ctrl+C stops all.
#
# Environment overrides: MINIKUBE_PROFILE (pneuma; also the kubectl context), KUBE_CONTEXT, PNEUMA_NAMESPACE
# (pneuma), PNEUMA_RELEASE (pneuma).

set -uo pipefail

PROFILE="${MINIKUBE_PROFILE:-pneuma}"
CONTEXT="${KUBE_CONTEXT:-${PROFILE}}"
NAMESPACE="${PNEUMA_NAMESPACE:-pneuma}"
RELEASE="${PNEUMA_RELEASE:-pneuma}"

# component:local-port
FORWARDS=(
  "server:8080"
  "admin-ui:3010"
  "subject-ui:3011"
  "user-ui:3012"
  "litegraph-ui:3001"
  "documentatom-ui:3002"
  "less3-ui:3003"
  "recalldb-dashboard:8601"
  "litegraph:8701"
  "documentatom:8000"
  "recalldb:8600"
  "less3:8100"
  "ollama:11434"
  "postgres:15432"
)

PIDS=()
# Stop every forward loop and kubectl process in this process group on exit.
trap 'trap - EXIT INT TERM; kill 0 >/dev/null 2>&1' EXIT INT TERM

forward() {
  local svc="$1" local_port="$2" remote_port="$3"
  while true; do
    kubectl --context "${CONTEXT}" -n "${NAMESPACE}" port-forward "svc/${svc}" "${local_port}:${remote_port}" >/dev/null 2>&1
    sleep 2
  done
}

for entry in "${FORWARDS[@]}"; do
  component="${entry%%:*}"
  local_port="${entry##*:}"
  selector="app.kubernetes.io/instance=${RELEASE},app.kubernetes.io/component=${component}"
  svc="$(kubectl --context "${CONTEXT}" -n "${NAMESPACE}" get svc -l "${selector}" -o jsonpath='{.items[0].metadata.name}' 2>/dev/null || true)"
  if [[ -z "${svc}" ]]; then
    continue
  fi
  remote_port="$(kubectl --context "${CONTEXT}" -n "${NAMESPACE}" get svc "${svc}" -o jsonpath='{.spec.ports[0].port}')"
  printf "  %-20s http://localhost:%-6s -> svc/%s:%s\n" "${component}" "${local_port}" "${svc}" "${remote_port}"
  forward "${svc}" "${local_port}" "${remote_port}" &
  PIDS+=("$!")
done

if [[ ${#PIDS[@]} -eq 0 ]]; then
  echo "no services found for release '${RELEASE}' in namespace '${NAMESPACE}' (context '${CONTEXT}')" >&2
  exit 1
fi

echo "port-forwards running; press Ctrl+C to stop"
wait
