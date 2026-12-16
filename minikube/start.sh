#!/usr/bin/env bash
# Start (or reuse) a minikube cluster and install or upgrade Pneuma into it.
#
# Usage: minikube/start.sh [extra helm args...]
#   OLLAMA=1 minikube/start.sh                 # also deploy Ollama (give minikube 12 GB or more)
#   minikube/start.sh --set server.replicaCount=2
#
# Environment overrides: MINIKUBE_PROFILE (pneuma), MINIKUBE_MEMORY (8192), MINIKUBE_CPUS (4),
# MINIKUBE_DISK (40g), MINIKUBE_DRIVER (minikube default), PNEUMA_NAMESPACE (pneuma), PNEUMA_RELEASE (pneuma),
# HELM_TIMEOUT (20m).

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
CHART="${REPO_ROOT}/k8s/helm/pneuma"
VALUES="${SCRIPT_DIR}/values-minikube.yaml"

PROFILE="${MINIKUBE_PROFILE:-pneuma}"
MEMORY="${MINIKUBE_MEMORY:-8192}"
CPUS="${MINIKUBE_CPUS:-4}"
DISK="${MINIKUBE_DISK:-40g}"
DRIVER="${MINIKUBE_DRIVER:-}"
NAMESPACE="${PNEUMA_NAMESPACE:-pneuma}"
RELEASE="${PNEUMA_RELEASE:-pneuma}"
TIMEOUT="${HELM_TIMEOUT:-20m}"

for cmd in minikube helm kubectl; do
  if ! command -v "${cmd}" >/dev/null 2>&1; then
    echo "error: ${cmd} is not installed or not on PATH" >&2
    exit 1
  fi
done

if minikube status -p "${PROFILE}" >/dev/null 2>&1; then
  echo "minikube profile '${PROFILE}' is already running"
else
  echo "starting minikube profile '${PROFILE}' (memory ${MEMORY} MB, ${CPUS} CPUs, disk ${DISK})"
  START_ARGS=(start -p "${PROFILE}" --memory "${MEMORY}" --cpus "${CPUS}" --disk-size "${DISK}")
  if [[ -n "${DRIVER}" ]]; then
    START_ARGS+=(--driver "${DRIVER}")
  fi
  minikube "${START_ARGS[@]}"
fi

EXTRA_ARGS=()
if [[ "${OLLAMA:-0}" == "1" ]]; then
  EXTRA_ARGS+=(--set ollama.enabled=true)
fi

echo "installing release '${RELEASE}' into namespace '${NAMESPACE}' (this pulls images on first run)"
helm upgrade --install "${RELEASE}" "${CHART}" \
  --kube-context "${PROFILE}" \
  --namespace "${NAMESPACE}" --create-namespace \
  -f "${VALUES}" \
  "${EXTRA_ARGS[@]+"${EXTRA_ARGS[@]}"}" \
  "$@" \
  --wait --timeout "${TIMEOUT}"

kubectl --context "${PROFILE}" -n "${NAMESPACE}" get pods -l "app.kubernetes.io/instance=${RELEASE}"

echo
echo "Pneuma is installed. Run ${SCRIPT_DIR}/port-forward.sh, then open:"
echo "  admin    http://localhost:3010"
echo "  subject  http://localhost:3011"
echo "  user     http://localhost:3012"
echo "  API      http://localhost:8080 (login admin@pneuma / password)"
