-- =============================================================================
-- 110_customer_journey.sql
-- Customer Journey in ORBIT and Sync, on one copy of the data:
--   samsync.services, service_promises   what each service gives a customer: how much notice, how often we review, who does what.
--                                        An admin types these in ORBIT. None are filled in here, because they come from Softcat's own documents
--   samsync.promise_log                  each time a promise was kept, for a customer
--   shared.account_renewals              which service it is, when we told them it's ending, and what they answered
--   samsync.calendar_events              the time, how long, who runs it, who's invited and the join link; and five more kinds of meeting
--   samsync.consultancy_projects         completed_at: the day it was finished, kept by a trigger whichever app changes the status.
--                                        due_on and waiting_on: when it should finish, and what it's stuck on, typed by the consultant
--   samsync.project_notes                a view of the notes on a project, so ORBIT can read those and no others
--   rights for ORBIT to book and write up calls, and to record the answers
-- Safe to run more than once.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS samsync.services (
    id                  uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    name                text        NOT NULL CHECK (btrim(name) <> ''),
    platform            text        NOT NULL DEFAULT '',        -- ORBIT's name for the platform it's for, so ORBIT can suggest it. Empty: any
    if_silent           text        NOT NULL DEFAULT 'Ask' CHECK (if_silent IN ('Renews', 'Stops', 'Ask')),   -- what happens if the customer never answers
    notice_amount       int         CHECK (notice_amount BETWEEN 1 AND 400),                                  -- NULL: nobody has said
    notice_unit         text        NOT NULL DEFAULT 'days' CHECK (notice_unit IN ('days', 'working days', 'months')),
    review_months       int         NOT NULL DEFAULT 0 CHECK (review_months IN (0, 3, 6, 12)),                -- 0: no reviews
    call_days           int         NOT NULL DEFAULT 0 CHECK (call_days BETWEEN 0 AND 366),                   -- 0: ORBIT's usual
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    archived_at         timestamptz
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_services_name ON samsync.services (lower(name)) WHERE archived_at IS NULL;

CREATE TABLE IF NOT EXISTS samsync.service_promises (
    id                  uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    service_id          uuid        NOT NULL REFERENCES samsync.services(id) ON DELETE CASCADE,
    what                text        NOT NULL CHECK (btrim(what) <> ''),
    team                text        NOT NULL DEFAULT 'cjt' CHECK (team IN ('tech', 'intel', 'deliv', 'dex', 'cjt', 'finops')),
    every_months        int         NOT NULL DEFAULT 0 CHECK (every_months BETWEEN 0 AND 24),                 -- 0: once, in their first 90 days
    counts_as           text        NOT NULL DEFAULT '' CHECK (counts_as IN ('', 'Call', 'Meeting', 'QBR', 'Workshop')),   -- writing one of these up counts as keeping it
    position            int         NOT NULL DEFAULT 0,
    archived_at         timestamptz
);
CREATE INDEX IF NOT EXISTS ix_service_promises_service ON samsync.service_promises (service_id) WHERE archived_at IS NULL;

CREATE TABLE IF NOT EXISTS samsync.promise_log (
    id                  uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id          uuid        NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    promise_id          uuid        NOT NULL REFERENCES samsync.service_promises(id) ON DELETE CASCADE,
    done_on             date        NOT NULL,
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    CONSTRAINT uq_promise_log UNIQUE (account_id, promise_id, done_on)
);

-- What they bought, whether they've been told it's ending, and their answer
ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS service_id      uuid REFERENCES samsync.services(id) ON DELETE SET NULL;
ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS told_on         date;
ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS told_by_user_id uuid REFERENCES shared.users(id) ON DELETE SET NULL;
ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS answer          text;
ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS answered_on     date;
ALTER TABLE shared.account_renewals DROP CONSTRAINT IF EXISTS ck_account_renewals_answer;
ALTER TABLE shared.account_renewals ADD CONSTRAINT ck_account_renewals_answer CHECK (answer IN ('Staying', 'Leaving', 'Not sure'));

-- A meeting has a time and people, not only a day
ALTER TABLE samsync.calendar_events ADD COLUMN IF NOT EXISTS starts_at         timestamptz;
ALTER TABLE samsync.calendar_events ADD COLUMN IF NOT EXISTS duration_minutes  int;
ALTER TABLE samsync.calendar_events ADD COLUMN IF NOT EXISTS organiser_user_id uuid REFERENCES shared.users(id) ON DELETE SET NULL;
ALTER TABLE samsync.calendar_events ADD COLUMN IF NOT EXISTS attendees         text NOT NULL DEFAULT '';
ALTER TABLE samsync.calendar_events ADD COLUMN IF NOT EXISTS join_url          text;
ALTER TABLE samsync.calendar_events ADD COLUMN IF NOT EXISTS archived_at       timestamptz;   -- deleted by a person, and a rule must not plan it again
ALTER TABLE samsync.calendar_events DROP CONSTRAINT IF EXISTS ck_calendar_event_minutes;
ALTER TABLE samsync.calendar_events ADD CONSTRAINT ck_calendar_event_minutes CHECK (duration_minutes BETWEEN 5 AND 480);
-- KEEP IN STEP: ValidEventTypes in CalendarScheduleCalculator.cs, CalendarRuleEventType in frontend/src/types.ts, and MeetingKinds in orbit's Journey.cs
ALTER TABLE samsync.calendar_events DROP CONSTRAINT IF EXISTS ck_calendar_event_type;
ALTER TABLE samsync.calendar_events ADD CONSTRAINT ck_calendar_event_type
    CHECK (event_type IN ('Healthcheck', 'QBR', 'Reminder', 'Consultancy', 'Custom', 'Call', 'Check-in', 'Kick-off', 'Sign-off', 'Session'));
ALTER TABLE samsync.calendar_schedule_rules DROP CONSTRAINT IF EXISTS ck_calendar_rule_event_type;
ALTER TABLE samsync.calendar_schedule_rules ADD CONSTRAINT ck_calendar_rule_event_type
    CHECK (event_type IN ('Healthcheck', 'QBR', 'Reminder', 'Consultancy', 'Custom', 'Call', 'Check-in', 'Kick-off', 'Sign-off', 'Session'));

-- The day a project was finished. A customer's first 90 days start here. The trigger means it's right whichever app or import changed the status
ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS completed_at timestamptz;
ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS due_on       date;
ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS waiting_on   text NOT NULL DEFAULT '';
CREATE OR REPLACE FUNCTION samsync.mark_project_completed() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    -- KEEP IN STEP: Closed in SamSyncCustomers.cs. A cancelled project was never finished
    IF lower(NEW.status_code) IN ('completed', 'closed', 'signed off') THEN
        IF TG_OP = 'INSERT' OR lower(OLD.status_code) NOT IN ('completed', 'closed', 'signed off') THEN
            NEW.completed_at := COALESCE(NEW.completed_at, now());
        END IF;
    ELSE
        NEW.completed_at := NULL;
    END IF;
    RETURN NEW;
END $$;
-- Before the trigger is there: the ones already finished. When they were last changed is the closest there is
UPDATE samsync.consultancy_projects SET completed_at = updated_at
 WHERE completed_at IS NULL AND lower(status_code) IN ('completed', 'closed', 'signed off');
DROP TRIGGER IF EXISTS consultancy_projects_completed ON samsync.consultancy_projects;
CREATE TRIGGER consultancy_projects_completed BEFORE INSERT OR UPDATE OF status_code ON samsync.consultancy_projects
    FOR EACH ROW EXECUTE FUNCTION samsync.mark_project_completed();

-- What consultants write on a project. ORBIT reads this, not shared.timeline_notes, which also holds notes on customers and cases
CREATE OR REPLACE VIEW samsync.project_notes AS
    SELECT n.entity_id AS project_id, n.body, n.created_at, u.full_name AS written_by
      FROM shared.timeline_notes n LEFT JOIN shared.users u ON u.id = n.author_user_id
     WHERE n.entity_type = 'Project' AND n.archived_at IS NULL;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT ON samsync.services TO role_samsync_api;
    END IF;
    -- ORBIT books and writes up calls, records the answers, and an admin types in the services. On a renewal it can change only the five new columns
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT USAGE ON SCHEMA shared, samsync TO role_orbit_api;
        GRANT SELECT, INSERT, UPDATE ON samsync.services, samsync.service_promises, samsync.calendar_events, samsync.account_activities TO role_orbit_api;
        GRANT SELECT, INSERT, DELETE ON samsync.promise_log TO role_orbit_api;
        GRANT SELECT ON shared.account_renewals, samsync.consultancy_projects, samsync.consultancy_tasks, samsync.project_notes TO role_orbit_api;
        GRANT UPDATE (service_id, told_on, told_by_user_id, answer, answered_on, updated_at, updated_by_user_id) ON shared.account_renewals TO role_orbit_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.services, samsync.service_promises, samsync.promise_log TO role_bi_ro;
    END IF;
END $$;

COMMIT;