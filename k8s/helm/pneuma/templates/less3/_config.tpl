{{/* Less3 system.json (mirrors docker/less3/system.json). */}}
{{- define "pneuma.less3.config" -}}
{
  "EnableConsole": false,
  "ValidateSignatures": false,
  "UseTcpServer": false,
  "HeaderApiKey": "x-api-key",
  "AdminApiKey": {{ .Values.secrets.less3AdminApiKey | toJson }},
  "RegionString": {{ .Values.less3.region | toJson }},
  "Database": {
    "Type": "Postgresql",
    "Hostname": {{ include "pneuma.db.host" . | toJson }},
    "Port": {{ include "pneuma.db.port" . }},
    "Username": {{ include "pneuma.db.username" . | toJson }},
    "Password": {{ include "pneuma.db.password" . | toJson }},
    "DatabaseName": {{ .Values.databases.less3 | toJson }},
    "RequireEncryption": false,
    "LogQueries": false
  },
  "Webserver": {
    "Hostname": "*",
    "Port": 8000,
    "IO": {
      "StreamBufferSize": 65536,
      "MaxRequests": 1024,
      "ReadTimeoutMs": 10000,
      "MaxIncomingHeadersSize": 65536,
      "EnableKeepAlive": false
    },
    "Ssl": { "Enable": false, "MutuallyAuthenticate": false, "AcceptInvalidAcertificates": true },
    "Headers": {
      "IncludeContentLength": true,
      "DefaultHeaders": {
        "Access-Control-Allow-Origin": "*",
        "Access-Control-Allow-Methods": "OPTIONS, HEAD, GET, PUT, POST, DELETE, PATCH",
        "Access-Control-Allow-Headers": "*",
        "Access-Control-Expose-Headers": "",
        "Accept": "*/*",
        "Accept-Language": "en-US, en",
        "Accept-Charset": "ISO-8859-1, utf-8",
        "Cache-Control": "no-cache",
        "Connection": "close"
      }
    },
    "AccessControl": { "DenyList": {}, "PermitList": {}, "Mode": "DefaultPermit" },
    "Debug": { "AccessControl": false, "Routing": false, "Requests": false, "Responses": false }
  },
  "Storage": {
    "TempDirectory": "/less3/temp/",
    "StorageType": "Disk",
    "DiskDirectory": "/less3/disk/"
  },
  "Logging": {
    "SyslogServerIp": "127.0.0.1",
    "SyslogServerPort": 514,
    "MinimumLevel": "Info",
    "LogHttpRequests": false,
    "LogS3Requests": false,
    "LogExceptions": false,
    "LogSignatureValidation": false,
    "ConsoleLogging": true,
    "DiskLogging": false,
    "DiskDirectory": "/less3/logs/"
  },
  "Debug": { "Authentication": false, "S3Requests": false, "Exceptions": false }
}
{{- end -}}
