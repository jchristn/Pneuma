#!/usr/bin/env python3
"""Offline tests for the graph explorer, graph curation, entity resolution, provenance, audit verification, and health probe methods.

A loopback HTTP server records what the SDK sends and answers with canned JSON, so these run without a Pneuma server.

Runnable directly (``python tests/test_graph.py``) or with pytest.
"""

import json
import os
import sys
import threading
from http.server import BaseHTTPRequestHandler, HTTPServer
from urllib.parse import parse_qs, urlparse

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from pneuma_sdk import PneumaClient, PneumaError  # noqa: E402

RECORDED = []
RESPONSE = {"status": 200, "body": {}}


class _Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):  # silence the default stderr logging
        pass

    def _handle(self):
        raw = self.rfile.read(int(self.headers.get("Content-Length") or 0))
        url = urlparse(self.path)
        RECORDED.append({
            "method": self.command,
            "path": url.path,
            "query": parse_qs(url.query, keep_blank_values=True),
            "auth": self.headers.get("Authorization"),
            "body": json.loads(raw) if raw else None,
        })
        status = RESPONSE["status"]
        self.send_response(status)
        if status == 204:
            self.send_header("Content-Length", "0")
            self.end_headers()
            return
        payload = json.dumps(RESPONSE["body"]).encode()
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)

    do_GET = _handle
    do_POST = _handle
    do_PUT = _handle
    do_DELETE = _handle


def _respond(body, status=200):
    RESPONSE["status"] = status
    RESPONSE["body"] = body


