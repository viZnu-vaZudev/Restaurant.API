\set ON_ERROR_STOP on
BEGIN;

DO $verify$
DECLARE
    restaurant_a uuid := gen_random_uuid();
    restaurant_b uuid := gen_random_uuid();
    branch_a uuid := gen_random_uuid();
    branch_b uuid := gen_random_uuid();
    foreign_branch uuid := gen_random_uuid();
    owner_id uuid := gen_random_uuid();
    outsider_id uuid := gen_random_uuid();
    reader_id uuid := gen_random_uuid();
    writer_id uuid := gen_random_uuid();
    reader_role uuid := gen_random_uuid();
    writer_role uuid := gen_random_uuid();
    root_id uuid := gen_random_uuid();
    child_id uuid := gen_random_uuid();
    foreign_category uuid := gen_random_uuid();
    item_id uuid := gen_random_uuid();
    details jsonb := '{"description":"Test dish","images":["https://example.invalid/second","https://example.invalid/first"],"ingredients":["Rice"],"allergens":null,"dietLabels":["Vegan"],"variants":[],"portions":[{"name":"Large","priceAdjustment":25}],"addOns":[],"spiceOptions":["Mild"],"allowSpecialInstructions":true}';
    windows jsonb := '[{"dayOfWeek":6,"start":"23:00","end":"01:00"},{"dayOfWeek":0,"start":"01:00","end":"24:00"}]';
    resolved jsonb;
