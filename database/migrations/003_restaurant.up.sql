-- Restaurant Management extends the existing tenant, branch and identity records.
CREATE SCHEMA restaurant;
REVOKE ALL ON SCHEMA restaurant FROM PUBLIC;
GRANT USAGE ON SCHEMA restaurant TO restaurant_runtime;

CREATE TABLE restaurant.profiles (
    tenant_id uuid PRIMARY KEY REFERENCES tenant.tenants (id),
    address text CHECK (length(address) <= 500),
    phone text CHECK (length(phone) <= 64),
    email text CHECK (length(email) <= 256),
    branding jsonb NOT NULL DEFAULT '{}' CHECK (jsonb_typeof(branding) = 'object'),
    version bigint NOT NULL CHECK (version > 0)
);

CREATE TABLE restaurant.branch_profiles (
    tenant_id uuid NOT NULL,
    branch_id uuid NOT NULL,
    address text CHECK (length(address) <= 500),
    phone text CHECK (length(phone) <= 64),
    email text CHECK (length(email) <= 256),
    branding jsonb NOT NULL DEFAULT '{}' CHECK (jsonb_typeof(branding) = 'object'),
    version bigint NOT NULL CHECK (version > 0),
    PRIMARY KEY (tenant_id, branch_id),
    FOREIGN KEY (tenant_id, branch_id) REFERENCES tenant.branches (tenant_id, id)
);

CREATE TABLE restaurant.roles (
    tenant_id uuid NOT NULL REFERENCES tenant.tenants (id),
    id uuid NOT NULL,
    name text NOT NULL CHECK (length(btrim(name)) BETWEEN 1 AND 128),
    permissions text[] NOT NULL CHECK (
        array_position(permissions, NULL) IS NULL AND permissions <@ ARRAY[
            'restaurant.branches.profile.read', 'restaurant.branches.profile.write'
        ]::text[]
    ),
    version bigint NOT NULL CHECK (version > 0),
    PRIMARY KEY (tenant_id, id)
);
CREATE UNIQUE INDEX roles_name_idx ON restaurant.roles (tenant_id, lower(name));

CREATE TABLE restaurant.staff (
    tenant_id uuid NOT NULL,
    user_id uuid NOT NULL REFERENCES identity.users (id),
    email text NOT NULL CHECK (length(email) BETWEEN 1 AND 256),
    role_id uuid NOT NULL,
    branch_ids uuid[] NOT NULL CHECK (array_position(branch_ids, NULL) IS NULL),
    version bigint NOT NULL CHECK (version > 0),
    PRIMARY KEY (tenant_id, user_id),
    FOREIGN KEY (tenant_id, role_id) REFERENCES restaurant.roles (tenant_id, id)
);
CREATE INDEX staff_user_idx ON restaurant.staff (user_id, tenant_id);
CREATE INDEX staff_role_idx ON restaurant.staff (tenant_id, role_id);

CREATE TABLE restaurant.invitations (
    tenant_id uuid NOT NULL,
    id uuid NOT NULL,
    email text NOT NULL CHECK (length(email) BETWEEN 1 AND 256),
    role_id uuid NOT NULL,
    branch_ids uuid[] NOT NULL CHECK (array_position(branch_ids, NULL) IS NULL),
    token_hash text NOT NULL UNIQUE CHECK (token_hash ~ '^[a-f0-9]{64}$'),
    expires_at timestamptz NOT NULL CHECK (isfinite(expires_at)),
    accepted_at timestamptz,
    revoked_at timestamptz,
    PRIMARY KEY (tenant_id, id),
    FOREIGN KEY (tenant_id, role_id) REFERENCES restaurant.roles (tenant_id, id),
    CHECK (accepted_at IS NULL OR revoked_at IS NULL)
);
CREATE INDEX invitations_role_idx ON restaurant.invitations (tenant_id, role_id);

DO $policies$
DECLARE
    relation text;
