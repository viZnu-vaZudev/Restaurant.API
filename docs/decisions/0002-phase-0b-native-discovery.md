# 0002 · Phase 0B Codex discovery and delegation

- Status: Accepted by the human owner with a managed-runtime limitation.
- Recorded date (UTC): 2026-12-01.
- Scope: Restaurant.API and Restaurant.UI Phase 0B foundation.

The local Codex CLI initially failed to initialize state in its read-only user directory. With authorized local execution, `codex debug prompt-input` contained the corresponding root instructions for each checkout. The native app-server `skills/list` response listed all nine project skills from Restaurant.API with no errors. The Restaurant.UI query reported no API-local skills, consistent with the canonical location.

A managed native subagent completed an independent governance and workflow review after receiving the Code Reviewer skill path. The managed spawn interface used for this check did not select a repository TOML role. The CLI also reported that the API project configuration was untrusted. The named profiles remain available for future verification without a change to project trust in this phase.

The generic native delegation rehearsal establishes a baseline for skill use. The owner subsequently approved native generic delegation with explicitly defined roles and skills for Phase 0B. The independent review rehearsed the interview limit, version-based approval gate, and review evidence tied to commit SHAs. These rules remain procedural pending Phase 0C.

## Named profile follow-up

The installed Codex CLI exposes `codex exec --trust` for persisting project trust. Its user configuration has no explicit trust entry for the canonical API checkout or its workspace. The managed collaboration interface does not expose a named role selector. Local CLI project trust is separate from the managed task's tool interface. The Cloud task CLI exposes environment and branch selection, with no project-trust option.

All nine TOML files parsed and their referenced skill files existed. The nine skills were discovered through the local app server in the initial check. Named profile discovery, execution with configured instructions and skills, and Orchestrator selection remain unverified for all roles. No trust setting was changed. Native CLI verification requires an approved trusted checkout and a Codex session exposing the named spawn selector. The cloud proxy denied the ChatGPT host probe during this follow-up.

## Accepted Cloud delegation

Use the Orchestrator skill to choose the specialist, load its role definition and skill, delegate with explicit instructions, and record the selected role and execution evidence. Retain all nine named profiles for future support. The managed tool does not select these files as native named profiles. The owner approved this limitation and conditional PR publication in the Phase 0B conversation.

### Routing rehearsal evidence

On 2026-12-01 the parent acted as Orchestrator and used native generic delegation with the explicit role instructions and skill for each case. The inputs were read-only rehearsal tasks. No requirement approval or application execution was simulated as a real result.

| Selected role and task identifier | Routing rationale and source files | Inspected revision and actual result |
| --- | --- | --- |
| Angular · `/root/routing_angular` | Frontend loading and error behavior. `.codex/agents/angular.toml` and `.agents/skills/angular/SKILL.md`. | UI `6a39bd6`. Read both instruction files and Angular standards. Blocked hypothetical implementation because the handoff lacked an approved requirement version and verified API contract. |
| PostgreSQL · `/root/routing_postgresql` | Destructive migration and recoverability. `.codex/agents/postgresql.toml` and `.agents/skills/postgresql/SKILL.md`. | API `2f7b8c2`. Read database and security standards. Blocked the hypothetical column drop pending a rollback or restore path and verification evidence. |
| Code Reviewer · `/root/routing_review` | Independent diff and governance review. `.codex/agents/code-reviewer.toml` and `.agents/skills/code-reviewer/SKILL.md`. | API `2f7b8c2`, UI `6a39bd6`. Governance sections matched byte for byte. Committed diffs passed whitespace checks and preserved both READMEs. |
