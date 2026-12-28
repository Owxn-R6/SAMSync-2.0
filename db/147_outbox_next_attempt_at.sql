-- =============================================================================
-- 147_outbox_next_attempt_at.sql
-- When a Pending outbox event that failed may be tried again, as a column, so the
-- notification engine leaves backing-off events out in SQL (issue #646).
-- Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

ALTER TABLE platform.outbox_events
    ADD COLUMN IF NOT EXISTS next_attempt_at timestamptz;

-- Until now the engine kept it inside the payload
UPDATE platform.outbox_events
SET next_attempt_at = (payload_json -> '_delivery' ->> 'nextAttemptAt')::timestamptz
WHERE status = 'Pending'
  AND retry_count > 0
  AND next_attempt_at IS NULL
  AND payload_json -> '_delivery' ->> 'nextAttemptAt' ~ '^\d{4}-\d{2}-\d{2}T';

CREATE INDEX IF NOT EXISTS ix_outbox_events_status_next_attempt
    ON platform.outbox_events (status, next_attempt_at);

COMMIT;
