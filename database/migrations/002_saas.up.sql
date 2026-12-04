-- Applied by the SaaS EF migration after Foundation.
CREATE SCHEMA saas;
REVOKE ALL ON SCHEMA saas FROM PUBLIC;
GRANT USAGE ON SCHEMA saas TO restaurant_runtime;
-- ASP.NET Identity creates verified accounts inside the owner-provisioning transaction.
GRANT INSERT ON identity.users TO restaurant_runtime;

CREATE TABLE saas.admin_permissions (
    user_id uuid NOT NULL REFERENCES identity.users (id) ON DELETE CASCADE,
    permission text NOT NULL CHECK (permission IN (
        'saas.admin_permissions.manage', 'saas.tenants.read', 'saas.tenants.write',
        'saas.plans.read', 'saas.plans.write', 'saas.subscriptions.read',
        'saas.subscriptions.write', 'saas.payments.verify', 'saas.settings.read',
        'saas.settings.write', 'saas.support.read', 'saas.support.write', 'saas.support.access',
        'saas.announcements.read', 'saas.announcements.write', 'saas.platform.read', 'saas.audit.read'
    )),
    PRIMARY KEY (user_id, permission)
);

CREATE TABLE saas.tenant_owners (
    tenant_id uuid PRIMARY KEY REFERENCES tenant.tenants (id),
    user_id uuid NOT NULL REFERENCES identity.users (id)
);
CREATE INDEX tenant_owners_user_idx ON saas.tenant_owners (user_id, tenant_id);

CREATE TABLE saas.tenant_creations (
    actor_id uuid NOT NULL REFERENCES identity.users (id),
    request_id uuid NOT NULL,
    tenant_id uuid NOT NULL REFERENCES saas.tenant_owners (tenant_id) DEFERRABLE INITIALLY DEFERRED,
    owner_id uuid NOT NULL REFERENCES identity.users (id),
    tenant_name text NOT NULL,
    PRIMARY KEY (actor_id, request_id)
);

CREATE TABLE saas.owner_verifications (
    token_hash text PRIMARY KEY CHECK (token_hash ~ '^[a-f0-9]{64}$'),
    email text NOT NULL CHECK (length(email) BETWEEN 1 AND 256),
    tenant_name text NOT NULL CHECK (length(btrim(tenant_name)) BETWEEN 1 AND 128),
    request_id uuid NOT NULL,
    invited_by uuid REFERENCES identity.users (id),
    expires_at timestamptz NOT NULL,
    consumed_at timestamptz
);
CREATE INDEX owner_verifications_expiry_idx ON saas.owner_verifications (expires_at);

CREATE TABLE saas.onboarding_steps (
    tenant_id uuid NOT NULL REFERENCES tenant.tenants (id),
    step text NOT NULL CHECK (step IN ('restaurant', 'branches', 'menu', 'tablesQr', 'staff', 'subscription')),
    completed boolean NOT NULL DEFAULT false,
    updated_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (tenant_id, step)
);

CREATE TABLE saas.plans (
    id uuid PRIMARY KEY,
    name text NOT NULL CHECK (length(btrim(name)) BETWEEN 1 AND 128),
    tier text NOT NULL CHECK (length(btrim(tier)) BETWEEN 1 AND 64),
    price_minor bigint NOT NULL CHECK (price_minor >= 0),
    billing_cycle text NOT NULL CHECK (billing_cycle IN ('monthly', 'annual')),
    trial_days integer NOT NULL CHECK (trial_days >= 0),
    features jsonb NOT NULL CHECK (jsonb_typeof(features) = 'array'),
    feature_limits jsonb NOT NULL CHECK (jsonb_typeof(feature_limits) = 'object'),
    active boolean NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    version bigint NOT NULL DEFAULT 1 CHECK (version > 0)
);

CREATE TABLE saas.subscriptions (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenant.tenants (id),
    request_id uuid NOT NULL,
    plan_id uuid NOT NULL REFERENCES saas.plans (id),
    branch_count integer NOT NULL CHECK (branch_count > 0),
    price_minor bigint NOT NULL CHECK (price_minor >= 0),
    billing_cycle text NOT NULL CHECK (billing_cycle IN ('monthly', 'annual')),
    status text NOT NULL CHECK (status IN ('pending', 'trialing', 'active', 'suspended', 'expired')),
    starts_at timestamptz,
    ends_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    version bigint NOT NULL DEFAULT 1 CHECK (version > 0),
    UNIQUE (tenant_id, id),
    UNIQUE (tenant_id, request_id),
    CHECK ((starts_at IS NULL) = (ends_at IS NULL)),
    CHECK (ends_at IS NULL OR ends_at > starts_at),
    CHECK (status NOT IN ('active', 'trialing') OR starts_at IS NOT NULL)
);
CREATE INDEX subscriptions_tenant_recent_idx ON saas.subscriptions (tenant_id, created_at DESC, id);
CREATE INDEX subscriptions_plan_idx ON saas.subscriptions (plan_id);
CREATE INDEX subscriptions_renewal_due_idx ON saas.subscriptions (ends_at, id)
    WHERE status IN ('active', 'trialing');
