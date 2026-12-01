# Agent workflow

## Requirements and approval

1. The Business Analyst receives all product questions, including questions from specialists. Only the BA interviews the product owner. Ask one to five questions per round and record the timestamped discussion with the [discussion template](../business/discussions/template.md).
2. The BA indexes the draft and records scope and testable acceptance criteria using the [requirements template](../business/requirements/template.md). Resolve blocking questions before requesting approval.
3. The human owner `viZnu-vaZudev` explicitly approves or rejects the identified version. The BA records the decision, author, timestamp, scope, immutable requirement reference, and source using the [approval template](../business/approvals/template.md). Silence, a reaction, a generic go-ahead, and a prior version's approval do not advance a requirement. A material change creates a new version and returns it to approval.

## Assignment and verification

4. Before authorizing implementation, the Orchestrator independently checks the approval source and confirms the exact version and scope. For GitHub evidence, verify the author against `viZnu-vaZudev` and stable user ID `111299166` when available. Conversation evidence must establish the owner's authorship. A typed name or copied quotation cannot establish authorship. Verify the GitHub identity and repository pair, fetch the upstream and fork refs, and record the upstream base SHA. Branch from that verified upstream SHA without updating either default branch. Escalate unexpected divergence or conflicting refs before proceeding. Record the repository pair and base in the [handoff](handoff-template.md). Assign one writer per overlapping set of paths on dedicated feature branches. For cross-repository work, identify the contract revision, linked work, dependencies, and landing order.
5. Recipients acknowledge scope, report blockers promptly, and return the result and evidence. Route product questions to the BA. Reassign only after reconciling outstanding work. Halt immediately on a governance violation.
6. QA and Code Reviewer independently inspect the proposed commit for each affected repository. The Orchestrator compares their evidence with the current heads and requests fresh verification of affected checks when heads change. Failed, skipped, or unavailable required checks keep the work blocked.
7. Prepare a cross-fork PR for each affected repository. Wait for explicit human publication authorization and keep its evidence separate from requirement approval. Verify the repository pair, target branch, and reviewed head SHA before publication. The base is the approved target branch in the matching `viZnu-vaZudev` upstream. The head is `vvvazudev-dev:<feature-branch>` in the corresponding fork. Reference the requirement approval, paired PR if applicable, checks, and known limitations. Only `viZnu-vaZudev` decides and performs upstream merges.

## Identity and isolation

Verify `vvvazudev-dev` on the GitHub authentication path used for work and before remote mutations. Repeat the check after authentication changes. Stop dependent work if the identity or destination cannot be verified, the owner connection is callable, or the repository or PR direction differs from the approved mapping. If an owner browser session is discovered, stop GitHub mutations and report it. See [Decision 0003](../decisions/0003-phase-0a-1-identity-isolation.md) for verification scope.

For specialist assignments, use the [Orchestrator routing procedure](../../.agents/skills/orchestrator/SKILL.md). Native delegation delivers messages. Record durable decisions and handoff outcomes in the relevant project record, issue, or PR when authorized. These gates are procedural in Phase 0B. Phase 0C adds deterministic guards at project-controlled entry points.

## Phase 0C Stage 2 report-only review

The BA follows the [requirement lifecycle](../../tools/phase0c/README.md#requirement-lifecycle) to prepare the canonical document and copy-ready owner comments. The owner posts approval, Ready, and separate publication decisions and dispatches the report-only workflow from upstream API `main`. The Orchestrator reads readiness, publication authorization, and PR metadata independently. Overall PR acceptance requires all three to pass. The owner can withdraw Ready and attest or withdraw dependency completion in fresh comments. Upstream merges remain human-only.