BEGIN
    INSERT INTO identity.users (
        id, display_name, email, normalized_email, is_active, email_confirmed,
        phone_number_confirmed, two_factor_enabled, lockout_enabled, access_failed_count
    )
    SELECT id, 'Synthetic menu actor', id::text || '@example.invalid', upper(id::text) || '@EXAMPLE.INVALID',
        true, true, false, false, false, 0
    FROM unnest(ARRAY[owner_id, outsider_id, reader_id, writer_id]) AS actor(id);
    INSERT INTO tenant.tenants (id, name) VALUES (restaurant_a, 'Menu A'), (restaurant_b, 'Menu B');
    INSERT INTO tenant.branches (tenant_id, id, name)
    VALUES (restaurant_a, branch_a, 'Central'), (restaurant_a, branch_b, 'North'), (restaurant_b, foreign_branch, 'Other');
    INSERT INTO saas.tenant_owners (tenant_id, user_id) VALUES (restaurant_a, owner_id), (restaurant_b, outsider_id);
    INSERT INTO restaurant.roles (tenant_id, id, name, permissions, version)
    VALUES (restaurant_a, reader_role, 'Reader', ARRAY['menu.branches.read'], 1),
        (restaurant_a, writer_role, 'Writer', ARRAY['restaurant.branches.profile.write'], 1);
    INSERT INTO restaurant.staff (tenant_id, user_id, email, role_id, branch_ids, version)
    VALUES (restaurant_a, reader_id, reader_id::text || '@example.invalid', reader_role, ARRAY[branch_a], 1),
        (restaurant_a, writer_id, writer_id::text || '@example.invalid', writer_role, ARRAY[branch_a], 2);
    INSERT INTO menu.categories (tenant_id, id, name, sort_order, archived, version)
    VALUES (restaurant_b, foreign_category, 'Foreign menu', 0, false, 1);

    SET LOCAL ROLE restaurant_runtime;
    BEGIN
        PERFORM menu.read_catalog(restaurant_a);
        RAISE EXCEPTION 'Unscoped caller read the catalog';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    BEGIN
        PERFORM 1 FROM menu.categories;
        RAISE EXCEPTION 'Runtime queried menu tables directly';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    BEGIN
        PERFORM menu.catalog_data(restaurant_b);
        RAISE EXCEPTION 'Runtime executed the internal helper';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;

    PERFORM set_config('restaurant.user_id', owner_id::text, true);
    PERFORM set_config('restaurant.tenant_id', restaurant_a::text, true);
    PERFORM set_config('restaurant.branch_id', branch_a::text, true);
    IF menu.read_catalog(restaurant_a) IS DISTINCT FROM '{"categories":[],"items":[]}'::jsonb THEN
        RAISE EXCEPTION 'A tenant without menu data did not get an empty catalog';
    END IF;
    PERFORM menu.save_category(restaurant_a, root_id, NULL, 'Root', 10, false, 0);
    PERFORM menu.save_category(restaurant_a, child_id, root_id, 'Child', 20, false, 0);
    PERFORM menu.save_category(restaurant_a, root_id, NULL, 'Root', 30, true, 1);
    PERFORM menu.save_category(restaurant_a, root_id, NULL, 'Root', 5, false, 2);
    BEGIN
        PERFORM menu.save_category(restaurant_a, gen_random_uuid(), child_id, 'Grandchild', 0, false, 0);
        RAISE EXCEPTION 'Three-level categories persisted';
    EXCEPTION WHEN invalid_parameter_value THEN NULL;
    END;
    BEGIN
        PERFORM menu.save_category(restaurant_a, root_id, child_id, 'Cycle', 0, false, 3);
        RAISE EXCEPTION 'Category cycle persisted';
    EXCEPTION WHEN invalid_parameter_value THEN NULL;
    END;
    BEGIN
        PERFORM menu.save_category(restaurant_a, root_id, child_id, 'Stale move', 0, false, 1);
        RAISE EXCEPTION 'Stale category move did not take precedence over hierarchy validation';
    EXCEPTION WHEN serialization_failure THEN NULL;
    END;
    BEGIN
        PERFORM menu.save_item(restaurant_a, item_id, foreign_category, 'Invalid', 0, false, 80, 25, details, 0);
        RAISE EXCEPTION 'Cross-tenant category reference persisted';
    EXCEPTION WHEN foreign_key_violation THEN NULL;
    END;
    PERFORM menu.save_item(restaurant_a, item_id, child_id, 'Test dish', 0, false, 80, 25, details, 0);
    BEGIN
        PERFORM menu.save_item(restaurant_a, item_id, child_id, 'Invalid amounts', 0, false, 80.001, 25, details, 1);
        RAISE EXCEPTION 'Invalid price persisted';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        PERFORM menu.read_catalog(restaurant_b);
        RAISE EXCEPTION 'Owner read a foreign tenant';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;

    PERFORM set_config('restaurant.user_id', reader_id::text, true);
    resolved := menu.resolve_branch(restaurant_a, branch_a);
    IF resolved->>'timeZone' IS DISTINCT FROM 'Asia/Kolkata'
        OR resolved->'overrides' IS DISTINCT FROM '[]'::jsonb
        OR resolved#>'{items,0,details}' IS DISTINCT FROM details
        OR resolved#>>'{categories,0,version}' IS DISTINCT FROM '3'
        OR resolved#>>'{categories,0,archived}' IS DISTINCT FROM 'false'
        OR resolved#>>'{items,0,version}' IS DISTINCT FROM '1' THEN
        RAISE EXCEPTION 'Branch defaults, archive/reopen, item details or ordering did not round-trip';
    END IF;
    IF menu.list_branches(restaurant_a) IS DISTINCT FROM
        jsonb_build_array(jsonb_build_object('id', branch_a, 'name', 'Central', 'canWrite', false)) THEN
        RAISE EXCEPTION 'Read-only branch discovery returned an incorrect assignment or capability';
    END IF;
    BEGIN
        PERFORM menu.save_override(restaurant_a, branch_a, item_id, 100, 15, true, windows, 0);
        RAISE EXCEPTION 'Read-only staff changed an override';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    BEGIN
        PERFORM menu.save_item(restaurant_a, item_id, child_id, 'Staff edit', 0, false, 80, 25, details, 1);
        RAISE EXCEPTION 'Read-only staff changed a master item';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;

    PERFORM set_config('restaurant.user_id', writer_id::text, true);
    IF menu.list_branches(restaurant_a) IS DISTINCT FROM '[]'::jsonb THEN
        RAISE EXCEPTION 'Existing profile-only grant exposed menu branch discovery';
    END IF;
    BEGIN
        PERFORM menu.save_override(restaurant_a, branch_a, item_id, 100, 15, true, windows, 0);
        RAISE EXCEPTION 'Existing profile-only grant permitted a menu pricing change';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;

    PERFORM set_config('restaurant.user_id', owner_id::text, true);
    PERFORM restaurant.save_role(restaurant_a, writer_role, 'Writer',
        ARRAY['restaurant.branches.profile.write', 'menu.branches.write'], 1);
    PERFORM set_config('restaurant.user_id', writer_id::text, true);
    PERFORM menu.save_branch_timezone(restaurant_a, branch_a, 'America/New_York', 0);
    PERFORM menu.save_override(restaurant_a, branch_a, item_id, 100, 15, true, windows, 0);
    BEGIN
        PERFORM menu.save_override(restaurant_a, branch_a, item_id, NULL, NULL, false,
            '[{"dayOfWeek":6,"start":"23:00","end":"01:00"},{"dayOfWeek":0,"start":"00:59","end":"02:00"}]', 1);
        RAISE EXCEPTION 'Overlapping overnight window persisted';
    EXCEPTION WHEN invalid_parameter_value THEN NULL;
    END;
    resolved := menu.resolve_branch(restaurant_a, branch_a);
    IF resolved->>'timeZone' IS DISTINCT FROM 'America/New_York'
        OR resolved->>'timeZoneVersion' IS DISTINCT FROM '1'
        OR resolved#>>'{overrides,0,preparationMinutes}' IS DISTINCT FROM '15'
        OR resolved#>>'{overrides,0,soldOut}' IS DISTINCT FROM 'true'
        OR resolved#>'{overrides,0,windows}' IS DISTINCT FROM windows THEN
        RAISE EXCEPTION 'Invalid write changed a saved override or branch time zone';
    END IF;
    PERFORM menu.save_override(restaurant_a, branch_a, item_id, NULL, NULL, NULL, NULL, 1);
    BEGIN
        PERFORM menu.save_override(restaurant_a, branch_a, item_id, 100, 15, true, windows, 1);
        RAISE EXCEPTION 'Stale write restored a cleared override';
    EXCEPTION WHEN serialization_failure THEN NULL;
    END;
    IF menu.read_branch(restaurant_a, branch_a)->'overrides' IS DISTINCT FROM jsonb_build_array(
        jsonb_build_object('itemId', item_id, 'price', NULL, 'preparationMinutes', NULL, 'soldOut', NULL,
            'windows', NULL, 'version', 2, 'offer', NULL)) THEN
        RAISE EXCEPTION 'Clearing an override did not preserve nullable inheritance and version';
    END IF;

    PERFORM set_config('restaurant.user_id', owner_id::text, true);
    PERFORM menu.save_item_with_offer(restaurant_a, item_id, child_id, 'Offer dish', 0, false, 80, 25, details, 1,
        '{"kind":"percentage","value":25,"startsAt":"2026-01-01T00:00:00Z","endsAt":"2027-01-01T00:00:00Z"}');
    PERFORM menu.save_override_with_offer(restaurant_a, branch_a, item_id, 100, NULL, NULL, NULL, 2,
        '{"kind":"fixed","value":20,"startsAt":"2026-01-01T00:00:00Z","endsAt":"2027-01-01T00:00:00Z"}');
    BEGIN
        PERFORM menu.save_override_with_offer(restaurant_a, branch_a, item_id, 100, NULL, NULL, NULL, 3,
            '{"kind":"percentage","value":101,"startsAt":"2026-01-01T00:00:00Z","endsAt":"2027-01-01T00:00:00Z"}');
        RAISE EXCEPTION 'Invalid offer accepted';
    EXCEPTION WHEN invalid_parameter_value THEN NULL;
    END;
    PERFORM set_config('restaurant.user_id', '', true);
    resolved := menu.public_branch(restaurant_a, branch_a);
    IF resolved#>>'{items,0,offer,value}' <> '25' OR resolved#>>'{overrides,0,offer,value}' <> '20' THEN
        RAISE EXCEPTION 'Anonymous read lost saved offers';
    END IF;
    BEGIN
        PERFORM menu.public_branch(restaurant_a, foreign_branch);
        RAISE EXCEPTION 'Anonymous read crossed branch tenant';
    EXCEPTION WHEN no_data_found THEN NULL;
    END;
    BEGIN
        PERFORM menu.public_branch(restaurant_b, foreign_branch);
        RAISE EXCEPTION 'Anonymous read crossed scoped tenant';
    EXCEPTION WHEN no_data_found THEN NULL;
    END;
    PERFORM set_config('restaurant.user_id', writer_id::text, true);

    PERFORM set_config('restaurant.branch_id', branch_b::text, true);
    BEGIN
        PERFORM menu.resolve_branch(restaurant_a, branch_b);
        RAISE EXCEPTION 'Assigned staff resolved another branch';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    PERFORM set_config('restaurant.user_id', owner_id::text, true);
    IF menu.resolve_branch(restaurant_a, branch_b)->'overrides' IS DISTINCT FROM '[]'::jsonb THEN
        RAISE EXCEPTION 'Branch override leaked into a sibling branch';
    END IF;
    PERFORM set_config('restaurant.tenant_id', restaurant_b::text, true);
    PERFORM set_config('restaurant.branch_id', foreign_branch::text, true);
    BEGIN
        PERFORM menu.resolve_branch(restaurant_b, foreign_branch);
        RAISE EXCEPTION 'Owner resolved another tenant branch';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
END
$verify$;

ROLLBACK;
