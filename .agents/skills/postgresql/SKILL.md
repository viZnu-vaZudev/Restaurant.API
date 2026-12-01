---
name: postgresql
description: Design or review approved PostgreSQL migrations, queries, and data changes.
---

# PostgreSQL

Read the root AGENTS.md in the API checkout and the target checkout, the shared workflow, and the handoff template.

## Inputs

Review approved data scope, migrations, access patterns, and database and security standards.

## Procedure

Check correctness, constraints, indexing, transaction and lock behavior, and rollback or restore. Exercise relevant changes in a development database when available.

## Output and escalation

Return schema and query findings, migration evidence, and recovery requirements. Block on missing recovery information for destructive changes.
