"""Evaluate already-normalized synthetic observations. No GitHub mutations or network client."""

import hashlib
import json
import re
from pathlib import Path

POLICY = json.loads(Path(__file__).with_name("policy.json").read_text())
ALLOW, BLOCK, UNVERIFIED = "ALLOW", "BLOCK", "UNVERIFIED"


def decide(condition):
    if condition is None:
        return UNVERIFIED
    return ALLOW if condition else BLOCK


def check(observed, required):
    return decide(None if observed is None else observed == required)


def fields(record, expected):
    if record is None:
        return UNVERIFIED
    results = [check(record.get(key), value) for key, value in expected.items()]
    return verdict(results)


def verdict(results):
    if BLOCK in results:
        return BLOCK
    if UNVERIFIED in results:
        return UNVERIFIED
    return ALLOW


def safe_path(path):
    return (
        isinstance(path, str)
        and not any(char in path for char in "\\\0\n\r")
        and all(part not in {"", ".", "..", ".git"} for part in path.split("/"))
    )


def scope_status(changes, allowed):
    if changes is None:
        return UNVERIFIED
    for change in changes:
        operation = change.get("operation")
        if operation not in {"add", "modify", "delete", "rename", "copy"}:
            return BLOCK
        endpoints = [change.get("path")]
        if operation in {"rename", "copy"}:
            endpoints.append(change.get("source"))
        if (
            change.get("mode") not in {"100644", "100755"}
            or not all(safe_path(path) and path in allowed for path in endpoints)
        ):
            return BLOCK
    return ALLOW


def dependencies_status(required, observed):
    if observed is None:
        return UNVERIFIED
    return verdict([
        fields(observed.get(name), {"ready": True, "revision": revision})
        for name, revision in required.items()
    ])


def evaluate(case, reservations):
    requirement = case["requirement"]
    route = case["route"]
    expected_fork = POLICY["repositories"].get(route["upstream"])
    digest = hashlib.sha256(case["content"]).hexdigest() if case["content"] is not None else None
    expectation = {key: requirement[key] for key in ("id", "version", "sha256")}
    identity = case["developer_id"]
    work_key = (requirement["id"], requirement["version"], requirement["sha256"], case["work_id"])

    checks = {
        "identity": check(identity, POLICY["developer_id"]),
        "repository_routing": BLOCK if expected_fork is None else fields(
            case["repository"], {
                "upstream": route["upstream"], "fork": expected_fork,
                "parent": route["upstream"], "base": POLICY["base_ref"],
            },
        ),
        "feature_ref": decide(
            None if route["head"] is None else bool(re.fullmatch(
                re.escape(POLICY["feature_prefix"]) + r"[a-z0-9][a-z0-9-]*", route["head"]
            ))
        ),
        "owner_approval": fields(case["approval"], {
            **expectation, "author_id": POLICY["owner_id"], "decision": "approved",
        }),
        "requirement_version": check(case["observed_version"], requirement["version"]),
        "requirement_hash": check(digest, requirement["sha256"]),
        "ready": check(case["ready"], True),
        "dependencies": dependencies_status(case["depends_on"], case["dependency_evidence"]),
        "scope": scope_status(case["changes"], case["allowed_paths"]),
        "duplicate": decide(None if reservations is None else work_key not in reservations),
    }
    execution = verdict(list(checks.values()))
    if execution == ALLOW:
        reservations.add(work_key)
    publication = fields(case["publication"], {
        **expectation, "author_id": POLICY["owner_id"], "decision": "publish",
        "work_id": case["work_id"], "upstream": route["upstream"], "fork": expected_fork,
        "base": POLICY["base_ref"], "head": route["head"], "head_sha": route["head_sha"],
    })
    checks["publication_authorization"] = publication
    return {"checks": checks, "execution": execution, "publication": verdict([execution, publication])}