BEGIN
    FOREACH relation IN ARRAY ARRAY['profiles', 'branch_profiles', 'roles', 'staff', 'invitations']
    LOOP
        EXECUTE format('ALTER TABLE restaurant.%I ENABLE ROW LEVEL SECURITY', relation);
        EXECUTE format('ALTER TABLE restaurant.%I FORCE ROW LEVEL SECURITY', relation);
        EXECUTE format('CREATE POLICY checked_functions ON restaurant.%I FOR ALL TO CURRENT_USER USING (true) WITH CHECK (true)', relation);
    END LOOP;
END
$policies$;

-- The existing migration owner performs checked operations through fixed functions.
CREATE POLICY restaurant_membership_sync ON tenant.branch_memberships
    FOR ALL TO CURRENT_USER USING (true) WITH CHECK (true);
CREATE POLICY restaurant_onboarding_sync ON saas.onboarding_steps
    FOR ALL TO CURRENT_USER USING (true) WITH CHECK (true);

CREATE FUNCTION restaurant.can_manage(p_tenant uuid)
RETURNS boolean
LANGUAGE sql STABLE
SET search_path = pg_catalog
AS $owner$
    SELECT COALESCE(p_tenant = tenant.scope_uuid('restaurant.tenant_id'), false)
        AND saas.is_owner(p_tenant)
$owner$;

CREATE FUNCTION restaurant.branch_access(p_tenant uuid, p_branch uuid, p_write boolean)
RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog
AS $access$
    SELECT COALESCE(p_tenant = tenant.scope_uuid('restaurant.tenant_id')
        AND p_branch = tenant.scope_uuid('restaurant.branch_id'), false)
        AND EXISTS (SELECT 1 FROM tenant.branches WHERE tenant_id = p_tenant AND id = p_branch)
        AND (saas.is_owner(p_tenant) OR EXISTS (
            SELECT 1
            FROM restaurant.staff AS member
            JOIN restaurant.roles AS role ON (role.tenant_id, role.id) = (member.tenant_id, member.role_id)
            JOIN identity.users AS actor ON actor.id = member.user_id
            WHERE member.tenant_id = p_tenant AND p_branch = ANY(member.branch_ids)
                AND actor.id = tenant.scope_uuid('restaurant.user_id') AND actor.is_active
                AND (actor.lockout_end IS NULL OR actor.lockout_end <= statement_timestamp())
                AND ('restaurant.branches.profile.write' = ANY(role.permissions)
                    OR (NOT p_write AND 'restaurant.branches.profile.read' = ANY(role.permissions)))
        ))
$access$;

CREATE POLICY profiles_read ON restaurant.profiles FOR SELECT TO restaurant_runtime
    USING (restaurant.can_manage(tenant_id));
CREATE POLICY branch_profiles_read ON restaurant.branch_profiles FOR SELECT TO restaurant_runtime
    USING (restaurant.branch_access(tenant_id, branch_id, false));
CREATE POLICY roles_read ON restaurant.roles FOR SELECT TO restaurant_runtime
    USING (restaurant.can_manage(tenant_id));
CREATE POLICY staff_read ON restaurant.staff FOR SELECT TO restaurant_runtime
    USING (restaurant.can_manage(tenant_id));
CREATE POLICY invitations_read ON restaurant.invitations FOR SELECT TO restaurant_runtime
    USING (restaurant.can_manage(tenant_id));

GRANT SELECT ON restaurant.profiles, restaurant.branch_profiles, restaurant.roles, restaurant.staff TO restaurant_runtime;
GRANT SELECT (tenant_id, id, email, role_id, branch_ids, expires_at, accepted_at, revoked_at)
    ON restaurant.invitations TO restaurant_runtime;

CREATE FUNCTION restaurant.list_tenants()
RETURNS TABLE (id uuid, name text, is_owner boolean)
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog
AS $tenants$
    SELECT existing.id, existing.name, membership.is_owner
    FROM (
        SELECT owner.tenant_id, true AS is_owner
        FROM saas.tenant_owners AS owner
        WHERE owner.user_id = tenant.scope_uuid('restaurant.user_id')
        UNION
        SELECT member.tenant_id, false
        FROM restaurant.staff AS member
        WHERE member.user_id = tenant.scope_uuid('restaurant.user_id')
    ) AS membership
    JOIN tenant.tenants AS existing ON existing.id = membership.tenant_id
    JOIN identity.users AS actor ON actor.id = tenant.scope_uuid('restaurant.user_id')
    WHERE actor.is_active AND (actor.lockout_end IS NULL OR actor.lockout_end <= statement_timestamp())
    ORDER BY existing.name, existing.id
