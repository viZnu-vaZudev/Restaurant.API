-- The Foundation EF migration embeds this SQL after creating identity.users.
CREATE SCHEMA tenant;
REVOKE ALL ON SCHEMA tenant FROM PUBLIC;
GRANT USAGE ON SCHEMA tenant TO restaurant_runtime;

CREATE TABLE tenant.tenants (
    id uuid PRIMARY KEY,
    name text NOT NULL CHECK (btrim(name) <> ''),
    created_at timestamp with time zone NOT NULL DEFAULT now()
);

CREATE TABLE tenant.branches (
    tenant_id uuid NOT NULL REFERENCES tenant.tenants (id),
    id uuid NOT NULL,
    name text NOT NULL CHECK (btrim(name) <> ''),
    created_at timestamp with time zone NOT NULL DEFAULT now(),
    PRIMARY KEY (tenant_id, id)
);

CREATE TABLE tenant.branch_memberships (
    user_id uuid NOT NULL REFERENCES identity.users (id) ON DELETE CASCADE,
    tenant_id uuid NOT NULL,
    branch_id uuid NOT NULL,
    permission text NOT NULL CHECK (permission ~ '^[a-z][a-z0-9_.:-]{0,127}$'),
    created_at timestamp with time zone NOT NULL DEFAULT now(),
    PRIMARY KEY (user_id, tenant_id, branch_id, permission),
    FOREIGN KEY (tenant_id, branch_id) REFERENCES tenant.branches (tenant_id, id)
);

CREATE INDEX branch_memberships_branch_idx ON tenant.branch_memberships (tenant_id, branch_id);

-- A missing, reset or malformed context has no scope. These settings are supplied
-- through parameterized statements by the server after authenticating the user.
CREATE FUNCTION tenant.scope_uuid(setting_name text)
RETURNS uuid
LANGUAGE sql
STABLE
SET search_path = pg_catalog
AS $scope$
    SELECT CASE WHEN pg_input_is_valid(setting_value, 'uuid') THEN setting_value::uuid END
    FROM (SELECT current_setting(setting_name, true) AS setting_value) AS scope
$scope$;

REVOKE ALL ON FUNCTION tenant.scope_uuid(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tenant.scope_uuid(text) TO restaurant_runtime;
GRANT SELECT ON tenant.tenants, tenant.branches, tenant.branch_memberships TO restaurant_runtime;

ALTER TABLE tenant.tenants ENABLE ROW LEVEL SECURITY;
ALTER TABLE tenant.tenants FORCE ROW LEVEL SECURITY;
ALTER TABLE tenant.branches ENABLE ROW LEVEL SECURITY;
ALTER TABLE tenant.branches FORCE ROW LEVEL SECURITY;
ALTER TABLE tenant.branch_memberships ENABLE ROW LEVEL SECURITY;
ALTER TABLE tenant.branch_memberships FORCE ROW LEVEL SECURITY;

-- Membership discovery happens before a branch is selected. The authenticated
-- actor can discover only their own grants.
CREATE POLICY branch_memberships_actor_select ON tenant.branch_memberships
    FOR SELECT TO restaurant_runtime
    USING (user_id = (SELECT tenant.scope_uuid('restaurant.user_id')));

CREATE POLICY branches_scope_select ON tenant.branches
    FOR SELECT TO restaurant_runtime
    USING (
        tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
        AND id = (SELECT tenant.scope_uuid('restaurant.branch_id'))
        AND EXISTS (
            SELECT 1 FROM tenant.branch_memberships AS membership
            WHERE membership.user_id = (SELECT tenant.scope_uuid('restaurant.user_id'))
              AND membership.tenant_id = branches.tenant_id
              AND membership.branch_id = branches.id
        )
    );

CREATE POLICY tenants_scope_select ON tenant.tenants
    FOR SELECT TO restaurant_runtime
    USING (
        id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
        AND EXISTS (
            SELECT 1 FROM tenant.branch_memberships AS membership
            WHERE membership.user_id = (SELECT tenant.scope_uuid('restaurant.user_id'))
              AND membership.tenant_id = tenants.id
              AND membership.branch_id = (SELECT tenant.scope_uuid('restaurant.branch_id'))
        )
    );

CREATE FUNCTION tenant.runtime_is_isolated()
RETURNS boolean
LANGUAGE sql
STABLE
SET search_path = pg_catalog
AS $isolation$
    SELECT current_user = session_user
        AND current_user <> 'restaurant_runtime'
        AND pg_has_role(current_user, 'restaurant_runtime', 'USAGE')
        AND current_setting('row_security') = 'on'
        AND NOT has_database_privilege(current_database(), 'CREATE')
        AND NOT EXISTS (
            SELECT 1 FROM pg_roles AS role
            WHERE (role.rolname = current_user OR pg_has_role(current_user, role.oid, 'MEMBER'))
              AND (role.rolsuper OR role.rolbypassrls OR role.rolcreatedb
                   OR role.rolcreaterole OR role.rolreplication OR left(role.rolname, 3) = 'pg_')
        )
        AND NOT EXISTS (
            SELECT 1 FROM pg_namespace AS namespace
            WHERE namespace.nspname IN ('public', 'identity', 'audit', 'tenant')
              AND has_schema_privilege(namespace.oid, 'CREATE')
        )
        AND (
            SELECT count(*)
            FROM pg_class AS relation
            JOIN pg_namespace AS namespace ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname = 'tenant'
              AND relation.relname IN ('tenants', 'branches', 'branch_memberships')
              AND relation.relrowsecurity AND relation.relforcerowsecurity
              AND NOT pg_has_role(current_user, relation.relowner, 'MEMBER')
              AND has_table_privilege(relation.oid, 'SELECT')
              AND NOT has_table_privilege(relation.oid, 'INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN')
              AND NOT has_any_column_privilege(relation.oid, 'INSERT, UPDATE, REFERENCES')
        ) = 3
$isolation$;

REVOKE ALL ON FUNCTION tenant.runtime_is_isolated() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tenant.runtime_is_isolated() TO restaurant_runtime;
