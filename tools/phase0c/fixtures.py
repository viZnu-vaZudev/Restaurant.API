"""Synthetic data only. Scenario names and expected outcomes form the rehearsal matrix."""

from copy import deepcopy
from hashlib import sha256

from guards import ALLOW, BLOCK, UNVERIFIED, POLICY


def valid():
    content = b"# Synthetic requirement v1\n"
    requirement = {"id": "synthetic-001", "version": "v1", "sha256": sha256(content).hexdigest()}
    upstream = POLICY["upstream_repository"]
    fork = POLICY["repositories"][upstream]
    route = {"upstream": upstream, "head": "phase-0c/test/example", "head_sha": "a" * 40}
    return {
        "work_id": "synthetic-work",
        "developer_id": POLICY["developer_id"],
        "requirement": requirement,
        "observed_version": "v1",
        "content": content,
        "repository": {"upstream": upstream, "fork": fork, "parent": upstream, "base": "main"},
        "route": route,
        "approval": {**requirement, "author_id": POLICY["owner_id"], "decision": "approved"},
        "ready": True,
        "depends_on": {"synthetic-dependency": "v2"},
        "dependency_evidence": {"synthetic-dependency": {"ready": True, "revision": "v2"}},
        "allowed_paths": ["fixtures/example.txt"],
        "changes": [{"operation": "modify", "path": "fixtures/example.txt", "mode": "100644"}],
        "publication": {
            **requirement, **route, "fork": fork, "base": "main", "work_id": "synthetic-work",
            "author_id": POLICY["owner_id"], "decision": "publish",
        },
    }


def scenarios():
    yield "valid", valid(), set(), "execution", ALLOW
    pairs = [
        ("identity", "developer_id", POLICY["owner_id"]),
        ("owner_approval", "approval", {**valid()["approval"], "author_id": POLICY["developer_id"]}),
        ("requirement_version", "observed_version", "v2"),
        ("requirement_hash", "content", b"changed bytes"),
        ("repository_routing", "repository", {**valid()["repository"], "parent": "other/Repository"}),
        ("ready", "ready", False),
        ("dependencies", "dependency_evidence", {"synthetic-dependency": {"ready": True, "revision": "v1"}}),
        ("scope", "changes", [{**valid()["changes"][0], "path": "../outside.txt"}]),
        ("publication_authorization", "publication", {**valid()["publication"], "head_sha": "b" * 40}),
    ]
    for guard, field, bad in pairs:
        for label, override, expected in [("block", bad, BLOCK), ("unverified", None, UNVERIFIED)]:
            case = valid()
            case[field] = deepcopy(override)
            yield f"{guard}-{label}", case, set(), guard, expected
    case = valid()
    requirement = case["requirement"]
    key = (requirement["id"], requirement["version"], requirement["sha256"], case["work_id"])
    yield "duplicate-block", case, {key}, "duplicate", BLOCK
    yield "duplicate-unverified", valid(), None, "duplicate", UNVERIFIED
