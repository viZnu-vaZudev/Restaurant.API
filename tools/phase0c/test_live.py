import base64
import copy
import json
import unittest
from unittest.mock import Mock

from github_evidence import GitHub, Unverified, strict_json
from prepare_comment import prepare
from validate import PREFIX, ROOT, IDS, POLICY, Validator, digest

FORK = POLICY["repositories"][ROOT]
BASE, HEAD, DOC = "a" * 40, "b" * 40, "c" * 40
FEATURE = "phase-0c/test/sample"
ISSUE = 12


def encoded(path, content):
    return {"type": "file", "path": path, "size": len(content), "encoding": "base64",
            "sha": "d" * 40, "content": base64.b64encode(content).decode()}


class PublicFixture:
    def __init__(self):
        self.objects = {}
        self.rows = []
        for upstream, fork in POLICY["repositories"].items():
            self.put(upstream, "", id=IDS[upstream], full_name=upstream, fork=False,
                     visibility="public", owner={"id": POLICY["owner_id"]})
            self.put(fork, "", id=IDS[fork], full_name=fork, fork=True, visibility="public",
                     owner={"id": POLICY["developer_id"]}, parent={"id": IDS[upstream], "full_name": upstream})
        self.put(ROOT, "/branches/main", name="main", commit={"sha": BASE})
        self.put(FORK, "/branches/phase-0c%2Ftest%2Fsample", name=FEATURE, commit={"sha": HEAD})
        self.put(ROOT, f"/compare/{DOC}...{BASE}", base_commit={"sha": DOC},
                 merge_base_commit={"sha": DOC}, status="ahead")
        self.put(FORK, f"/compare/{BASE}...{HEAD}", base_commit={"sha": BASE},
                 merge_base_commit={"sha": BASE}, status="ahead")
        self.put(ROOT, f"/issues/{ISSUE}", id=987, number=ISSUE, state="open", updated_at="2026-12-01T10:00:59Z")
        self.manifest = {"id": "sample", "version": "v01", "commit": DOC, "work_id": "work",
                         "scope": {ROOT: ["fixtures/sample.txt"]}, "dependencies": []}
        self.document = b"# Synthetic requirement\n"
        self.sync_manifest()
        self.req_path = "docs/business/requirements/sample/v01.md"
        for sha in (BASE, DOC):
            self.objects[f"/repos/{ROOT}/contents/{self.req_path}?ref={sha}"] = encoded(self.req_path, self.document)
            self.tree(ROOT, sha, [(self.req_path, "100644", "d" * 40),
                                  (self.manifest_path, "100644", "d" * 40)])
        self.tree(FORK, HEAD, [(self.req_path, "100644", "d" * 40),
                               (self.manifest_path, "100644", "d" * 40),
                               ("fixtures/sample.txt", "100644", "e" * 40)])
        self.record = {key: self.manifest[key] for key in ("id", "version", "commit", "work_id")}
        self.record.update(sha256=digest(self.document), manifest_sha256=digest(self.raw_manifest))
        self.route = {"upstream": ROOT, "fork": FORK, "base": "main", "base_sha": BASE,
                      "head": FEATURE, "head_sha": HEAD}
        self.comment("approve", 1)
        self.comment("ready", 2, approval_id=1)
        self.comment("publish", 3, ready_id=2, **self.route)
        self.put(ROOT, "/pulls/3", id=678, number=3, state="open", draft=False, merged=False,
                 created_at="2026-12-01T10:00:10Z", user={"id": POLICY["developer_id"]},
                 base={"sha": BASE, "ref": "main", "repo": {"id": IDS[ROOT], "full_name": ROOT}},
                 head={"sha": HEAD, "ref": FEATURE, "repo": {"id": IDS[FORK], "full_name": FORK}})

    def sync_manifest(self):
        self.manifest_path = f"docs/business/requirements/stage2/{ISSUE}.json"
        self.raw_manifest = json.dumps(self.manifest).encode()
        self.objects[f"/repos/{ROOT}/contents/{self.manifest_path}?ref={BASE}"] = encoded(
            self.manifest_path, self.raw_manifest)

    def comment(self, kind, number, **kwargs):
        stamp = f"2026-12-01T10:00:{number:02d}Z"
        data = {"decision": kind, **self.record, **kwargs}
        self.rows.append({"id": number, "issue_url": f"https://api.github.com/repos/{ROOT}/issues/{ISSUE}",
                          "user": {"id": POLICY["owner_id"]}, "created_at": stamp, "updated_at": stamp,
                          "body": PREFIX + json.dumps(data)})

    def tree(self, repo, commit, entries):
        tree_id = commit[0] * 39 + "f"
        self.put(repo, f"/git/commits/{commit}", sha=commit, tree={"sha": tree_id})
        self.put(repo, f"/git/trees/{tree_id}?recursive=1", sha=tree_id, truncated=False,
                 tree=[{"path": path, "mode": mode, "sha": sha,
                        "type": "commit" if mode == "160000" else "blob"} for path, mode, sha in entries])

    def put(self, repo, path, **kwargs):
        self.objects[f"/repos/{repo}{path}"] = kwargs

    def object(self, path):
        if path not in self.objects:
            raise Unverified("github_http_404")
        result = copy.deepcopy(self.objects[path])
        if path == f"/repos/{ROOT}/issues/{ISSUE}":
            result["comments"] = len(self.rows)
        return result

    def comments(self, repository, issue, count):
        if (repository, issue, count) != (ROOT, ISSUE, len(self.rows)):
            raise Unverified("incomplete_comment_snapshot")
        return copy.deepcopy(self.rows)


