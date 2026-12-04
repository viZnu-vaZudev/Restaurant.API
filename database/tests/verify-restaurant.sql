\set ON_ERROR_STOP on
BEGIN;

DO $verify$
DECLARE
    restaurant_a uuid := gen_random_uuid();
    restaurant_b uuid := gen_random_uuid();
    branch_a uuid := gen_random_uuid();
    branch_b uuid := gen_random_uuid();
    foreign_branch uuid := gen_random_uuid();
    owner_a uuid := gen_random_uuid();
    owner_b uuid := gen_random_uuid();
    member_id uuid := gen_random_uuid();
    outsider_id uuid := gen_random_uuid();
    role_a uuid := gen_random_uuid();
    invite_id uuid := gen_random_uuid();
    revoke_id uuid := gen_random_uuid();
    member_email text := member_id::text || '@example.invalid';
    token text := encode(sha256(gen_random_uuid()::text::bytea), 'hex');
    revoked_token text := encode(sha256(gen_random_uuid()::text::bytea), 'hex');
    found_version bigint;
BEGIN
    INSERT INTO identity.users (
        id, display_name, email, normalized_email, is_active, email_confirmed,
        phone_number_confirmed, two_factor_enabled, lockout_enabled, access_failed_count
    )
    SELECT id, 'Synthetic restaurant actor', email, upper(email), true, true, false, false, false, 0
    FROM (VALUES
        (owner_a, owner_a::text || '@example.invalid'),
        (owner_b, owner_b::text || '@example.invalid'),
        (member_id, member_email),
        (outsider_id, outsider_id::text || '@example.invalid')
    ) AS identities(id, email);
    INSERT INTO tenant.tenants (id, name) VALUES (restaurant_a, 'First Restaurant'), (restaurant_b, 'Second Restaurant');
    INSERT INTO tenant.branches (tenant_id, id, name)
    VALUES (restaurant_a, branch_a, 'Central'), (restaurant_a, branch_b, 'North'),
        (restaurant_b, foreign_branch, 'Other');
    INSERT INTO saas.tenant_owners (tenant_id, user_id) VALUES (restaurant_a, owner_a), (restaurant_b, owner_b);

    SET LOCAL ROLE restaurant_runtime;
    IF EXISTS (SELECT 1 FROM restaurant.list_tenants()) OR EXISTS (SELECT 1 FROM restaurant.profiles)
        OR EXISTS (SELECT 1 FROM restaurant.branch_profiles) THEN
        RAISE EXCEPTION 'Unscoped runtime can read restaurant records';
    END IF;
    PERFORM set_config('restaurant.user_id', owner_a::text, true);
    PERFORM set_config('restaurant.tenant_id', restaurant_a::text, true);
    IF NOT EXISTS (SELECT 1 FROM restaurant.list_tenants() WHERE id = restaurant_a AND is_owner)
        OR EXISTS (SELECT 1 FROM restaurant.list_tenants() WHERE id = restaurant_b)
        OR (SELECT count(*) FROM restaurant.list_branches(restaurant_a)) <> 2
        OR EXISTS (SELECT 1 FROM restaurant.list_branches(restaurant_b)) THEN
        RAISE EXCEPTION 'Owner discovery crossed an unauthorized tenant';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM restaurant.read_profile(restaurant_a, NULL) WHERE name = 'First Restaurant' AND version = 0) THEN
        RAISE EXCEPTION 'Existing SaaS restaurant profile did not fall back to the canonical name';
    END IF;
    PERFORM restaurant.save_profile(restaurant_a, NULL, 'First Restaurant Renamed', 'Shared address',
        '555-0100', NULL, '{"language":"ml","primaryColor":"#abc123"}', 0);
    PERFORM set_config('restaurant.branch_id', branch_a::text, true);
    PERFORM restaurant.save_profile(restaurant_a, branch_a, 'Central branch', 'Central address',
        NULL, NULL, '{"language":"hi","primaryColor":"#ffee00"}', 0);

    BEGIN
        PERFORM restaurant.save_profile(restaurant_a, branch_b, 'Wrong scope', NULL, NULL, NULL, '{}', 0);
        RAISE EXCEPTION 'Owner wrote a different branch from selected scope';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    BEGIN
        PERFORM restaurant.save_profile(restaurant_a, branch_a, 'Invalid values', NULL, NULL, NULL, '{"language":"xx"}', 1);
        RAISE EXCEPTION 'Invalid language persisted';
    EXCEPTION WHEN invalid_parameter_value THEN NULL;
    END;
    BEGIN
        PERFORM restaurant.save_profile(restaurant_a, branch_a, 'Stale settings', NULL, NULL, NULL, '{}', 0);
        RAISE EXCEPTION 'Stale write persisted';
    EXCEPTION WHEN serialization_failure THEN NULL;
    END;
    IF NOT EXISTS (
        SELECT 1 FROM restaurant.read_profile(restaurant_a, branch_a)
        WHERE name = 'Central branch' AND address = 'Central address' AND version = 1
            AND branding->>'language' = 'hi' AND inherited_branding->>'language' = 'ml'
    ) OR EXISTS (SELECT 1 FROM restaurant.branch_profiles WHERE branch_id <> branch_a) THEN
        RAISE EXCEPTION 'Branch reads did not preserve stored settings or scope';
    END IF;
    PERFORM set_config('restaurant.branch_id', branch_b::text, true);
    IF NOT EXISTS (
        SELECT 1 FROM restaurant.read_profile(restaurant_a, branch_b)
        WHERE name = 'North' AND address IS NULL AND branding = '{}' AND inherited_branding->>'language' = 'ml'
    ) OR EXISTS (SELECT 1 FROM restaurant.branch_profiles) THEN
        RAISE EXCEPTION 'Second branch inherited the wrong values or has unwanted overrides';
    END IF;
    PERFORM restaurant.save_profile(restaurant_a, branch_b, 'North branch', 'North address',
        NULL, NULL, '{"primaryColor":"#420420"}', 0);
    PERFORM set_config('restaurant.branch_id', branch_a::text, true);
    PERFORM restaurant.save_profile(restaurant_a, branch_a, 'Central branch', 'Central address',
        NULL, NULL, '{"language":null}', 1);
    IF NOT EXISTS (
        SELECT 1 FROM restaurant.read_profile(restaurant_a, branch_a)
        WHERE branding = '{}' AND inherited_branding->>'primaryColor' = '#abc123' AND version = 2
    ) THEN
        RAISE EXCEPTION 'Clearing a branch override did not restore inheritance';
    END IF;
    PERFORM set_config('restaurant.branch_id', '', true);
    PERFORM saas.rename_tenant(restaurant_a, 'Changed in SaaS');
    IF NOT EXISTS (
        SELECT 1 FROM restaurant.read_profile(restaurant_a, NULL)
        WHERE name = 'Changed in SaaS' AND address = 'Shared address' AND version = 2
    ) THEN
        RAISE EXCEPTION 'Legacy name updates did not preserve profile fields or increment the revision';
    END IF;

    PERFORM restaurant.save_role(restaurant_a, role_a, 'Manager', ARRAY['restaurant.branches.profile.write'], 0);
    BEGIN
        PERFORM restaurant.invite_staff(restaurant_a, invite_id, member_email, role_a,
            ARRAY[branch_a, foreign_branch], token, now() + interval '1 day');
        RAISE EXCEPTION 'Cross-restaurant assignment persisted';
    EXCEPTION WHEN invalid_parameter_value THEN NULL;
    END;
    PERFORM restaurant.invite_staff(restaurant_a, invite_id, member_email, role_a, ARRAY[branch_a], token, now() + interval '1 day');
    PERFORM restaurant.invite_staff(restaurant_a, revoke_id, outsider_id::text || '@example.invalid', role_a,
        ARRAY[branch_a], revoked_token, now() + interval '1 day');
    PERFORM restaurant.revoke_invitation(restaurant_a, revoke_id);
    IF restaurant.invitation_email(token) <> member_email THEN
        RAISE EXCEPTION 'Invitation did not resolve the pending recipient';
    END IF;
    BEGIN
        PERFORM restaurant.invitation_email(revoked_token);
        RAISE EXCEPTION 'Revoked invitation remained usable';
    EXCEPTION WHEN no_data_found THEN NULL;
    END;
    BEGIN
        PERFORM token_hash FROM restaurant.invitations WHERE id = invite_id;
        RAISE EXCEPTION 'Invitation hashes were exposed to runtime';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;

    PERFORM set_config('restaurant.user_id', outsider_id::text, true);
    BEGIN
        PERFORM restaurant.accept_invitation(token);
        RAISE EXCEPTION 'An identity with another email accepted the invitation';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    PERFORM set_config('restaurant.user_id', member_id::text, true);
    IF restaurant.accept_invitation(token) <> restaurant_a THEN
        RAISE EXCEPTION 'Invitation acceptance returned the wrong tenant';
    END IF;
    BEGIN
        PERFORM restaurant.accept_invitation(token);
        RAISE EXCEPTION 'Invitation could be reused';
    EXCEPTION WHEN no_data_found THEN NULL;
    END;
    IF NOT EXISTS (SELECT 1 FROM restaurant.list_tenants() WHERE id = restaurant_a AND NOT is_owner)
        OR (SELECT count(*) FROM restaurant.list_branches(restaurant_a)) <> 1
        OR NOT EXISTS (SELECT 1 FROM restaurant.list_branches(restaurant_a) WHERE id = branch_a AND can_manage_profile)
        OR EXISTS (SELECT 1 FROM restaurant.staff)
        OR EXISTS (SELECT 1 FROM restaurant.roles)
        OR EXISTS (SELECT id FROM restaurant.invitations) THEN
        RAISE EXCEPTION 'Manager membership or delegation scope is incorrect';
    END IF;
    PERFORM set_config('restaurant.branch_id', branch_a::text, true);
    IF EXISTS (SELECT 1 FROM restaurant.profiles) THEN
        RAISE EXCEPTION 'Manager could read tenant contact and profile data';
    END IF;
    PERFORM restaurant.save_profile(restaurant_a, branch_a, 'Central branch', 'Updated by manager', NULL, NULL, '{}', 2);
    PERFORM set_config('restaurant.branch_id', branch_b::text, true);
    BEGIN
        PERFORM restaurant.read_profile(restaurant_a, branch_b);
        RAISE EXCEPTION 'Manager read an unassigned branch';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    BEGIN
        PERFORM restaurant.save_role(restaurant_a, role_a, 'Unauthorized role', '{}', 1);
        RAISE EXCEPTION 'Manager delegated management permissions';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    PERFORM set_config('restaurant.tenant_id', restaurant_b::text, true);
    PERFORM set_config('restaurant.branch_id', foreign_branch::text, true);
    BEGIN
        PERFORM restaurant.read_profile(restaurant_b, foreign_branch);
        RAISE EXCEPTION 'Manager read a branch in another tenant';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;

    PERFORM set_config('restaurant.user_id', owner_a::text, true);
    PERFORM set_config('restaurant.tenant_id', restaurant_a::text, true);
    PERFORM set_config('restaurant.branch_id', '', true);
    BEGIN
        PERFORM restaurant.invite_staff(restaurant_a, gen_random_uuid(), member_email, role_a,
            ARRAY[branch_a], encode(sha256(gen_random_uuid()::text::bytea), 'hex'), now() + interval '1 day');
        RAISE EXCEPTION 'Current staff could obtain a backup invitation and undo revocation';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    SELECT version INTO STRICT found_version FROM restaurant.staff WHERE tenant_id = restaurant_a AND user_id = member_id;
    PERFORM restaurant.save_staff(restaurant_a, member_id, role_a, ARRAY[branch_b], found_version);
    BEGIN
        PERFORM restaurant.remove_staff(restaurant_a, member_id, found_version);
        RAISE EXCEPTION 'Stale assignment could remove staff';
    EXCEPTION WHEN serialization_failure THEN NULL;
    END;
    PERFORM set_config('restaurant.user_id', member_id::text, true);
    PERFORM set_config('restaurant.branch_id', branch_a::text, true);
    BEGIN
        PERFORM restaurant.read_profile(restaurant_a, branch_a);
        RAISE EXCEPTION 'Reassigned manager retained old branch access';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    PERFORM set_config('restaurant.branch_id', branch_b::text, true);
    IF NOT EXISTS (SELECT 1 FROM restaurant.read_profile(restaurant_a, branch_b) WHERE address = 'North address') THEN
        RAISE EXCEPTION 'New assignment or second branch profile was lost';
    END IF;
    PERFORM set_config('restaurant.user_id', owner_a::text, true);
    PERFORM restaurant.save_role(restaurant_a, role_a, 'Staff', '{}', 1);
    PERFORM set_config('restaurant.user_id', member_id::text, true);
    BEGIN
        PERFORM restaurant.save_profile(restaurant_a, branch_b, 'Revoked write', NULL, NULL, NULL, '{}', 1);
        RAISE EXCEPTION 'Manager retained revoked permissions';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    IF NOT EXISTS (SELECT 1 FROM restaurant.list_tenants() WHERE id = restaurant_a)
        OR EXISTS (SELECT 1 FROM restaurant.list_branches(restaurant_a)) THEN
        RAISE EXCEPTION 'Zero-grant staff management visibility is incorrect';
    END IF;

    PERFORM set_config('restaurant.user_id', owner_a::text, true);
    SELECT version INTO STRICT found_version FROM restaurant.staff WHERE tenant_id = restaurant_a AND user_id = member_id;
    PERFORM restaurant.remove_staff(restaurant_a, member_id, found_version);
    PERFORM set_config('restaurant.user_id', member_id::text, true);
    IF EXISTS (SELECT 1 FROM restaurant.list_tenants())
        OR EXISTS (SELECT 1 FROM tenant.branch_memberships WHERE user_id = member_id) THEN
        RAISE EXCEPTION 'Removed member retained tenant or branch membership';
    END IF;
    BEGIN
        INSERT INTO restaurant.roles (tenant_id, id, name, permissions, version)
        VALUES (restaurant_a, gen_random_uuid(), 'Direct insert', '{}', 1);
        RAISE EXCEPTION 'Runtime received direct writes to role permissions';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;

    RESET ROLE;
    IF (SELECT count(*) FROM saas.onboarding_steps WHERE tenant_id = restaurant_a AND completed
        AND step IN ('restaurant', 'branches', 'staff')) <> 3 THEN
        RAISE EXCEPTION 'Restaurant setup did not update onboarding';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM saas.audit_events WHERE tenant_id = restaurant_a
            AND actor_id = member_id AND target_id = branch_a AND action = 'restaurant.branch.profile.save'
    ) OR NOT EXISTS (
        SELECT 1 FROM saas.audit_events WHERE tenant_id = restaurant_a
            AND actor_id = owner_a AND target_id = member_id AND action = 'restaurant.staff.remove'
    ) THEN
        RAISE EXCEPTION 'Restaurant audit evidence did not capture the responsible actor';
    END IF;
END
$verify$;

ROLLBACK;
