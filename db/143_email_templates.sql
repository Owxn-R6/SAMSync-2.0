-- =============================================================================
-- 143_email_templates.sql
-- Shared editable email draft templates for Sync customer communications (issue #595).
--   - samsync.email_templates: managed in the Admin console and read in Sync to
--     draft emails locally. Sync never sends email itself.
-- Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS samsync.email_templates (
    id                 uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    name               text        NOT NULL,
    category           text        NOT NULL CHECK (category IN ('Vulnerability', 'Maintenance', 'ServiceUpdate', 'Incident')),
    subject            text        NOT NULL,
    body               text        NOT NULL,
    is_active          boolean     NOT NULL DEFAULT true,
    created_at         timestamptz NOT NULL DEFAULT now(),
    updated_at         timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id uuid
);

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        REVOKE ALL ON samsync.email_templates FROM role_samsync_api;
        GRANT SELECT ON samsync.email_templates TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        REVOKE ALL ON samsync.email_templates FROM role_admin_api;
        GRANT SELECT, INSERT, UPDATE, DELETE ON samsync.email_templates TO role_admin_api;
    END IF;
END $$;

INSERT INTO samsync.email_templates (id, name, category, subject, body)
VALUES
    (
        'a1000000-0000-4000-8000-000000000001',
        'Vulnerability notification',
        'Vulnerability',
        '[Action Required] {{platform}} security update for {{customerName}} ({{date}})',
        E'Hi {{contactName}},\n\nWe have identified a vulnerability affecting {{platform}} for {{customerName}} as of {{date}}.\n\nPlease review the recommended remediation steps below and let our Sync support team know if you need any assistance scheduling the update.\n\nKind regards,\nSAM Operations Team'
    ),
    (
        'a1000000-0000-4000-8000-000000000002',
        'Maintenance notice',
        'Maintenance',
        'Planned {{platform}} maintenance notice — {{customerName}} ({{date}})',
        E'Hi {{contactName}},\n\nThis is a notice of planned maintenance for {{customerName}}''s {{platform}} environment scheduled for {{date}}.\n\nDuring the maintenance window, brief service interruptions may occur. We will confirm via Sync once work is complete.\n\nKind regards,\nSAM Operations Team'
    ),
    (
        'a1000000-0000-4000-8000-000000000003',
        'Service or customer update',
        'ServiceUpdate',
        '{{platform}} service update for {{customerName}} — {{date}}',
        E'Hi {{contactName}},\n\nHere is your latest {{platform}} service update for {{customerName}} ({{date}}).\n\nKey highlights and upcoming actions are noted below. Please reply if you would like to walk through anything with your Sync team.\n\nKind regards,\nSAM Operations Team'
    ),
    (
        'a1000000-0000-4000-8000-000000000004',
        'Incident or outage communication',
        'Incident',
        '[Incident Update] {{platform}} service disruption — {{customerName}} ({{date}})',
        E'Hi {{contactName}},\n\nWe are investigating an active incident affecting {{platform}} for {{customerName}} (reported {{date}}).\n\nCurrent impact and next update time are summarised below. Our team is monitoring closely and will share further updates as they are confirmed in Sync.\n\nKind regards,\nSAM Operations Team'
    )
ON CONFLICT (id) DO NOTHING;

COMMIT;
