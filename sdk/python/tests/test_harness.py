#!/usr/bin/env python3
"""Pneuma Python SDK test harness.

Runs a small end-to-end smoke test against a live Pneuma server:
  - health check
  - login as admin@pneuma / password
  - list tenants, roles, subjects
  - create a subject
  - submit a link for that subject
  - approve, pin, unpin, and retire an ontology version
  - curate the graph (create, search, update, revert, delete with suppression)
  - verify provenance and the audit chain; probe health live and ready
  - list ingestion jobs

Behavior:
  - Prints PASS/FAIL for each step.
  - Exits non-zero if any step fails.
  - Exits 0 (SKIP) if the server is unreachable.

Runnable directly::

    python tests/test_harness.py [base_url]

Also collectable by pytest (``test_harness`` skips gracefully when the server
is unreachable).
"""

import os
import sys
import uuid

# Make the SDK importable when run directly from the tests/ directory or repo root.
sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

import requests  # noqa: E402

from pneuma_sdk import PneumaClient, PneumaError  # noqa: E402

BASE_URL = os.environ.get("PNEUMA_BASE_URL", "http://127.0.0.1:8080")
ADMIN_EMAIL = os.environ.get("PNEUMA_ADMIN_EMAIL", "admin@pneuma")
ADMIN_PASSWORD = os.environ.get("PNEUMA_ADMIN_PASSWORD", "password")


class _ServerUnreachable(Exception):
    """Raised when the Pneuma server cannot be contacted at all."""


def _pass(name):
    print(f"  [PASS] {name}")


def _fail(name, error):
    print(f"  [FAIL] {name}")
    print(f"         {error}")


