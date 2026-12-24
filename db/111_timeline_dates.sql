-- =============================================================================
-- 111_timeline_dates.sql (issue #178). Safe to run more than once.
-- The customer timeline shows when a renewal's notice was served and when a project was completed. Only the flags were
-- stored, so these columns record the dates:
--   - shared.account_renewals.notice_served_at: set when is_notice_served turns on, cleared when it turns off.
--   - samsync.consultancy_projects.completed_at: set when status_code becomes 'Completed', cleared when it moves away.
-- Triggers set them, so every write path (Sync, ORBIT, bulk update, rules, imports) records them the same way, and a value
-- an app sends is ignored. Rows already served or completed keep NULL: the real date was never recorded, so none is made up.
-- =============================================================================

BEGIN;

ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS notice_served_at timestamptz;
ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS completed_at timestamptz;

CREATE OR REPLACE FUNCTION shared.account_renewals_notice_served_at() RETURNS trigger
LANGUAGE plpgsql
SET search_path = pg_catalog
AS $$
BEGIN
    IF NOT NEW.is_notice_served THEN
        NEW.notice_served_at := NULL;
    ELSIF TG_OP = 'UPDATE' AND OLD.is_notice_served THEN
        NEW.notice_served_at := OLD.notice_served_at;
    ELSE
        NEW.notice_served_at := now();
    END IF;
    RETURN NEW;
END $$;

CREATE OR REPLACE FUNCTION samsync.consultancy_projects_completed_at() RETURNS trigger
LANGUAGE plpgsql
SET search_path = pg_catalog
AS $$
BEGIN
    IF NEW.status_code IS DISTINCT FROM 'Completed' THEN
        NEW.completed_at := NULL;
    ELSIF TG_OP = 'UPDATE' AND OLD.status_code = 'Completed' THEN
        NEW.completed_at := OLD.completed_at;
    ELSE
        NEW.completed_at := now();
    END IF;
    RETURN NEW;
END $$;

DROP TRIGGER IF EXISTS account_renewals_notice_served_at ON shared.account_renewals;
CREATE TRIGGER account_renewals_notice_served_at BEFORE INSERT OR UPDATE ON shared.account_renewals
    FOR EACH ROW EXECUTE FUNCTION shared.account_renewals_notice_served_at();

DROP TRIGGER IF EXISTS consultancy_projects_completed_at ON samsync.consultancy_projects;
CREATE TRIGGER consultancy_projects_completed_at BEFORE INSERT OR UPDATE ON samsync.consultancy_projects
    FOR EACH ROW EXECUTE FUNCTION samsync.consultancy_projects_completed_at();

COMMIT;
