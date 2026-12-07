-- Permission managers need mutation metadata for optimistic concurrency, including an empty set.
-- Own-target visibility lets a manager receive the final snapshot after self-revocation.
CREATE POLICY permissions_version_read ON saas.audit_events FOR SELECT TO restaurant_runtime
    USING (action = 'permissions.update' AND
        (target_id = (SELECT tenant.scope_uuid('restaurant.user_id'))
         OR (SELECT saas.has_permission('saas.admin_permissions.manage'))));
