"""Live read-only evidence collection. GitHub objects are data, never commands."""

import base64
import hashlib
import json
import re
import sys
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import quote

from github_evidence import GitHub, Unverified, strict_json
from guards import ALLOW, BLOCK, UNVERIFIED, POLICY, safe_path, scope_status

ROOT = POLICY["upstream_repository"]
IDS = POLICY["repository_ids"]
PREFIX = "Phase 0C decision v1\n"
SHA = r"[0-9a-f]{40}"
SLUG = r"[a-z0-9][a-z0-9-]{0,63}"
HEAD = r"phase-0c/(?:test/)?[a-z0-9][a-z0-9-]{0,79}"
RECORD = {"id", "version", "commit", "sha256", "manifest_sha256", "work_id"}
ROUTE = {"upstream", "fork", "base", "base_sha", "head", "head_sha"}
SHAPES = {
    "approve": RECORD, "withdraw": RECORD, "ready": RECORD | {"approval_id"},
    "withdraw-ready": RECORD, "complete": RECORD | {"ready_id"}, "withdraw-completion": RECORD,
    "publish": RECORD | ROUTE | {"ready_id"}, "withdraw-publication": RECORD | ROUTE,
}


VERDICTS = ("readiness", "publication", "pr_metadata", "pr_acceptance")


class Blocked(Exception):
    """Authoritative evidence contradicts the policy."""


def require(condition, reason):
    if not condition:
        raise Blocked(reason)


def schema(value, pattern):
    if not isinstance(value, str) or not re.fullmatch(pattern, value):
        raise Unverified("malformed_evidence")
    return value


def positive(value):
    if type(value) is not int or value < 1:
        raise Unverified("invalid_numeric_id")
    return value


def exact(value, keys):
    if not isinstance(value, dict) or set(value) != keys:
        raise Unverified("unexpected_evidence_schema")
    return value


