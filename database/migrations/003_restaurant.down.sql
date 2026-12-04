-- Remove Module 03's derived memberships while leaving other grants in place.
DELETE FROM tenant.branch_memberships AS membership
USING restaurant.staff AS staff
WHERE membership.tenant_id = staff.tenant_id AND membership.user_id = staff.user_id
    AND membership.branch_id = ANY(staff.branch_ids) AND membership.permission = 'restaurant.staff.access';

DROP TRIGGER restaurant_tenant_rename ON tenant.tenants;
DROP TRIGGER restaurant_branch_rename ON tenant.branches;
DROP POLICY restaurant_membership_sync ON tenant.branch_memberships;
DROP POLICY restaurant_onboarding_sync ON saas.onboarding_steps;

DROP TABLE restaurant.invitations, restaurant.staff, restaurant.roles, restaurant.branch_profiles, restaurant.profiles;
DROP FUNCTION restaurant.runtime_is_isolated(), restaurant.accept_invitation(text),
    restaurant.invitation_email(text), restaurant.revoke_invitation(uuid, uuid),
    restaurant.invite_staff(uuid, uuid, text, uuid, uuid[], text, timestamptz),
    restaurant.remove_staff(uuid, uuid, bigint), restaurant.save_staff(uuid, uuid, uuid, uuid[], bigint),
    restaurant.save_role(uuid, uuid, text, text[], bigint),
    restaurant.save_profile(uuid, uuid, text, text, text, text, jsonb, bigint),
    restaurant.audit(uuid, text, uuid, text), restaurant.complete_step(uuid, text),
    restaurant.bump_profile_version(), restaurant.read_profile(uuid, uuid),
    restaurant.list_branches(uuid), restaurant.list_tenants(), restaurant.branch_access(uuid, uuid, boolean),
    restaurant.can_manage(uuid), restaurant.lock_owner(uuid), restaurant.validate_assignment(uuid, uuid, uuid[]),
    restaurant.sync_membership(uuid, uuid, uuid[]);
DROP SEQUENCE restaurant.staff_versions;
DROP SCHEMA restaurant;
