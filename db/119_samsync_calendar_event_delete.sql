-- =============================================================================
-- 119_samsync_calendar_event_delete.sql. Safe to run more than once.
-- Sync's calendar planner removes a rule's "Planned" events when it plans them again, and a person can delete an
-- event (PostgresCalendarRulePlanner, PostgresCalendarService). db/107 took DELETE on samsync.calendar_events away
-- from Sync on live, treating it as a demo-only mirror write, so planning a rule again failed there. Give it back,
-- on live and demo. calendar_rule_account_settings stays without DELETE: no code removes those rows.
-- =============================================================================

BEGIN;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT DELETE ON samsync.calendar_events TO role_samsync_api;
    END IF;
END $$;

COMMIT;