CREATE UNIQUE INDEX subscriptions_one_current_idx ON saas.subscriptions (tenant_id)
    WHERE status IN ('active', 'trialing', 'suspended');

CREATE TABLE saas.payments (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    subscription_id uuid NOT NULL,
    request_id uuid NOT NULL,
    provider text NOT NULL DEFAULT 'manual' CHECK (length(btrim(provider)) BETWEEN 1 AND 64),
    reference text NOT NULL CHECK (length(btrim(reference)) BETWEEN 1 AND 128),
    amount_minor bigint NOT NULL CHECK (amount_minor >= 0),
    status text NOT NULL CHECK (status IN ('pending', 'verified', 'rejected')),
    recorded_at timestamptz NOT NULL DEFAULT now(),
    verified_at timestamptz,
    verified_by uuid REFERENCES identity.users (id),
    applied_at timestamptz,
    FOREIGN KEY (tenant_id, subscription_id) REFERENCES saas.subscriptions (tenant_id, id),
    UNIQUE (tenant_id, request_id),
    CHECK ((verified_at IS NULL) = (verified_by IS NULL)),
    CHECK (status <> 'verified' OR verified_at IS NOT NULL),
    CHECK (status <> 'pending' OR verified_at IS NULL),
    CHECK (applied_at IS NULL OR (status = 'verified' AND applied_at >= verified_at))
);
CREATE UNIQUE INDEX payments_tenant_reference_idx
    ON saas.payments (tenant_id, provider, lower(btrim(reference)));
CREATE UNIQUE INDEX payments_verified_reference_idx
    ON saas.payments (provider, lower(btrim(reference))) WHERE status = 'verified';
CREATE INDEX payments_subscription_idx ON saas.payments (tenant_id, subscription_id);

CREATE TABLE saas.renewal_reminders (
    id uuid PRIMARY KEY,
    subscription_id uuid NOT NULL,
    tenant_id uuid NOT NULL,
    due_at timestamptz NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    FOREIGN KEY (tenant_id, subscription_id) REFERENCES saas.subscriptions (tenant_id, id),
    UNIQUE (subscription_id, due_at)
);
CREATE INDEX renewal_reminders_tenant_due_idx ON saas.renewal_reminders (tenant_id, due_at);