$tenants$;

CREATE FUNCTION restaurant.list_branches(p_tenant uuid)
RETURNS TABLE (id uuid, name text, can_manage_profile boolean)
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog
AS $branches$
    SELECT branch.id, branch.name, access.is_owner OR access.can_write
    FROM tenant.branches AS branch
    CROSS JOIN (
        SELECT saas.is_owner(p_tenant) AS is_owner,
            COALESCE(member.branch_ids, '{}') AS branch_ids,
            COALESCE('restaurant.branches.profile.write' = ANY(role.permissions), false) AS can_write,
            COALESCE('restaurant.branches.profile.read' = ANY(role.permissions), false) AS can_read
        FROM identity.users AS actor
        LEFT JOIN restaurant.staff AS member ON actor.id = member.user_id AND member.tenant_id = p_tenant
        LEFT JOIN restaurant.roles AS role ON (role.tenant_id, role.id) = (member.tenant_id, member.role_id)
        WHERE actor.id = tenant.scope_uuid('restaurant.user_id') AND actor.is_active
            AND (actor.lockout_end IS NULL OR actor.lockout_end <= statement_timestamp())
    ) AS access
    WHERE branch.tenant_id = p_tenant AND p_tenant = tenant.scope_uuid('restaurant.tenant_id')
        AND (tenant.scope_uuid('restaurant.branch_id') IS NULL
            OR branch.id = tenant.scope_uuid('restaurant.branch_id'))
        AND (access.is_owner OR (branch.id = ANY(access.branch_ids) AND (access.can_read OR access.can_write)))
    ORDER BY branch.name, branch.id
$branches$;

CREATE FUNCTION restaurant.read_profile(p_tenant uuid, p_branch uuid)
RETURNS TABLE (name text, address text, phone text, email text, branding jsonb, version bigint, inherited_branding jsonb)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path = pg_catalog
AS $profile$
BEGIN
    IF p_branch IS NULL AND restaurant.can_manage(p_tenant) THEN
        RETURN QUERY
        SELECT existing.name, profile.address, profile.phone, profile.email,
            COALESCE(profile.branding, '{}'::jsonb), COALESCE(profile.version, 0), NULL::jsonb
        FROM tenant.tenants AS existing
        LEFT JOIN restaurant.profiles AS profile ON profile.tenant_id = existing.id
        WHERE existing.id = p_tenant;
    ELSIF p_branch IS NOT NULL AND restaurant.branch_access(p_tenant, p_branch, false) THEN
        RETURN QUERY
        SELECT existing.name, profile.address, profile.phone, profile.email,
            COALESCE(profile.branding, '{}'::jsonb), COALESCE(profile.version, 0),
            COALESCE(defaults.branding, '{}'::jsonb)
        FROM tenant.branches AS existing
        LEFT JOIN restaurant.branch_profiles AS profile ON (profile.tenant_id, profile.branch_id) = (existing.tenant_id, existing.id)
        LEFT JOIN restaurant.profiles AS defaults ON defaults.tenant_id = existing.tenant_id
        WHERE existing.tenant_id = p_tenant AND existing.id = p_branch;
    ELSE
        RAISE EXCEPTION 'Profile is outside the authorized scope' USING ERRCODE = '42501';
    END IF;
END
$profile$;

CREATE FUNCTION restaurant.bump_profile_version()
RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $revision$
BEGIN
    IF TG_TABLE_NAME = 'tenants' THEN
        INSERT INTO restaurant.profiles AS profile (tenant_id, version) VALUES (NEW.id, 1)
        ON CONFLICT (tenant_id) DO UPDATE SET version = profile.version + 1;
    ELSE
        INSERT INTO restaurant.branch_profiles AS profile (tenant_id, branch_id, version) VALUES (NEW.tenant_id, NEW.id, 1)
        ON CONFLICT (tenant_id, branch_id) DO UPDATE SET version = profile.version + 1;
    END IF;
    RETURN NEW;