def timestamp(value):
    return datetime.strptime(schema(value, r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ"), "%Y-%m-%dT%H:%M:%SZ")


def digest(data):
    return hashlib.sha256(data).hexdigest()


def as_result(function, evidence):
    try:
        return {"result": ALLOW, "reason": "matched", "evidence": function()}
    except Blocked as error:
        return {"result": BLOCK, "reason": str(error), "evidence": evidence}
    except Unverified as error:
        return {"result": UNVERIFIED, "reason": str(error), "evidence": evidence}
    except (KeyError, TypeError, ValueError, AttributeError, RecursionError):
        return {"result": UNVERIFIED, "reason": "malformed_evidence", "evidence": evidence}


def decision(raw):
    data = strict_json(raw)
    kind = data["decision"]
    exact(data, SHAPES[kind] | {"decision"})
    for key, pattern in {
        "id": SLUG, "work_id": SLUG, "version": r"v[0-9]{2,6}", "commit": SHA,
        "sha256": r"[0-9a-f]{64}", "manifest_sha256": r"[0-9a-f]{64}",
    }.items():
        schema(data[key], pattern)
    if kind in {"ready", "publish", "complete"}:
        positive(data["approval_id" if kind == "ready" else "ready_id"])
    if kind in {"publish", "withdraw-publication"}:
        for key, pattern in {"base": r"main", "head": HEAD, "head_sha": SHA, "base_sha": SHA}.items():
            schema(data[key], pattern)
        if not all(isinstance(data[key], str) and data[key] in IDS for key in ("upstream", "fork")):
            raise Unverified("invalid_decision_route")
    return data


def owner_decisions(comments, record, issue):
    valid = []
    invalid_actor = False
    latest_edit = None
    for comment in comments:
        body = comment["body"]
        if not isinstance(body, str):
            raise Unverified("malformed_comment_body")
        if comment["issue_url"] != f"https://api.github.com/repos/{ROOT}/issues/{issue}":
            raise Unverified("comment_issue_provenance_mismatch")
        if positive(comment["user"]["id"]) != POLICY["owner_id"]:
            invalid_actor |= body.startswith(PREFIX)
            continue
        created = timestamp(comment["created_at"])
        updated = timestamp(comment["updated_at"])
        if updated < created:
            raise Unverified("invalid_comment_timestamps")
        if updated != created:
            latest_edit = max(latest_edit, updated) if latest_edit else updated
            continue
        if not body.startswith(PREFIX):
            continue
        try:
            data = decision(body[len(PREFIX):])
        except (KeyError, TypeError, ValueError, RecursionError) as error:
            raise Unverified("malformed_owner_comment") from error
        if data["id"] == record["id"] and data["work_id"] == record["work_id"]:
            valid.append((created, positive(comment["id"]), data))
    if latest_edit:
        valid = [row for row in valid if row[0] > latest_edit]
        if not valid:
            raise Unverified("edited_owner_comment_requires_fresh_owner_comment")
    return sorted(valid, key=lambda row: row[:2]), invalid_actor


def latest(rows, kinds, invalid_actor=False, *, missing="owner_decision_missing"):
    choices = [row for row in rows if row[2]["decision"] in kinds]
    if not choices:
        if invalid_actor:
            raise Blocked("owner_author_required")
        raise Unverified(missing)
    if len(choices) > 1 and choices[-2][0] == choices[-1][0]:
        raise Unverified("ambiguous_decision_order")
    return choices[-1]


class Validator:
    def __init__(self, reader, issue, route, head=None, pr=None):
        self.reader = reader
        self.issue = positive(issue)
        self.upstream = f"viZnu-vaZudev/Restaurant.{route}"
        require(self.upstream in POLICY["repositories"], "unknown_route")
        self.fork = POLICY["repositories"][self.upstream]
        self.head = schema(head, HEAD) if head else None
        self.pr = positive(pr) if pr is not None else None
        self.snapshots = {}
        self.trees = {}
        self.comment_snapshots = {}
        self.dependency_completions = {}
        self.sources = {"issue": f"https://github.com/{ROOT}/issues/{issue}"}
        if self.pr:
            self.sources["pr"] = f"https://github.com/{self.upstream}/pull/{self.pr}"

    def read(self, repo, suffix="", *, snapshot=False):
        path = f"/repos/{repo}{suffix}"
        data = self.reader.object(path)
        if snapshot:
            if path in self.snapshots and self.snapshots[path] != data:
                raise Unverified("github_snapshot_changed")
            self.snapshots[path] = data
        return data

    def unchanged(self):
        for path, original in self.snapshots.items():
            value = self.reader.object(path)
            # Counter and mergeability fields may change without changing evidence.
            if self.stable(path, value) != self.stable(path, original):
                raise Unverified("github_snapshot_changed")

    @staticmethod
    def stable(path, value):
        if "/pulls/" in path:
            return {key: value[key] for key in ("id", "number", "state", "merged", "draft", "created_at", "head", "base", "user")}
        if "/branches/" in path:
            return value["commit"]["sha"]
        if "/issues/" in path:
            return [value[key] for key in ("id", "number", "state", "comments", "updated_at")]
        return [value[key] for key in ("id", "full_name", "fork", "visibility")] + [
            value["owner"]["id"], (value.get("parent") or {}).get("id"), (value.get("parent") or {}).get("full_name"),
        ]

    def branch(self, repo, name):
        data = self.read(repo, f"/branches/{quote(name, safe='')}", snapshot=True)
        require(data["name"] == name, "branch_name_mismatch")
        return schema(data["commit"]["sha"], SHA)

    def contents(self, repo, path, commit):
        if not safe_path(path):
            raise Unverified("invalid_file_path")
        file = self.read(repo, f"/contents/{quote(path, safe='/')}?ref={commit}")
        blob = schema(file["sha"], SHA)
        # The Contents API can follow a repository symlink. Verify the actual tree entry.
        entry = self.tree(repo, commit).get(path)
        require(entry in {("100644", blob), ("100755", blob)}, "unexpected_requirement_mode")
        data = file
        require(data["type"] == "file" and data["path"] == path, "unexpected_requirement_path")
        if data["encoding"] != "base64" or type(data["size"]) is not int or not 0 <= data["size"] <= 100_000:
            raise Unverified("unsupported_requirement_file")
        content = base64.b64decode(data["content"].replace("\n", ""), validate=True)
        if len(content) != data["size"]:
            raise Unverified("incomplete_requirement_bytes")
        return content

    def repositories(self):
        for upstream, fork in POLICY["repositories"].items():
            for repo, owner, is_fork in [(upstream, POLICY["owner_id"], False), (fork, POLICY["developer_id"], True)]:
                data = self.read(repo, snapshot=True)
                require(
                    positive(data["id"]) == IDS[repo] and data["full_name"] == repo
                    and positive(data["owner"]["id"]) == owner and data["fork"] is is_fork
                    and data["visibility"] == "public",
                    "repository_identity_mismatch",
                )
                if is_fork:
                    require(positive(data["parent"]["id"]) == IDS[upstream]
                            and data["parent"]["full_name"] == upstream, "wrong_fork_parent")

    def ancestry(self, repo, base, head):
        if base == head:
            return
        data = self.read(repo, f"/compare/{base}...{head}")
        require(data["base_commit"]["sha"] == base and data["merge_base_commit"]["sha"] == base
                and data["status"] == "ahead", "base_not_ancestor")

    def requirement(self, issue, main, chain=(), *, draft=False):
        require(issue not in chain, "dependency_cycle")
        if len(chain) >= 4:
            raise Unverified("dependency_depth_limit")
        issue_data = self.read(ROOT, f"/issues/{issue}", snapshot=True)
        state = schema(issue_data["state"], r"open|closed")
        positive(issue_data["id"])
        timestamp(issue_data["updated_at"])
        require("pull_request" not in issue_data and positive(issue_data["number"]) == issue,
                "canonical_issue_mismatch")
        require(state == "open" or bool(chain), "canonical_issue_not_open")
        count = issue_data["comments"]
        if type(count) is not int or not 0 <= count <= 500:
            raise Unverified("invalid_comment_count")
        direct = f"docs/business/requirements/stage2/{issue}.json"
        raw = self.contents(ROOT, direct, main)
        manifest = exact(strict_json(raw), {"id", "version", "work_id", "commit", "dependencies", "scope"})
        identifier = schema(manifest["id"], SLUG)
        version = schema(manifest["version"], r"v[0-9]{2,6}")
        commit = schema(manifest["commit"], SHA)
        work = schema(manifest["work_id"], SLUG)
        path = f"docs/business/requirements/{identifier}/{version}.md"
        self.ancestry(ROOT, commit, main)
        content = self.contents(ROOT, path, commit)
        require(content == self.contents(ROOT, path, main), "requirement_bytes_changed")
        record = {"id": identifier, "version": version, "commit": commit, "sha256": digest(content),
                  "manifest_sha256": digest(raw), "work_id": work}
        scope = manifest["scope"]
        if (not isinstance(scope, dict) or not scope or not set(scope) <= POLICY["repositories"].keys()
                or not all(isinstance(paths, list) and paths and len(paths) <= 100
                           and all(safe_path(path) for path in paths) and len(set(paths)) == len(paths)
                           for paths in scope.values())):
            raise Unverified("invalid_scope_manifest")
        dependencies = manifest["dependencies"]
        if not isinstance(dependencies, list) or len(dependencies) > 8:
            raise Unverified("invalid_dependency_manifest")
        seen = set()
        completion_times = []
        for dep in dependencies:
            exact(dep, {"issue", "version", "commit", "sha256"})
            number = positive(dep["issue"])
            schema(dep["version"], r"v[0-9]{2,6}")
            schema(dep["commit"], SHA)
            schema(dep["sha256"], r"[0-9a-f]{64}")
            if number in seen:
                raise Unverified("duplicate_dependency_entry")
            seen.add(number)
            child, _, rows, invalid, (_, ready) = self.requirement(number, main, (*chain, issue))
            require(all(child[key] == dep[key] for key in ("version", "commit", "sha256")),
                    "dependency_revision_mismatch")
            completed = latest(rows, {"complete", "withdraw-completion"}, invalid,
                               missing="dependency_completion_missing")
            require(completed[2]["decision"] == "complete", "dependency_completion_withdrawn")
            require(completed[0] > ready[0] and completed[2]["ready_id"] == ready[1]
                    and all(completed[2][key] == value for key, value in child.items()),
                    "dependency_completion_does_not_match_ready")
            completion_times.append(completed[0])
            self.dependency_completions[number] = {
                "issue": f"https://github.com/{ROOT}/issues/{number}",
                "commit": child["commit"], "ready_id": ready[1], "completion_id": completed[1],
            }
        if draft:
            return record, scope
        comments = self.reader.comments(ROOT, issue, count)
        # Preserve complete decision observations for a second read.
        self.comment_snapshots[issue] = (count, comments)
        rows, invalid = owner_decisions(comments, record, issue)
        approve = latest(rows, {"approve", "withdraw"}, invalid)
        require(approve[2]["decision"] == "approve", "approval_withdrawn")
        require(all(approve[2][key] == value for key, value in record.items()), "approval_version_or_hash_mismatch")
        ready = latest(rows, {"ready", "withdraw-ready"}, invalid, missing="ready_decision_missing")
        require(ready[2]["decision"] == "ready", "ready_withdrawn")
        require(ready[0] > approve[0] and ready[2]["approval_id"] == approve[1]
                and all(ready[2][key] == value for key, value in record.items()), "ready_does_not_match_approval")
        require(all(ready[0] > completed_at for completed_at in completion_times),
                "ready_predates_dependency_completion")
        return record, scope, rows, invalid, (approve, ready)

    def tree(self, repo, commit):
        key = (repo, commit)
        if key in self.trees:
            return self.trees[key]
        obj = self.read(repo, f"/git/commits/{commit}")
        require(obj["sha"] == commit, "git_commit_mismatch")
        tree = schema(obj["tree"]["sha"], SHA)
        listing = self.read(repo, f"/git/trees/{tree}?recursive=1")
        if listing["sha"] != tree or listing["truncated"] is not False or not isinstance(listing["tree"], list):
            raise Unverified("incomplete_git_tree")
        entries = {}
        seen = set()
        for item in listing["tree"]:
            path = item["path"]
            if not safe_path(path) or path in seen:
                raise Unverified("invalid_tree_paths")
            seen.add(path)
            mode = schema(item["mode"], r"(?:040000|100644|100755|120000|160000)")
            kind = "tree" if mode == "040000" else "commit" if mode == "160000" else "blob"
            if item["type"] != kind:
                raise Unverified("inconsistent_git_tree")
            sha = schema(item["sha"], SHA)
            if kind != "tree":
                entries[path] = (mode, sha)
        self.trees[key] = entries
        return entries

    def candidate(self):
        if self.pr:
            suffix = f"/pulls/{self.pr}"
            self.pr_data = self.read(self.upstream, suffix)
            positive(self.pr_data["id"])
            timestamp(self.pr_data["created_at"])
            require(positive(self.pr_data["number"]) == self.pr, "pr_number_mismatch")
            require("pull_request" not in self.pr_data, "unexpected_pr_payload")
            require(self.pr_data["state"] == "open" and self.pr_data["draft"] is False
                    and self.pr_data["merged"] is False, "pr_not_open_for_review")
            actual = schema(self.pr_data["head"]["ref"], HEAD)
            source = f"/repos/{self.upstream}{suffix}"
            self.stable(source, self.pr_data)
            self.snapshots[source] = self.pr_data
            require(self.head is None or self.head == actual, "pr_head_ref_mismatch")
            self.head = actual
        if self.head is None:
            raise Unverified("candidate_head_missing")
        base = self.branch(self.upstream, "main")
        head = self.branch(self.fork, self.head)
        self.ancestry(self.fork, base, head)
        require(base != head, "candidate_has_no_changes")
        return {"upstream": self.upstream, "fork": self.fork, "base": "main", "base_sha": base,
                "head": self.head, "head_sha": head}

    def verify_scope(self, route, allowed):
        base = self.tree(self.upstream, route["base_sha"])
        head = self.tree(self.fork, route["head_sha"])
        paths = sorted(path for path in base.keys() | head.keys() if base.get(path) != head.get(path))
        require(bool(paths), "candidate_has_no_changes")
        changes = []
        for path in paths:
            modes = {entry[0] for entry in (base.get(path), head.get(path)) if entry}
            require(modes <= {"100644", "100755"}, "unsafe_file_mode")
            changes.append({"operation": "modify", "path": path, "mode": (head.get(path) or base[path])[0]})
        require(scope_status(changes, allowed) == ALLOW, "candidate_outside_approved_scope")
        return len(paths)

    def run(self):
        self.comment_snapshots = {}
        self.dependency_completions = {}
        output = {}

        def setup():
            self.repositories()
            return {"repository_ids": IDS, "canonical_main": self.branch(ROOT, "main")}

        inventory = as_result(setup, self.sources)
        if inventory["result"] != ALLOW:
            return dict.fromkeys(VERDICTS, inventory)

        def ready():
            self.record, self.scope, self.rows, self.invalid, self.decisions = self.requirement(
                self.issue, inventory["evidence"]["canonical_main"])
            require(self.upstream in self.scope, "repository_outside_approved_scope")
            return {**self.sources, **self.record, "approval_id": self.decisions[0][1],
                    "ready_id": self.decisions[1][1], "canonical_main": inventory["evidence"]["canonical_main"],
                    "dependency_completions": list(self.dependency_completions.values())}

        output["readiness"] = as_result(ready, self.sources)
        candidate = as_result(self.candidate, self.sources)

        def publish():
            if candidate["result"] != ALLOW:
                if candidate["result"] == BLOCK:
                    raise Blocked(candidate["reason"])
                raise Unverified(candidate["reason"])
            if output["readiness"]["result"] == BLOCK:
                raise Blocked("matching_ready_evidence_required")
            if output["readiness"]["result"] != ALLOW:
                raise Unverified("matching_ready_evidence_required")
            route = candidate["evidence"]
            count = self.verify_scope(route, self.scope[self.upstream])
            published = latest(self.rows, {"publish", "withdraw-publication"}, self.invalid)
            require(published[2]["decision"] == "publish", "publication_withdrawn")
            require(published[0] > self.decisions[1][0]
                    and published[2]["ready_id"] == self.decisions[1][1]
                    and all(published[2][key] == value for key, value in {**self.record, **route}.items()),
                    "publication_authorization_mismatch")
            if self.pr:
                require(published[0] < timestamp(self.pr_data["created_at"]), "authorization_not_before_pr")
            return {**self.sources, **route, "comment_id": published[1], "changed_path_count": count}

        output["publication"] = as_result(publish, self.sources)

        def existing_pr():
            if not self.pr:
                raise Unverified("no_existing_pr_requested")
            if candidate["result"] != ALLOW:
                if candidate["result"] == BLOCK:
                    raise Blocked(candidate["reason"])
                raise Unverified(candidate["reason"])
            pr = self.pr_data
            route = candidate["evidence"]
            require(positive(pr["user"]["id"]) == POLICY["developer_id"], "unexpected_pr_author")
            for side, repo, ref, sha in [
                ("base", self.upstream, "main", route["base_sha"]),
                ("head", self.fork, route["head"], route["head_sha"]),
            ]:
                pointer = pr[side]
                require(positive(pointer["repo"]["id"]) == IDS[repo] and pointer["repo"]["full_name"] == repo
                        and pointer["ref"] == ref and pointer["sha"] == sha, "pr_route_or_revision_mismatch")
            return {**self.sources, **route, "author_id": pr["user"]["id"]}

        output["pr_metadata"] = as_result(existing_pr, self.sources)

        def consistent():
            self.unchanged()
            for issue, (count, comments) in self.comment_snapshots.items():
                if self.reader.comments(ROOT, issue, count) != comments:
                    raise Unverified("comment_snapshot_changed")
            return {}

        stability = as_result(consistent, self.sources)
        if stability["result"] != ALLOW:
            output = {key: stability if result["result"] == ALLOW else result for key, result in output.items()}
        output["pr_acceptance"] = acceptance(output, self.sources)
        return output


def acceptance(results, sources):
    prerequisites = {key: results[key]["result"] for key in ("readiness", "publication", "pr_metadata")}
    if BLOCK in prerequisites.values():
        result, reason = BLOCK, "pr_acceptance_check_blocked"
    elif all(value == ALLOW for value in prerequisites.values()):
        result, reason = ALLOW, "pr_acceptance_checks_matched"
    else:
        result, reason = UNVERIFIED, "pr_acceptance_evidence_incomplete"
    return {"result": result, "reason": reason, "evidence": {**sources, "prerequisites": prerequisites}}


def live_decisions(issue, route, head, pr):
    sources = {"issue_number": issue}
    try:
        return Validator(GitHub(), issue, route, head, pr).run()
    except (Blocked, Unverified) as error:
        result = {"result": BLOCK if isinstance(error, Blocked) else UNVERIFIED,
                  "reason": str(error), "evidence": sources}
        return dict.fromkeys(VERDICTS, result)
    except Exception:
        # Last-resort boundary. Do not emit raw response bodies, URLs, or tracebacks.
        result = {"result": UNVERIFIED, "reason": "unexpected_validation_failure", "evidence": sources}
        return dict.fromkeys(VERDICTS, result)


def run(issue, route, head, pr, directory):
    decisions = live_decisions(issue, route, head, pr)
    report = {
        "mode": "report-only", "evidence": "public-github", "observed_at": datetime.now(timezone.utc).isoformat(),
        "decisions": decisions, "cross_run_duplicates": "unsupported", "automatic_recovery": "unsupported",
    }
    directory.mkdir(parents=True, exist_ok=True)
    path = directory / "live-report.json"
    path.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    (directory / "LIVE-SHA256SUMS").write_text(f"{digest(path.read_bytes())}  {path.name}\n", encoding="utf-8")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    # Inputs arrive through environment variables, never through generated shell code.
    import os
    try:
        issue = positive(int(os.environ.get("PHASE_ISSUE", "")))
        raw_pr = os.environ.get("PHASE_PR", "")
        pr = positive(int(raw_pr)) if raw_pr else None
    except (ValueError, Unverified):
        issue, pr = None, None
    run(issue, os.environ.get("PHASE_ROUTE"), os.environ.get("PHASE_HEAD"), pr, Path(sys.argv[1]))
