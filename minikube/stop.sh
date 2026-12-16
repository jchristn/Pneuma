#!/usr/bin/env bash
# Stop the Pneuma minikube cluster.
#
# Usage: minikube/stop.sh              stop the cluster; data and the release are kept
#        minikube/stop.sh --uninstall  uninstall the Helm release first (PVCs are kept), then stop
#        minikube/stop.sh --delete     delete the minikube profile and all of its data
#
# Environment overrides: MINIKUBE_PROFILE (pneuma), PNEUMA_NAMESPACE (pneuma), PNEUMA_RELEASE (pneuma).

set -euo pipefail

PROFILE="${MINIKUBE_PROFILE:-pneuma}"
NAMESPACE="${PNEUMA_NAMESPACE:-pneuma}"
RELEASE="${PNEUMA_RELEASE:-pneuma}"
MODE="${1:-}"

case "${MODE}" in
  "")
    minikube stop -p "${PROFILE}"
    ;;
  --uninstall)
    helm uninstall "${RELEASE}" --kube-context "${PROFILE}" --namespace "${NAMESPACE}" || true
    minikube stop -p "${PROFILE}"
    ;;
  --delete)
    minikube delete -p "${PROFILE}"
    ;;
  *)
    echo "usage: $0 [--uninstall|--delete]" >&2
    exit 1
    ;;
esac
