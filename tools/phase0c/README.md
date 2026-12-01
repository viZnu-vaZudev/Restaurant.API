# Phase 0C report-only rehearsal

Synthetic mode evaluates fixture evidence without reading GitHub. Live mode reads public GitHub evidence. Both modes report decisions and have no publisher, merge operation, or access to owner credentials.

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

## Stage 2 live evidence

The same owner-dispatched workflow offers **synthetic** and **live** modes. Live mode uses unauthenticated GET requests to the public GitHub API. The runner reads only the four pinned Restaurant repositories. It runs no candidate code and cannot push, approve, publish, or merge.

### Requirement lifecycle

1. The Business Analyst drafts the next version at `docs/business/requirements/<id>/vNN.md` on a dedicated API fork branch. This is a documentation proposal. Feature development waits for Ready.
2. Obtain explicit permission to publish the documentation PR. The AI opens it from its API fork, and the human reviews and merges it into API upstream `main`. The owner designates a canonical issue in the API upstream.
3. The Business Analyst records the merged requirement commit in `docs/business/requirements/stage2/<issue-number>.json`. Submit this manifest using the same documentation-only fork PR and human merge process. The separate manifest PR avoids a commit referring to its own hash. The active manifest on upstream `main` is the current version for that issue. The runner verifies that the document commit is an ancestor of upstream `main` and that the current document contains the same bytes.
4. The Business Analyst generates the approval comment in Codex Cloud and gives the owner the **whole comment** to paste into the canonical issue. The owner checks the document and scope, then posts the comment from their account. The Business Analyst generates the Ready comment after GitHub exposes the approval. The owner posts Ready when all dependencies are satisfied and the work can start. If posting sequential decisions within the same second, wait and post a fresh decision so their order is unambiguous.
5. The owner runs **Actions → Phase 0C report-only rehearsal → Run workflow** from API upstream `main`. Choose `live`, enter the issue number and `API` or `UI`, and leave **head** and **pr** blank for the initial readiness check. An ALLOW readiness verdict covers requirements, dependencies, and the approved repository scope. The candidate file diff is checked later, before publication.
6. After implementing and reviewing a candidate, get separate permission to push its branch to the matching fork if needed. The Business Analyst generates the publication comment against the **pushed** branch. The owner reviews the exact base/head pair and pastes the generated comment. Dispatch again using the fork branch in **head**. After separately authorized PR publication, dispatch with the upstream PR number in **pr** to verify its actual metadata and that publication authorization predated creation. Only the human merges.
7. For changed requirements, merge the new version and update the canonical manifest through documentation PRs. Post fresh approval, Ready, and publication decisions as needed. For a withdrawal, post a new owner-authored withdrawal comment and preserve prior comments. An updated candidate or base SHA requires fresh publication authorization.

The manifest has exactly these keys. The `scope` map contains approved file paths keyed by upstream repository. Dependencies use canonical issue number, exact version, full commit SHA, and requirement SHA-256. The dependency must also have a current owner approval and Ready decision, plus a newer owner-authored `complete` comment tied to that exact requirement and Ready comment. The owner posts completion after reviewing the completed work. An open or closed dependency issue can carry that evidence. Matching bytes, Ready alone, or issue closure cannot establish completion. Missing completion is UNVERIFIED. If completion is posted or renewed after the dependent requirement was marked Ready, that requirement needs a fresh Ready decision and separate publication authorization. A later `withdraw-completion` blocks dependent work until the owner posts fresh completion evidence.

```json
{
  "id": "example",
  "version": "v01",
  "work_id": "example-api",
  "commit": "0123456789abcdef0123456789abcdef01234567",
  "dependencies": [],
  "scope": {"viZnu-vaZudev/Restaurant.API": ["fixtures/example.txt"]}
}
```

### Copy-ready comments

