#!/usr/bin/env python3
"""Manual smoke test of the application crawlers against real services, through a running Pneuma server.

For each crawler whose environment variables are set: create a plan, test its connection, run it, print a summary, and
delete the plan with its links (PNEUMA_KEEP=1 keeps them). Crawlers without variables are skipped. Never run in CI.
See "Live smoke tests" in docs/CRAWLING.md for the variables and the setup in each service.

Usage: python3 scripts/crawler-smoke.py [type ...]
"""

import json
import os
import sys
import time
import urllib.error
import urllib.request

FINISHED = {"Succeeded", "PartiallySucceeded", "Failed", "Cancelled", "Held"}


def env(name, default=None):
    return os.environ.get(name) or default


def items(name):
    return [v.strip() for v in (env(name) or "").split(",") if v.strip()]


def sharepoint():
    return "sharePoint", {
        "tenantId": env("SMOKE_SHAREPOINT_TENANT_ID"),
        "clientId": env("SMOKE_SHAREPOINT_CLIENT_ID"),
        "clientSecret": env("SMOKE_SHAREPOINT_CLIENT_SECRET"),
        "sites": items("SMOKE_SHAREPOINT_SITES"),
        "folderPath": env("SMOKE_SHAREPOINT_FOLDER"),
        "authorityUrl": env("SMOKE_SHAREPOINT_AUTHORITY_URL"),
        "graphUrl": env("SMOKE_SHAREPOINT_GRAPH_URL"),
    }


def sql():
    return "sql", {
        "provider": env("SMOKE_SQL_PROVIDER"),
        "hostname": env("SMOKE_SQL_HOSTNAME"),
        "port": int(env("SMOKE_SQL_PORT")) if env("SMOKE_SQL_PORT") else None,
        "databaseName": env("SMOKE_SQL_DATABASE"),
        "schema": env("SMOKE_SQL_SCHEMA"),
        "username": env("SMOKE_SQL_USERNAME"),
        "password": env("SMOKE_SQL_PASSWORD"),
        "encryption": env("SMOKE_SQL_ENCRYPTION", "Preferred"),
        "filename": env("SMOKE_SQL_FILENAME"),
        "query": env("SMOKE_SQL_QUERY"),
        "keyColumn": env("SMOKE_SQL_KEY_COLUMN", "id"),
        "versionColumn": env("SMOKE_SQL_VERSION_COLUMN"),
        "template": env("SMOKE_SQL_TEMPLATE"),
    }


def confluence():
    return "confluence", {
        "baseUrl": env("SMOKE_ATLASSIAN_URL"),
        "email": env("SMOKE_ATLASSIAN_EMAIL"),
        "apiToken": env("SMOKE_ATLASSIAN_TOKEN"),
        "spaces": items("SMOKE_CONFLUENCE_SPACES"),
        "includeAttachments": env("SMOKE_CONFLUENCE_ATTACHMENTS") == "1",
    }


def jira():
    return "jira", {
        "baseUrl": env("SMOKE_ATLASSIAN_URL"),
        "email": env("SMOKE_ATLASSIAN_EMAIL"),
        "apiToken": env("SMOKE_ATLASSIAN_TOKEN"),
        "projects": items("SMOKE_JIRA_PROJECTS"),
    }


def servicenow():
    oauth = env("SMOKE_SERVICENOW_CLIENT_ID") is not None
    return "serviceNow", {
        "baseUrl": env("SMOKE_SERVICENOW_URL"),
        "authentication": "OAuth" if oauth else "Basic",
        "username": None if oauth else env("SMOKE_SERVICENOW_USERNAME"),
        "password": None if oauth else env("SMOKE_SERVICENOW_PASSWORD"),
        "clientId": env("SMOKE_SERVICENOW_CLIENT_ID"),
        "clientSecret": env("SMOKE_SERVICENOW_CLIENT_SECRET"),
        "tables": items("SMOKE_SERVICENOW_TABLES") or ["kb_knowledge"],
    }


ATLASSIAN = ["SMOKE_ATLASSIAN_URL", "SMOKE_ATLASSIAN_EMAIL", "SMOKE_ATLASSIAN_TOKEN"]
SERVICENOW = ["SMOKE_SERVICENOW_CLIENT_ID", "SMOKE_SERVICENOW_CLIENT_SECRET"] if env("SMOKE_SERVICENOW_CLIENT_ID") else ["SMOKE_SERVICENOW_USERNAME", "SMOKE_SERVICENOW_PASSWORD"]

