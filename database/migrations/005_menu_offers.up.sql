CREATE FUNCTION menu.valid_offer(p_offer jsonb)
RETURNS boolean LANGUAGE plpgsql IMMUTABLE SET search_path = pg_catalog AS $body$
BEGIN
    IF p_offer IS NULL THEN RETURN true; END IF;
    RETURN COALESCE(jsonb_typeof(p_offer) = 'object'
        AND p_offer->>'kind' IN ('fixed', 'percentage')
        AND jsonb_typeof(p_offer->'value') = 'number'
        AND (p_offer->>'value')::numeric > 0
        AND (p_offer->>'value')::numeric <= CASE WHEN p_offer->>'kind' = 'percentage' THEN 100 ELSE 999999.99 END
        AND min_scale((p_offer->>'value')::numeric) <= 2
        AND (p_offer->>'startsAt') ~ '(Z|\+00:00)$'
        AND (p_offer->>'endsAt') ~ '(Z|\+00:00)$'
        AND (p_offer->>'startsAt')::timestamptz < (p_offer->>'endsAt')::timestamptz, false);
EXCEPTION WHEN OTHERS THEN RETURN false;
END
$body$;
ALTER TABLE menu.items ADD COLUMN offer jsonb CHECK (menu.valid_offer(offer));
ALTER TABLE menu.branch_overrides ADD COLUMN offer jsonb CHECK (menu.valid_offer(offer));
CREATE OR REPLACE FUNCTION menu.catalog_data(p_tenant uuid)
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
                'preparationMinutes', preparation_minutes, 'details', details, 'version', version, 'offer', offer) ORDER BY sort_order, id)
            FROM menu.items WHERE tenant_id = p_tenant
        ), '[]'::jsonb))
$catalog$;

CREATE OR REPLACE FUNCTION menu.branch_data(p_tenant uuid, p_branch uuid)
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
                'version', version, 'offer', offer) ORDER BY item_id)
            FROM menu.branch_overrides WHERE tenant_id = p_tenant AND branch_id = p_branch
        ), '[]'::jsonb))
    FROM (SELECT 1) AS branch
    LEFT JOIN menu.branch_time_zones AS settings ON (settings.tenant_id, settings.branch_id) = (p_tenant, p_branch)
$branch$;


CREATE FUNCTION menu.save_item_with_offer(p_tenant uuid, p_id uuid, p_category uuid, p_name text,
    p_sort_order integer, p_archived boolean, p_price numeric, p_prep integer, p_details jsonb, p_version bigint, p_offer jsonb)
RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $body$
BEGIN
    IF NOT menu.valid_offer(p_offer) THEN RAISE EXCEPTION 'Invalid offer' USING ERRCODE = '22023'; END IF;
    PERFORM menu.save_item(p_tenant, p_id, p_category, p_name, p_sort_order, p_archived, p_price, p_prep, p_details, p_version);
    UPDATE menu.items SET offer = p_offer WHERE tenant_id = p_tenant AND id = p_id;
END
$body$;
CREATE FUNCTION menu.save_override_with_offer(p_tenant uuid, p_branch uuid, p_item uuid, p_price numeric,
    p_prep integer, p_sold_out boolean, p_windows jsonb, p_version bigint, p_offer jsonb)
RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $body$
BEGIN
    IF NOT menu.valid_offer(p_offer) THEN RAISE EXCEPTION 'Invalid offer' USING ERRCODE = '22023'; END IF;
    PERFORM menu.save_override(p_tenant, p_branch, p_item, p_price, p_prep, p_sold_out, p_windows, p_version);
    UPDATE menu.branch_overrides SET offer = p_offer WHERE tenant_id = p_tenant AND branch_id = p_branch AND item_id = p_item;
END
$body$;
CREATE FUNCTION menu.public_branch(p_tenant uuid, p_branch uuid)
RETURNS jsonb LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = pg_catalog AS $body$
BEGIN
    IF p_tenant IS DISTINCT FROM tenant.scope_uuid('restaurant.tenant_id') OR NOT EXISTS (
        SELECT 1 FROM tenant.branches WHERE tenant_id = p_tenant AND id = p_branch) THEN
        RAISE EXCEPTION 'Branch unavailable' USING ERRCODE = 'P0002';
    END IF;
    RETURN menu.catalog_data(p_tenant) || menu.branch_data(p_tenant, p_branch);
END
$body$;
REVOKE ALL ON FUNCTION menu.valid_offer(jsonb),
    menu.save_item_with_offer(uuid,uuid,uuid,text,integer,boolean,numeric,integer,jsonb,bigint,jsonb),
    menu.save_override_with_offer(uuid,uuid,uuid,numeric,integer,boolean,jsonb,bigint,jsonb),
    menu.public_branch(uuid,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION menu.save_item_with_offer(uuid,uuid,uuid,text,integer,boolean,numeric,integer,jsonb,bigint,jsonb),
    menu.save_override_with_offer(uuid,uuid,uuid,numeric,integer,boolean,jsonb,bigint,jsonb),
    menu.public_branch(uuid,uuid) TO restaurant_runtime;
