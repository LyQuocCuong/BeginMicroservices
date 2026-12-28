{{- define "service.image" -}}
{{ .Values.image.repository | default (printf "shopflow/%s" .Values.name) }}:{{ .Values.image.tag }}
{{- end }}

{{- define "service.container" -}}
image: {{ include "service.image" . }}
env:
  {{- range $name, $value := .Values.env }}
  - { name: {{ $name }}, value: {{ $value | quote }} }
  {{- end }}
  {{- with .Values.database.secretName }}
  - { name: DATABASE, valueFrom: { secretKeyRef: { name: {{ . }}, key: connection } } }
  {{- end }}
securityContext:
  allowPrivilegeEscalation: false
  readOnlyRootFilesystem: true
  capabilities: { drop: [ALL] }
resources: {{- toYaml .Values.resources | nindent 2 }}
{{- end }}

{{- define "service.podSecurity" -}}
automountServiceAccountToken: false
securityContext:
  runAsNonRoot: true
  seccompProfile: { type: RuntimeDefault }
{{- end }}
