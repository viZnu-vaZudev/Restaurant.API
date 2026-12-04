-- Run against an isolated, migrated test database as its synthetic database administrator.
-- Everything in this fixture, including role grants and audit data, is rolled back.
BEGIN;
INSERT INTO identity.users (
    id, display_name, is_active, email_confirmed, phone_number_confirmed,
    two_factor_enabled, lockout_enabled, access_failed_count
) VALUES
    ('02000000-0000-0000-0000-000000000001', 'SaaS Owner A', true, true, false, false, false, 0),
    ('02000000-0000-0000-0000-000000000002', 'SaaS Owner B', true, true, false, false, false, 0),
    ('02000000-0000-0000-0000-000000000003', 'SaaS Admin', true, true, false, true, false, 0),
    ('02000000-0000-0000-0000-000000000004', 'SaaS Support', true, true, false, true, false, 0),
    ('02000000-0000-0000-0000-000000000005', 'SaaS Verifier', true, true, false, true, false, 0);
INSERT INTO identity.roles (id, name, normalized_name)
VALUES ('02000000-0000-0000-0000-00000000000e', 'GlobalAdmin', 'GLOBALADMIN')
ON CONFLICT (normalized_name) DO NOTHING;
INSERT INTO identity.user_roles (user_id, role_id)
SELECT actor_id, role.id
FROM (VALUES
    ('02000000-0000-0000-0000-000000000003'::uuid),
    ('02000000-0000-0000-0000-000000000004'::uuid),
    ('02000000-0000-0000-0000-000000000005'::uuid)
) AS actors(actor_id)
CROSS JOIN identity.roles AS role
WHERE role.normalized_name = 'GLOBALADMIN';

INSERT INTO saas.admin_permissions (user_id, permission) VALUES
    ('02000000-0000-0000-0000-000000000002', 'saas.tenants.write'),
    ('02000000-0000-0000-0000-000000000003', 'saas.tenants.read'),
    ('02000000-0000-0000-0000-000000000003', 'saas.tenants.write'),
    ('02000000-0000-0000-0000-000000000003', 'saas.plans.write'),
    ('02000000-0000-0000-0000-000000000003', 'saas.subscriptions.write'),
    ('02000000-0000-0000-0000-000000000003', 'saas.support.write'),
    ('02000000-0000-0000-0000-000000000003', 'saas.audit.read'),
    ('02000000-0000-0000-0000-000000000004', 'saas.support.access'),
    ('02000000-0000-0000-0000-000000000005', 'saas.payments.verify');

SET LOCAL ROLE restaurant_runtime;
DO $assert$
BEGIN
    IF EXISTS (SELECT 1 FROM saas.tenant_owners)
       OR EXISTS (SELECT 1 FROM saas.subscriptions)
       OR EXISTS (SELECT 1 FROM saas.plans)
       OR EXISTS (SELECT 1 FROM saas.support_grants) THEN
        RAISE EXCEPTION 'SaaS data was visible without an actor';
    END IF;
END
$assert$;

SELECT set_config('restaurant.user_id', '02000000-0000-0000-0000-000000000001', true);
DO $assert$
DECLARE
    tenant_a uuid := '02000000-0000-0000-0000-000000000011';
    request_a uuid := '02000000-0000-0000-0000-00000000001a';
BEGIN
    IF saas.create_tenant(tenant_a, 'Synthetic SaaS A',
            '02000000-0000-0000-0000-000000000001', request_a) <> tenant_a
       OR saas.create_tenant('02000000-0000-0000-0000-00000000001b', 'Synthetic SaaS A',
            '02000000-0000-0000-0000-000000000001', request_a) <> tenant_a THEN
        RAISE EXCEPTION 'A tenant creation retry did not reuse the original result';
    END IF;

    BEGIN
        PERFORM saas.create_tenant(tenant_a, 'Conflicting metadata',
            '02000000-0000-0000-0000-000000000001', request_a);
        RAISE EXCEPTION 'Request ID was reusable for conflicting tenant attributes';
    EXCEPTION WHEN unique_violation THEN
        NULL;
    END;

    PERFORM set_config('restaurant.tenant_id', tenant_a::text, true);
    PERFORM saas.upsert_branch(tenant_a, '02000000-0000-0000-0000-00000000001b', 'First branch');
    IF NOT EXISTS (SELECT 1 FROM tenant.branch_memberships WHERE tenant_id = tenant_a AND permission = 'portal.access') THEN
        RAISE EXCEPTION 'Foundation Portal permission was not linked when the first branch was created';
    END IF;

    BEGIN
        UPDATE tenant.tenants SET name = 'Direct Foundation write' WHERE id = tenant_a;
        RAISE EXCEPTION 'Runtime can write Foundation tenant tables directly';
    EXCEPTION WHEN insufficient_privilege THEN
        NULL;
    END;
END
$assert$;

