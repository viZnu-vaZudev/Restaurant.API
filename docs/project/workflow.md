# Agent workflow

## Requirements and approval

1. The Business Analyst receives all product questions, including questions from specialists. Only the BA interviews the product owner. Ask one to five questions per round and record the timestamped discussion with the [discussion template](../business/discussions/template.md).
2. The BA indexes the draft and records scope and testable acceptance criteria using the [requirements template](../business/requirements/template.md). Resolve blocking questions before requesting approval.
3. The owner explicitly approves or rejects the identified version. The BA records the decision and its source using the [approval template](../business/approvals/template.md). Silence, a reaction, a generic go-ahead, and a prior version's approval do not advance a requirement. A material change creates a new version and returns it to approval.

## Assignment and verification

4. Before authorizing implementation, the Orchestrator checks the approval's identity, version, and source, resolves each repository and base SHA, and issues a [handoff](handoff-template.md). Assign one writer per overlapping set of paths on dedicated feature branches. For cross-repository work, identify the contract revision, linked work, dependencies, and landing order.
5. Recipients acknowledge scope, report blockers promptly, and return the result and evidence. Route product questions to the BA. Reassign only after reconciling outstanding work. Halt immediately on a governance violation.
6. QA and Code Reviewer independently inspect the proposed commit for each affected repository. The Orchestrator compares their evidence with the current heads and requests fresh verification of affected checks when heads change. Failed, skipped, or unavailable required checks keep the work blocked.
7. Prepare a PR for each affected repository. Wait for explicit authorization before publishing it. Reference the approval record, paired PR if applicable, checks, and known limitations. Leave the merge decision and merge operation to the human owner.

For specialist assignments, use the [Orchestrator routing procedure](../../.agents/skills/orchestrator/SKILL.md). Native delegation delivers messages. Record durable decisions and handoff outcomes in the relevant project record, issue, or PR when authorized. These gates are procedural in Phase 0B. Phase 0C adds deterministic guards at project-controlled entry points.