# Plan type -> (settings builder, variables that must be set).
CRAWLERS = {
    "SharePoint": (sharepoint, ["SMOKE_SHAREPOINT_TENANT_ID", "SMOKE_SHAREPOINT_CLIENT_ID", "SMOKE_SHAREPOINT_CLIENT_SECRET", "SMOKE_SHAREPOINT_SITES"]),
    "Sql": (sql, ["SMOKE_SQL_PROVIDER", "SMOKE_SQL_QUERY"]),
    "Confluence": (confluence, ATLASSIAN + ["SMOKE_CONFLUENCE_SPACES"]),
    "Jira": (jira, ATLASSIAN + ["SMOKE_JIRA_PROJECTS"]),
    "ServiceNow": (servicenow, ["SMOKE_SERVICENOW_URL"] + SERVICENOW),
}


def call(method, path, body=None):
    request = urllib.request.Request(
        os.environ["PNEUMA_URL"].rstrip("/") + path, method=method,
        data=None if body is None else json.dumps(body).encode(),
        headers={"Authorization": "Bearer " + os.environ["PNEUMA_TOKEN"], "Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(request, timeout=120) as response:
            text = response.read()
            return json.loads(text) if text else None
    except urllib.error.HTTPError as error:
        raise RuntimeError(f"{method} {path} returned {error.code}: {error.read().decode(errors='replace')[:500]}") from None


def run(kind, build):
    name, settings = build()
    plan = call("POST", f"/v1.0/subjects/{os.environ['PNEUMA_SUBJECT']}/crawl-plans", {
        "name": f"Smoke test: {kind}",
        "type": kind,
        name: {k: v for k, v in settings.items() if v is not None},
        "filter": {"maxObjects": int(env("SMOKE_MAX_OBJECTS", "25"))},
        "labels": ["smoke-test"],
    })
    try:
        test = call("POST", f"/v1.0/crawl-plans/{plan['id']}/test")
        for layer in test["layers"]:
            print(f"    {'ok  ' if layer['success'] else 'FAIL'} {layer['name']}: {layer['message']}")
        if not test["success"]:
            return False
        operation = call("POST", f"/v1.0/crawl-plans/{plan['id']}/start")
        deadline = time.time() + int(env("SMOKE_TIMEOUT_SECONDS", "1800"))
        while operation["status"] not in FINISHED:
            if time.time() > deadline:
                print("    timed out waiting for the run")
                call("POST", f"/v1.0/crawl-plans/{plan['id']}/stop")
                return False
            time.sleep(5)
            operation = call("GET", f"/v1.0/crawl-operations/{operation['id']}")
        counts = ", ".join(f"{c} {operation[c]}" for c in ("enumerated", "added", "updated", "unchanged", "skipped", "failed"))
        print(f"    {operation['status']}: {counts}" + (f" ({operation['error']})" if operation.get("error") else ""))
        return operation["status"] == "Succeeded"
    finally:
        if not env("PNEUMA_KEEP"):
            for _ in range(30):
                try:
                    call("DELETE", f"/v1.0/crawl-plans/{plan['id']}?deleteLinks=true")
                    break
                except RuntimeError as error:
                    if " 409" not in str(error):
                        print(f"    clean-up failed: {error}")
                        break
                    time.sleep(2)


def main():
    missing = [n for n in ("PNEUMA_URL", "PNEUMA_TOKEN", "PNEUMA_SUBJECT") if not env(n)]
    wanted = {a.lower() for a in sys.argv[1:]}
    unknown = wanted - {k.lower() for k in CRAWLERS}
    if unknown:
        print("Unknown crawler: " + ", ".join(sorted(unknown)) + ". Choose from " + ", ".join(CRAWLERS) + ".")
        return 2
    failed = 0
    for kind, (build, required) in CRAWLERS.items():
        if wanted and kind.lower() not in wanted:
            continue
        unset = missing + [n for n in required if not env(n)]
        if unset:
            print(f"SKIP {kind}: set {', '.join(unset)}")
            continue
        print(f"RUN  {kind}")
        try:
            ok = run(kind, build)
        except (RuntimeError, urllib.error.URLError) as error:
            print(f"    {error}")
            ok = False
        print(f"{'PASS' if ok else 'FAIL'} {kind}")
        failed += 0 if ok else 1
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