class LiveTests(unittest.TestCase):
    def setUp(self):
        self.api = PublicFixture()

    def check(self, readiness="ALLOW", publication="ALLOW", pr_validation="ALLOW", *, pr=3, head=None):
        result = Validator(self.api, ISSUE, "API", head, pr).run()
        self.assertEqual([result[key]["result"] for key in ("readiness", "publication", "pr_validation")],
                         [readiness, publication, pr_validation], result)
        return result

    def test_valid_live_observations(self):
        self.check()

    def test_predevelopment_without_candidate(self):
        self.check(publication="UNVERIFIED", pr_validation="UNVERIFIED", pr=None)

    def test_prepublication_without_pr(self):
        self.check(pr_validation="UNVERIFIED", pr=None, head=FEATURE)

    def test_missing_publication_is_independent(self):
        self.api.rows.pop()
        self.check(publication="UNVERIFIED")

    def test_edited_owner_comment_is_unverified_until_fresh_decisions(self):
        self.api.rows[0]["updated_at"] = "2026-12-01T10:00:08Z"
        self.check("UNVERIFIED", "UNVERIFIED")
        self.api.comment("approve", 11)
        self.api.comment("ready", 12, approval_id=11)
        self.api.comment("publish", 13, ready_id=12, **self.api.route)
        self.check(pr_validation="UNVERIFIED", pr=None, head=FEATURE)
        self.check(publication="BLOCK")  # Authorization was posted after PR creation.

    def test_owner_withdrawal(self):
        self.api.comment("withdraw", 4)
        self.check("BLOCK", "BLOCK")

    def test_publication_withdrawal(self):
        self.api.comment("withdraw-publication", 4, **self.api.route)
        self.check(publication="BLOCK")

    def test_lookalike_owner_is_rejected(self):
        self.api.rows[0]["user"]["id"] = POLICY["developer_id"]
        self.check("BLOCK", "BLOCK")

    def test_stale_version(self):
        self.api.record["version"] = "v02"
        self.api.comment("approve", 4)
        self.check("BLOCK", "BLOCK")

    def test_actual_requirement_byte_hash_mismatch(self):
        self.api.record["sha256"] = "0" * 64
        self.api.comment("approve", 4)
        self.check("BLOCK", "BLOCK")

    def test_scope_outside_allowlist(self):
        tree = self.api.objects[f"/repos/{FORK}/git/trees/{'b' * 39}f?recursive=1"]
        tree["tree"][-1]["path"] = "other.txt"
        self.check(publication="BLOCK")

    def test_changed_pr_head_commit(self):
        self.api.objects[f"/repos/{ROOT}/pulls/3"]["head"]["sha"] = "f" * 40
        self.check(pr_validation="BLOCK")

    def test_changed_reviewed_head_in_authorization(self):
        self.api.route["head_sha"] = "f" * 40
        self.api.comment("publish", 4, ready_id=2, **self.api.route)
        self.check(publication="BLOCK")

    def test_truncated_tree(self):
        tree = self.api.objects[f"/repos/{FORK}/git/trees/{'b' * 39}f?recursive=1"]
        tree["truncated"] = True
        self.check(publication="UNVERIFIED")

    def test_unsafe_mode(self):
        tree = self.api.objects[f"/repos/{FORK}/git/trees/{'b' * 39}f?recursive=1"]
        tree["tree"][-1]["mode"] = "120000"
        self.check(publication="BLOCK")

    def test_invalid_fork_identity(self):
        self.api.objects[f"/repos/{FORK}"]["parent"]["id"] = IDS[FORK]
        self.check("BLOCK", "BLOCK", "BLOCK")

    def test_api_failure_for_required_git_evidence(self):
        del self.api.objects[f"/repos/{FORK}/git/commits/{HEAD}"]
        self.check(publication="UNVERIFIED")

    def test_changed_comments_during_collection(self):
        original = self.api.comments
        self.api.comments = Mock(side_effect=[original(ROOT, ISSUE, 3), []])
        self.check("UNVERIFIED", "UNVERIFIED", "UNVERIFIED")

    def test_wrong_comment_provenance(self):
        self.api.rows[0]["issue_url"] += "0"
        self.check("UNVERIFIED", "UNVERIFIED")

    def test_dependency_cycle(self):
        self.api.manifest["dependencies"] = [{"issue": ISSUE, "version": "v01", "commit": DOC, "sha256": "0" * 64}]
        self.api.sync_manifest()
        self.check("BLOCK", "BLOCK")

    def test_copy_ready_owner_comments(self):
        for name in ("approve", "ready", "publish"):
            check = Validator(self.api, ISSUE, "API", FEATURE)
            value = strict_json(prepare(check, name)[len(PREFIX):])
            self.assertEqual(value["decision"], name)
            self.assertEqual(value["sha256"], digest(self.api.document))
            if name == "publish":
                self.assertEqual(value["head_sha"], HEAD)

    def test_malformed_owner_decision(self):
        self.api.rows[0]["body"] = PREFIX + '{"decision":"approve","decision":"withdraw"}'
        self.check("UNVERIFIED", "UNVERIFIED")


class ReaderTests(unittest.TestCase):
    def test_incomplete_pagination_is_unverified(self):
        api = GitHub()
        api.get = Mock(return_value=([{"id": 1}], ""))
        with self.assertRaisesRegex(Unverified, "incomplete_comment_snapshot"):
            api.comments(ROOT, ISSUE, 2)

    def test_complete_pagination(self):
        api = GitHub()
        api.get = Mock(side_effect=[([{"id": 1}], 'rel="next"'), ([{"id": 2}], "")])
        self.assertEqual(api.comments(ROOT, ISSUE, 2), [{"id": 1}, {"id": 2}])

    def test_transport_failure_consumes_at_most_three_retries(self):
        api = GitHub()
        api.opener = Mock()
        api.opener.open.side_effect = TimeoutError
        with self.assertRaises(Unverified):
            api.get(f"/repos/{ROOT}")
        self.assertEqual(api.opener.open.call_count, 4)
