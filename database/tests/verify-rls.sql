-- Invoke with -v user_a=<UUID> -v user_b=<UUID> for two synthetic identity.users.
-- Run as the disposable database administrator, with the migration already applied.
BEGIN;

DO $assert$
BEGIN
    IF (
        SELECT count(*)
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS schema ON schema.oid = relation.relnamespace
        WHERE schema.nspname = 'tenant'
          AND relation.relname IN ('tenants', 'branches', 'branch_memberships')
          AND relation.relrowsecurity AND relation.relforcerowsecurity
    ) <> 3 THEN
        RAISE EXCEPTION 'Foundation tenant tables must enable and force row-level security';
    END IF;
END
$assert$;

INSERT INTO tenant.tenants (id, name) VALUES
    ('f0010000-0000-0000-0000-000000000001', 'Synthetic A'),
    ('f0010000-0000-0000-0000-000000000002', 'Synthetic B');
INSERT INTO tenant.branches (tenant_id, id, name) VALUES
    ('f0010000-0000-0000-0000-000000000001', 'f0010000-0000-0000-0000-000000000011', 'A1'),
    ('f0010000-0000-0000-0000-000000000001', 'f0010000-0000-0000-0000-000000000012', 'A2'),
    ('f0010000-0000-0000-0000-000000000002', 'f0010000-0000-0000-0000-000000000021', 'B1');
INSERT INTO tenant.branch_memberships (user_id, tenant_id, branch_id, permission) VALUES
    (:'user_a'::uuid, 'f0010000-0000-0000-0000-000000000001', 'f0010000-0000-0000-0000-000000000011', 'branch.read'),
    (:'user_b'::uuid, 'f0010000-0000-0000-0000-000000000001', 'f0010000-0000-0000-0000-000000000012', 'branch.read'),
    (:'user_b'::uuid, 'f0010000-0000-0000-0000-000000000002', 'f0010000-0000-0000-0000-000000000021', 'branch.read');

SET ROLE restaurant_runtime;
DO $assert$
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_catalog.pg_roles
        WHERE rolname = current_user AND (rolsuper OR rolbypassrls OR rolcanlogin)
    ) THEN
        RAISE EXCEPTION 'runtime group can bypass the intended security boundary';
    END IF;
    IF EXISTS (SELECT 1 FROM tenant.tenants)
       OR EXISTS (SELECT 1 FROM tenant.branches)
       OR EXISTS (SELECT 1 FROM tenant.branch_memberships) THEN
        RAISE EXCEPTION 'no-scope request exposed data';
    END IF;
END
$assert$;

SELECT set_config('restaurant.user_id', :'user_a', true);
DO $assert$
BEGIN
    IF (SELECT count(*) FROM tenant.branch_memberships) <> 1
       OR EXISTS (SELECT 1 FROM tenant.tenants)
       OR EXISTS (SELECT 1 FROM tenant.branches) THEN
        RAISE EXCEPTION 'user discovery did not limit access to the actor grants';
    END IF;
END
$assert$;

SELECT set_config('restaurant.tenant_id', 'f0010000-0000-0000-0000-000000000001', true);
SELECT set_config('restaurant.branch_id', 'f0010000-0000-0000-0000-000000000011', true);
DO $assert$
BEGIN
    IF (SELECT array_agg(name) FROM tenant.tenants) IS DISTINCT FROM ARRAY['Synthetic A']
       OR (SELECT array_agg(name) FROM tenant.branches) IS DISTINCT FROM ARRAY['A1'] THEN
        RAISE EXCEPTION 'valid actor/tenant/branch scope did not return exactly the allowed rows';
    END IF;

    BEGIN
        UPDATE tenant.branches SET name = 'unexpected';
        RAISE EXCEPTION 'runtime can update branches';
    EXCEPTION WHEN insufficient_privilege THEN
        NULL;
    END;
    BEGIN
        DELETE FROM tenant.branch_memberships;
        RAISE EXCEPTION 'runtime can delete permissions';
    EXCEPTION WHEN insufficient_privilege THEN
        NULL;
    END;
    BEGIN
        CREATE TABLE tenant.unexpected_table (id uuid);
        RAISE EXCEPTION 'runtime can create schema objects';
    EXCEPTION WHEN insufficient_privilege THEN
        NULL;
    END;
END
$assert$;

SELECT set_config('restaurant.branch_id', 'f0010000-0000-0000-0000-000000000012', true);
DO $assert$
BEGIN
    IF EXISTS (SELECT 1 FROM tenant.tenants) OR EXISTS (SELECT 1 FROM tenant.branches) THEN
        RAISE EXCEPTION 'same-tenant cross-branch access leaked data';
    END IF;
END
$assert$;

SELECT set_config('restaurant.tenant_id', 'f0010000-0000-0000-0000-000000000002', true);
SELECT set_config('restaurant.branch_id', 'f0010000-0000-0000-0000-000000000021', true);
DO $assert$
BEGIN
    IF EXISTS (SELECT 1 FROM tenant.tenants) OR EXISTS (SELECT 1 FROM tenant.branches) THEN
        RAISE EXCEPTION 'cross-tenant access leaked data';
    END IF;
END
$assert$;

SELECT set_config('restaurant.user_id', 'not-a-uuid', true);
DO $assert$
BEGIN
    IF EXISTS (SELECT 1 FROM tenant.tenants)
       OR EXISTS (SELECT 1 FROM tenant.branches)
       OR EXISTS (SELECT 1 FROM tenant.branch_memberships) THEN
        RAISE EXCEPTION 'malformed actor context exposed data';
    END IF;
END
$assert$;
COMMIT;

-- A new request on the same physical connection must start out of scope.
BEGIN;
DO $assert$
BEGIN
    IF EXISTS (SELECT 1 FROM tenant.tenants)
       OR EXISTS (SELECT 1 FROM tenant.branches)
       OR EXISTS (SELECT 1 FROM tenant.branch_memberships)
       OR tenant.scope_uuid('restaurant.user_id') IS NOT NULL
       OR tenant.scope_uuid('restaurant.tenant_id') IS NOT NULL
       OR tenant.scope_uuid('restaurant.branch_id') IS NOT NULL THEN
        RAISE EXCEPTION 'committed request scope survived into the next transaction';
    END IF;
END
$assert$;
SELECT set_config('restaurant.user_id', :'user_b', true);
ROLLBACK;
BEGIN;
DO $assert$
BEGIN
    IF EXISTS (SELECT 1 FROM tenant.branch_memberships)
       OR tenant.scope_uuid('restaurant.user_id') IS NOT NULL THEN
        RAISE EXCEPTION 'rolled-back request scope survived into the next transaction';
    END IF;
END
$assert$;
COMMIT;
RESET ROLE;

BEGIN;
DELETE FROM tenant.branch_memberships
WHERE tenant_id IN ('f0010000-0000-0000-0000-000000000001', 'f0010000-0000-0000-0000-000000000002');
DELETE FROM tenant.branches
WHERE tenant_id IN ('f0010000-0000-0000-0000-000000000001', 'f0010000-0000-0000-0000-000000000002');
DELETE FROM tenant.tenants
WHERE id IN ('f0010000-0000-0000-0000-000000000001', 'f0010000-0000-0000-0000-000000000002');
COMMIT;

\echo PostgreSQL Foundation RLS checks passed
