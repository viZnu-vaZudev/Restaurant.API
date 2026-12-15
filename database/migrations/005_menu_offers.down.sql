DROP FUNCTION menu.public_branch(uuid,uuid);
DROP FUNCTION menu.save_override_with_offer(uuid,uuid,uuid,numeric,integer,boolean,jsonb,bigint,jsonb);
DROP FUNCTION menu.save_item_with_offer(uuid,uuid,uuid,text,integer,boolean,numeric,integer,jsonb,bigint,jsonb);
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
                'preparationMinutes', preparation_minutes, 'details', details, 'version', version) ORDER BY sort_order, id)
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
                'version', version) ORDER BY item_id)
            FROM menu.branch_overrides WHERE tenant_id = p_tenant AND branch_id = p_branch
        ), '[]'::jsonb))
    FROM (SELECT 1) AS branch
    LEFT JOIN menu.branch_time_zones AS settings ON (settings.tenant_id, settings.branch_id) = (p_tenant, p_branch)
$branch$;

ALTER TABLE menu.branch_overrides DROP COLUMN offer;
ALTER TABLE menu.items DROP COLUMN offer;
DROP FUNCTION menu.valid_offer(jsonb);