END
$revision$;
CREATE TRIGGER restaurant_tenant_rename AFTER UPDATE OF name ON tenant.tenants
    FOR EACH ROW WHEN (OLD.name IS DISTINCT FROM NEW.name) EXECUTE FUNCTION restaurant.bump_profile_version();
CREATE TRIGGER restaurant_branch_rename AFTER UPDATE OF name ON tenant.branches
    FOR EACH ROW WHEN (OLD.name IS DISTINCT FROM NEW.name) EXECUTE FUNCTION restaurant.bump_profile_version();

CREATE FUNCTION restaurant.complete_step(p_tenant uuid, p_step text)
RETURNS void
LANGUAGE sql
SET search_path = pg_catalog
AS $step$
    INSERT INTO saas.onboarding_steps (tenant_id, step, completed, updated_at)
    VALUES (p_tenant, p_step, true, statement_timestamp())
    ON CONFLICT (tenant_id, step) DO UPDATE SET completed = true, updated_at = EXCLUDED.updated_at
$step$;

CREATE FUNCTION restaurant.audit(p_tenant uuid, p_action text, p_target uuid, p_outcome text)
RETURNS void
LANGUAGE sql
SET search_path = pg_catalog
AS $audit$
    INSERT INTO saas.audit_events (id, actor_id, tenant_id, action, target_id, outcome)
    VALUES (gen_random_uuid(), tenant.scope_uuid('restaurant.user_id'), p_tenant, p_action, p_target, p_outcome)
$audit$;

CREATE FUNCTION restaurant.save_profile(p_tenant uuid, p_branch uuid, p_name text, p_address text,
    p_phone text, p_email text, p_branding jsonb, p_version bigint)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $save$
DECLARE
    stored_version bigint;
