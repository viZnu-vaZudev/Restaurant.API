-- Rollback removes Foundation data. Restore a snapshot if the rows must be kept.
-- Explicit dependencies keep later objects from being deleted accidentally.
DROP POLICY branches_scope_select ON tenant.branches;
DROP POLICY tenants_scope_select ON tenant.tenants;
DROP TABLE tenant.branch_memberships;
DROP TABLE tenant.branches;
DROP TABLE tenant.tenants;
DROP FUNCTION tenant.runtime_is_isolated();
DROP FUNCTION tenant.scope_uuid(text);
DROP SCHEMA tenant;
