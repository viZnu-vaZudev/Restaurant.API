#!/usr/bin/env bash
set -euo pipefail

# This test writes synthetic rows. Use an isolated database migrated by EF.
test_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
read -r user_a user_b < <(psql -X -At --field-separator=' ' --set=ON_ERROR_STOP=1 \
    --command='SELECT gen_random_uuid(), gen_random_uuid()')
psql_args=(-X --set=ON_ERROR_STOP=1 "--set=user_a=$user_a" "--set=user_b=$user_b")

cleanup_users() {
    psql "${psql_args[@]}" <<'SQL'
DELETE FROM identity.users WHERE id IN (:'user_a'::uuid, :'user_b'::uuid);
SQL
}

psql "${psql_args[@]}" <<'SQL'
INSERT INTO identity.users (
    id, display_name, is_active, email_confirmed, phone_number_confirmed,
    two_factor_enabled, lockout_enabled, access_failed_count
) VALUES (
    :'user_a'::uuid, 'Synthetic RLS A', true, false, false, false, false, 0
), (
    :'user_b'::uuid, 'Synthetic RLS B', true, false, false, false, false, 0
);
SQL

trap cleanup_users EXIT
psql "${psql_args[@]}" --file="$test_dir/verify-rls.sql"
