-- =============================================================================
-- 005_access_requests.sql
-- Add shared.access_requests for user self-service access requests reviewed by
-- SAMSync Admins, and grant API write access to access_requests and alerts.
-- Safe to run multiple times (idempotent).
-- =============================================================================

CREATE TABLE IF NOT EXISTS shared.access_requests (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    full_name           text NOT NULL,
    email               citext NOT NULL,
    team_name           text,
    requested_role      text NOT NULL DEFAULT 'ReadOnly',
    justification       text,
    status              text NOT NULL DEFAULT 'Pending',
    reviewed_by_user_id uuid REFERENCES shared.users(id),
    reviewed_at         timestamptz,
    review_note         text,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_access_requests_role CHECK (requested_role IN ('Admin', 'Lead', 'Consultant', 'Support', 'CJT', 'ReadOnly')),
    CONSTRAINT ck_access_requests_status CHECK (status IN ('Pending', 'Approved', 'Declined'))
);

CREATE INDEX IF NOT EXISTS ix_access_requests_status_created
    ON shared.access_requests (status, created_at DESC);

GRANT SELECT, INSERT, UPDATE, DELETE ON shared.access_requests TO role_samsync_api, role_orbit_api;
GRANT INSERT, UPDATE ON platform.notifications TO role_samsync_api;
