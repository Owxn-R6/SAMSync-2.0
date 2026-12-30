-- 164_drop_flexera_cases_login.sql
-- Issue #666: the Flexera cases job has no database connection any more, so its login app_flexera_cases (db/087) goes.
-- Logins belong to the whole server: this clears what the login holds in this database, then drops it unless it still
-- holds something in another one (the run on that database drops it). Safe to run again.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'app_flexera_cases') THEN
        RETURN;
    END IF;
    BEGIN
        -- REASSIGN and DROP OWNED need the login's own privileges, which making it didn't give pgadmin
        IF NOT pg_has_role(current_user, 'app_flexera_cases', 'USAGE') THEN
            EXECUTE format('GRANT app_flexera_cases TO %I', current_user);
        END IF;
        REASSIGN OWNED BY app_flexera_cases TO CURRENT_USER;   -- it should own nothing; never drop data if it does
        DROP OWNED BY app_flexera_cases;                       -- what is left: grants made to it directly
    EXCEPTION WHEN insufficient_privilege OR undefined_object OR duplicate_object OR unique_violation THEN
        RAISE NOTICE 'app_flexera_cases: nothing cleared in %: %', current_database(), SQLERRM;
    END;
    BEGIN
        DROP ROLE IF EXISTS app_flexera_cases;
    EXCEPTION WHEN dependent_objects_still_exist OR insufficient_privilege OR undefined_object THEN
        RAISE NOTICE 'app_flexera_cases was not dropped: %', SQLERRM;
    END;
END
$$;
