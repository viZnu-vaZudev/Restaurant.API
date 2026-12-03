-- Apply once per development/test cluster as its database administrator.
DO $bootstrap$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'restaurant_runtime') THEN
        CREATE ROLE restaurant_runtime NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
    END IF;

    IF EXISTS (
        SELECT 1
        FROM pg_catalog.pg_roles
        WHERE rolname = 'restaurant_runtime'
          AND (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)
    ) OR EXISTS (
        SELECT 1 FROM pg_catalog.pg_auth_members
        WHERE member = 'restaurant_runtime'::regrole
    ) THEN
        RAISE EXCEPTION 'restaurant_runtime must be an unprivileged NOLOGIN role without parent roles';
    END IF;
END
$bootstrap$;
