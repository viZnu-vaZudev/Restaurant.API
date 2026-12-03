# Foundation PostgreSQL

Foundation uses PostgreSQL 17. The API's EF migration owns the schema lifecycle and embeds the versioned SQL in `migrations/` after creating the Identity tables. Apply those files through EF.

1. Apply `bootstrap-roles.sql` as database administrator to create the unprivileged `restaurant_runtime` group.
2. Create separate migration and runtime logins for the target database. The migration login must own its database-specific migration objects. Grant `restaurant_runtime` to the runtime login. Keep that login out of migration, ownership, superuser, and RLS bypass roles.
3. Run EF migrations with the migration credential. Configure the API with the runtime credential. Supply credentials through local secret storage or CI secret bindings.

The runtime role can read tenant data through RLS. Foundation grants no tenant data writes to runtime. Membership discovery requires the transaction-local authenticated user ID and exposes only that user's permissions. Branch and tenant reads also require a matching transaction-local tenant and branch plus an active membership. Deleting the corresponding grant row revokes the permission. The repository must separately check the permission required by the operation and apply explicit SQL or EF filters. Set the three `restaurant.*` context values inside each transaction using bound parameters. The HTTP caller must never have direct access to the runtime database login. `tenant.runtime_is_isolated()` verifies that the API connects directly as a restricted runtime login and that its tenant privileges and RLS configuration match this baseline.

Run `database/tests/run-rls.sh` against a disposable migrated database. Set the standard `PGHOST`, `PGPORT`, `PGDATABASE`, and `PGUSER` variables for its test administrator connection. The script creates two synthetic Identity users, exercises the runtime group under an explicit role switch, and removes its synthetic records. An interrupted run can leave test tenant records. Discard that test database before retrying.

Set `FOUNDATION_TEST_RUNTIME_CONNECTION` to the runtime connection string for that test database and run `dotnet run --project tests/Restaurant.Foundation.Database.Tests --configuration Release` from the API checkout. The probe authenticates directly as runtime and verifies that the same physical pooled connection clears scope after commit and rollback.

The down migration drops the Foundation tables and schema. Take a backup before rolling back a database with retained data. The migration removes only its own objects and fails if later objects still depend on them.