The Business Analyst runs these from the API checkout in Cloud, replacing `42` and the branch with the actual issue and reviewed branch. The owner does not calculate hashes, type commit IDs, or construct JSON.

```sh
timeout 105s python3 -B tools/phase0c/prepare_comment.py approve 42 API
timeout 105s python3 -B tools/phase0c/prepare_comment.py ready 42 API
timeout 105s python3 -B tools/phase0c/prepare_comment.py withdraw-ready 42 API
timeout 105s python3 -B tools/phase0c/prepare_comment.py complete 42 API
timeout 105s python3 -B tools/phase0c/prepare_comment.py withdraw-completion 42 API
timeout 105s python3 -B tools/phase0c/prepare_comment.py publish 42 API --head phase-0c/test/example
```

Copy the generated text exactly, including its first line. Post each decision as a **new comment**, outside a Markdown code fence. Ask the Business Analyst to generate the relevant withdrawal comment. After a Ready withdrawal, the owner must post fresh Ready and publication comments to authorize subsequent work. An older publication comment cannot satisfy a new Ready decision. The payload binds the decision to the document commit, exact byte hash, and active manifest hash. Ready links to the approval comment ID, and publication links to Ready and the reviewed base/head commits.

### Reading reports and limits

- `readiness` evaluates requirement and dependency evidence. `publication` evaluates separate owner authorization and candidate scope. `pr_metadata` evaluates the actual PR author, state, route, and revisions. A missing PR makes metadata UNVERIFIED during pre-publication review.
- `pr_acceptance` is ALLOW only when all three checks are ALLOW. Any BLOCK blocks acceptance. Otherwise incomplete evidence leaves it UNVERIFIED. This is a report-only verdict and cannot merge the PR.
- Dependency completion verifies the owner's attestation and its link to the current Ready decision. It does not independently establish which implementation commits were merged or verify those commits' test results.
- Invalid JSON, partial response bodies, inaccessible records, inconsistent pagination, and unexpected validation failures cannot produce ALLOW. An unexpected failure produces a redacted UNVERIFIED report when the process can finish. A hard timeout or canceled job may prevent artifact creation.
- Publication checks require the fork head to contain the current upstream base. Scope is evaluated from complete commit trees. Both ends of a rename appear as changed paths, and changed symlinks or submodules block publication. Incomplete trees, inaccessible records, unsupported files, and changing snapshots are non-ALLOW.
- An owner comment whose GitHub update time differs from its creation time never authorizes work. An observed edit invalidates earlier decisions until fresh comments are posted. GitHub's public REST view has timestamp granularity and does not expose deleted comments or complete edit history. It cannot attest that a comment was never changed in a way absent from the API response. Use new comments and preserve the issue history.
- Live reads have a 50-request budget, a shared three-retry limit, and a 90-second reader deadline. The hosted step has a 105-second process limit. Five comment pages, four levels of requirement traversal, and response size limits protect the run. Larger evidence sets or API rate limits may yield UNVERIFIED.
- The runner verifies the author metadata of recorded GitHub events. It cannot inspect another session's active credentials. Cross-run deduplication and automatic recovery are unsupported. Reports describe a point-in-time snapshot and cannot prevent a later GitHub mutation.
- The workflow emits `live-report.json` and `LIVE-SHA256SUMS`. Run `sha256sum -c LIVE-SHA256SUMS` against downloaded files.

### Stage 1 artifact status

GitHub-hosted run [46695556627](https://github.com/viZnu-vaZudev/Restaurant.API/actions/runs/46695556627) passed at `7c35c03c0dffa98001696e8ab6bef20336f82494`. Its job log and GitHub artifact metadata both reported ZIP SHA-256 `d25a41af5d28e512bcc32e0382c4ad277043bed261e0ef6073e4a737bde92af0`. Cloud download attempts were denied, including a Stage 2 recheck. The hosted ZIP and its internal file checksums remain **independently unverified**. Local rehearsal checksum results apply only to local rehearsal output.
