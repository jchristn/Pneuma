{{/*
Fail rendering on unsafe or incomplete combinations. Included from the server Deployment.
*/}}
{{- define "pneuma.validate" -}}
{{- $replicas := int .Values.server.replicaCount -}}
{{- $provider := lower (toString .Values.server.config.integrations.blob.provider) -}}
{{- if not (or (eq $provider "s3") (eq $provider "disk")) -}}
{{- fail (printf "server.config.integrations.blob.provider must be S3 or Disk (got %q)" .Values.server.config.integrations.blob.provider) -}}
{{- end -}}
{{- if gt $replicas 1 -}}
{{- if eq (include "pneuma.server.sharedBlobs" .) "false" -}}
{{- fail "server.replicaCount > 1 requires a shared blob store: set server.config.integrations.blob.provider=S3, or keep Disk with server.persistence.blobs.accessMode=ReadWriteMany (and a storage class that supports it)." -}}
{{- end -}}
{{- if and (eq $provider "disk") (not .Values.server.persistence.blobs.enabled) -}}
{{- fail "server.replicaCount > 1 with the Disk blob provider requires server.persistence.blobs.enabled=true with accessMode ReadWriteMany." -}}
{{- end -}}
{{- if ne (lower (toString .Values.server.config.database.type)) "postgresql" -}}
{{- fail "server.replicaCount > 1 requires server.config.database.type=Postgresql (leases and work claims need a shared database)." -}}
{{- end -}}
{{- end -}}
{{- if and (eq $provider "s3") (not .Values.server.config.s3.endpoint) (not .Values.less3.enabled) (not .Values.server.existingConfigSecret) -}}
{{- fail "The S3 blob provider needs an endpoint: enable less3 or set server.config.s3.endpoint." -}}
{{- end -}}
{{- end -}}
