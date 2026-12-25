-- =============================================================================
-- 137_vendor_audits.sql
-- Issue #555: vendor audit cases, kept in Sync only (never sent to ServiceNow).
--   - vendor_audits: one row per audit of a customer: publisher, auditor, notice date, scope, status (Notified,
--     DataCollection, Review, Negotiation, Closed), the exposure estimate and settled pounds. Deleting sets archived_at.
--     The pounds are finance data: the API shows and takes them only for finance roles (FinanceAccess).
--   - vendor_audit_milestones: each audit's key dates, due on due_date, done on done_on. reminded_for is the due date the
--     "Vendor Audit Milestone Reminders" rule last reminded about; set by the engine only.
--   - vendor_audit_open_counts: open (not closed) audits per account. ORBIT may read this view, never the rows; nothing
--     here changes ORBIT's score.
-- Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS samsync.vendor_audits (
    id                  uuid          PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id          uuid          NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    publisher           text          NOT NULL CHECK (btrim(publisher) <> ''),
    auditor             text,
    notice_date         date          NOT NULL,
    scope               text          NOT NULL DEFAULT '',
    status              text          NOT NULL DEFAULT 'Notified'
                                      CHECK (status IN ('Notified', 'DataCollection', 'Review', 'Negotiation', 'Closed')),
    exposure_value      numeric(12,2) CHECK (exposure_value >= 0),
    settled_value       numeric(12,2) CHECK (settled_value >= 0),
    created_at          timestamptz   NOT NULL DEFAULT now(),
    created_by_user_id  uuid          REFERENCES shared.users(id) ON DELETE SET NULL,
    updated_at          timestamptz   NOT NULL DEFAULT now(),
    updated_by_user_id  uuid          REFERENCES shared.users(id) ON DELETE SET NULL,
    archived_at         timestamptz
);

CREATE INDEX IF NOT EXISTS ix_vendor_audits_account ON samsync.vendor_audits (account_id) WHERE archived_at IS NULL;

CREATE TABLE IF NOT EXISTS samsync.vendor_audit_milestones (
    id            uuid  PRIMARY KEY DEFAULT gen_random_uuid(),
    audit_id      uuid  NOT NULL REFERENCES samsync.vendor_audits(id) ON DELETE CASCADE,
    title         text  NOT NULL CHECK (btrim(title) <> ''),
    due_date      date  NOT NULL,
    done_on       date,
    reminded_for  date
);

CREATE INDEX IF NOT EXISTS ix_vendor_audit_milestones_audit ON samsync.vendor_audit_milestones (audit_id);

CREATE OR REPLACE VIEW samsync.vendor_audit_open_counts AS
SELECT account_id, count(*)::int AS open_audits
FROM samsync.vendor_audits
WHERE archived_at IS NULL AND status <> 'Closed'
GROUP BY account_id;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE ON samsync.vendor_audits TO role_samsync_api;
        -- A milestone taken off the list is deleted
        GRANT SELECT, INSERT, UPDATE, DELETE ON samsync.vendor_audit_milestones TO role_samsync_api;
    END IF;
    -- The reminder rule reads audits and notes which due date it reminded about
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT SELECT ON samsync.vendor_audits, samsync.vendor_audit_milestones TO role_auto_engine;
        GRANT UPDATE (reminded_for) ON samsync.vendor_audit_milestones TO role_auto_engine;
    END IF;
    -- The count only, for a note on ORBIT's page; ORBIT's score never reads it
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT USAGE ON SCHEMA samsync TO role_orbit_api;
        GRANT SELECT ON samsync.vendor_audit_open_counts TO role_orbit_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.vendor_audits, samsync.vendor_audit_milestones, samsync.vendor_audit_open_counts TO role_bi_ro;
    END IF;
END $$;

COMMIT;
