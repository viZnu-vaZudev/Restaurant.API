# Foundation PostgreSQL

Foundation uses PostgreSQL 17. The API's EF migration owns the schema lifecycle and embeds the versioned SQL in `migrations/` after creating the Identity tables. Apply those files through EF.

1. Apply `bootstrap-roles.sql` as database administrator to create the unprivileged `restaurant_runtime` group.
2. Create separate migration and runtime logins for the target database. The migration login must own its database-specific migration objects. Grant `restaurant_runtime` to the runtime login. Keep that login out of migration, ownership, superuser, and RLS bypass roles.
3. Run EF migrations with the migration credential. Configure the API with the runtime credential. Supply credentials through local secret storage or CI secret bindings.

The runtime role can read tenant data through RLS. Foundation grants no tenant data writes to runtime. Membership discovery requires the transaction-local authenticated user ID and exposes only that user's permissions. Branch and tenant reads also require a matching transaction-local tenant and branch plus an active membership. Deleting the corresponding grant row revokes the permission. The repository must separately check the permission required by the operation and apply explicit SQL or EF filters. Set the three `restaurant.*` context values inside each transaction using bound parameters. The HTTP caller must never have direct access to the runtime database login. `tenant.runtime_is_isolated()` verifies that the API connects directly as a restricted runtime login and that its tenant privileges and RLS configuration match this baseline.

Run `database/tests/run-rls.sh` against a disposable migrated database. Set the standard `PGHOST`, `PGPORT`, `PGDATABASE`, and `PGUSER` variables for its test administrator connection. The script creates two synthetic Identity users, exercises the runtime group under an explicit role switch, and removes its synthetic records. An interrupted run can leave test tenant records. Discard that test database before retrying.

Set `FOUNDATION_TEST_RUNTIME_CONNECTION` to the runtime connection string for that test database and run `dotnet run --project tests/Restaurant.Foundation.Database.Tests --configuration Release` from the API checkout. The probe authenticates directly as runtime and verifies that the same physical pooled connection clears scope after commit and rollback.

The down migration drops the Foundation tables and schema. Take a backup before rolling back a database with retained data. The migration removes only its own objects and fails if later objects still depend on them.

## Restaurant Management

The SaaS EF context applies migration `20261204000000_RestaurantManagement` after Foundation and SaaS. Existing restaurant and branch names remain in the canonical Foundation records. A profile without saved settings reads with version zero. Legacy SaaS name changes increment the same profile version, which prevents an older Portal edit from overwriting a newer name.

Restaurant operations use the same transaction-local authenticated actor and tenant scope as SaaS. Branch profile reads and writes also require the matching branch scope. Runtime has scoped read access and uses checked functions for profile, role, invitation, and assignment changes. Those functions record actors in SaaS audit events. Invitation redemption checks the confirmed recipient identity, and protected branch operations read current assignments and role permissions.

Run `psql -X -v ON_ERROR_STOP=1 -f database/tests/verify-restaurant.sql` as a test administrator against a disposable migrated PostgreSQL 17 database. It creates synthetic tenants, branches, and users, switches to the restricted runtime role, and rolls back its data. After both clean and upgrade migrations, connect separately as the runtime login and check that `SELECT restaurant.runtime_is_isolated()` returns true.

Back up the database before rolling back this migration. Downgrading removes Module 03 profile details, roles, staff assignments, and invitations. Canonical tenant and branch names, Identity accounts, SaaS onboarding completions, and audit history remain in their original schemas.

## Menu Management

The SaaS EF context applies `20261205000000_MenuManagement` after Restaurant Management. It starts with an empty catalog and leaves existing tenant and branch records in place. Branch schedules default to Asia/Kolkata until the branch saves an IANA time zone. Null override fields inherit master values, and clearing all fields preserves the override version for stale-write checks.

Runtime calls checked functions under the existing transaction-local tenant and branch scope. These functions use restaurant ownership and the explicit menu branch read and write permissions. Menu tables enforce RLS and give runtime no direct access. Run `psql -X -v ON_ERROR_STOP=1 -f database/tests/verify-menu.sql` as a test administrator on a disposable PostgreSQL 17 database after migration. Connect separately as the runtime login and check that `SELECT menu.runtime_is_isolated()` returns true.

Back up a populated database before downgrading. This migration's down script removes menu catalog data, overrides, and time zones. Downgrading removes menu permissions from staff roles and retains the other role permissions, shared audit history, and preexisting Restaurant Management records.
