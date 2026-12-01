# 0003 · Phase 0A.1 GitHub identity isolation

- Status: Accepted for documentation implementation. Publication requires separate authorization.
- Recorded at (UTC): 2026-12-01.
- Owner: `viZnu-vaZudev`.
- Evidence: Phase 0A.1 GitHub permission and fresh-session connector checks in the Codex task conversation.

## Context

[Decision 0001](0001-phase-0a-governance.md) records the earlier shared-owner configuration. This decision supersedes that identity arrangement. [Decision 0002](0002-phase-0b-native-discovery.md) records the existing delegation baseline.

## Decision

| Role | GitHub identity | Authority |
| --- | --- | --- |
| Human owner | `viZnu-vaZudev` (111299166) | Approve exact requirement versions, authorize PR publication separately, and merge upstream. |
| AI developer | `vvvazudev-dev` (264750342) | Develop on dedicated fork branches and publish explicitly authorized cross-fork PRs. |

| Canonical upstream | AI development fork |
| --- | --- |
| `viZnu-vaZudev/Restaurant.API` | `vvvazudev-dev/Restaurant.API` |
| `viZnu-vaZudev/Restaurant.UI` | `vvvazudev-dev/Restaurant.UI` |

Synchronize development by fetching the current upstream base and branching from its verified SHA. Feature branch pushes target the corresponding AI fork. Upstream PRs target the approved upstream base branch from the reviewed fork head. The [workflow](../project/workflow.md) defines owner approval verification and the conditions for stopping work. This decision authorizes no ruleset or permission changes.

## Verification and revisit conditions

GitHub reported push permission on the two forks and no push or admin permission on either original for `vvvazudev-dev`. The fresh-session connector account and installation listings exposed only `vvvazudev-dev`, and its authenticated identity lookup agreed. The former owner selector was rejected before authentication. That evidence establishes connector behavior in the checked session. Revocation of the underlying owner credential and browser isolation remain unverified.

Keep owner sign-in and merging outside agent-accessible browser sessions. Repeat identity, repository, and credential isolation checks when the authentication setup changes. Stop dependent work on unexpected identities, callable owner connections, or unverifiable repository routing.
