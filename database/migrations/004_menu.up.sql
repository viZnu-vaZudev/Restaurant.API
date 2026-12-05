CREATE SCHEMA menu;
REVOKE ALL ON SCHEMA menu FROM PUBLIC;
GRANT USAGE ON SCHEMA menu TO restaurant_runtime;

ALTER TABLE restaurant.roles DROP CONSTRAINT roles_permissions_check;
ALTER TABLE restaurant.roles ADD CONSTRAINT roles_permissions_check CHECK (
    array_position(permissions, NULL) IS NULL AND permissions <@ ARRAY[
        'restaurant.branches.profile.read', 'restaurant.branches.profile.write',
            'menu.branches.read', 'menu.branches.write'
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
        OR NOT p_permissions <@ ARRAY[
            'restaurant.branches.profile.read', 'restaurant.branches.profile.write',
            'menu.branches.read', 'menu.branches.write'
        ]::text[]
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

CREATE TABLE menu.categories (
    tenant_id uuid NOT NULL REFERENCES tenant.tenants (id),
    id uuid NOT NULL,
    parent_id uuid,
    name text NOT NULL CHECK (length(btrim(name)) BETWEEN 1 AND 128),
    sort_order integer NOT NULL CHECK (sort_order BETWEEN 0 AND 1000000),
    archived boolean NOT NULL,
    version bigint NOT NULL CHECK (version > 0),
    PRIMARY KEY (tenant_id, id),
    FOREIGN KEY (tenant_id, parent_id) REFERENCES menu.categories (tenant_id, id),
    CHECK (parent_id IS DISTINCT FROM id)
);
CREATE INDEX menu_categories_order_idx ON menu.categories (tenant_id, sort_order, id);
CREATE INDEX menu_categories_parent_idx ON menu.categories (tenant_id, parent_id);

CREATE TABLE menu.items (
    tenant_id uuid NOT NULL,
    id uuid NOT NULL,
    category_id uuid NOT NULL,
    name text NOT NULL CHECK (length(btrim(name)) BETWEEN 1 AND 128),
    sort_order integer NOT NULL CHECK (sort_order BETWEEN 0 AND 1000000),
    archived boolean NOT NULL,
    price numeric NOT NULL CHECK (price BETWEEN 0 AND 999999.99 AND min_scale(price) <= 2),
    preparation_minutes integer NOT NULL CHECK (preparation_minutes BETWEEN 0 AND 1440),
    details jsonb NOT NULL CHECK (jsonb_typeof(details) = 'object'),
    version bigint NOT NULL CHECK (version > 0),
    PRIMARY KEY (tenant_id, id),
    FOREIGN KEY (tenant_id, category_id) REFERENCES menu.categories (tenant_id, id)
);
CREATE INDEX menu_items_category_idx ON menu.items (tenant_id, category_id, sort_order, id);

CREATE TABLE menu.branch_time_zones (
    tenant_id uuid NOT NULL,
    branch_id uuid NOT NULL,
    time_zone text NOT NULL,
    version bigint NOT NULL CHECK (version > 0),
    PRIMARY KEY (tenant_id, branch_id),
    FOREIGN KEY (tenant_id, branch_id) REFERENCES tenant.branches (tenant_id, id)
);

CREATE TABLE menu.branch_overrides (
    tenant_id uuid NOT NULL,
    branch_id uuid NOT NULL,
    item_id uuid NOT NULL,
    price numeric CHECK (price BETWEEN 0 AND 999999.99 AND min_scale(price) <= 2),
    preparation_minutes integer CHECK (preparation_minutes BETWEEN 0 AND 1440),
    sold_out boolean,
    windows jsonb CHECK (jsonb_typeof(windows) = 'array'),
    version bigint NOT NULL CHECK (version > 0),
    PRIMARY KEY (tenant_id, branch_id, item_id),
    FOREIGN KEY (tenant_id, branch_id) REFERENCES tenant.branches (tenant_id, id),
    FOREIGN KEY (tenant_id, item_id) REFERENCES menu.items (tenant_id, id)
);
CREATE INDEX menu_overrides_item_idx ON menu.branch_overrides (tenant_id, item_id);

DO $policies$
DECLARE
    relation text;
BEGIN
    FOREACH relation IN ARRAY ARRAY['categories', 'items', 'branch_time_zones', 'branch_overrides']
    LOOP
        EXECUTE format('ALTER TABLE menu.%I ENABLE ROW LEVEL SECURITY', relation);
        EXECUTE format('ALTER TABLE menu.%I FORCE ROW LEVEL SECURITY', relation);
        EXECUTE format('CREATE POLICY checked_functions ON menu.%I FOR ALL TO CURRENT_USER USING (true) WITH CHECK (true)', relation);
    END LOOP;
END
$policies$;

CREATE FUNCTION menu.catalog_data(p_tenant uuid)
RETURNS jsonb
LANGUAGE sql STABLE
SET search_path = pg_catalog
AS $catalog$
    SELECT jsonb_build_object(
        'categories', COALESCE((
            SELECT jsonb_agg(jsonb_build_object('id', id, 'parentId', parent_id, 'name', name,
                'sortOrder', sort_order, 'archived', archived, 'version', version) ORDER BY sort_order, id)
            FROM menu.categories WHERE tenant_id = p_tenant
        ), '[]'::jsonb),
        'items', COALESCE((
            SELECT jsonb_agg(jsonb_build_object('id', id, 'categoryId', category_id, 'name', name,
                'sortOrder', sort_order, 'archived', archived, 'price', price,
                'preparationMinutes', preparation_minutes, 'details', details, 'version', version) ORDER BY sort_order, id)
            FROM menu.items WHERE tenant_id = p_tenant
        ), '[]'::jsonb))
$catalog$;

CREATE FUNCTION menu.branch_data(p_tenant uuid, p_branch uuid)
RETURNS jsonb
LANGUAGE sql STABLE
SET search_path = pg_catalog
AS $branch$
    SELECT jsonb_build_object(
        'timeZone', COALESCE(settings.time_zone, 'Asia/Kolkata'),
        'timeZoneVersion', COALESCE(settings.version, 0),
        'overrides', COALESCE((
            SELECT jsonb_agg(jsonb_build_object('itemId', item_id, 'price', price,
                'preparationMinutes', preparation_minutes, 'soldOut', sold_out, 'windows', windows,
                'version', version) ORDER BY item_id)
            FROM menu.branch_overrides WHERE tenant_id = p_tenant AND branch_id = p_branch
        ), '[]'::jsonb))
    FROM (SELECT 1) AS branch
    LEFT JOIN menu.branch_time_zones AS settings ON (settings.tenant_id, settings.branch_id) = (p_tenant, p_branch)
$branch$;

-- 0 means no access, 1 permits reads and 2 also permits writes.
CREATE FUNCTION menu.branch_permission(p_tenant uuid, p_branch uuid)
RETURNS integer
LANGUAGE sql STABLE
SET search_path = pg_catalog
AS $permission$
    SELECT CASE WHEN NOT COALESCE(p_tenant = tenant.scope_uuid('restaurant.tenant_id'), false) THEN 0
        WHEN saas.is_owner(p_tenant) THEN 2
        ELSE COALESCE((
            SELECT CASE WHEN 'menu.branches.write' = ANY(role.permissions) THEN 2
                WHEN 'menu.branches.read' = ANY(role.permissions) THEN 1 ELSE 0 END
            FROM restaurant.staff AS member
            JOIN restaurant.roles AS role ON (role.tenant_id, role.id) = (member.tenant_id, member.role_id)
            JOIN identity.users AS actor ON actor.id = member.user_id
            WHERE member.tenant_id = p_tenant AND p_branch = ANY(member.branch_ids)
                AND actor.id = tenant.scope_uuid('restaurant.user_id') AND actor.is_active
                AND (actor.lockout_end IS NULL OR actor.lockout_end <= statement_timestamp())
        ), 0)
    END
$permission$;

CREATE FUNCTION menu.branch_access(p_tenant uuid, p_branch uuid, p_write boolean)
RETURNS boolean
LANGUAGE sql STABLE
SET search_path = pg_catalog
AS $access$
    SELECT COALESCE(p_branch = tenant.scope_uuid('restaurant.branch_id'), false)
        AND EXISTS (SELECT 1 FROM tenant.branches WHERE tenant_id = p_tenant AND id = p_branch)
        AND menu.branch_permission(p_tenant, p_branch) >= CASE WHEN p_write THEN 2 ELSE 1 END
$access$;

CREATE FUNCTION menu.read_catalog(p_tenant uuid)
RETURNS jsonb
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path = pg_catalog
AS $read$
BEGIN
    IF NOT restaurant.can_manage(p_tenant) THEN
        RAISE EXCEPTION 'Catalog is outside the authorized scope' USING ERRCODE = '42501';
    END IF;
    RETURN menu.catalog_data(p_tenant);
END
$read$;

CREATE FUNCTION menu.read_branch(p_tenant uuid, p_branch uuid)
RETURNS jsonb
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path = pg_catalog
AS $read$
BEGIN
    IF NOT menu.branch_access(p_tenant, p_branch, false) THEN
        RAISE EXCEPTION 'Branch catalog is outside the authorized scope' USING ERRCODE = '42501';
    END IF;
    RETURN menu.branch_data(p_tenant, p_branch);
END
$read$;

CREATE FUNCTION menu.resolve_branch(p_tenant uuid, p_branch uuid)
RETURNS jsonb
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path = pg_catalog
AS $read$
BEGIN
    IF NOT menu.branch_access(p_tenant, p_branch, false) THEN
        RAISE EXCEPTION 'Branch catalog is outside the authorized scope' USING ERRCODE = '42501';
    END IF;
    RETURN menu.catalog_data(p_tenant) || menu.branch_data(p_tenant, p_branch);
END
$read$;

CREATE FUNCTION menu.list_branches(p_tenant uuid)
RETURNS jsonb
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path = pg_catalog
AS $branches$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM restaurant.list_tenants() AS membership WHERE id = p_tenant)
        OR p_tenant IS DISTINCT FROM tenant.scope_uuid('restaurant.tenant_id') THEN
        RAISE EXCEPTION 'Branches are outside the authorized scope' USING ERRCODE = '42501';
    END IF;
    RETURN COALESCE((
        SELECT jsonb_agg(jsonb_build_object('id', branch.id, 'name', branch.name, 'canWrite', access.level = 2)
            ORDER BY branch.name, branch.id)
        FROM tenant.branches AS branch
        CROSS JOIN LATERAL (SELECT menu.branch_permission(p_tenant, branch.id) AS level) AS access
        WHERE branch.tenant_id = p_tenant AND access.level > 0
            AND (tenant.scope_uuid('restaurant.branch_id') IS NULL
                OR branch.id = tenant.scope_uuid('restaurant.branch_id'))
    ), '[]'::jsonb);
END
$branches$;

CREATE FUNCTION menu.lock_branch(p_tenant uuid, p_branch uuid)
RETURNS void
LANGUAGE plpgsql
SET search_path = pg_catalog
AS $lock$
BEGIN
    IF NOT menu.branch_access(p_tenant, p_branch, true) THEN
        RAISE EXCEPTION 'Branch catalog is outside the authorized scope' USING ERRCODE = '42501';
    END IF;
    -- Use the Restaurant Management lock so assignment changes cannot race authorization.
    PERFORM pg_advisory_xact_lock(hashtextextended(p_tenant::text, 72003));
    IF NOT menu.branch_access(p_tenant, p_branch, true) THEN
        RAISE EXCEPTION 'Branch catalog is outside the authorized scope' USING ERRCODE = '42501';
    END IF;
END
$lock$;

CREATE FUNCTION menu.save_category(p_tenant uuid, p_id uuid, p_parent uuid, p_name text,
    p_sort_order integer, p_archived boolean, p_version bigint)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $save$
DECLARE
    stored_version bigint;
BEGIN
    PERFORM restaurant.lock_owner(p_tenant);
    IF p_version IS NULL OR p_version < 0 OR p_id IS NULL THEN
        RAISE EXCEPTION 'Invalid category identity or version' USING ERRCODE = '22023';
    END IF;
    SELECT version INTO stored_version FROM menu.categories WHERE tenant_id = p_tenant AND id = p_id;
    IF COALESCE(stored_version, 0) <> p_version THEN
        RAISE EXCEPTION 'Category changed. Reload it and try again.' USING ERRCODE = '40001';
    END IF;
    IF p_parent IS NOT NULL AND (
        p_parent = p_id OR NOT EXISTS (
            SELECT 1 FROM menu.categories WHERE tenant_id = p_tenant AND id = p_parent AND parent_id IS NULL
        ) OR EXISTS (
            SELECT 1 FROM menu.categories WHERE tenant_id = p_tenant AND parent_id = p_id
        )
    ) THEN
        RAISE EXCEPTION 'Select a top-level category from the current restaurant' USING ERRCODE = '22023';
    END IF;

    IF p_version = 0 THEN
        INSERT INTO menu.categories (tenant_id, id, parent_id, name, sort_order, archived, version)
        VALUES (p_tenant, p_id, p_parent, btrim(p_name), p_sort_order, p_archived, 1);
    ELSE
        UPDATE menu.categories SET parent_id = p_parent, name = btrim(p_name), sort_order = p_sort_order,
            archived = p_archived, version = version + 1
        WHERE tenant_id = p_tenant AND id = p_id;
    END IF;
    PERFORM restaurant.audit(p_tenant, 'menu.category.save', p_id, 'saved');
END
$save$;

CREATE FUNCTION menu.save_item(p_tenant uuid, p_id uuid, p_category uuid, p_name text,
    p_sort_order integer, p_archived boolean, p_price numeric, p_prep integer, p_details jsonb, p_version bigint)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $save$
BEGIN
    PERFORM restaurant.lock_owner(p_tenant);
    IF p_version IS NULL OR p_version < 0 OR p_id IS NULL THEN
        RAISE EXCEPTION 'Invalid item identity or version' USING ERRCODE = '22023';
    END IF;

    IF p_version = 0 THEN
        INSERT INTO menu.items (tenant_id, id, category_id, name, sort_order, archived, price,
            preparation_minutes, details, version)
        VALUES (p_tenant, p_id, p_category, btrim(p_name), p_sort_order, p_archived, p_price, p_prep, p_details, 1)
        ON CONFLICT (tenant_id, id) DO NOTHING;
    ELSE
        UPDATE menu.items SET category_id = p_category, name = btrim(p_name), sort_order = p_sort_order,
            archived = p_archived, price = p_price, preparation_minutes = p_prep, details = p_details,
            version = version + 1
        WHERE tenant_id = p_tenant AND id = p_id AND version = p_version;
    END IF;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Item changed. Reload it and try again.' USING ERRCODE = '40001';
    END IF;
    PERFORM restaurant.audit(p_tenant, 'menu.item.save', p_id, 'saved');
END
$save$;

CREATE FUNCTION menu.validate_windows(p_windows jsonb)
RETURNS void
LANGUAGE plpgsql
SET search_path = pg_catalog
AS $validate$
BEGIN
    IF p_windows IS NULL THEN
        RETURN;
    END IF;
    IF jsonb_typeof(p_windows) <> 'array' OR jsonb_array_length(p_windows) > 50 THEN
        RAISE EXCEPTION 'Provide at most 50 availability windows' USING ERRCODE = '22023';
    END IF;
    IF EXISTS (
        SELECT 1 FROM jsonb_array_elements(p_windows) AS entry(availability)
        WHERE NOT COALESCE(
            jsonb_typeof(availability->'dayOfWeek') = 'number' AND availability->>'dayOfWeek' ~ '^[0-6]$'
            AND jsonb_typeof(availability->'start') = 'string' AND availability->>'start' ~ '^([01][0-9]|2[0-3]):[0-5][0-9]$'
            AND jsonb_typeof(availability->'end') = 'string' AND availability->>'end' ~ '^(([01][0-9]|2[0-3]):[0-5][0-9]|24:00)$'
            AND availability->>'start' <> availability->>'end', false)
    ) THEN
        RAISE EXCEPTION 'Invalid availability window' USING ERRCODE = '22023';
    END IF;

    -- Represent each window on a weekly minute axis. Split the Saturday overnight wrap at Sunday.
    IF EXISTS (
        WITH minutes AS (
            SELECT (availability->>'dayOfWeek')::integer * 1440 AS day_start,
                extract(epoch FROM (availability->>'start')::time)::integer / 60 AS start_minute,
                extract(epoch FROM (availability->>'end')::time)::integer / 60 AS end_minute
            FROM jsonb_array_elements(p_windows) AS entry(availability)
        ), weekly AS (
            SELECT day_start + start_minute AS opens,
                day_start + end_minute + CASE WHEN end_minute < start_minute THEN 1440 ELSE 0 END AS closes
            FROM minutes
        ), ranges AS (
            SELECT opens, least(closes, 10080) AS closes FROM weekly
            UNION ALL
            SELECT 0, closes - 10080 FROM weekly WHERE closes > 10080
        )
        SELECT 1 FROM (
            SELECT opens, lag(closes) OVER (ORDER BY opens, closes) AS previous_close FROM ranges
        ) AS ordered WHERE opens < previous_close
    ) THEN
        RAISE EXCEPTION 'Availability windows overlap' USING ERRCODE = '22023';
    END IF;
END
$validate$;

CREATE FUNCTION menu.save_override(p_tenant uuid, p_branch uuid, p_item uuid, p_price numeric,
    p_prep integer, p_sold_out boolean, p_windows jsonb, p_version bigint)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $save$
BEGIN
    PERFORM menu.lock_branch(p_tenant, p_branch);
    IF p_version IS NULL OR p_version < 0 OR p_item IS NULL THEN
        RAISE EXCEPTION 'Invalid override identity or version' USING ERRCODE = '22023';
    END IF;
    PERFORM menu.validate_windows(p_windows);

    -- Keep the version after clearing every value so an older request cannot recreate the override.
    IF p_version = 0 THEN
        INSERT INTO menu.branch_overrides (tenant_id, branch_id, item_id, price, preparation_minutes,
            sold_out, windows, version)
        VALUES (p_tenant, p_branch, p_item, p_price, p_prep, p_sold_out, p_windows, 1)
        ON CONFLICT (tenant_id, branch_id, item_id) DO NOTHING;
    ELSE
        UPDATE menu.branch_overrides SET price = p_price, preparation_minutes = p_prep, sold_out = p_sold_out,
            windows = p_windows, version = version + 1
        WHERE tenant_id = p_tenant AND branch_id = p_branch AND item_id = p_item AND version = p_version;
    END IF;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Branch override changed. Reload it and try again.' USING ERRCODE = '40001';
    END IF;
    PERFORM restaurant.audit(p_tenant, 'menu.branch.override.save', p_item, 'saved');
END
$save$;

CREATE FUNCTION menu.save_branch_timezone(p_tenant uuid, p_branch uuid, p_time_zone text, p_version bigint)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $save$
BEGIN
    PERFORM menu.lock_branch(p_tenant, p_branch);
    IF p_version IS NULL OR p_version < 0 OR length(p_time_zone) > 100 OR NOT EXISTS (
        SELECT 1 FROM pg_timezone_names WHERE name = p_time_zone
    ) THEN
        RAISE EXCEPTION 'Use a valid IANA time zone and version' USING ERRCODE = '22023';
    END IF;

    IF p_version = 0 THEN
        INSERT INTO menu.branch_time_zones (tenant_id, branch_id, time_zone, version)
        VALUES (p_tenant, p_branch, p_time_zone, 1)
        ON CONFLICT (tenant_id, branch_id) DO NOTHING;
    ELSE
        UPDATE menu.branch_time_zones SET time_zone = p_time_zone, version = version + 1
        WHERE tenant_id = p_tenant AND branch_id = p_branch AND version = p_version;
    END IF;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Branch time zone changed. Reload it and try again.' USING ERRCODE = '40001';
    END IF;
    PERFORM restaurant.audit(p_tenant, 'menu.branch.timezone.save', p_branch, 'saved');
END
$save$;

CREATE FUNCTION menu.runtime_is_isolated()
RETURNS boolean
LANGUAGE sql STABLE
SET search_path = pg_catalog
AS $guard$
    SELECT restaurant.runtime_is_isolated()
        AND has_schema_privilege('menu', 'USAGE')
        AND NOT has_schema_privilege('menu', 'CREATE')
        AND (
            SELECT count(*)
            FROM pg_class AS relation JOIN pg_namespace AS namespace ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname = 'menu'
                AND relation.relname IN ('categories', 'items', 'branch_time_zones', 'branch_overrides')
                AND relation.relrowsecurity AND relation.relforcerowsecurity
                AND NOT pg_has_role(current_user, relation.relowner, 'MEMBER')
                AND NOT has_table_privilege(relation.oid, 'SELECT, INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN')
                AND NOT has_any_column_privilege(relation.oid, 'SELECT, INSERT, UPDATE, REFERENCES')
                AND (SELECT count(*) FROM pg_policy WHERE polrelid = relation.oid) = 1
                AND EXISTS (
                    SELECT 1 FROM pg_policy WHERE polrelid = relation.oid
                        AND polcmd = '*' AND polroles = ARRAY[relation.relowner]
                )
        ) = 4
        AND NOT EXISTS (
            SELECT 1 FROM pg_proc AS routine JOIN pg_namespace AS namespace ON namespace.oid = routine.pronamespace
            WHERE namespace.nspname = 'menu'
                AND (pg_has_role(current_user, routine.proowner, 'MEMBER') OR EXISTS (
                    SELECT 1 FROM aclexplode(COALESCE(routine.proacl, acldefault('f', routine.proowner))) AS grant_row
                    WHERE grant_row.grantee = 0
                ))
        )
        AND NOT (
            has_function_privilege('menu.catalog_data(uuid)', 'EXECUTE')
            OR has_function_privilege('menu.branch_data(uuid,uuid)', 'EXECUTE')
            OR has_function_privilege('menu.branch_permission(uuid,uuid)', 'EXECUTE')
            OR has_function_privilege('menu.branch_access(uuid,uuid,boolean)', 'EXECUTE')
            OR has_function_privilege('menu.lock_branch(uuid,uuid)', 'EXECUTE')
            OR has_function_privilege('menu.validate_windows(jsonb)', 'EXECUTE')
        )
$guard$;

REVOKE ALL ON ALL FUNCTIONS IN SCHEMA menu FROM PUBLIC;
GRANT EXECUTE ON FUNCTION menu.list_branches(uuid), menu.read_catalog(uuid), menu.read_branch(uuid, uuid), menu.resolve_branch(uuid, uuid),
    menu.save_category(uuid, uuid, uuid, text, integer, boolean, bigint),
    menu.save_item(uuid, uuid, uuid, text, integer, boolean, numeric, integer, jsonb, bigint),
    menu.save_override(uuid, uuid, uuid, numeric, integer, boolean, jsonb, bigint),
    menu.save_branch_timezone(uuid, uuid, text, bigint), menu.runtime_is_isolated() TO restaurant_runtime;
