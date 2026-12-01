# Phase 0C report-only rehearsal

The runner evaluates synthetic observations and records the decisions it would make. It has no network client, publisher, merge operation, or access to owner credentials. An ALLOW result is a fixture outcome. Live GitHub identity, approval provenance, readiness, dependency evidence, and publication authorization are outside this rehearsal.

## Run in Cloud

From the Restaurant.API checkout, run:

```sh
output=$(mktemp -d)
python3 -B tools/phase0c/rehearse.py "$output/evidence"
(cd "$output/evidence" && sha256sum -c SHA256SUMS)
```

After the separately authorized PR is merged, sign in as `viZnu-vaZudev` in the owner-only browser. In the upstream Restaurant.API repository, select **Actions → Phase 0C report-only rehearsal → Run workflow**, select **main**, and run it. Review the job log and download the run's evidence artifact. Check that the recorded revision matches the run SHA and validate the digest manifest. The first hosted dispatch still needs observation.

## Workflow and evidence boundaries

- The upstream workflow gates the manual event, repository ID, owner actor ID, triggering owner, and exact main workflow ref before checkout. It checks out the dispatch SHA and verifies the checkout. The dispatch revision may precede the current tip if main advances while the workflow is queued.
- The workflow grants contents read only, persists no checkout credentials, and uses no repository secrets. Only pinned actions and owner-reviewed code from the dispatch commit execute. No fork checkout, PR event, or candidate command runs.
- GitHub settings were confirmed by the owner. The developer integration cannot read the administrative settings endpoints. Pinned Actions still need to pass the upstream action allowlist on the first hosted run.
- The job timeout is 30 minutes and the supervisor bounds its own processes, permits two tasks, three retries after initial execution, and one replan reservation. It stops on the second matching failure, deadline, retry exhaustion, or a non-retryable failure. Journal entries use fixed stage names and normalized outcomes. No automatic replanning is performed in this rehearsal.
- Reservations, retry counters, and breaker state apply to one run. Checkpoints provide failure evidence and do not enable cross-run recovery. The workflow concurrency group does not provide a durable queue or a duplicate ledger. It does not supervise native Codex sessions or prevent direct connector writes.
- Public artifacts contain synthetic data only and expire. Digests detect corruption when compared to a trusted manifest. A cancellation or platform timeout can prevent artifact upload.
- The owner still controls upstream changes and merges. Underlying owner credential revocation and browser isolation remain unverified.