BEGIN
    IF (p_branch IS NULL AND NOT restaurant.can_manage(p_tenant))
        OR (p_branch IS NOT NULL AND NOT restaurant.branch_access(p_tenant, p_branch, true)) THEN
        RAISE EXCEPTION 'Profile is outside the authorized scope' USING ERRCODE = '42501';
    END IF;
    -- Serialize protected writes with grant changes, then recheck the grant.
    PERFORM pg_advisory_xact_lock(hashtextextended(p_tenant::text, 72003));
    IF p_branch IS NOT NULL AND NOT restaurant.branch_access(p_tenant, p_branch, true) THEN
        RAISE EXCEPTION 'Profile is outside the authorized scope' USING ERRCODE = '42501';
    END IF;
    IF p_name IS NULL OR length(btrim(p_name)) NOT BETWEEN 1 AND 128
        OR p_version IS NULL OR p_version < 0 OR p_branding IS NULL
        OR length(p_address) > 500 OR length(p_phone) > 64 OR length(p_email) > 256
        OR jsonb_typeof(p_branding) <> 'object' THEN
        RAISE EXCEPTION 'Invalid profile values' USING ERRCODE = '22023';
    END IF;
    IF EXISTS (
        SELECT 1 FROM jsonb_each(p_branding) AS field(key, value)
        WHERE key NOT IN ('logoUrl', 'primaryColor', 'secondaryColor', 'bannerUrl',
            'contactEmail', 'contactPhone', 'websiteUrl', 'facebookUrl', 'instagramUrl',
            'welcomeMessage', 'thanksMessage', 'language')
        OR (jsonb_typeof(value) <> 'null' AND (
            jsonb_typeof(value) <> 'string' OR length(value #>> '{}') > 2048
            OR (key = 'language' AND value #>> '{}' NOT IN ('en', 'ml', 'hi'))
            OR (key IN ('primaryColor', 'secondaryColor') AND value #>> '{}' !~ '^#[a-fA-F0-9]{6}$')
        ))
    ) THEN
        RAISE EXCEPTION 'Invalid branding preferences' USING ERRCODE = '22023';
    END IF;

    -- Serialize against the same canonical row touched by legacy SaaS edits.
    IF p_branch IS NULL THEN
        PERFORM 1 FROM tenant.tenants WHERE id = p_tenant FOR NO KEY UPDATE;
        SELECT version INTO stored_version FROM restaurant.profiles WHERE tenant_id = p_tenant;
    ELSE
        PERFORM 1 FROM tenant.branches WHERE tenant_id = p_tenant AND id = p_branch FOR NO KEY UPDATE;
        SELECT version INTO stored_version FROM restaurant.branch_profiles WHERE tenant_id = p_tenant AND branch_id = p_branch;
    END IF;
    IF COALESCE(stored_version, 0) <> p_version THEN
        RAISE EXCEPTION 'Profile changed. Reload it and try again.' USING ERRCODE = '40001';
    END IF;

    IF p_branch IS NULL THEN
        UPDATE tenant.tenants SET name = btrim(p_name) WHERE id = p_tenant;
        INSERT INTO restaurant.profiles (tenant_id, address, phone, email, branding, version)
        VALUES (p_tenant, p_address, p_phone, p_email, jsonb_strip_nulls(p_branding), p_version + 1)
        ON CONFLICT (tenant_id) DO UPDATE SET address = EXCLUDED.address, phone = EXCLUDED.phone,
            email = EXCLUDED.email, branding = EXCLUDED.branding, version = EXCLUDED.version;
        PERFORM restaurant.complete_step(p_tenant, 'restaurant');
        PERFORM restaurant.audit(p_tenant, 'restaurant.profile.save', p_tenant, 'saved');
    ELSE
        UPDATE tenant.branches SET name = btrim(p_name) WHERE tenant_id = p_tenant AND id = p_branch;
        INSERT INTO restaurant.branch_profiles (tenant_id, branch_id, address, phone, email, branding, version)
        VALUES (p_tenant, p_branch, p_address, p_phone, p_email, jsonb_strip_nulls(p_branding), p_version + 1)
        ON CONFLICT (tenant_id, branch_id) DO UPDATE SET address = EXCLUDED.address, phone = EXCLUDED.phone,
            email = EXCLUDED.email, branding = EXCLUDED.branding, version = EXCLUDED.version;
        PERFORM restaurant.complete_step(p_tenant, 'branches');
        PERFORM restaurant.audit(p_tenant, 'restaurant.branch.profile.save', p_branch, 'saved');
    END IF;
END
$save$;

CREATE SEQUENCE restaurant.staff_versions AS bigint;

CREATE FUNCTION restaurant.lock_owner(p_tenant uuid)
RETURNS void
LANGUAGE plpgsql
SET search_path = pg_catalog
AS $owner$
BEGIN
    IF NOT restaurant.can_manage(p_tenant) THEN
        RAISE EXCEPTION 'Staff management requires the scoped restaurant owner' USING ERRCODE = '42501';
    END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended(p_tenant::text, 72003));
END
$owner$;

CREATE FUNCTION restaurant.validate_assignment(p_tenant uuid, p_role uuid, p_branches uuid[])
RETURNS void
LANGUAGE plpgsql
SET search_path = pg_catalog
AS $validate$
BEGIN
    IF p_role IS NULL OR p_branches IS NULL OR cardinality(p_branches) > 100
        OR NOT EXISTS (SELECT 1 FROM restaurant.roles WHERE tenant_id = p_tenant AND id = p_role)
        OR cardinality(p_branches) <> (
            SELECT count(*) FROM tenant.branches WHERE tenant_id = p_tenant AND id = ANY(p_branches)
        ) THEN
        RAISE EXCEPTION 'Select a role and distinct branches from the current restaurant' USING ERRCODE = '22023';
    END IF;
END
$validate$;

CREATE FUNCTION restaurant.sync_membership(p_tenant uuid, p_user uuid, p_branches uuid[])
RETURNS void
LANGUAGE plpgsql
SET search_path = pg_catalog
AS $sync$
BEGIN
    DELETE FROM tenant.branch_memberships
    WHERE tenant_id = p_tenant AND user_id = p_user
        AND permission = 'restaurant.staff.access' AND NOT (branch_id = ANY(p_branches));

    INSERT INTO tenant.branch_memberships (user_id, tenant_id, branch_id, permission)
    SELECT p_user, p_tenant, assigned_branch, 'restaurant.staff.access'
    FROM unnest(p_branches) AS assignment(assigned_branch)
    ON CONFLICT DO NOTHING;
END
$sync$;

CREATE FUNCTION restaurant.save_role(p_tenant uuid, p_id uuid, p_name text, p_permissions text[], p_version bigint)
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

CREATE FUNCTION restaurant.save_staff(p_tenant uuid, p_user uuid, p_role uuid, p_branches uuid[], p_version bigint)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $staff$
BEGIN
    PERFORM restaurant.lock_owner(p_tenant);
    PERFORM restaurant.validate_assignment(p_tenant, p_role, p_branches);

    UPDATE restaurant.staff SET role_id = p_role, branch_ids = p_branches,
        version = nextval('restaurant.staff_versions')
    WHERE tenant_id = p_tenant AND user_id = p_user AND version = p_version;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Staff assignment changed. Reload it and try again.' USING ERRCODE = '40001';
    END IF;

    PERFORM restaurant.sync_membership(p_tenant, p_user, p_branches);
    PERFORM restaurant.audit(p_tenant, 'restaurant.staff.assign', p_user, 'saved');
END
$staff$;

CREATE FUNCTION restaurant.remove_staff(p_tenant uuid, p_user uuid, p_version bigint)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $remove$
DECLARE
    assigned_email text;
BEGIN
    PERFORM restaurant.lock_owner(p_tenant);
    DELETE FROM restaurant.staff WHERE tenant_id = p_tenant AND user_id = p_user AND version = p_version
    RETURNING email INTO assigned_email;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Staff assignment changed. Reload it and try again.' USING ERRCODE = '40001';
    END IF;
    UPDATE restaurant.invitations
    SET revoked_at = statement_timestamp()
    WHERE tenant_id = p_tenant AND accepted_at IS NULL AND revoked_at IS NULL
        AND (lower(email) = lower(assigned_email)
            OR lower(email) = (SELECT lower(actor.email) FROM identity.users AS actor WHERE actor.id = p_user));
    PERFORM restaurant.sync_membership(p_tenant, p_user, '{}');
    PERFORM restaurant.audit(p_tenant, 'restaurant.staff.remove', p_user, 'removed');
END
$remove$;

CREATE FUNCTION restaurant.invite_staff(p_tenant uuid, p_id uuid, p_email text, p_role uuid,
    p_branches uuid[], p_token_hash text, p_expires_at timestamptz)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $invitation$
BEGIN
    PERFORM restaurant.lock_owner(p_tenant);
    PERFORM restaurant.validate_assignment(p_tenant, p_role, p_branches);
    IF p_id IS NULL OR p_email IS NULL OR length(btrim(p_email)) NOT BETWEEN 1 AND 256
        OR btrim(p_email) !~ '^[^[:space:]@]+@[^[:space:]@]+$'
        OR p_token_hash IS NULL OR p_token_hash !~ '^[a-f0-9]{64}$'
        OR p_expires_at IS NULL OR NOT isfinite(p_expires_at) OR p_expires_at <= statement_timestamp() THEN
        RAISE EXCEPTION 'Invalid staff invitation' USING ERRCODE = '22023';
    END IF;
    IF EXISTS (
        SELECT 1 FROM restaurant.staff AS member
        JOIN identity.users AS member_identity ON member_identity.id = member.user_id
        WHERE member.tenant_id = p_tenant
            AND (lower(member.email) = lower(btrim(p_email))
                OR lower(member_identity.email) = lower(btrim(p_email)))
    ) THEN
        RAISE EXCEPTION 'A staff member already uses this address' USING ERRCODE = '23505';
    END IF;
    IF EXISTS (
        SELECT 1 FROM restaurant.invitations
        WHERE tenant_id = p_tenant AND lower(email) = lower(btrim(p_email))
            AND accepted_at IS NULL AND revoked_at IS NULL AND expires_at > statement_timestamp()
    ) THEN
        RAISE EXCEPTION 'A pending invitation already exists for this address' USING ERRCODE = '23505';
    END IF;

    INSERT INTO restaurant.invitations (tenant_id, id, email, role_id, branch_ids, token_hash, expires_at)
    VALUES (p_tenant, p_id, btrim(p_email), p_role, p_branches, p_token_hash, p_expires_at);
    PERFORM restaurant.audit(p_tenant, 'restaurant.staff.invite', p_id, 'invited');
END
$invitation$;

CREATE FUNCTION restaurant.revoke_invitation(p_tenant uuid, p_id uuid)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $revoke$
BEGIN
    PERFORM restaurant.lock_owner(p_tenant);
    UPDATE restaurant.invitations SET revoked_at = statement_timestamp()
    WHERE tenant_id = p_tenant AND id = p_id AND accepted_at IS NULL AND revoked_at IS NULL;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Pending invitation was not found' USING ERRCODE = 'P0002';
    END IF;
    PERFORM restaurant.audit(p_tenant, 'restaurant.staff.invitation.revoke', p_id, 'revoked');
END
$revoke$;

CREATE FUNCTION restaurant.invitation_email(p_token_hash text)
RETURNS text
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path = pg_catalog
AS $email$
DECLARE
    recipient text;
BEGIN
    SELECT email INTO recipient FROM restaurant.invitations
    WHERE token_hash = p_token_hash AND accepted_at IS NULL AND revoked_at IS NULL
        AND expires_at > statement_timestamp();
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Invitation is invalid, expired or already used' USING ERRCODE = 'P0002';
    END IF;
    RETURN recipient;
END
$email$;

CREATE FUNCTION restaurant.accept_invitation(p_token_hash text)
RETURNS uuid
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $accept$
DECLARE
    invitation restaurant.invitations%ROWTYPE;
    actor_id uuid := tenant.scope_uuid('restaurant.user_id');
BEGIN
    IF actor_id IS NULL THEN
        RAISE EXCEPTION 'A verified identity is required' USING ERRCODE = '42501';
    END IF;
    SELECT * INTO invitation FROM restaurant.invitations WHERE token_hash = p_token_hash;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Invitation is invalid, expired or already used' USING ERRCODE = 'P0002';
    END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended(invitation.tenant_id::text, 72003));
    SELECT * INTO invitation FROM restaurant.invitations WHERE token_hash = p_token_hash;
    IF invitation.accepted_at IS NOT NULL OR invitation.revoked_at IS NOT NULL
        OR invitation.expires_at <= clock_timestamp() THEN
        RAISE EXCEPTION 'Invitation is invalid, expired or already used' USING ERRCODE = 'P0002';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM identity.users AS actor
        WHERE actor.id = actor_id AND actor.email_confirmed AND actor.is_active
            AND (actor.lockout_end IS NULL OR actor.lockout_end <= statement_timestamp())
            AND lower(actor.email) = lower(invitation.email)
    ) OR saas.is_owner(invitation.tenant_id) THEN
        RAISE EXCEPTION 'Invitation requires the verified recipient identity' USING ERRCODE = '42501';
    END IF;

    PERFORM restaurant.validate_assignment(invitation.tenant_id, invitation.role_id, invitation.branch_ids);
    INSERT INTO restaurant.staff (tenant_id, user_id, email, role_id, branch_ids, version)
    VALUES (invitation.tenant_id, actor_id, invitation.email, invitation.role_id,
        invitation.branch_ids, nextval('restaurant.staff_versions'));
    PERFORM restaurant.sync_membership(invitation.tenant_id, actor_id, invitation.branch_ids);
    UPDATE restaurant.invitations SET accepted_at = statement_timestamp()
    WHERE tenant_id = invitation.tenant_id AND id = invitation.id;
    PERFORM restaurant.complete_step(invitation.tenant_id, 'staff');
    PERFORM restaurant.audit(invitation.tenant_id, 'restaurant.staff.invitation.accept', invitation.id, 'accepted');
    RETURN invitation.tenant_id;
