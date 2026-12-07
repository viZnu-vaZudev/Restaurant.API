# M02-ENH-01 migration review

Status: draft for human owner review; not authorized for application yet.

The existing permission table has no version column. Existing immutable `permissions.update` audit events provide change history, including transitions to an empty set and changes away from then back to the same permission set. Both permission endpoints use the same transaction advisory lock `(728419,1)` and write events only for actual grants/revocations. The response version hashes sorted permissions and sorted audit IDs; reading an audit subset would produce incorrect versions. UUID ordering alone is not used as a monotonic revision.

Existing audit RLS allows only `saas.audit.read`, which permission managers need not possess. Migration 005 adds one SELECT policy restricted to `permissions.update` events, available to permission managers or the target themselves. The latter permits the final response after self-revoking management. Existing general audit visibility remains unchanged. No tables, columns, rows, grants, or existing policies change. The additional metadata is permission mutation actor, outcome and time for sets already visible to that reader.

Forward: inspect `database/migrations/005_access_management.up.sql`, apply the EF migration after 004 only after owner approval, verify runtime manager/own-target visibility and unrelated-audit denial. API must land before the UI, with this migration applied alongside API release (deployment remains deferred).

Rollback: revert API/UI use of access management first, then run `005_access_management.down.sql` through EF downgrade. Dropping the policy restores previous audit visibility without data loss. Permission and audit data are preserved; existing single-permission operations remain compatible. Never run the downgrade while new API writes are in use because their optimistic versions would lose audit visibility.
