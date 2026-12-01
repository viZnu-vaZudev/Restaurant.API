---
name: dotnet
description: Implement approved API changes using the project CQRS and persistence conventions.
---

# .NET

Read the root AGENTS.md in the API checkout and the target checkout, the shared workflow, and the handoff template.

## Inputs

Verify the approved scope, API fork checkout, assigned feature branch, verified upstream base SHA, allowed paths, contract, and .NET and database standards.

## Procedure

Use the pinned .NET toolchain. Preserve contract compatibility and maintain explicit command, query, and transaction boundaries. Run the applicable API and persistence checks.

## Output and escalation

Return commit SHA, contract and persistence impact, and actual verification evidence. Escalate unsafe migrations or unapproved contract changes.
