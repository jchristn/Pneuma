{{/* Chart name. */}}
{{- define "pneuma.name" -}}
{{- default .Chart.Name .Values.nameOverride | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{/* Fully qualified release name. */}}
{{- define "pneuma.fullname" -}}
{{- if .Values.fullnameOverride -}}
{{- .Values.fullnameOverride | trunc 63 | trimSuffix "-" -}}
{{- else -}}
{{- $name := default .Chart.Name .Values.nameOverride -}}
{{- if contains $name .Release.Name -}}
{{- .Release.Name | trunc 63 | trimSuffix "-" -}}
{{- else -}}
{{- printf "%s-%s" .Release.Name $name | trunc 63 | trimSuffix "-" -}}
{{- end -}}
{{- end -}}
{{- end -}}

{{/* Chart label. */}}
{{- define "pneuma.chart" -}}
{{- printf "%s-%s" .Chart.Name .Chart.Version | replace "+" "_" | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{/* Component resource name. Usage: include "pneuma.componentName" (dict "root" $ "component" "server") */}}
{{- define "pneuma.componentName" -}}
{{- printf "%s-%s" (include "pneuma.fullname" .root) .component | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{/* Common labels. Usage: include "pneuma.labels" (dict "root" $ "component" "server") */}}
{{- define "pneuma.labels" -}}
helm.sh/chart: {{ include "pneuma.chart" .root }}
{{ include "pneuma.selectorLabels" . }}
app.kubernetes.io/version: {{ .root.Chart.AppVersion | quote }}
app.kubernetes.io/managed-by: {{ .root.Release.Service }}
app.kubernetes.io/part-of: pneuma
{{- end -}}

{{/* Selector labels. Usage: include "pneuma.selectorLabels" (dict "root" $ "component" "server") */}}
{{- define "pneuma.selectorLabels" -}}
app.kubernetes.io/name: {{ include "pneuma.name" .root }}
app.kubernetes.io/instance: {{ .root.Release.Name }}
app.kubernetes.io/component: {{ .component }}
{{- end -}}

{{/* Image reference. Usage: include "pneuma.image" (dict "root" $ "image" .Values.server.image) */}}
{{- define "pneuma.image" -}}
{{- $tag := default (printf "v%s" .root.Chart.AppVersion) .image.tag -}}
{{- printf "%s:%s" .image.repository $tag -}}
{{- end -}}

{{/* Service account name. */}}
{{- define "pneuma.serviceAccountName" -}}
{{- if .Values.serviceAccount.create -}}
{{- default (include "pneuma.fullname" .) .Values.serviceAccount.name -}}
{{- else -}}
{{- default "default" .Values.serviceAccount.name -}}
{{- end -}}
{{- end -}}

{{/* Pod-level settings shared by every pod. */}}
{{- define "pneuma.podCommon" -}}
serviceAccountName: {{ include "pneuma.serviceAccountName" . }}
automountServiceAccountToken: false
{{- with .Values.global.imagePullSecrets }}
imagePullSecrets:
  {{- toYaml . | nindent 2 }}
{{- end }}
{{- end -}}

{{/* Scheduling block. Usage: include "pneuma.scheduling" .Values.server */}}
{{- define "pneuma.scheduling" -}}
{{- with .nodeSelector }}
nodeSelector:
  {{- toYaml . | nindent 2 }}
{{- end }}
{{- with .tolerations }}
tolerations:
  {{- toYaml . | nindent 2 }}
{{- end }}
{{- with .affinity }}
affinity:
  {{- toYaml . | nindent 2 }}
{{- end }}
{{- end -}}

{{/*
PersistentVolumeClaim. Usage:
include "pneuma.pvc" (dict "root" $ "component" "postgres" "name" "data" "persistence" .Values.postgres.persistence)
*/}}
{{- define "pneuma.pvc" -}}
apiVersion: v1
kind: PersistentVolumeClaim
metadata:
  name: {{ include "pneuma.componentName" (dict "root" .root "component" (printf "%s-%s" .component .name)) }}
  labels:
    {{- include "pneuma.labels" (dict "root" .root "component" .component) | nindent 4 }}
  {{- if .root.Values.keepPersistentVolumeClaims }}
  annotations:
    helm.sh/resource-policy: keep
  {{- end }}
spec:
  accessModes:
    - {{ .persistence.accessMode | default "ReadWriteOnce" }}
  {{- $sc := default .root.Values.global.storageClass .persistence.storageClass }}
  {{- if $sc }}
  {{- if eq "-" $sc }}
  storageClassName: ""
  {{- else }}
  storageClassName: {{ $sc | quote }}
  {{- end }}
  {{- end }}
  resources:
    requests:
      storage: {{ .persistence.size | quote }}
{{- end -}}

{{/* Claim name for a component volume. Usage: same dict as pneuma.pvc. */}}
{{- define "pneuma.claimName" -}}
{{- if .persistence.existingClaim -}}
{{- .persistence.existingClaim -}}
{{- else -}}
{{- include "pneuma.componentName" (dict "root" .root "component" (printf "%s-%s" .component .name)) -}}
{{- end -}}
{{- end -}}

{{/* ------------------------------------------------------------------------------------------------------- */}}
{{/* Database connection. The bundled Postgres when enabled, otherwise externalDatabase.                    */}}
{{/* ------------------------------------------------------------------------------------------------------- */}}

{{- define "pneuma.db.host" -}}
{{- if .Values.postgres.enabled -}}
{{- include "pneuma.componentName" (dict "root" . "component" "postgres") -}}
{{- else -}}
{{- required "externalDatabase.host is required when postgres.enabled=false" .Values.externalDatabase.host -}}
{{- end -}}
{{- end -}}

{{- define "pneuma.db.port" -}}
{{- if .Values.postgres.enabled -}}
{{- .Values.postgres.service.port -}}
{{- else -}}
{{- .Values.externalDatabase.port -}}
{{- end -}}
{{- end -}}

{{- define "pneuma.db.username" -}}
{{- if .Values.postgres.enabled -}}
{{- .Values.postgres.username -}}
{{- else -}}
{{- .Values.externalDatabase.username -}}
{{- end -}}
{{- end -}}

{{- define "pneuma.db.password" -}}
{{- if .Values.postgres.enabled -}}
{{- .Values.secrets.postgresPassword -}}
{{- else -}}
{{- required "externalDatabase.password is required when postgres.enabled=false" .Values.externalDatabase.password -}}
{{- end -}}
{{- end -}}

{{/* In-cluster service URLs. */}}
{{- define "pneuma.url.documentatom" -}}
{{- printf "http://%s:%v/" (include "pneuma.componentName" (dict "root" . "component" "documentatom")) .Values.documentatom.service.port -}}
{{- end -}}

{{- define "pneuma.url.recalldb" -}}
{{- printf "http://%s:%v/" (include "pneuma.componentName" (dict "root" . "component" "recalldb")) .Values.recalldb.service.port -}}
{{- end -}}

{{- define "pneuma.url.litegraph" -}}
{{- printf "http://%s:%v/" (include "pneuma.componentName" (dict "root" . "component" "litegraph")) .Values.litegraph.service.port -}}
{{- end -}}

{{- define "pneuma.url.less3" -}}
{{- printf "http://%s:%v" (include "pneuma.componentName" (dict "root" . "component" "less3")) .Values.less3.service.port -}}
{{- end -}}

{{- define "pneuma.url.ollama" -}}
{{- printf "http://%s:%v" (include "pneuma.componentName" (dict "root" . "component" "ollama")) .Values.ollama.service.port -}}
{{- end -}}

{{/* True ("true") when the server's blob store is shared between replicas. */}}
{{- define "pneuma.server.sharedBlobs" -}}
{{- $provider := lower (toString .Values.server.config.integrations.blob.provider) -}}
{{- if eq $provider "s3" -}}
true
{{- else if eq .Values.server.persistence.blobs.accessMode "ReadWriteMany" -}}
true
{{- else -}}
false
{{- end -}}
{{- end -}}

{{/* True ("true") when the server uses the Disk blob provider. */}}
{{- define "pneuma.server.diskBlobs" -}}
{{- if eq (lower (toString .Values.server.config.integrations.blob.provider)) "disk" -}}true{{- else -}}false{{- end -}}
{{- end -}}

{{/* Init container that waits for a TCP port. Usage: include "pneuma.waitFor" (dict "root" $ "name" "postgres" "host" "x" "port" 5432) */}}
{{- define "pneuma.waitFor" -}}
- name: wait-for-{{ .name }}
  image: {{ include "pneuma.image" (dict "root" .root "image" .root.Values.initImage) }}
  imagePullPolicy: {{ .root.Values.initImage.pullPolicy }}
  command:
    - sh
    - -c
    - |
      echo "waiting for {{ .host }}:{{ .port }}"
      until nc -z -w 2 {{ .host }} {{ .port }}; do sleep 2; done
      echo "{{ .host }}:{{ .port }} is accepting connections"
  resources:
    requests:
      cpu: 10m
      memory: 16Mi
    limits:
      cpu: 100m
      memory: 32Mi
{{- end -}}

{{/* Init container that copies a settings file into a writable volume. Usage: include "pneuma.copyConfig" (dict "root" $ "file" "litegraph.json") */}}
{{- define "pneuma.copyConfig" -}}
- name: copy-config
  image: {{ include "pneuma.image" (dict "root" .root "image" .root.Values.initImage) }}
  imagePullPolicy: {{ .root.Values.initImage.pullPolicy }}
  command: ["sh", "-c", "cp /config-src/{{ .file }} /config/{{ .file }}"]
  volumeMounts:
    - name: config-src
      mountPath: /config-src
      readOnly: true
    - name: config
      mountPath: /config
  resources:
    requests:
      cpu: 10m
      memory: 16Mi
    limits:
      cpu: 100m
      memory: 32Mi
{{- end -}}