def _server():
    server = HTTPServer(("127.0.0.1", 0), _Handler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    return server


def test_graph_provenance_and_health():
    RECORDED.clear()
    server = _server()
    try:
        client = PneumaClient(f"http://127.0.0.1:{server.server_port}", token="tok")

        # Graph explorer.
        _respond({"objects": [{"id": "n1", "name": "Ada Lovelace"}], "totalRecords": 1})
        page = client.list_subject_graph_nodes("sub_1", type="Person", q="ada", include_system=True, max_results=25)
        sent = RECORDED[-1]
        assert sent["method"] == "GET"
        assert sent["path"] == "/v1.0/subjects/sub_1/graph/nodes"
        assert sent["query"] == {"type": ["Person"], "q": ["ada"], "includeSystem": ["true"], "maxResults": ["25"]}
        assert sent["auth"] == "Bearer tok"
        assert page["objects"][0]["name"] == "Ada Lovelace"

        client.list_subject_graph_nodes("sub_1")
        assert "includeSystem" not in RECORDED[-1]["query"]

        _respond({"subjectId": "sub_1", "nodeTypes": [{"type": "Person", "count": 3}], "truncated": False})
        assert client.get_subject_graph_types("sub_1")["nodeTypes"][0]["count"] == 3
        assert RECORDED[-1]["path"] == "/v1.0/subjects/sub_1/graph/types"

        _respond({"nodes": [], "edges": []})
        client.get_graph_subgraph("n1", depth=2)
        assert RECORDED[-1]["path"] == "/v1.0/graph/nodes/n1/subgraph"
        assert RECORDED[-1]["query"] == {"depth": ["2"], "maxNodes": ["100"], "maxEdges": ["300"]}

        _respond({"found": True, "nodes": [], "edges": [], "visited": 7})
        assert client.find_graph_path("n1", "n2")["visited"] == 7
        assert RECORDED[-1]["query"] == {"from": ["n1"], "to": ["n2"], "maxDepth": ["4"]}

        _respond({"nodeId": "n1", "curated": False, "sources": [], "excerpts": []})
        client.get_graph_node_provenance("n1")
        assert RECORDED[-1]["path"] == "/v1.0/graph/nodes/n1/provenance"

        # Graph curation.
        _respond({"id": "n1"}, 201)
        client.create_graph_node("sub_1", "Person", "Ada", reason="missing")
        assert RECORDED[-1]["method"] == "POST"
        assert RECORDED[-1]["path"] == "/v1.0/graph/nodes"
        assert RECORDED[-1]["body"] == {"subjectId": "sub_1", "nodeType": "Person", "name": "Ada", "reason": "missing"}

        _respond({"id": "n1"})
        client.update_graph_node("n1", name="Ada Lovelace", reason="full name")
        assert RECORDED[-1]["method"] == "PUT"
        assert RECORDED[-1]["body"] == {"name": "Ada Lovelace", "reason": "full name"}

        _respond({"id": "gedit_1", "operation": "Delete"})
        client.delete_graph_node("n1", suppress=True, reason="duplicate")
        assert RECORDED[-1]["method"] == "DELETE"
        assert RECORDED[-1]["query"] == {"suppress": ["true"], "reason": ["duplicate"]}

        _respond({"id": "e1"}, 201)
        client.create_graph_edge("n1", "n2", "KNOWS", confidence=0.9)
        assert RECORDED[-1]["path"] == "/v1.0/graph/edges"
        assert RECORDED[-1]["body"] == {"fromNodeId": "n1", "toNodeId": "n2", "edgeType": "KNOWS", "confidence": 0.9}

        _respond({"id": "e1"})
        client.update_graph_edge("e1", edge_type="MENTORED")
        assert RECORDED[-1]["path"] == "/v1.0/graph/edges/e1"
        assert RECORDED[-1]["body"] == {"edgeType": "MENTORED"}

        client.delete_graph_edge("e1")
        assert RECORDED[-1]["query"] == {"suppress": ["true"]}
        client.delete_graph_edge("e1", suppress=False)
        assert RECORDED[-1]["query"] == {"suppress": ["false"]}

        _respond({"objects": []})
        client.list_graph_edits("sub_1", entity_id="n1", max_results=10)
        assert RECORDED[-1]["path"] == "/v1.0/subjects/sub_1/graph/edits"
        assert RECORDED[-1]["query"] == {"entityId": ["n1"], "maxResults": ["10"]}

        _respond({"id": "gedit_1"})
        client.get_graph_edit("gedit_1")
        assert RECORDED[-1]["path"] == "/v1.0/graph/edits/gedit_1"

        _respond({"id": "gedit_2", "revertsEditId": "gedit_1"})
        assert client.revert_graph_edit("gedit_1", reason="mistake")["revertsEditId"] == "gedit_1"
        assert RECORDED[-1]["path"] == "/v1.0/graph/edits/gedit_1/revert"
        assert RECORDED[-1]["body"] == {"reason": "mistake"}

        _respond({"error": "Conflict", "message": "The edit was already reverted."}, 409)
        try:
            client.revert_graph_edit("gedit_1")
            raise AssertionError("a 409 should raise")
        except PneumaError as err:
            assert err.status == 409

        _respond({"objects": []})
        client.list_graph_suppressions("sub_1")
        assert RECORDED[-1]["path"] == "/v1.0/subjects/sub_1/graph/suppressions"

        _respond(None, 204)
        assert client.delete_graph_suppression("gsup_1") is None
        assert RECORDED[-1]["method"] == "DELETE"
        assert RECORDED[-1]["path"] == "/v1.0/graph/suppressions/gsup_1"

        # Provenance and audit.
        _respond({"subjectId": "sub_1", "checked": 1, "results": [{"jobId": "job_1", "status": "Match"}]})
        assert client.verify_subject_provenance("sub_1", max_results=20)["results"][0]["status"] == "Match"
        assert RECORDED[-1]["method"] == "POST"
        assert RECORDED[-1]["path"] == "/v1.0/subjects/sub_1/provenance/verify"
        assert RECORDED[-1]["query"] == {"skip": ["0"], "maxResults": ["20"]}

        _respond({"valid": True, "checked": 42, "unsealedCount": 0})
        assert client.verify_audit_chain(from_sequence=1, max_records=500)["valid"] is True
        assert RECORDED[-1]["path"] == "/v1.0/audit/verify"
        assert RECORDED[-1]["query"] == {"fromSequence": ["1"], "maxRecords": ["500"]}

        # Health probes.
        _respond({"status": "live"})
        assert client.health_live()["status"] == "live"
        assert RECORDED[-1]["path"] == "/v1.0/api/health/live"

        _respond({"status": "starting", "reason": "Migrations running."}, 503)
        ready = client.health_ready()
        assert RECORDED[-1]["path"] == "/v1.0/api/health/ready"
        assert ready == {"status": "starting", "reason": "Migrations running."}
    finally:
        server.shutdown()



def test_node_merge_and_entity_resolution():
    RECORDED.clear()
    server = _server()
    try:
        client = PneumaClient(f"http://127.0.0.1:{server.server_port}", token="tok")

        _respond({"id": "gedit_4", "entityId": "n2", "operation": "Merge"})
        assert client.merge_graph_node("n2", "n1", reason="same person")["operation"] == "Merge"
        assert RECORDED[-1]["method"] == "POST"
        assert RECORDED[-1]["path"] == "/v1.0/graph/nodes/n2/merge"
        assert RECORDED[-1]["body"] == {"intoNodeId": "n1", "reason": "same person"}
        client.merge_graph_node("n2", "n1")
        assert RECORDED[-1]["body"] == {"intoNodeId": "n1"}

        resolution = {"id": "eres_1", "subjectId": "sub_1", "nodeType": "Person", "candidateName": "A. Lovelace",
                      "matchedNodeId": "n1", "score": 0.82, "method": "Similarity", "decision": "Review", "decidedUtc": None}
        _respond({"objects": [resolution], "totalRecords": 1})
        page = client.list_entity_resolutions("sub_1", decision="Review", skip=0, max_results=10)
        assert RECORDED[-1]["method"] == "GET"
        assert RECORDED[-1]["path"] == "/v1.0/subjects/sub_1/entity-resolutions"
        assert RECORDED[-1]["query"] == {"decision": ["Review"], "skip": ["0"], "maxResults": ["10"]}
        assert page["objects"][0]["score"] == 0.82
        client.list_entity_resolutions("sub_1")
        assert RECORDED[-1]["query"] == {}

        _respond(resolution)
        client.get_entity_resolution("eres_1")
        assert RECORDED[-1]["method"] == "GET"
        assert RECORDED[-1]["path"] == "/v1.0/entity-resolutions/eres_1"

        _respond(dict(resolution, decision="Merged", editId="gedit_5"))
        assert client.merge_entity_resolution("eres_1", reason="confirmed")["decision"] == "Merged"
        assert RECORDED[-1]["method"] == "POST"
        assert RECORDED[-1]["path"] == "/v1.0/entity-resolutions/eres_1/merge"
        assert RECORDED[-1]["body"] == {"reason": "confirmed"}

        _respond(dict(resolution, decision="Distinct"))
        assert client.mark_entity_resolution_distinct("eres_1")["decision"] == "Distinct"
        assert RECORDED[-1]["path"] == "/v1.0/entity-resolutions/eres_1/distinct"
        assert RECORDED[-1]["body"] == {}
    finally:
        server.shutdown()


if __name__ == "__main__":
    test_graph_provenance_and_health()
    print("  [PASS] graph, provenance, and health")
    test_node_merge_and_entity_resolution()
    print("  [PASS] node merge and entity resolution")
