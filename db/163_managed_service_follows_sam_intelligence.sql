-- 163_managed_service_follows_sam_intelligence.sql (issue #740)
-- Owner: the managed service is the "SAM Intelligence" product, so it starts, expires, renews and changes like any product.
-- account_profiles.is_managed_service stays (ORBIT and reports read it) but the database now works it out: true while the
-- customer has a SAM Intelligence product that isn't ended and is either on no renewal or on one that hasn't ended.
-- On its first run only, everyone ticked without such a product is given one, on their current renewal when they have one.
-- Safe to run more than once. Run before the new code.
BEGIN;

-- 'connector' on the renewal a connector makes for each licence, null when a person made it. Those never take on SAM Intelligence
ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS source text;
-- The ones made before this: nobody created them and they carry a connector's licence
UPDATE shared.account_renewals r SET source = 'connector'
 WHERE r.source IS NULL AND r.created_by_user_id IS NULL
   AND EXISTS (SELECT 1 FROM shared.renewal_products rp JOIN shared.account_products ap ON ap.id = rp.account_product_id
                WHERE rp.renewal_id = r.id AND ap.source IS NOT NULL);

-- The fixed id keeps a fresh live and demo database the same; an existing row of that name is left as it is
INSERT INTO shared.products (id, product_name, product_set, product_vendor, is_connector)
VALUES (md5('product-sam-intelligence')::uuid, 'SAM Intelligence', 'Snow', 'Softcat', false)
ON CONFLICT (product_name) DO NOTHING;

CREATE OR REPLACE FUNCTION samsync.is_sam_intelligence(p_product uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, shared AS $$
BEGIN
    RETURN EXISTS (SELECT 1 FROM shared.products WHERE id = p_product AND lower(btrim(product_name)) = 'sam intelligence');
END $$;

-- plpgsql and volatile, so it sees what is committed at the moment it is called (after any lock), not the caller's snapshot
CREATE OR REPLACE FUNCTION samsync.has_active_sam_intelligence(p_account uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, shared, samsync AS $$
BEGIN
    RETURN EXISTS (
        SELECT 1 FROM shared.account_products ap
         WHERE ap.account_id = p_account AND samsync.is_sam_intelligence(ap.product_id)
           AND ap.archived_at IS NULL AND ap.ended_at IS NULL
           AND (NOT EXISTS (SELECT 1 FROM shared.renewal_products rp JOIN shared.account_renewals r ON r.id = rp.renewal_id
                             WHERE rp.account_product_id = ap.id AND r.archived_at IS NULL)
             OR EXISTS (SELECT 1 FROM shared.renewal_products rp JOIN shared.account_renewals r ON r.id = rp.renewal_id
                         WHERE rp.account_product_id = ap.id AND r.archived_at IS NULL AND NOT r.is_expired
                           AND r.end_date >= (now() AT TIME ZONE 'Europe/London')::date)));
END $$;

-- Recomputes one account. Returns true when the tick or its type changed
CREATE OR REPLACE FUNCTION samsync.recompute_managed_service(p_account uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, shared, samsync AS $$
DECLARE
    active boolean;
BEGIN
    -- an account being deleted takes its profile with it
    IF NOT EXISTS (SELECT 1 FROM shared.accounts WHERE id = p_account) THEN RETURN false; END IF;
    -- two changes to one account at once take turns, so the second sees the first
    PERFORM 1 FROM samsync.account_profiles WHERE account_id = p_account FOR UPDATE;
    IF NOT FOUND THEN
        IF NOT samsync.has_active_sam_intelligence(p_account) THEN RETURN false; END IF;
        INSERT INTO samsync.account_profiles (account_id) VALUES (p_account) ON CONFLICT (account_id) DO NOTHING;
        IF FOUND THEN RETURN true; END IF;
    END IF;
    active := samsync.has_active_sam_intelligence(p_account);
    UPDATE samsync.account_profiles SET is_managed_service = is_managed_service
     WHERE account_id = p_account
       AND (is_managed_service IS DISTINCT FROM active
            OR managed_service_type IS DISTINCT FROM CASE WHEN active THEN 'SAM Intelligence' END);
    RETURN FOUND;
END $$;

-- For the daily expiry job: renewals pass their end date without anything being written
CREATE OR REPLACE FUNCTION samsync.recompute_managed_services() RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, shared, samsync AS $$
DECLARE
    account uuid;
    changed integer := 0;
BEGIN
    FOR account IN
        SELECT account_id FROM samsync.account_profiles
        UNION
        SELECT ap.account_id FROM shared.account_products ap WHERE samsync.is_sam_intelligence(ap.product_id)
        ORDER BY 1
    LOOP
        IF samsync.recompute_managed_service(account) THEN changed := changed + 1; END IF;
    END LOOP;
    RETURN changed;
END $$;

-- Whoever writes the profile (Sync, ORBIT, the admin import), the two columns are what the products say
CREATE OR REPLACE FUNCTION samsync.account_profiles_managed_follows() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, samsync AS $$
BEGIN
    NEW.is_managed_service := samsync.has_active_sam_intelligence(NEW.account_id);
    NEW.managed_service_type := CASE WHEN NEW.is_managed_service THEN 'SAM Intelligence' END;
    IF TG_OP = 'UPDATE' THEN
        IF NEW.is_managed_service IS DISTINCT FROM OLD.is_managed_service THEN NEW.updated_at := now(); END IF;
    END IF;
    RETURN NEW;
END $$;

CREATE OR REPLACE FUNCTION samsync.account_profiles_managed_audit() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, shared AS $$
DECLARE
    was boolean := false;
BEGIN
    IF TG_OP = 'UPDATE' THEN was := OLD.is_managed_service; END IF;
    IF was IS DISTINCT FROM NEW.is_managed_service THEN
        INSERT INTO shared.audit_log (source_app, action, entity_schema, entity_table, entity_id, diff_json)
        VALUES ('samsync', 'ManagedServiceChanged', 'shared', 'accounts', NEW.account_id,
                jsonb_build_object('from', was, 'to', NEW.is_managed_service));
    END IF;
    RETURN NULL;
END $$;

CREATE OR REPLACE FUNCTION samsync.account_products_managed_follows() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, samsync AS $$
BEGIN
    IF TG_OP <> 'INSERT' THEN
        IF samsync.is_sam_intelligence(OLD.product_id) THEN PERFORM samsync.recompute_managed_service(OLD.account_id); END IF;
    END IF;
    IF TG_OP <> 'DELETE' THEN
        IF samsync.is_sam_intelligence(NEW.product_id) THEN PERFORM samsync.recompute_managed_service(NEW.account_id); END IF;
    END IF;
    RETURN NULL;
END $$;

CREATE OR REPLACE FUNCTION samsync.renewal_products_managed_follows() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, shared, samsync AS $$
DECLARE
    product uuid;
BEGIN
    IF TG_OP = 'DELETE' THEN product := OLD.account_product_id; ELSE product := NEW.account_product_id; END IF;
    PERFORM samsync.recompute_managed_service(ap.account_id) FROM shared.account_products ap
      WHERE ap.id = product AND samsync.is_sam_intelligence(ap.product_id);
    RETURN NULL;
END $$;

CREATE OR REPLACE FUNCTION samsync.account_renewals_managed_follows() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, shared, samsync AS $$
BEGIN
    PERFORM samsync.recompute_managed_service(ap.account_id)
       FROM shared.renewal_products rp JOIN shared.account_products ap ON ap.id = rp.account_product_id
      WHERE rp.renewal_id = NEW.id AND samsync.is_sam_intelligence(ap.product_id);
    RETURN NULL;
END $$;

-- A renewal a person makes (Sync, an import) carries the service forward: a line that was on an earlier renewal and
-- hasn't been ended goes on the new one too
CREATE OR REPLACE FUNCTION samsync.account_renewals_managed_carry() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, shared, samsync AS $$
BEGIN
    INSERT INTO shared.renewal_products (renewal_id, account_product_id)
    SELECT NEW.id, ap.id FROM shared.account_products ap
     WHERE ap.account_id = NEW.account_id AND ap.archived_at IS NULL AND ap.ended_at IS NULL
       AND samsync.is_sam_intelligence(ap.product_id)
       AND EXISTS (SELECT 1 FROM shared.renewal_products rp JOIN shared.account_renewals r ON r.id = rp.renewal_id
                    WHERE rp.account_product_id = ap.id AND r.id <> NEW.id AND r.account_id = NEW.account_id
                      AND r.archived_at IS NULL AND r.end_date <= NEW.end_date)
    ON CONFLICT DO NOTHING;
    RETURN NULL;
END $$;

-- Once only, before the triggers exist: afterwards an unticked customer stays unticked, so running this again adds nothing
DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'account_profiles_managed_follows'
                    AND tgrelid = 'samsync.account_profiles'::regclass) THEN
        WITH added AS (
            INSERT INTO shared.account_products (account_id, product_id)
            SELECT p.account_id, (SELECT id FROM shared.products WHERE product_name = 'SAM Intelligence')
              FROM samsync.account_profiles p
             WHERE p.is_managed_service AND NOT samsync.has_active_sam_intelligence(p.account_id)
            RETURNING id, account_id
        ), audited AS (
            INSERT INTO shared.audit_log (source_app, action, entity_schema, entity_table, entity_id, diff_json)
            SELECT 'samsync', 'AccountProductCreated', 'shared', 'account_products', id,
                   jsonb_build_object('productName', 'SAM Intelligence', 'accountId', account_id, 'from', 'db/163')
              FROM added
        )
        INSERT INTO shared.renewal_products (renewal_id, account_product_id)
        SELECT r.id, a.id
          FROM added a
         CROSS JOIN LATERAL (SELECT id FROM shared.account_renewals
                              WHERE account_id = a.account_id AND archived_at IS NULL AND NOT is_expired
                                AND source IS DISTINCT FROM 'connector'
                                AND end_date >= (now() AT TIME ZONE 'Europe/London')::date
                              ORDER BY end_date DESC, id LIMIT 1) r;
    END IF;
END $$;

DROP TRIGGER IF EXISTS account_profiles_managed_follows ON samsync.account_profiles;
CREATE TRIGGER account_profiles_managed_follows BEFORE INSERT OR UPDATE OF is_managed_service, managed_service_type ON samsync.account_profiles
    FOR EACH ROW EXECUTE FUNCTION samsync.account_profiles_managed_follows();
DROP TRIGGER IF EXISTS account_profiles_managed_audit ON samsync.account_profiles;
CREATE TRIGGER account_profiles_managed_audit AFTER INSERT OR UPDATE OF is_managed_service, managed_service_type ON samsync.account_profiles
    FOR EACH ROW EXECUTE FUNCTION samsync.account_profiles_managed_audit();
DROP TRIGGER IF EXISTS account_products_managed_follows ON shared.account_products;
CREATE TRIGGER account_products_managed_follows AFTER INSERT OR DELETE OR UPDATE OF account_id, product_id, ended_at, archived_at ON shared.account_products
    FOR EACH ROW EXECUTE FUNCTION samsync.account_products_managed_follows();
DROP TRIGGER IF EXISTS renewal_products_managed_follows ON shared.renewal_products;
CREATE TRIGGER renewal_products_managed_follows AFTER INSERT OR DELETE OR UPDATE OF renewal_id, account_product_id ON shared.renewal_products
    FOR EACH ROW EXECUTE FUNCTION samsync.renewal_products_managed_follows();
DROP TRIGGER IF EXISTS account_renewals_managed_follows ON shared.account_renewals;
CREATE TRIGGER account_renewals_managed_follows AFTER UPDATE OF end_date, is_expired, archived_at ON shared.account_renewals
    FOR EACH ROW EXECUTE FUNCTION samsync.account_renewals_managed_follows();

DROP TRIGGER IF EXISTS account_renewals_managed_carry ON shared.account_renewals;
CREATE TRIGGER account_renewals_managed_carry AFTER INSERT ON shared.account_renewals
    FOR EACH ROW WHEN (NEW.archived_at IS NULL AND NEW.source IS DISTINCT FROM 'connector') EXECUTE FUNCTION samsync.account_renewals_managed_carry();

-- Sets the type on those already ticked, and ticks anyone who had the product without the tick
SELECT samsync.recompute_managed_services();

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT EXECUTE ON FUNCTION samsync.recompute_managed_services() TO role_auto_engine;
    END IF;
END $$;

COMMIT;
