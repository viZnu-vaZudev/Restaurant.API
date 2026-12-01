"""Print a copy-ready owner comment. This command never posts it."""

import argparse
import json

from github_evidence import GitHub
from validate import PREFIX, ROOT, Validator, owner_decisions, latest, require


def prepare(check, kind):
    check.repositories()
    main = check.branch(ROOT, "main")
    record, scope = check.requirement(check.issue, main, draft=True)
    require(check.upstream in scope, "repository_outside_approved_scope")
    if kind == "ready":
        issue = check.read(ROOT, f"/issues/{check.issue}", snapshot=True)
        comments = check.reader.comments(ROOT, check.issue, issue["comments"])
        check.comment_snapshots[check.issue] = (issue["comments"], comments)
        rows, invalid = owner_decisions(comments, record, check.issue)
        _, approval_id, approval = latest(rows, {"approve", "withdraw"}, invalid)
        require(approval["decision"] == "approve" and all(approval[key] == value for key, value in record.items()),
                "matching_approval_required")
        record["approval_id"] = approval_id
    if kind == "complete":
        _, _, _, _, (_, ready) = check.requirement(check.issue, main)
        record["ready_id"] = ready[1]
    if kind in {"publish", "withdraw-publication"}:
        if kind == "publish":
            _, _, _, _, (_, ready) = check.requirement(check.issue, main)
            record["ready_id"] = ready[1]
        route = check.candidate()
        check.verify_scope(route, scope[check.upstream])
        record.update(route)
    check.unchanged()
    for issue, (count, comments) in check.comment_snapshots.items():
        require(check.reader.comments(ROOT, issue, count) == comments, "comment_snapshot_changed")
    return PREFIX + json.dumps({"decision": kind, **record}, indent=2)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("decision", choices=["approve", "ready", "withdraw-ready", "complete", "withdraw-completion",
                                               "publish", "withdraw", "withdraw-publication"])
    parser.add_argument("issue", type=int)
    parser.add_argument("route", choices=["API", "UI"])
    parser.add_argument("--head")
    args = parser.parse_args()
    try:
        print(prepare(Validator(GitHub(), args.issue, args.route, args.head), args.decision))
    except Exception as error:
        from github_evidence import Unverified
        from validate import Blocked
        reason = str(error) if isinstance(error, (Blocked, Unverified)) else "malformed_or_unavailable_evidence"
        parser.exit(1, f"Could not prepare comment: {reason}\n")
