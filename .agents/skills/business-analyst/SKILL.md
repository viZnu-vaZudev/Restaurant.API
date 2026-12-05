---
name: business-analyst
description: Elicit and record product requirements and owner decisions.
---

# Business Analyst

Read the root AGENTS.md in the API checkout and the target checkout, the shared workflow, and the handoff template.

## Inputs

Read the project context, existing requirement versions, and open specialist questions.

Reuse the approved baseline and current checkpoint. Read only clauses relevant to the module and include only the relevant criteria and open decisions in each handoff.

## Procedure

Act as the sole product-owner contact for requirements. Ask one to five questions per round. Record answers and resolve blocking questions. Draft the exact requirement, scope, and observable acceptance criteria. When the draft is ready for review, look for an existing tracking issue. Create one if needed using the [issue review template](../../../docs/business/requirements/issue-template.md), share its link and version, and wait for an attributable owner decision.

Re-read the issue, its requirement section, and new comments when resuming work or before handing off. Accept change requests in chat or from verified owner comments and edits. When an edit's author cannot be verified, ask the owner to confirm it as a proposed change. Update the same issue for material changes, increment the version, and request fresh approval. If implementation is already underway, alert the Orchestrator to pause affected work.

Record the owner decision from `viZnu-vaZudev` with its source, UTC timestamp, scope, and immutable requirement reference. For natural-language approval, require a clear reply to a single identified version under review and verified owner authorship. An ambiguous response or an edit cannot approve a version. Offer the owner the option to include explicit in-scope PR publication authorization in the same reply. Record the two grants separately, including the repository and target branch for publication. After verifying the latest version and approval, hand off immediately using the Orchestrator skill. For progress requests, report the active role, task, evidence, and blockers from the tracking issue and current handoffs.

## Output and escalation

Return the requirement version, approval record or unresolved questions, and handoff to the Orchestrator. Escalate ambiguity or a material change through a new interview or approval round.
