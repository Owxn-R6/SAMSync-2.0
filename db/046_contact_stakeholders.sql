-- =============================================================================
-- 046_contact_stakeholders.sql
-- Issue #180: stakeholder role and influence on contacts. Run before the new code:
-- every service that reads shared.contacts selects these columns.
-- Table grants already cover new columns. Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE shared.contacts
    ADD COLUMN IF NOT EXISTS stakeholder_role text,
    ADD COLUMN IF NOT EXISTS influence        text;

ALTER TABLE shared.contacts DROP CONSTRAINT IF EXISTS ck_contacts_stakeholder_role;
ALTER TABLE shared.contacts ADD CONSTRAINT ck_contacts_stakeholder_role
    CHECK (stakeholder_role IN ('Champion', 'Decision maker', 'Technical lead', 'Influencer', 'User', 'Finance', 'Detractor'));

ALTER TABLE shared.contacts DROP CONSTRAINT IF EXISTS ck_contacts_influence;
ALTER TABLE shared.contacts ADD CONSTRAINT ck_contacts_influence CHECK (influence IN ('High', 'Medium', 'Low'));

COMMIT;