SELECT set_config('restaurant.user_id', '02000000-0000-0000-0000-000000000002', true);
SELECT set_config('restaurant.tenant_id', '', true);
SELECT saas.create_tenant('02000000-0000-0000-0000-000000000012', 'Synthetic SaaS B',
    '02000000-0000-0000-0000-000000000002', '02000000-0000-0000-0000-000000000012');
DO $assert$
BEGIN
    IF saas.has_permission('saas.tenants.write')
       OR (SELECT array_agg(name) FROM tenant.tenants) IS DISTINCT FROM ARRAY['Synthetic SaaS B']
       OR (SELECT count(*) FROM saas.tenant_owners) <> 1 THEN
        RAISE EXCEPTION 'Owner tenant listing or implicit administrator isolation failed';
    END IF;
    PERFORM set_config('restaurant.tenant_id', '02000000-0000-0000-0000-000000000011', true);
    IF EXISTS (SELECT 1 FROM tenant.tenants) OR EXISTS (SELECT 1 FROM tenant.branches) THEN
        RAISE EXCEPTION 'Owner escaped tenant isolation';
    END IF;
    BEGIN
        PERFORM saas.rename_tenant('02000000-0000-0000-0000-000000000011', 'Cross-tenant edit');
        RAISE EXCEPTION 'Owner escaped protected tenant write scope';
    EXCEPTION WHEN insufficient_privilege THEN
        NULL;
    END;
END
$assert$;

SELECT set_config('restaurant.user_id', '02000000-0000-0000-0000-000000000003', true);
SELECT set_config('restaurant.tenant_id', '', true);
INSERT INTO saas.plans (id, name, tier, price_minor, billing_cycle, trial_days, features, feature_limits, active)
VALUES ('02000000-0000-0000-0000-000000000030', 'Synthetic configurable plan', 'test',
    3000, 'monthly', 7, '["reports"]', '{"reports":10}', true);
DO $assert$
BEGIN
    IF (SELECT count(*) FROM tenant.tenants WHERE name LIKE 'Synthetic SaaS %') <> 2
       OR (SELECT count(*) FROM saas.audit_events WHERE action = 'tenant.create'
           AND tenant_id IN ('02000000-0000-0000-0000-000000000011', '02000000-0000-0000-0000-000000000012')) <> 2 THEN
        RAISE EXCEPTION 'Explicit administrator visibility or create audit failed';
    END IF;
END
$assert$;

SELECT set_config('restaurant.user_id', '02000000-0000-0000-0000-000000000001', true);
SELECT set_config('restaurant.tenant_id', '02000000-0000-0000-0000-000000000011', true);
INSERT INTO saas.onboarding_steps (tenant_id, step, completed)
VALUES ('02000000-0000-0000-0000-000000000011', 'restaurant', true);
INSERT INTO saas.subscriptions (id, tenant_id, request_id, plan_id, branch_count, price_minor, billing_cycle, status)
VALUES ('02000000-0000-0000-0000-000000000031', '02000000-0000-0000-0000-000000000011',
    '02000000-0000-0000-0000-000000000031', '02000000-0000-0000-0000-000000000030',
    1, 3000, 'monthly', 'pending');
INSERT INTO saas.payments (id, tenant_id, subscription_id, request_id, reference, amount_minor, status)
VALUES ('02000000-0000-0000-0000-000000000041', '02000000-0000-0000-0000-000000000011',
    '02000000-0000-0000-0000-000000000031', '02000000-0000-0000-0000-000000000041',
    'Synthetic-Ref', 3000, 'pending');

SELECT set_config('restaurant.user_id', '02000000-0000-0000-0000-000000000005', true);
DO $assert$
BEGIN
    UPDATE saas.subscriptions SET status = 'expired'
    WHERE id = '02000000-0000-0000-0000-000000000031';
    IF FOUND THEN
        RAISE EXCEPTION 'Verifier can directly change subscription lifecycles';
    END IF;
END
$assert$;
UPDATE saas.payments SET status = 'verified', verified_at = now(),
    verified_by = '02000000-0000-0000-0000-000000000005'
WHERE id = '02000000-0000-0000-0000-000000000041';
DO $assert$
BEGIN
    BEGIN
        UPDATE saas.payments SET applied_at = now() WHERE id = '02000000-0000-0000-0000-000000000041';
        RAISE EXCEPTION 'Verifier could apply verified payment to a lifecycle';
    EXCEPTION WHEN check_violation THEN
        NULL;
    END;
END
$assert$;

SELECT set_config('restaurant.user_id', '02000000-0000-0000-0000-000000000002', true);
SELECT set_config('restaurant.tenant_id', '02000000-0000-0000-0000-000000000012', true);
INSERT INTO saas.subscriptions (id, tenant_id, request_id, plan_id, branch_count, price_minor, billing_cycle, status)
VALUES ('02000000-0000-0000-0000-000000000032', '02000000-0000-0000-0000-000000000012',
    '02000000-0000-0000-0000-000000000032', '02000000-0000-0000-0000-000000000030',
    1, 3000, 'monthly', 'pending');
