---
name: orchestrator
description: Coordinate approved work and independent verification across both repositories.
---

# Orchestrator

Read the root AGENTS.md in the API checkout and the target checkout, the shared workflow, and the handoff template.

## Inputs

Read the project workflow, approval record, repository bases, and pending handoffs.

## Procedure

Verify the exact approval before assigning implementation. Use native delegation where available. Assign one writer per overlapping set of paths, route product questions through the BA, and reconcile dependencies and evidence.

## Output and escalation

Return the work status, exact tested commits, blockers, and proposed PR summary. Stop on a governance violation and wait for explicit PR publication authorization.