CREATE TABLE saas.platform_settings (
    key text PRIMARY KEY CHECK (length(btrim(key)) BETWEEN 1 AND 128),
    value jsonb NOT NULL,
    updated_by uuid NOT NULL REFERENCES identity.users (id),
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE saas.support_tickets (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenant.tenants (id),
    title text NOT NULL CHECK (length(btrim(title)) BETWEEN 1 AND 160),
    description text NOT NULL CHECK (length(btrim(description)) BETWEEN 1 AND 4000),
    status text NOT NULL CHECK (status IN ('open', 'pending', 'closed')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX support_tickets_tenant_idx ON saas.support_tickets (tenant_id, created_at DESC, id);

CREATE TABLE saas.announcements (
    id uuid PRIMARY KEY,
    title text NOT NULL CHECK (length(btrim(title)) BETWEEN 1 AND 160),
    message text NOT NULL CHECK (length(btrim(message)) BETWEEN 1 AND 4000),
    published boolean NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE saas.support_grants (
    id uuid PRIMARY KEY,
    actor_id uuid NOT NULL REFERENCES identity.users (id),
    tenant_id uuid NOT NULL REFERENCES tenant.tenants (id),
    permission text NOT NULL CHECK (permission IN ('tenant.read', 'onboarding.read', 'subscription.read')),
    reason text NOT NULL CHECK (length(btrim(reason)) BETWEEN 1 AND 400),
    expires_at timestamptz NOT NULL,
    revoked_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    CHECK (expires_at > created_at),
    CHECK (revoked_at IS NULL OR revoked_at >= created_at)
);
CREATE INDEX support_grants_active_idx ON saas.support_grants (actor_id, tenant_id, permission, expires_at)
    WHERE revoked_at IS NULL;

CREATE TABLE saas.audit_events (
    id uuid PRIMARY KEY,
    actor_id uuid NOT NULL REFERENCES identity.users (id),
    tenant_id uuid REFERENCES tenant.tenants (id),
    action text NOT NULL CHECK (length(btrim(action)) BETWEEN 1 AND 128),
    target_id uuid,
    outcome text NOT NULL CHECK (length(btrim(outcome)) BETWEEN 1 AND 64),
    occurred_at timestamptz NOT NULL DEFAULT now(),
    details jsonb NOT NULL DEFAULT '{}'::jsonb CHECK (jsonb_typeof(details) = 'object')
);
CREATE INDEX audit_events_tenant_time_idx ON saas.audit_events (tenant_id, occurred_at DESC, id);

-- Keep the migration owner usable only through the fixed, audited functions
-- below. The application runtime never receives Foundation write grants.
DO $policies$
DECLARE
    relation text;
BEGIN
    FOREACH relation IN ARRAY ARRAY[
        'admin_permissions', 'tenant_owners', 'tenant_creations', 'owner_verifications', 'onboarding_steps',
        'plans', 'subscriptions', 'payments', 'renewal_reminders', 'platform_settings',
        'support_tickets', 'announcements', 'support_grants', 'audit_events'
    ]
    LOOP
        EXECUTE format('ALTER TABLE saas.%I ENABLE ROW LEVEL SECURITY', relation);
        EXECUTE format('ALTER TABLE saas.%I FORCE ROW LEVEL SECURITY', relation);
    END LOOP;
END
$policies$;

CREATE POLICY administration_owner_read ON saas.admin_permissions FOR SELECT TO CURRENT_USER USING (true);
CREATE POLICY provisioning_owners ON saas.tenant_owners FOR ALL TO CURRENT_USER USING (true) WITH CHECK (true);
CREATE POLICY provisioning_creations ON saas.tenant_creations FOR ALL TO CURRENT_USER USING (true) WITH CHECK (true);
CREATE POLICY provisioning_audit ON saas.audit_events FOR INSERT TO CURRENT_USER WITH CHECK (true);
CREATE POLICY reminder_scheduler_read ON saas.subscriptions FOR SELECT TO CURRENT_USER USING (true);
CREATE POLICY reminder_scheduler_conflicts ON saas.renewal_reminders FOR SELECT TO CURRENT_USER USING (true);
CREATE POLICY reminder_scheduler_insert ON saas.renewal_reminders FOR INSERT TO CURRENT_USER WITH CHECK (true);
CREATE POLICY saas_provision_tenants ON tenant.tenants FOR ALL TO CURRENT_USER USING (true) WITH CHECK (true);
CREATE POLICY saas_provision_branches ON tenant.branches FOR ALL TO CURRENT_USER USING (true) WITH CHECK (true);
CREATE POLICY saas_provision_memberships ON tenant.branch_memberships
    FOR INSERT TO CURRENT_USER WITH CHECK (true);

CREATE FUNCTION saas.has_permission(required_permission text)
RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog
AS $permission$
    SELECT EXISTS (
        SELECT 1
        FROM saas.admin_permissions AS grant_row
        JOIN identity.users AS actor ON actor.id = grant_row.user_id
        JOIN identity.user_roles AS membership ON membership.user_id = actor.id
        JOIN identity.roles AS role ON role.id = membership.role_id
        WHERE actor.id = tenant.scope_uuid('restaurant.user_id')
          AND actor.is_active AND actor.two_factor_enabled
          AND (actor.lockout_end IS NULL OR actor.lockout_end <= statement_timestamp())
          AND role.normalized_name = 'GLOBALADMIN'
          AND grant_row.permission = required_permission
    )
$permission$;

CREATE FUNCTION saas.is_owner(target_tenant uuid)
RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog
AS $owner$
    SELECT EXISTS (
        SELECT 1
        FROM saas.tenant_owners AS ownership
        JOIN identity.users AS actor ON actor.id = ownership.user_id
        WHERE ownership.tenant_id = target_tenant
          AND actor.id = tenant.scope_uuid('restaurant.user_id')
          AND actor.is_active
          AND (actor.lockout_end IS NULL OR actor.lockout_end <= statement_timestamp())
    )
$owner$;

CREATE POLICY owner_verification_read ON saas.owner_verifications FOR SELECT TO restaurant_runtime
    USING (token_hash = current_setting('restaurant.verification_hash', true));
CREATE POLICY owner_verification_add ON saas.owner_verifications FOR INSERT TO restaurant_runtime
    WITH CHECK (token_hash = current_setting('restaurant.verification_hash', true)
        AND consumed_at IS NULL AND expires_at <= statement_timestamp() + INTERVAL '1 hour'
        AND (invited_by IS NULL OR (invited_by = tenant.scope_uuid('restaurant.user_id')
            AND saas.has_permission('saas.tenants.write'))));
CREATE POLICY owner_verification_consume ON saas.owner_verifications FOR UPDATE TO restaurant_runtime
    USING (token_hash = current_setting('restaurant.verification_hash', true)
        AND consumed_at IS NULL AND expires_at > statement_timestamp())
    WITH CHECK (token_hash = current_setting('restaurant.verification_hash', true)
        AND consumed_at IS NOT NULL);
GRANT SELECT, INSERT ON saas.owner_verifications TO restaurant_runtime;
GRANT UPDATE (consumed_at) ON saas.owner_verifications TO restaurant_runtime;

CREATE POLICY permissions_select ON saas.admin_permissions
    FOR SELECT TO restaurant_runtime USING (
        user_id = (SELECT tenant.scope_uuid('restaurant.user_id'))
        OR (SELECT saas.has_permission('saas.admin_permissions.manage'))
    );
CREATE POLICY permissions_add ON saas.admin_permissions
    FOR INSERT TO restaurant_runtime WITH CHECK ((SELECT saas.has_permission('saas.admin_permissions.manage')));
CREATE POLICY permissions_remove ON saas.admin_permissions
    FOR DELETE TO restaurant_runtime USING ((SELECT saas.has_permission('saas.admin_permissions.manage')));

CREATE POLICY tenant_owners_read ON saas.tenant_owners
    FOR SELECT TO restaurant_runtime USING (
        user_id = (SELECT tenant.scope_uuid('restaurant.user_id'))
        OR (SELECT saas.has_permission('saas.tenants.read'))
        OR (SELECT saas.has_permission('saas.tenants.write'))
    );

CREATE POLICY support_grants_read ON saas.support_grants FOR SELECT TO restaurant_runtime
    USING (
        (SELECT saas.has_permission('saas.support.write'))
        OR (SELECT saas.has_permission('saas.support.read'))
        OR (actor_id = (SELECT tenant.scope_uuid('restaurant.user_id'))
            AND (SELECT saas.has_permission('saas.support.access')))
    );
CREATE POLICY support_grants_add ON saas.support_grants FOR INSERT TO restaurant_runtime
    WITH CHECK ((SELECT saas.has_permission('saas.support.write')));
CREATE POLICY support_grants_revoke ON saas.support_grants FOR UPDATE TO restaurant_runtime
    USING ((SELECT saas.has_permission('saas.support.write')))
    WITH CHECK ((SELECT saas.has_permission('saas.support.write')));

CREATE FUNCTION saas.has_support_access(target_tenant uuid, required_permission text)
RETURNS boolean
LANGUAGE sql STABLE
SET search_path = pg_catalog
AS $support$
    SELECT target_tenant = tenant.scope_uuid('restaurant.tenant_id')
        AND saas.has_permission('saas.support.access')
        AND EXISTS (
            SELECT 1 FROM saas.support_grants AS grant_row
            WHERE grant_row.actor_id = tenant.scope_uuid('restaurant.user_id')
              AND grant_row.tenant_id = target_tenant
              AND grant_row.permission = required_permission
              AND grant_row.revoked_at IS NULL
              AND grant_row.expires_at > statement_timestamp()
        )
$support$;

CREATE FUNCTION saas.can_read_tenant(target_tenant uuid, admin_permission text, support_permission text)
RETURNS boolean
LANGUAGE sql STABLE
SET search_path = pg_catalog
AS $tenant_access$
    SELECT
        (saas.has_permission(admin_permission)
            AND (NULLIF(current_setting('restaurant.tenant_id', true), '') IS NULL
                OR tenant.scope_uuid('restaurant.tenant_id') = target_tenant))
        OR (tenant.scope_uuid('restaurant.tenant_id') = target_tenant AND saas.is_owner(target_tenant))
        OR (support_permission IS NOT NULL AND saas.has_support_access(target_tenant, support_permission))
$tenant_access$;

CREATE POLICY saas_tenants_read ON tenant.tenants FOR SELECT TO restaurant_runtime
    USING (saas.can_read_tenant(id, 'saas.tenants.read', 'tenant.read')
           OR (NULLIF(current_setting('restaurant.tenant_id', true), '') IS NULL AND saas.is_owner(id))
           OR (id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
               AND (SELECT saas.has_permission('saas.tenants.write'))));
CREATE POLICY saas_branches_read ON tenant.branches FOR SELECT TO restaurant_runtime
    USING (
        saas.can_read_tenant(tenant_id, 'saas.tenants.read', 'tenant.read')
        AND ((SELECT tenant.scope_uuid('restaurant.branch_id')) IS NULL
             OR id = (SELECT tenant.scope_uuid('restaurant.branch_id')))
    );

CREATE POLICY onboarding_read ON saas.onboarding_steps FOR SELECT TO restaurant_runtime
    USING (saas.can_read_tenant(tenant_id, 'saas.tenants.read', 'onboarding.read')
        OR (tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
            AND (SELECT saas.has_permission('saas.tenants.write'))));
CREATE POLICY onboarding_write ON saas.onboarding_steps FOR ALL TO restaurant_runtime
    USING (tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
        AND (saas.is_owner(tenant_id) OR (SELECT saas.has_permission('saas.tenants.write'))))
    WITH CHECK (tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
        AND (saas.is_owner(tenant_id) OR (SELECT saas.has_permission('saas.tenants.write'))));

CREATE POLICY plans_read ON saas.plans FOR SELECT TO restaurant_runtime
    USING ((active AND (SELECT tenant.scope_uuid('restaurant.user_id')) IS NOT NULL)
        OR (SELECT saas.has_permission('saas.plans.read'))
        OR (SELECT saas.has_permission('saas.plans.write'))
        OR EXISTS (SELECT 1 FROM saas.subscriptions AS subscription WHERE subscription.plan_id = plans.id));
CREATE POLICY plans_write ON saas.plans FOR ALL TO restaurant_runtime
    USING ((SELECT saas.has_permission('saas.plans.write')))
    WITH CHECK ((SELECT saas.has_permission('saas.plans.write')));

CREATE POLICY subscriptions_read ON saas.subscriptions FOR SELECT TO restaurant_runtime
    USING (
        saas.can_read_tenant(tenant_id, 'saas.subscriptions.read', 'subscription.read')
        OR (tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
            AND ((SELECT saas.has_permission('saas.subscriptions.write'))
                 OR (SELECT saas.has_permission('saas.payments.verify'))))
    );
CREATE POLICY subscriptions_add ON saas.subscriptions FOR INSERT TO restaurant_runtime
    WITH CHECK (
        tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
        AND ((SELECT saas.has_permission('saas.subscriptions.write'))
             OR (saas.is_owner(tenant_id) AND status IN ('pending', 'trialing')))
    );
CREATE POLICY subscriptions_update ON saas.subscriptions FOR UPDATE TO restaurant_runtime
    USING (tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
        AND (SELECT saas.has_permission('saas.subscriptions.write')))
    WITH CHECK (tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
        AND (SELECT saas.has_permission('saas.subscriptions.write')));

CREATE POLICY payments_read ON saas.payments FOR SELECT TO restaurant_runtime
    USING (
        saas.can_read_tenant(tenant_id, 'saas.subscriptions.read', NULL)
        OR (status = 'verified' AND (SELECT saas.has_permission('saas.platform.read')))
        OR (tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
            AND ((SELECT saas.has_permission('saas.payments.verify'))
                 OR (SELECT saas.has_permission('saas.subscriptions.write'))))
    );
CREATE POLICY payments_add ON saas.payments FOR INSERT TO restaurant_runtime
    WITH CHECK (tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
        AND (saas.is_owner(tenant_id) OR (SELECT saas.has_permission('saas.payments.verify')))
        AND status = 'pending');
CREATE POLICY payments_verify ON saas.payments FOR UPDATE TO restaurant_runtime
    USING (tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
        AND (SELECT saas.has_permission('saas.payments.verify')))
    WITH CHECK (tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
        AND (SELECT saas.has_permission('saas.payments.verify'))
        AND status IN ('verified', 'rejected')
        AND verified_by = (SELECT tenant.scope_uuid('restaurant.user_id')));
CREATE POLICY payments_apply ON saas.payments FOR UPDATE TO restaurant_runtime
    USING (tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
        AND (SELECT saas.has_permission('saas.subscriptions.write')))
    WITH CHECK (tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
        AND (SELECT saas.has_permission('saas.subscriptions.write'))
        AND status = 'verified');

CREATE FUNCTION saas.keep_payment_evidence()
RETURNS trigger
LANGUAGE plpgsql
SET search_path = pg_catalog
AS $payment$
BEGIN
    IF (OLD.id, OLD.tenant_id, OLD.subscription_id, OLD.request_id, OLD.provider,
            OLD.reference, OLD.amount_minor, OLD.recorded_at)
            IS DISTINCT FROM
           (NEW.id, NEW.tenant_id, NEW.subscription_id, NEW.request_id, NEW.provider,
            NEW.reference, NEW.amount_minor, NEW.recorded_at) THEN
        RAISE EXCEPTION 'Recorded payment evidence is immutable' USING ERRCODE = '23514';
    END IF;
    IF (OLD.status, OLD.verified_at, OLD.verified_by)
            IS DISTINCT FROM (NEW.status, NEW.verified_at, NEW.verified_by)
        AND (OLD.status <> 'pending' OR NEW.status NOT IN ('verified', 'rejected')
             OR NOT saas.has_permission('saas.payments.verify')
             OR NEW.verified_by IS DISTINCT FROM tenant.scope_uuid('restaurant.user_id')
             OR NEW.verified_at IS NULL OR NEW.applied_at IS NOT NULL) THEN
        RAISE EXCEPTION 'Payment verification is a one-time permitted transition' USING ERRCODE = '23514';
    END IF;
    IF OLD.applied_at IS DISTINCT FROM NEW.applied_at
        AND (OLD.status <> 'verified' OR OLD.applied_at IS NOT NULL OR NEW.applied_at IS NULL
             OR NOT saas.has_permission('saas.subscriptions.write')) THEN
        RAISE EXCEPTION 'A verified payment can be applied once' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END
$payment$;
CREATE TRIGGER keep_payment_evidence BEFORE UPDATE ON saas.payments
    FOR EACH ROW EXECUTE FUNCTION saas.keep_payment_evidence();

CREATE POLICY reminders_read ON saas.renewal_reminders FOR SELECT TO restaurant_runtime
    USING (saas.can_read_tenant(tenant_id, 'saas.subscriptions.read', NULL)
        OR (SELECT saas.has_permission('saas.subscriptions.write')));

CREATE POLICY platform_settings_read ON saas.platform_settings FOR SELECT TO restaurant_runtime
    USING ((SELECT saas.has_permission('saas.settings.read')) OR (SELECT saas.has_permission('saas.settings.write')));
CREATE POLICY platform_settings_write ON saas.platform_settings FOR ALL TO restaurant_runtime
    USING ((SELECT saas.has_permission('saas.settings.write')))
    WITH CHECK ((SELECT saas.has_permission('saas.settings.write'))
        AND updated_by = (SELECT tenant.scope_uuid('restaurant.user_id')));

CREATE POLICY tickets_read ON saas.support_tickets FOR SELECT TO restaurant_runtime
    USING (saas.can_read_tenant(tenant_id, 'saas.support.read', NULL)
        OR (SELECT saas.has_permission('saas.support.write')));
CREATE POLICY tickets_add ON saas.support_tickets FOR INSERT TO restaurant_runtime
    WITH CHECK (tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))
        AND (saas.is_owner(tenant_id) OR (SELECT saas.has_permission('saas.support.write'))));
CREATE POLICY tickets_update ON saas.support_tickets FOR UPDATE TO restaurant_runtime
    USING ((SELECT saas.has_permission('saas.support.write')))
    WITH CHECK ((SELECT saas.has_permission('saas.support.write')));

CREATE POLICY announcements_read ON saas.announcements FOR SELECT TO restaurant_runtime
    USING ((SELECT saas.has_permission('saas.announcements.read'))
        OR (SELECT saas.has_permission('saas.announcements.write'))
        OR (published AND saas.is_owner((SELECT tenant.scope_uuid('restaurant.tenant_id')))));
CREATE POLICY announcements_write ON saas.announcements FOR ALL TO restaurant_runtime
    USING ((SELECT saas.has_permission('saas.announcements.write')))
    WITH CHECK ((SELECT saas.has_permission('saas.announcements.write')));

CREATE POLICY audit_read ON saas.audit_events FOR SELECT TO restaurant_runtime
    USING ((SELECT saas.has_permission('saas.audit.read')));
CREATE POLICY audit_append ON saas.audit_events FOR INSERT TO restaurant_runtime
    WITH CHECK (actor_id = (SELECT tenant.scope_uuid('restaurant.user_id'))
        AND (tenant_id IS NULL OR tenant_id = (SELECT tenant.scope_uuid('restaurant.tenant_id'))));

GRANT SELECT ON saas.admin_permissions, saas.tenant_owners, saas.plans,
    saas.onboarding_steps, saas.subscriptions, saas.payments, saas.renewal_reminders,
    saas.platform_settings, saas.support_tickets, saas.announcements, saas.support_grants,
    saas.audit_events TO restaurant_runtime;
GRANT INSERT, DELETE ON saas.admin_permissions TO restaurant_runtime;
GRANT INSERT, UPDATE ON saas.plans, saas.onboarding_steps, saas.subscriptions,
    saas.platform_settings, saas.support_tickets, saas.announcements TO restaurant_runtime;
GRANT INSERT ON saas.payments, saas.support_grants, saas.audit_events TO restaurant_runtime;
GRANT UPDATE (status, verified_at, verified_by, applied_at) ON saas.payments TO restaurant_runtime;
GRANT UPDATE (revoked_at) ON saas.support_grants TO restaurant_runtime;

CREATE FUNCTION saas.create_tenant(p_tenant_id uuid, p_name text, p_owner_id uuid, p_request_id uuid)
RETURNS uuid
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $create$
DECLARE
    actor uuid := tenant.scope_uuid('restaurant.user_id');
    tenant_name text := btrim(p_name);
    existing saas.tenant_creations%ROWTYPE;
BEGIN
    IF actor IS NULL OR (actor IS DISTINCT FROM p_owner_id
        AND NOT saas.has_permission('saas.tenants.write')) THEN
        RAISE EXCEPTION 'Tenant creation is outside the authorized scope' USING ERRCODE = '42501';
    END IF;
    IF p_tenant_id IS NULL OR p_request_id IS NULL OR p_owner_id IS NULL
        OR tenant_name IS NULL OR length(tenant_name) NOT BETWEEN 1 AND 128 THEN
        RAISE EXCEPTION 'Invalid tenant creation' USING ERRCODE = '23514';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM identity.users
        WHERE id = p_owner_id AND email_confirmed AND is_active
    ) THEN
        RAISE EXCEPTION 'Tenant owner must have a verified active identity' USING ERRCODE = '23514';
    END IF;

    INSERT INTO saas.tenant_creations (actor_id, request_id, tenant_id, owner_id, tenant_name)
    VALUES (actor, p_request_id, p_tenant_id, p_owner_id, tenant_name)
    ON CONFLICT ON CONSTRAINT tenant_creations_pkey DO NOTHING;
    IF NOT FOUND THEN
        SELECT * INTO STRICT existing FROM saas.tenant_creations AS creation
        WHERE creation.actor_id = actor AND creation.request_id = p_request_id;
        IF existing.owner_id IS DISTINCT FROM p_owner_id OR existing.tenant_name IS DISTINCT FROM tenant_name THEN
            RAISE EXCEPTION 'Tenant creation request ID was used with different values' USING ERRCODE = '23505';
        END IF;
        RETURN existing.tenant_id;
    END IF;

    INSERT INTO tenant.tenants (id, name) VALUES (p_tenant_id, tenant_name);
    INSERT INTO saas.tenant_owners (tenant_id, user_id) VALUES (p_tenant_id, p_owner_id);
    INSERT INTO saas.audit_events (id, actor_id, tenant_id, action, target_id, outcome)
    VALUES (gen_random_uuid(), actor, p_tenant_id, 'tenant.create', p_tenant_id, 'created');
    RETURN p_tenant_id;
END
$create$;

CREATE FUNCTION saas.subscription_branch_count(p_tenant_id uuid)
RETURNS integer
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path = pg_catalog
AS $branch_count$
BEGIN
    IF p_tenant_id IS DISTINCT FROM tenant.scope_uuid('restaurant.tenant_id')
        OR NOT (saas.is_owner(p_tenant_id) OR saas.has_permission('saas.subscriptions.write')) THEN
        RAISE EXCEPTION 'Subscription branch count is outside the authorized scope' USING ERRCODE = '42501';
    END IF;
    RETURN (SELECT count(*)::integer FROM tenant.branches WHERE tenant_id = p_tenant_id);
END
$branch_count$;

CREATE FUNCTION saas.was_tenant_created(p_request_id uuid, p_name text, p_owner_id uuid)
RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog
AS $created$
    SELECT EXISTS (
        SELECT 1 FROM saas.tenant_creations
        WHERE actor_id = tenant.scope_uuid('restaurant.user_id')
          AND request_id = p_request_id AND tenant_name = p_name AND owner_id = p_owner_id
    )
$created$;

CREATE FUNCTION saas.rename_tenant(p_tenant_id uuid, p_name text)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $rename$
DECLARE
    actor_id uuid := tenant.scope_uuid('restaurant.user_id');
    tenant_name text := btrim(p_name);
BEGIN
    IF actor_id IS NULL OR p_tenant_id IS NULL
        OR tenant.scope_uuid('restaurant.tenant_id') IS DISTINCT FROM p_tenant_id
        OR NOT (saas.is_owner(p_tenant_id) OR saas.has_permission('saas.tenants.write')) THEN
        RAISE EXCEPTION 'Tenant update is outside the authorized scope' USING ERRCODE = '42501';
    END IF;
    IF tenant_name IS NULL OR length(tenant_name) NOT BETWEEN 1 AND 128 THEN
        RAISE EXCEPTION 'Invalid tenant name' USING ERRCODE = '23514';
    END IF;

    UPDATE tenant.tenants SET name = tenant_name WHERE id = p_tenant_id;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Tenant was not found' USING ERRCODE = 'P0002';
    END IF;
    INSERT INTO saas.audit_events (id, actor_id, tenant_id, action, target_id, outcome)
    VALUES (gen_random_uuid(), actor_id, p_tenant_id, 'tenant.rename', p_tenant_id, 'updated');
END
$rename$;

CREATE FUNCTION saas.upsert_branch(p_tenant_id uuid, p_branch_id uuid, p_name text)
RETURNS uuid
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $branch$
DECLARE
    actor_id uuid := tenant.scope_uuid('restaurant.user_id');
    branch_name text := btrim(p_name);
    requested_branch uuid := tenant.scope_uuid('restaurant.branch_id');
BEGIN
    IF actor_id IS NULL OR p_tenant_id IS NULL
        OR tenant.scope_uuid('restaurant.tenant_id') IS DISTINCT FROM p_tenant_id
        OR (requested_branch IS NOT NULL AND requested_branch IS DISTINCT FROM p_branch_id)
        OR NOT (saas.is_owner(p_tenant_id) OR saas.has_permission('saas.tenants.write')) THEN
        RAISE EXCEPTION 'Branch update is outside the authorized scope' USING ERRCODE = '42501';
    END IF;
    IF p_branch_id IS NULL OR branch_name IS NULL OR length(branch_name) NOT BETWEEN 1 AND 128 THEN
        RAISE EXCEPTION 'Invalid branch' USING ERRCODE = '23514';
    END IF;

    PERFORM pg_advisory_xact_lock(hashtextextended(p_tenant_id::text, 72002));
    IF NOT EXISTS (SELECT 1 FROM tenant.branches WHERE tenant_id = p_tenant_id AND id = p_branch_id)
        AND EXISTS (
            SELECT 1 FROM saas.subscriptions AS subscription
            WHERE subscription.tenant_id = p_tenant_id
              AND (subscription.status = 'pending' OR (
                  subscription.status IN ('active', 'trialing', 'suspended')
                  AND subscription.ends_at > statement_timestamp()))
              AND subscription.branch_count <= (
                  SELECT count(*) FROM tenant.branches WHERE tenant_id = p_tenant_id)
        ) THEN
        RAISE EXCEPTION 'Adding a branch would exceed the current subscription quote' USING ERRCODE = '23514';
    END IF;
    INSERT INTO tenant.branches (tenant_id, id, name)
    VALUES (p_tenant_id, p_branch_id, branch_name)
    ON CONFLICT (tenant_id, id) DO UPDATE SET name = EXCLUDED.name;
    INSERT INTO tenant.branch_memberships (user_id, tenant_id, branch_id, permission)
    SELECT ownership.user_id, p_tenant_id, p_branch_id, 'portal.access'
    FROM saas.tenant_owners AS ownership
    WHERE ownership.tenant_id = p_tenant_id
    ON CONFLICT DO NOTHING;
    INSERT INTO saas.audit_events (id, actor_id, tenant_id, action, target_id, outcome)
    VALUES (gen_random_uuid(), actor_id, p_tenant_id, 'branch.save', p_branch_id, 'saved');
    RETURN p_branch_id;
END
$branch$;

CREATE FUNCTION saas.keep_revocation()
RETURNS trigger
LANGUAGE plpgsql
SET search_path = pg_catalog
AS $revocation$
BEGIN
    IF OLD.revoked_at IS NOT NULL AND OLD.revoked_at IS DISTINCT FROM NEW.revoked_at THEN
        RAISE EXCEPTION 'Support revocation is permanent for this grant' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END
$revocation$;
CREATE TRIGGER keep_revocation BEFORE UPDATE ON saas.support_grants
    FOR EACH ROW EXECUTE FUNCTION saas.keep_revocation();

CREATE FUNCTION saas.generate_reminders(p_through timestamptz)
RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $reminders$
DECLARE
    inserted integer;
BEGIN
    IF NOT saas.has_permission('saas.subscriptions.write') THEN
        RAISE EXCEPTION 'Renewal scheduling requires subscription write permission' USING ERRCODE = '42501';
    END IF;
    IF p_through IS NULL OR NOT isfinite(p_through) OR p_through <= statement_timestamp() THEN
        RAISE EXCEPTION 'A finite future renewal horizon is required' USING ERRCODE = '23514';
    END IF;

    INSERT INTO saas.renewal_reminders (id, subscription_id, tenant_id, due_at)
    SELECT gen_random_uuid(), id, tenant_id, ends_at
    FROM saas.subscriptions
    WHERE status IN ('active', 'trialing') AND ends_at > statement_timestamp() AND ends_at <= p_through
      AND (NULLIF(current_setting('restaurant.tenant_id', true), '') IS NULL
           OR tenant_id = tenant.scope_uuid('restaurant.tenant_id'))
    ORDER BY ends_at, id
    ON CONFLICT (subscription_id, due_at) DO NOTHING;
    GET DIAGNOSTICS inserted = ROW_COUNT;
    RETURN inserted;
END
$reminders$;

CREATE FUNCTION saas.runtime_is_isolated()
RETURNS boolean
LANGUAGE sql STABLE
SET search_path = pg_catalog
AS $guard$
    SELECT tenant.runtime_is_isolated()
        AND NOT has_schema_privilege('saas', 'CREATE')
        AND (
            SELECT count(*) FROM pg_class AS relation
            JOIN pg_namespace AS namespace ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname = 'saas'
              AND relation.relname IN (
                  'admin_permissions', 'tenant_owners', 'tenant_creations', 'owner_verifications', 'onboarding_steps',
                  'plans', 'subscriptions', 'payments', 'renewal_reminders', 'platform_settings',
                  'support_tickets', 'announcements', 'support_grants', 'audit_events'
              )
              AND relation.relrowsecurity AND relation.relforcerowsecurity
              AND NOT pg_has_role(current_user, relation.relowner, 'MEMBER')
              AND NOT has_table_privilege(relation.oid, 'TRUNCATE, TRIGGER, MAINTAIN')
        ) = 14
        AND NOT has_table_privilege('saas.tenant_creations', 'SELECT, INSERT, UPDATE, DELETE')
        AND NOT has_table_privilege('saas.audit_events', 'UPDATE, DELETE')
        AND NOT has_table_privilege('saas.payments', 'DELETE')
$guard$;

REVOKE ALL ON ALL FUNCTIONS IN SCHEMA saas FROM PUBLIC;
GRANT EXECUTE ON FUNCTION saas.has_permission(text), saas.is_owner(uuid),
    saas.has_support_access(uuid, text), saas.can_read_tenant(uuid, text, text),
    saas.create_tenant(uuid, text, uuid, uuid), saas.was_tenant_created(uuid, text, uuid),
    saas.rename_tenant(uuid, text), saas.subscription_branch_count(uuid),
    saas.upsert_branch(uuid, uuid, text), saas.generate_reminders(timestamptz),
    saas.runtime_is_isolated() TO restaurant_runtime;
