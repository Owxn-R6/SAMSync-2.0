-- =============================================================================
-- 039_account_activities.sql
-- Issue #173: a log of customer interactions (calls, meetings, ...) with optional follow-ups.
-- "Last touch" is worked out from activity_date, not stored. Deleting sets archived_at.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS samsync.account_activities (
    id                  uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id          uuid        NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    activity_type       text        NOT NULL CHECK (activity_type IN ('Call', 'Meeting', 'Email', 'QBR', 'Workshop', 'Site visit', 'Other')),
    activity_date       date        NOT NULL,
    attendees           text        NOT NULL DEFAULT '',
    summary             text        NOT NULL,
    outcome             text        NOT NULL DEFAULT '',
    follow_up_date      date,
    follow_up_owner     text,
    follow_up_done      boolean     NOT NULL DEFAULT false,
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    archived_at         timestamptz
);

CREATE INDEX IF NOT EXISTS ix_account_activities_account ON samsync.account_activities (account_id, activity_date DESC) WHERE archived_at IS NULL;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE ON samsync.account_activities TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.account_activities TO role_bi_ro;
    END IF;
END $$;

COMMIT;
