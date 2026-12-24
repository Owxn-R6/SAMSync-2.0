-- =============================================================================
-- 099_account_managers.sql (issue #489). Safe to run more than once.
-- Account managers are mostly people outside the platform, so they are a self-maintaining list of names, not shared.users
-- (owner decision, 24 Dec). The apps suggest these names as people type, and still take a new name.
--   - shared.account_managers: one row per name in use on a customer that isn't archived, keyed by its lower-case spelling.
--   - A trigger on shared.accounts, so every write path (Sync, ORBIT, imports, the ServiceNow sync) keeps it right in the
--     same transaction: it collapses spaces, turns a case variant into the spelling already listed, adds a new name and
--     removes a name no customer uses any more.
--   - shared.merge_account_managers: the admin console's merge of two spellings, which updates the customers.
--   - Fills the list from the customers already there, keeping each name's most used spelling.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS shared.account_managers (
    name_key    text PRIMARY KEY,
    name        text NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_accounts_account_manager_key ON shared.accounts (lower(account_manager)) WHERE archived_at IS NULL;

-- Trimmed, with every run of spaces made one; empty becomes NULL
CREATE OR REPLACE FUNCTION shared.tidy_account_manager(p text) RETURNS text
LANGUAGE sql IMMUTABLE
SET search_path = pg_catalog
AS $$ SELECT NULLIF(btrim(regexp_replace(p, '\s+', ' ', 'g')), '') $$;

-- Takes the name's lock, then adds it or removes it if no customer uses it. The lock makes one transaction's remove wait for
-- another's add of the same name (and the other way round), so the list never loses a name a customer still has.
CREATE OR REPLACE FUNCTION shared.sync_account_manager(p_name text, p_add boolean) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $$
BEGIN
    IF p_name IS NULL THEN RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtext('shared.account_managers:' || lower(p_name)));
    IF p_add THEN
        INSERT INTO shared.account_managers (name_key, name) VALUES (lower(p_name), p_name) ON CONFLICT (name_key) DO NOTHING;
    ELSE
        DELETE FROM shared.account_managers m
         WHERE m.name_key = lower(p_name)
           AND NOT EXISTS (SELECT 1 FROM shared.accounts a WHERE lower(a.account_manager) = m.name_key AND a.archived_at IS NULL);
    END IF;
END $$;
REVOKE ALL ON FUNCTION shared.sync_account_manager(text, boolean) FROM PUBLIC;

CREATE OR REPLACE FUNCTION shared.accounts_tidy_account_manager() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $$
DECLARE
    v_listed text;
BEGIN
    NEW.account_manager := shared.tidy_account_manager(NEW.account_manager);
    IF NEW.account_manager IS NOT NULL THEN
        SELECT m.name INTO v_listed FROM shared.account_managers m WHERE m.name_key = lower(NEW.account_manager);
        NEW.account_manager := COALESCE(v_listed, NEW.account_manager);
    END IF;
    RETURN NEW;
END $$;

CREATE OR REPLACE FUNCTION shared.accounts_sync_account_managers() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $$
BEGIN
    IF TG_OP <> 'DELETE' AND NEW.archived_at IS NULL THEN
        PERFORM shared.sync_account_manager(NEW.account_manager, true);
    END IF;
    IF TG_OP <> 'INSERT' AND (TG_OP = 'DELETE' OR NEW.archived_at IS NOT NULL
                              OR lower(OLD.account_manager) IS DISTINCT FROM lower(NEW.account_manager)) THEN
        PERFORM shared.sync_account_manager(OLD.account_manager, false);
    END IF;
    RETURN NULL;
END $$;

DROP TRIGGER IF EXISTS accounts_tidy_account_manager ON shared.accounts;
CREATE TRIGGER accounts_tidy_account_manager BEFORE INSERT OR UPDATE OF account_manager ON shared.accounts
    FOR EACH ROW EXECUTE FUNCTION shared.accounts_tidy_account_manager();

DROP TRIGGER IF EXISTS accounts_sync_account_managers ON shared.accounts;
CREATE TRIGGER accounts_sync_account_managers AFTER INSERT OR UPDATE OF account_manager, archived_at OR DELETE ON shared.accounts
    FOR EACH ROW EXECUTE FUNCTION shared.accounts_sync_account_managers();

-- Every customer with p_from's name (any case or spacing) gets p_to instead, as a hand edit so ServiceNow doesn't put the old
-- spelling back. p_to may differ from p_from only in case, to fix how a name is written. Returns how many customers changed.
CREATE OR REPLACE FUNCTION shared.merge_account_managers(p_from text, p_to text, p_actor uuid) RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $$
DECLARE
    v_from text := lower(shared.tidy_account_manager(p_from));
    v_to   text := shared.tidy_account_manager(p_to);
    v_count integer;
BEGIN
    IF v_from IS NULL OR v_to IS NULL THEN
        RAISE EXCEPTION 'Both names are needed.';
    END IF;
    PERFORM pg_advisory_xact_lock(hashtext('shared.account_managers:' || lower(v_to)));
    UPDATE shared.account_managers SET name = v_to WHERE name_key = lower(v_to);
    UPDATE shared.accounts
       SET account_manager = v_to, account_manager_set_locally_at = now(), updated_at = now(), updated_by_user_id = p_actor
     WHERE lower(account_manager) IN (v_from, lower(v_to)) AND account_manager IS DISTINCT FROM v_to;
    GET DIAGNOSTICS v_count = ROW_COUNT;
    RETURN v_count;
END $$;
REVOKE ALL ON FUNCTION shared.merge_account_managers(text, text, uuid) FROM PUBLIC;

-- Backfill: each name's most used spelling among the customers in use, then the customers' names made to match it
INSERT INTO shared.account_managers (name_key, name)
SELECT DISTINCT ON (lower(t.name)) lower(t.name), t.name
  FROM (SELECT shared.tidy_account_manager(account_manager) AS name, count(*) AS uses
          FROM shared.accounts WHERE archived_at IS NULL GROUP BY 1) t
 WHERE t.name IS NOT NULL
 ORDER BY lower(t.name), t.uses DESC, t.name
ON CONFLICT (name_key) DO NOTHING;

UPDATE shared.accounts a SET account_manager = a.account_manager
 WHERE a.account_manager IS DISTINCT FROM
       COALESCE((SELECT m.name FROM shared.account_managers m WHERE m.name_key = lower(shared.tidy_account_manager(a.account_manager))),
                shared.tidy_account_manager(a.account_manager));

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT ON shared.account_managers TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT SELECT ON shared.account_managers TO role_orbit_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT SELECT ON shared.account_managers TO role_admin_api;
        GRANT EXECUTE ON FUNCTION shared.merge_account_managers(text, text, uuid) TO role_admin_api;
    END IF;
END $$;

COMMIT;
