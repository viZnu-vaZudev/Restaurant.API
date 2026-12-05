DROP FUNCTION menu.runtime_is_isolated();
DROP FUNCTION menu.save_branch_timezone(uuid, uuid, text, bigint);
DROP FUNCTION menu.save_override(uuid, uuid, uuid, numeric, integer, boolean, jsonb, bigint);
DROP FUNCTION menu.validate_windows(jsonb);
DROP FUNCTION menu.save_item(uuid, uuid, uuid, text, integer, boolean, numeric, integer, jsonb, bigint);
DROP FUNCTION menu.save_category(uuid, uuid, uuid, text, integer, boolean, bigint);
DROP FUNCTION menu.lock_branch(uuid, uuid);
DROP FUNCTION menu.list_branches(uuid);
DROP FUNCTION menu.resolve_branch(uuid, uuid);
DROP FUNCTION menu.read_branch(uuid, uuid);
DROP FUNCTION menu.read_catalog(uuid);
DROP FUNCTION menu.branch_access(uuid, uuid, boolean);
DROP FUNCTION menu.branch_permission(uuid, uuid);
DROP FUNCTION menu.branch_data(uuid, uuid);
DROP FUNCTION menu.catalog_data(uuid);
DROP TABLE menu.branch_overrides;
DROP TABLE menu.branch_time_zones;
DROP TABLE menu.items;
DROP TABLE menu.categories;
DROP SCHEMA menu;

-- Retain each role and its original grants when removing the menu permissions.
UPDATE restaurant.roles
SET permissions = array_remove(array_remove(permissions, 'menu.branches.read'), 'menu.branches.write'),
    version = version + 1
WHERE permissions && ARRAY['menu.branches.read', 'menu.branches.write']::text[];

ALTER TABLE restaurant.roles DROP CONSTRAINT roles_permissions_check;
ALTER TABLE restaurant.roles ADD CONSTRAINT roles_permissions_check CHECK (
    array_position(permissions, NULL) IS NULL AND permissions <@ ARRAY[
        'restaurant.branches.profile.read', 'restaurant.branches.profile.write'
    ]::text[]
);

CREATE OR REPLACE FUNCTION restaurant.save_role(p_tenant uuid, p_id uuid, p_name text, p_permissions text[], p_version bigint)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $role$
BEGIN
    PERFORM restaurant.lock_owner(p_tenant);
    IF p_id IS NULL OR p_name IS NULL OR length(btrim(p_name)) NOT BETWEEN 1 AND 128
        OR p_version IS NULL OR p_version < 0 OR p_permissions IS NULL
        OR NOT p_permissions <@ ARRAY['restaurant.branches.profile.read', 'restaurant.branches.profile.write']::text[]
        OR cardinality(p_permissions) <> (SELECT count(DISTINCT permission) FROM unnest(p_permissions) AS input(permission)) THEN
        RAISE EXCEPTION 'Invalid role values' USING ERRCODE = '22023';
    END IF;
    IF p_version = 0 THEN
        INSERT INTO restaurant.roles (tenant_id, id, name, permissions, version)
        VALUES (p_tenant, p_id, btrim(p_name), p_permissions, 1);
    ELSE
        UPDATE restaurant.roles SET name = btrim(p_name), permissions = p_permissions, version = version + 1
        WHERE tenant_id = p_tenant AND id = p_id AND version = p_version;
        IF NOT FOUND THEN
            RAISE EXCEPTION 'Role changed. Reload it and try again.' USING ERRCODE = '40001';
        END IF;
    END IF;
    PERFORM restaurant.audit(p_tenant, 'restaurant.role.save', p_id, 'saved');
END
$role$;
