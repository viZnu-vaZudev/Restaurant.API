# Shared engineering standards

Follow the root governance instructions. Start from a verified base commit on a dedicated branch for approved work. Keep diffs scoped, preserve existing content, and reuse the repository's toolchain, lockfiles, and checks. Keep generated output and local configuration out of commits unless required by the repository.

Verify behavior through normal entry points. Report actual commands, outcome, and the tested commit. Track incomplete checks explicitly and link independent QA and review. For work spanning repositories, record the API contract revision, compatibility expectations, linked branches or PRs, and landing order before editing.
