# 0004 · Phase 0C live GitHub evidence

- Status: Architecture approved for implementation and review. PR publication requires separate authorization.
- Owner: `viZnu-vaZudev`.

## Decision

Extend the Stage 1 report-only workflow using public GitHub reads, owner-authored decisions, and requirement bytes pinned to upstream API commits. Keep the upstream owner-only dispatch gate, read-only permissions, four repository IDs, and trusted workflow revision. Separate readiness, publication authorization, and existing PR metadata verdicts. Overall PR acceptance requires all three to pass. Require a current owner completion attestation for dependencies and support fresh Ready and completion withdrawals. The Business Analyst generates copy-ready comments. The owner posts each decision and alone merges upstream.

Code and evidence remain inside the existing repository structure and GitHub-hosted workflow. The implementation has no publisher, private credential, or execution path for fork code. Preserve [Decision 0003](0003-phase-0a-1-identity-isolation.md) and earlier historical records.

## Verification and revisit conditions

Stage 1 successfully ran on GitHub Actions. Its archive digest matched between the log and GitHub metadata. Independent artifact checksum verification remains open. The [runner guide](../../tools/phase0c/README.md) records the exact scope and limitations. Stage 2 live fixtures and a hosted Stage 2 dispatch require later authorization. Durable cross-run deduplication, automatic recovery, and enforcement are outside this stage.