END
$accept$;

CREATE FUNCTION restaurant.runtime_is_isolated()
RETURNS boolean
LANGUAGE sql STABLE
SET search_path = pg_catalog
AS $guard$
    SELECT saas.runtime_is_isolated()
        AND has_schema_privilege('restaurant', 'USAGE')
        AND NOT has_schema_privilege('restaurant', 'CREATE')
        AND (
            SELECT count(*) FROM pg_class AS relation
            JOIN pg_namespace AS namespace ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname = 'restaurant'
                AND relation.relname IN ('profiles', 'branch_profiles', 'roles', 'staff', 'invitations')
                AND relation.relrowsecurity AND relation.relforcerowsecurity
                AND NOT pg_has_role(current_user, relation.relowner, 'MEMBER')
                AND NOT has_table_privilege(relation.oid, 'INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN')
                AND NOT has_any_column_privilege(relation.oid, 'INSERT, UPDATE, REFERENCES')
                AND (SELECT count(*) FROM pg_policy WHERE polrelid = relation.oid) = 2
                AND EXISTS (
                    SELECT 1 FROM pg_policy WHERE polrelid = relation.oid AND polcmd = '*'
                        AND polroles = ARRAY[relation.relowner]
                )
                AND EXISTS (
                    SELECT 1 FROM pg_policy WHERE polrelid = relation.oid AND polcmd = 'r'
                        AND polroles = ARRAY['restaurant_runtime'::regrole::oid]
                )
        ) = 5
        AND NOT has_column_privilege('restaurant.invitations', 'token_hash', 'SELECT')
        AND NOT has_sequence_privilege('restaurant.staff_versions', 'USAGE, SELECT, UPDATE')
        AND NOT EXISTS (
            SELECT 1 FROM pg_proc AS routine
            JOIN pg_namespace AS namespace ON namespace.oid = routine.pronamespace
            WHERE namespace.nspname = 'restaurant'
              AND (pg_has_role(current_user, routine.proowner, 'MEMBER') OR EXISTS (
                  SELECT 1 FROM aclexplode(COALESCE(routine.proacl, acldefault('f', routine.proowner))) AS grant_row
                  WHERE grant_row.grantee = 0
              ))
        )
        AND NOT (
            has_function_privilege('restaurant.audit(uuid,text,uuid,text)', 'EXECUTE')
            OR has_function_privilege('restaurant.complete_step(uuid,text)', 'EXECUTE')
            OR has_function_privilege('restaurant.lock_owner(uuid)', 'EXECUTE')
            OR has_function_privilege('restaurant.validate_assignment(uuid,uuid,uuid[])', 'EXECUTE')
            OR has_function_privilege('restaurant.sync_membership(uuid,uuid,uuid[])', 'EXECUTE')
            OR has_function_privilege('restaurant.bump_profile_version()', 'EXECUTE')
        )
$guard$;

REVOKE ALL ON ALL FUNCTIONS IN SCHEMA restaurant FROM PUBLIC;
GRANT EXECUTE ON FUNCTION restaurant.can_manage(uuid), restaurant.branch_access(uuid, uuid, boolean),
    restaurant.list_tenants(), restaurant.list_branches(uuid), restaurant.read_profile(uuid, uuid),
    restaurant.save_profile(uuid, uuid, text, text, text, text, jsonb, bigint),
    restaurant.save_role(uuid, uuid, text, text[], bigint),
    restaurant.save_staff(uuid, uuid, uuid, uuid[], bigint), restaurant.remove_staff(uuid, uuid, bigint),
    restaurant.invite_staff(uuid, uuid, text, uuid, uuid[], text, timestamptz),
    restaurant.revoke_invitation(uuid, uuid), restaurant.invitation_email(text),
    restaurant.accept_invitation(text), restaurant.runtime_is_isolated() TO restaurant_runtime;
