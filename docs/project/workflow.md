# Agent workflow

## Requirements and approval

1. The Business Analyst receives all product questions, including questions from specialists. Only the BA interviews the product owner. Ask one to five questions per round and record the timestamped discussion with the [discussion template](../business/discussions/template.md).
2. Resolve blocking questions and prepare the versioned [requirement record](../business/requirements/template.md). Before development, create or reuse one GitHub issue for the requirement. Include the version, finalized requirement, scope, and testable acceptance criteria using the [issue review template](../business/requirements/issue-template.md). Share the issue link and exact version, then request explicit owner approval.
3. The BA accepts changes in chat or from owner-authored GitHub comments and attributable edits. Check GitHub author or editor evidence independently of any name in the text. A body edit supplies proposed content. If editor attribution is unavailable, ask the owner to confirm the change in chat or a fresh GitHub comment. When behavior, scope, or acceptance criteria change, update the existing issue and canonical record, increment the version, and mark the previous approval superseded. Pause affected implementation, share the revised issue, and request approval again.
4. The human owner `viZnu-vaZudev` approves the latest version in chat or a fresh, unedited issue comment. “Okay, you can continue” can count as explicit approval when it directly answers an approval request for one identified version and the owner's authorship is established. Silence, reactions, ambiguous replies, edited approvals, and decisions on earlier versions keep the requirement awaiting approval. Record the decision, author, UTC timestamp, scope, source, and immutable requirement reference with the [approval template](../business/approvals/template.md). Where the Phase 0C report is used, the structured owner comment and canonical commit/hash remain required for its GitHub verdict. A chat approval does not generate that evidence.

## Assignment and verification

5. On verified approval, the BA hands off directly to the Orchestrator. Before authorizing implementation, the Orchestrator independently checks the approval source and confirms the exact version and scope. For GitHub evidence, verify the author against `viZnu-vaZudev` and stable user ID `111299166` when available. Conversation evidence must establish the owner's authorship. A typed name or copied quotation cannot establish authorship. Verify the GitHub identity and repository pair, fetch the upstream and fork refs, and record the upstream base SHA. Branch from that verified upstream SHA without updating either default branch. Escalate unexpected divergence or conflicting refs before proceeding. Record the repository pair and base in the [handoff](handoff-template.md). Assign one writer per overlapping set of paths on dedicated feature branches. For cross-repository work, identify the contract revision, linked work, dependencies, and landing order.
6. The Orchestrator manages internal tasks, GitHub sub-issues where supported and useful, implementation, tests, and review within approved scope. Recipients acknowledge scope, report blockers promptly, and return the result and evidence. Route product questions to the BA. Reassign only after reconciling outstanding work. Halt immediately on a governance violation.
7. QA and Code Reviewer independently inspect the proposed commit for each affected repository. The Orchestrator compares their evidence with the current heads and requests fresh verification of affected checks when heads change. Failed, skipped, or unavailable required checks keep the work blocked.
8. Re-read the current issue and latest owner decision before publication. Prepare a cross-fork PR for each affected repository. Wait for explicit human publication authorization and keep its evidence separate from requirement approval. Verify the repository pair, target branch, and reviewed head SHA before publication. The base is the approved target branch in the matching `viZnu-vaZudev` upstream. The head is `vvvazudev-dev:<feature-branch>` in the corresponding fork. Reference the requirement approval, paired PR if applicable, checks, and known limitations. Notify the owner when the PR is open, with its link, reviewed SHA, test results, and limitations. Only `viZnu-vaZudev` decides and performs upstream merges.

## Review and progress in chat

| Owner message | BA response |
| --- | --- |
| “Okay, you can continue.” | Verify the message answers the approval request for the current version. If so, record approval and hand off. |
| “Add this requirement” or “Change this functionality.” | Clarify the change where needed, revise the same issue, and present a new version for review. |
| “Show me the current progress.” | Report the active role, current task, completed checks, and blockers. Include the issue or PR link when available. |

The BA checks the issue when active and before delegation or publication. The report-only workflow remains owner-dispatched. A GitHub comment or edit does not, by itself, resume this chat or authorize implementation. A separate Codex task started from an integration must independently verify the owner and latest requirement before delegating.

## Identity and isolation

Verify `vvvazudev-dev` on the GitHub authentication path used for work and before remote mutations. Repeat the check after authentication changes. Stop dependent work if the identity or destination cannot be verified, the owner connection is callable, or the repository or PR direction differs from the approved mapping. If an owner browser session is discovered, stop GitHub mutations and report it. See [Decision 0003](../decisions/0003-phase-0a-1-identity-isolation.md) for verification scope.

For specialist assignments, use the [Orchestrator routing procedure](../../.agents/skills/orchestrator/SKILL.md). Native delegation delivers messages. Record durable decisions and handoff outcomes in the relevant project record, issue, or PR when authorized. These gates are procedural in Phase 0B. Phase 0C adds deterministic guards at project-controlled entry points.

## Phase 0C Stage 2 report-only review

The BA follows the [requirement lifecycle](../../tools/phase0c/README.md#requirement-lifecycle) to prepare the canonical document and copy-ready owner comments. The owner posts approval, Ready, and separate publication decisions and dispatches the report-only workflow from upstream API `main`. The Orchestrator reads readiness, publication authorization, and PR metadata independently. Overall PR acceptance requires all three to pass. The owner can withdraw Ready and attest or withdraw dependency completion in fresh comments. Upstream merges remain human-only.