def _run(base_url):
    """Run the smoke test. Returns (passed, failed) counts.

    Raises _ServerUnreachable if the server cannot be contacted.
    """
    passed = 0
    failed = 0
    client = PneumaClient(base_url)

    # Health first -- this doubles as the reachability probe.
    try:
        health = client.health()
    except (requests.ConnectionError, requests.Timeout) as exc:
        raise _ServerUnreachable(str(exc))

    try:
        assert health is not None, "health returned no payload"
        _pass("health")
        passed += 1
    except Exception as exc:  # noqa: BLE001
        _fail("health", exc)
        failed += 1

    # Login.
    try:
        result = client.login(ADMIN_EMAIL, ADMIN_PASSWORD)
        assert client.token, "no token stored after login"
        assert isinstance(result, dict) and result.get("token"), "login payload missing token"
        _pass("login")
        passed += 1
    except (requests.ConnectionError, requests.Timeout) as exc:
        raise _ServerUnreachable(str(exc))
    except Exception as exc:  # noqa: BLE001
        _fail("login", exc)
        failed += 1
        # Without a token the rest cannot run meaningfully.
        client.close()
        return passed, failed

    # Read-only listings.
    for name, fn in (
        ("list_tenants", client.list_tenants),
        ("list_roles", client.list_roles),
        ("list_subjects", client.list_subjects),
    ):
        try:
            fn()
            _pass(name)
            passed += 1
        except Exception as exc:  # noqa: BLE001
            _fail(name, exc)
            failed += 1

    # Create a subject.
    created_id = None
    try:
        subject = client.create_subject(
            {
                "displayName": f"SDK Harness Subject {uuid.uuid4().hex[:8]}",
                "type": "Person",
                "description": "Created by the Pneuma Python SDK test harness.",
            }
        )
        created_id = _extract_id(subject)
        assert created_id, f"could not determine subject id from response: {subject!r}"
        _pass("create_subject")
        passed += 1
    except Exception as exc:  # noqa: BLE001
        _fail("create_subject", exc)
        failed += 1

    # Submit a link (only if we have a subject).
    if created_id:
        try:
            client.submit_link(
                created_id,
                url="https://example.com/sdk-harness-sample",
                title="SDK Harness Sample",
            )
            _pass("submit_link")
            passed += 1
        except Exception as exc:  # noqa: BLE001
            _fail("submit_link", exc)
            failed += 1
    else:
        _fail("submit_link", "skipped: no subject id")
        failed += 1

    # Ontology governance: a template draft is approved, pinned, shown, unpinned, and retired.
    if created_id:
        try:
            created = client.create_ontology(f"SDK Harness Ontology {uuid.uuid4().hex[:8]}", template="Default")
            version_id = created["versions"][0]["id"]
            assert created["versions"][0]["status"] == "Draft", "the first version should be a draft"
            assert "Node types:" in client.get_ontology_definition(version_id)["definition"], "definition missing"
            client.approve_ontology_version(version_id, "Harness approval")
            view = client.set_subject_ontology(created_id, version_id)
            assert view["source"] == "Version", f"expected the pinned version to be used: {view!r}"
            assert client.list_ontology_violations(created_id)["totalRecords"] == 0
            client.set_subject_ontology(created_id, None)
            assert client.retire_ontology_version(version_id)["status"] == "Retired"
            client.delete_ontology(created["ontology"]["id"])
            _pass("ontology_lifecycle")
            passed += 1
        except Exception as exc:  # noqa: BLE001
            _fail("ontology_lifecycle", exc)
            failed += 1

    # Graph curation.
    if created_id:
        try:
            node = client.create_graph_node(created_id, "Person", f"Harness Curated {uuid.uuid4().hex[:8]}", reason="Harness")
            found = client.list_subject_graph_nodes(created_id, q="Harness Curated")
            assert any(n["id"] == node["id"] for n in found["objects"]), "the created node should be listed"
            updated = client.update_graph_node(node["id"], content="Edited by the harness.", reason="Add content")
            assert updated["content"] == "Edited by the harness.", "the update should persist"
            edits = client.list_graph_edits(created_id, entity_id=node["id"])
            assert len(edits["objects"]) >= 2, "expected create and update edits"
            revert = client.revert_graph_edit(edits["objects"][0]["id"], reason="Undo")
            assert revert["revertsEditId"] == edits["objects"][0]["id"]
            deleted = client.delete_graph_node(node["id"], suppress=True, reason="Harness cleanup")
            assert deleted["operation"] == "Delete"
            suppressions = client.list_graph_suppressions(created_id)
            suppression = next((x for x in suppressions["objects"] if x.get("editId") == deleted["id"]), None)
            assert suppression, "the delete should record a suppression"
            client.delete_graph_suppression(suppression["id"])
            _pass("graph_curation")
            passed += 1
        except Exception as exc:  # noqa: BLE001
            _fail("graph_curation", exc)
            failed += 1

    # Provenance, audit chain, and health probes.
    try:
        if created_id:
            verify = client.verify_subject_provenance(created_id)
            assert verify["subjectId"] == created_id
        audit = client.verify_audit_chain()
        assert audit["valid"] is True, f"audit chain broken at {audit.get('brokenAtSequence')}: {audit.get('reason')}"
        assert client.health_live()["status"] == "live"
        assert client.health_ready()["status"] in ("ready", "starting", "unavailable")
        _pass("provenance_audit_health")
        passed += 1
    except Exception as exc:  # noqa: BLE001
        _fail("provenance_audit_health", exc)
        failed += 1

    # List jobs.
    try:
        client.list_jobs()
        _pass("list_jobs")
        passed += 1
    except Exception as exc:  # noqa: BLE001
        _fail("list_jobs", exc)
        failed += 1

    client.close()
    return passed, failed


def _extract_id(obj):
    """Best-effort extraction of an entity id from an API response."""
    if isinstance(obj, dict):
        for key in ("id", "guid", "subjectId", "identifier"):
            if obj.get(key):
                return obj[key]
    return None


def main(argv=None):
    argv = argv if argv is not None else sys.argv[1:]
    base_url = argv[0] if argv else BASE_URL

    print("=" * 60)
    print("  Pneuma SDK Test Harness")
    print(f"  Base URL: {base_url}")
    print("=" * 60)

    try:
        passed, failed = _run(base_url)
    except _ServerUnreachable as exc:
        print(f"  [SKIP] Server unreachable at {base_url}: {exc}")
        print("  Skipping harness (exit 0).")
        return 0

    print("-" * 60)
    print(f"  Passed: {passed}  Failed: {failed}")
    print(f"  Result: {'SUCCESS' if failed == 0 else 'FAILURE'}")
    return 0 if failed == 0 else 1


def test_harness():
    """Pytest entry point. Skips when the server is unreachable, fails on any error."""
    try:
        passed, failed = _run(BASE_URL)
    except _ServerUnreachable as exc:
        try:
            import pytest

            pytest.skip(f"Pneuma server unreachable at {BASE_URL}: {exc}")
        except ImportError:
            return
    assert failed == 0, f"{failed} harness step(s) failed"


if __name__ == "__main__":
    sys.exit(main())