INSERT INTO saas.payments (id, tenant_id, subscription_id, request_id, reference, amount_minor, status)
VALUES ('02000000-0000-0000-0000-000000000042', '02000000-0000-0000-0000-000000000012',
    '02000000-0000-0000-0000-000000000032', '02000000-0000-0000-0000-000000000042',
    'synthetic-ref', 3000, 'pending');

SELECT set_config('restaurant.user_id', '02000000-0000-0000-0000-000000000005', true);
DO $assert$
BEGIN
    BEGIN
        UPDATE saas.payments SET status = 'verified', verified_at = now(),
            verified_by = '02000000-0000-0000-0000-000000000005'
        WHERE id = '02000000-0000-0000-0000-000000000042';
        RAISE EXCEPTION 'External payment reference was verified for two tenants';
    EXCEPTION WHEN unique_violation THEN
        NULL;
    END;
END
$assert$;

SELECT set_config('restaurant.user_id', '02000000-0000-0000-0000-000000000003', true);
SELECT set_config('restaurant.tenant_id', '02000000-0000-0000-0000-000000000011', true);
UPDATE saas.payments SET applied_at = now() WHERE id = '02000000-0000-0000-0000-000000000041';
DO $assert$
BEGIN
    BEGIN
        UPDATE saas.payments SET applied_at = now() + interval '1 second'
        WHERE id = '02000000-0000-0000-0000-000000000041';
        RAISE EXCEPTION 'Verified payment could be applied again';
    EXCEPTION WHEN check_violation THEN
        NULL;
    END;
END
$assert$;
UPDATE saas.subscriptions SET status = 'active', starts_at = now(), ends_at = now() + interval '1 month'
WHERE id = '02000000-0000-0000-0000-000000000031';
DO $assert$
BEGIN
    IF saas.generate_reminders(now() + interval '35 days') <> 1
        OR saas.generate_reminders(now() + interval '35 days') <> 0 THEN
        RAISE EXCEPTION 'Renewal generation was not tenant-scoped and idempotent';
    END IF;

    BEGIN
        PERFORM saas.upsert_branch('02000000-0000-0000-0000-000000000011',
            '02000000-0000-0000-0000-000000000019', 'Beyond the quoted branch count');
        RAISE EXCEPTION 'An active tenant exceeded its quoted branch count';
    EXCEPTION WHEN check_violation THEN
        NULL;
    END;

    BEGIN
        INSERT INTO saas.subscriptions (id, tenant_id, request_id, plan_id, branch_count,
            price_minor, billing_cycle, status, starts_at, ends_at)
        VALUES ('02000000-0000-0000-0000-000000000033', '02000000-0000-0000-0000-000000000011',
            '02000000-0000-0000-0000-000000000033', '02000000-0000-0000-0000-000000000030',
            1, 3000, 'monthly', 'active', now(), now() + interval '1 month');
        RAISE EXCEPTION 'Two current subscriptions were admitted for one tenant';
    EXCEPTION WHEN unique_violation THEN
        NULL;
    END;
END
$assert$;

INSERT INTO saas.support_grants (id, actor_id, tenant_id, permission, reason, expires_at, created_at)
VALUES
    ('02000000-0000-0000-0000-000000000051', '02000000-0000-0000-0000-000000000004',
        '02000000-0000-0000-0000-000000000011', 'onboarding.read', 'Synthetic investigation',
        now() + interval '1 hour', now()),
    ('02000000-0000-0000-0000-000000000052', '02000000-0000-0000-0000-000000000004',
        '02000000-0000-0000-0000-000000000011', 'subscription.read', 'Expired investigation',
        now() - interval '1 hour', now() - interval '2 hours');
SELECT set_config('restaurant.user_id', '02000000-0000-0000-0000-000000000004', true);
DO $assert$
BEGIN
    IF (SELECT count(*) FROM saas.onboarding_steps) <> 1
       OR EXISTS (SELECT 1 FROM saas.subscriptions)
       OR EXISTS (SELECT 1 FROM tenant.tenants) THEN
        RAISE EXCEPTION 'Support access was not restricted to its live authorized action';
    END IF;
    PERFORM set_config('restaurant.tenant_id', '02000000-0000-0000-0000-000000000012', true);
    IF EXISTS (SELECT 1 FROM saas.onboarding_steps) THEN
        RAISE EXCEPTION 'Support grant crossed tenant boundaries';
    END IF;
END
$assert$;
SELECT set_config('restaurant.user_id', '02000000-0000-0000-0000-000000000003', true);
UPDATE saas.support_grants SET revoked_at = now() WHERE id = '02000000-0000-0000-0000-000000000051';
SELECT set_config('restaurant.user_id', '02000000-0000-0000-0000-000000000004', true);
SELECT set_config('restaurant.tenant_id', '02000000-0000-0000-0000-000000000011', true);
DO $assert$
BEGIN
    IF EXISTS (SELECT 1 FROM saas.onboarding_steps) THEN
        RAISE EXCEPTION 'Revoked support access remained usable';
    END IF;
END
$assert$;

ROLLBACK;
\echo PostgreSQL SaaS RLS, idempotency and payment constraints passed
