---
name: orchestrator
description: Coordinate approved work and independent verification across both repositories.
---

# Orchestrator

Read the root AGENTS.md in the API checkout and the target checkout, the shared workflow, and the handoff template.

## Inputs

Read the project workflow, approval record, repository bases, and pending handoffs.

## Procedure

Verify owner authorship, exact requirement version, AI GitHub identity, and repository pairing before assigning implementation. Record the synchronized upstream base and the fork feature branch in the handoff. Assign one writer per overlapping set of paths, route product questions through the BA, and reconcile dependencies and evidence.

Select the role from the requested responsibility, not the repository alone:

| Responsibility | Role |
| --- | --- |
| Product questions, requirements, and owner approval | business-analyst |
| System boundaries, contract compatibility, or rollout design | architect |
| Interaction, accessibility, or design criteria | ui-ux |
| Angular implementation or frontend tests | angular |
| ASP.NET Core, CQRS, or persistence integration | dotnet |
| SQL, schema, migration safety, or recovery | postgresql |
| Independent acceptance verification | qa |
| Independent diff and risk review | code-reviewer |

Delegate only for a distinct specialist contribution or a required independent gate. Keep one concise checkpoint in the existing handoff record and resume from it. Pass the needed inputs rather than the full conversation or project history.

Read the selected role's `.codex/agents/<role>.toml` and `.agents/skills/<role>/SKILL.md` in the canonical API checkout. Pass the reviewed developer instructions, skill path and applicable procedure, and bounded handoff to a native generic subagent. Ask it to confirm the role, consult the skill, and report checks and evidence. Stop if either role file is missing or the task's scope cannot be verified.

Record the selected role and rationale, delegation mode, role sources, task identifier, inspected SHA or inputs, and actual results or blockers in the handoff. Label this mode **native generic subagent with explicit role instructions**. Retain the named profiles for a future runtime that supports selecting them.

## Output and escalation

Return the work status, exact tested commits, blockers, and proposed PR summary. Stop on a governance violation. Use any verified, explicit in-scope publication grant recorded with the owner’s approval. Recheck the current version, scope, target, and reviewed head before opening the PR. Ask for publication authorization only when the grant is absent, withdrawn, or no longer covers the work. Upstream merging is human-only.
