#!/usr/bin/env python3
"""Offline tests for the crawl plan methods.

A loopback HTTP server records what the SDK sends, so these run without a Pneuma server: each application crawler's
settings are sent as given, and an error status raises PneumaError.

Runnable directly (``python tests/test_crawl.py``) or with pytest.
"""

import json
import os
import sys
import threading
from http.server import BaseHTTPRequestHandler, HTTPServer

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from pneuma_sdk import PneumaClient, PneumaError  # noqa: E402

RECORDED = []

PLANS = {
    "SharePoint": {"sharePoint": {"tenantId": "contoso.example", "clientId": "app-1", "clientSecret": "s", "sites": ["https://contoso.example/sites/hr"]}},
    "Sql": {"sql": {"provider": "PostgreSql", "hostname": "db", "databaseName": "hr", "username": "reader", "password": "s", "query": "SELECT * FROM staff", "keyColumn": "id", "mode": "Mapping", "mapping": {"nodeType": "Person", "nameColumn": "name", "edges": [{"edgeType": "WORKS_FOR", "targetNodeType": "Organization", "targetKeyColumn": "dept"}]}}},
    "Confluence": {"confluence": {"baseUrl": "https://site.example", "email": "reader@site.example", "apiToken": "s", "spaces": ["HR"], "includeAttachments": True}},
    "Jira": {"jira": {"baseUrl": "https://site.example", "email": "reader@site.example", "apiToken": "s", "projects": ["HR"]}},
    "ServiceNow": {"serviceNow": {"baseUrl": "https://desk.example", "authentication": "OAuth", "clientId": "app-1", "clientSecret": "s", "tables": ["kb_knowledge"]}},
}


class _Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):  # silence the default stderr logging
        pass

    def _answer(self):
        body = json.loads(self.rfile.read(int(self.headers.get("Content-Length") or 0)))
        RECORDED.append((self.command, self.path, body))
        refused = "/sub_missing/" in self.path
        payload = json.dumps({"error": "NotFound", "message": "Subject not found."} if refused else {"id": "cpl_1", **body}).encode()
        self.send_response(404 if refused else 200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)

    do_POST = _answer
    do_PUT = _answer


def test_crawl_plans():
    RECORDED.clear()
    server = HTTPServer(("127.0.0.1", 0), _Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    try:
        client = PneumaClient(f"http://127.0.0.1:{server.server_port}", token="tok")
        for kind, settings in PLANS.items():
            plan = {"name": kind, "type": kind, **settings}
            assert client.create_crawl_plan("sub_1", plan)["type"] == kind
            assert RECORDED[-1] == ("POST", "/v1.0/subjects/sub_1/crawl-plans", plan)
            client.test_crawl_plan_draft(plan, from_plan_id="cpl_1")
            assert RECORDED[-1] == ("POST", "/v1.0/crawl-plans/test?fromPlanId=cpl_1", plan)
            client.update_crawl_plan("cpl_1", plan)
            assert RECORDED[-1] == ("PUT", "/v1.0/crawl-plans/cpl_1", plan)
        try:
            client.create_crawl_plan("sub_missing", {"name": "x", "type": "Web"})
            raise AssertionError("an unknown subject should raise")
        except PneumaError as error:
            assert error.status == 404
    finally:
        server.shutdown()


if __name__ == "__main__":
    test_crawl_plans()
    print("Crawl plan tests passed.")
