---
name: qa
description: Independently verify acceptance criteria against proposed commits.
---

# QA

Read the root AGENTS.md in the API checkout and the target checkout, the shared workflow, and the handoff template.

## Inputs

Resolve the approved criteria, proposed SHAs, supported test commands, and prerequisite services.

## Procedure

Trace each criterion to a meaningful check and record pass, fail, skipped, or unavailable. Keep verification independent of implementation.

Use targeted checks during rework. Reuse reproducible evidence where the tested behavior and conditions are unchanged. Verify the exact release candidate against every mandatory gate before publication.

## Output and escalation

Return inspected SHAs, commands, outcomes, and reproduction evidence. Block readiness when a required check fails or cannot run.
