-- Use only when the SaaS state can be restored or discarded. Preserve Foundation.
DROP POLICY saas_branches_read ON tenant.branches;
DROP POLICY saas_tenants_read ON tenant.tenants;
DROP POLICY saas_provision_memberships ON tenant.branch_memberships;
DROP POLICY saas_provision_branches ON tenant.branches;
DROP POLICY saas_provision_tenants ON tenant.tenants;

DROP TABLE saas.audit_events;
DROP TABLE saas.support_grants;
DROP TABLE saas.announcements;
DROP TABLE saas.support_tickets;
DROP TABLE saas.platform_settings;
DROP TABLE saas.renewal_reminders;
DROP TABLE saas.payments;
DROP POLICY plans_read ON saas.plans;
DROP TABLE saas.subscriptions;
DROP TABLE saas.plans;
DROP TABLE saas.onboarding_steps;
DROP TABLE saas.tenant_creations;
DROP TABLE saas.owner_verifications;
DROP TABLE saas.tenant_owners;
DROP TABLE saas.admin_permissions;

DROP FUNCTION saas.runtime_is_isolated();
DROP FUNCTION saas.generate_reminders(timestamptz);
DROP FUNCTION saas.keep_revocation();
DROP FUNCTION saas.upsert_branch(uuid, uuid, text);
DROP FUNCTION saas.rename_tenant(uuid, text);
DROP FUNCTION saas.subscription_branch_count(uuid);
DROP FUNCTION saas.create_tenant(uuid, text, uuid, uuid);
DROP FUNCTION saas.was_tenant_created(uuid, text, uuid);
DROP FUNCTION saas.keep_payment_evidence();
DROP FUNCTION saas.can_read_tenant(uuid, text, text);
DROP FUNCTION saas.has_support_access(uuid, text);
DROP FUNCTION saas.is_owner(uuid);
DROP FUNCTION saas.has_permission(text);
DROP SCHEMA saas;
REVOKE INSERT ON identity.users FROM restaurant_runtime;
