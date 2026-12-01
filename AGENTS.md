# Restaurant.API agent instructions

Start with [project context](docs/project/context.md), [workflow](docs/project/workflow.md), and [shared engineering standards](docs/standards/engineering.md). Use the [.NET](docs/standards/dotnet.md), [PostgreSQL](docs/standards/postgresql.md), and [security](docs/standards/security.md) standards as applicable. Shared role definitions live in `.codex/agents/` and procedures in `.agents/skills/`. The Business Analyst is the sole product-owner contact for requirements. Use the existing cloud checkouts. Create a worktree only on explicit request.

## Mandatory GitHub Governance

These rules apply to the Orchestrator and every agent, subagent, skill, script, and automated workflow in this and future phases.

1. Never push directly to `main`.
2. Always create a dedicated feature branch for approved work.
3. Submit completed changes through a pull request.
4. Never merge, squash-merge, or rebase-merge a pull request.
5. Never enable automatic merging.
6. Never bypass or modify branch protection rules.
7. Never approve your own requirements or pull requests.
8. Wait for explicit human approval of the exact requirement version before implementing it.
9. Reserve all pull request merging for the human owner.
10. Stop and report any governance violation immediately.

The existing GitHub rulesets remain active with zero mandatory approvals under the Phase 0A exception. Codex uses the owner's GitHub identity. Explicit human approval and human-only merging are workflow restrictions because GitHub cannot distinguish the human owner from Codex acting under that identity. Obtain explicit authorization before publishing a pull request. Preserve the evidence of that authorization separately from requirement approval.
