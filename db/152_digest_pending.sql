-- =============================================================================
-- 152_digest_pending.sql
-- Issue #703: a notification whose email is held for the daily digest is marked, and the
-- digest sends what is marked. platform.notifications needs no new grants: the column
-- takes the table's.
-- The built-in "Daily Digest" rule was first added switched on: the first run of this
-- script switches it off where no admin has changed it. A run of the rule also moves
-- updated_at (to the same moment as last_run_at), so that counts as unchanged too.
-- Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                   WHERE table_schema = 'platform' AND table_name = 'notifications' AND column_name = 'digest_pending') THEN
        ALTER TABLE platform.notifications ADD COLUMN digest_pending boolean NOT NULL DEFAULT false;

        -- Only with the new column, so a later run never undoes an admin who turned the rule on
        UPDATE platform.automation_rules
        SET is_enabled = false,
            description = 'Emails each person, on weekday mornings, the notification emails held since the last digest, with what My work has for them today. Off until an admin turns it on.'
        WHERE job_key = 'digest.daily' AND is_built_in
          AND (updated_at = created_at OR updated_at = last_run_at);
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS ix_notifications_digest_pending
    ON platform.notifications (recipient_user_id) WHERE digest_pending;

COMMIT;
