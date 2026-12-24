-- 087_app_logins.sql
-- Issue #37: one database login per app, so no app signs in as the admin (pgadmin keeps only the db scripts and admin work).
-- Each login only joins the app's existing group role, which holds every grant; the same group roles can take Entra
-- (managed identity) principals later instead. Logins belong to the whole server, so this covers live and demo.
-- No passwords here: a login without one can't sign in. infra/deploy.ps1 -AppDbLogins makes them and sets them through
-- db/apply-db.ps1 -LoginPasswords (docs/runbooks/app-db-logins.md). Safe to run again.
DO $$
DECLARE
    r record;
BEGIN
    FOR r IN SELECT * FROM (VALUES
        ('app_samsync_api', 'role_samsync_api'),
        ('app_orbit_api', 'role_orbit_api'),
        ('app_admin_api', 'role_admin_api'),
        ('app_notify_engine', 'role_notify_engine'),
        ('app_auto_engine', 'role_auto_engine'),
        -- The Flexera cases job reads its sign-in with the automation engine's settings
        ('app_flexera_cases', 'role_auto_engine')
    ) v(login, member_of)
    LOOP
        IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r.login) THEN
            BEGIN
                EXECUTE format('CREATE ROLE %I LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS INHERIT', r.login);
            -- #514: roles are server-wide, so a parallel run can create it between the check and here
            EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
            END;
        END IF;
        BEGIN
            EXECUTE format('GRANT %I TO %I', r.member_of, r.login);
        EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;  -- #514: a parallel run granted the same membership
        WHEN insufficient_privilege THEN
            -- On dev, role_admin_api was made by an Entra admin, so pgadmin may not hand it out yet
            RAISE EXCEPTION '% may not grant % to %. An Entra admin of the server runs once: GRANT % TO % WITH ADMIN OPTION, INHERIT FALSE, SET FALSE; then run apply-db.ps1 again.',
                current_user, r.member_of, r.login, r.member_of, current_user;
        END;
    END LOOP;
END
$$;
