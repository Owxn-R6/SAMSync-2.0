-- =============================================================================
-- 016_account_people_lists.sql
-- SAM Support, Analyst Aligned and L3 Escalation are picked from the
-- "Intelligence Analyst" list, and ITXM Specialist from the "ITXM Specialist"
-- list, as in SAMSync 1.x. The lists are rows of samsync.lookup_catalog
-- (categories IntelligenceAnalyst and ItxmSpecialist) that Admins and Leads
-- manage from the account screen. Account Manager stays free text.
-- Adds a lookup column for each of the four fields and copies across anyone
-- already set through the old user columns, which are kept for older readers.
-- Safe to run multiple times (idempotent).
-- =============================================================================

BEGIN;

ALTER TABLE samsync.account_profiles
    ADD COLUMN IF NOT EXISTS sam_support_lookup_id     uuid REFERENCES samsync.lookup_catalog(id),
    ADD COLUMN IF NOT EXISTS intel_analyst_lookup_id   uuid REFERENCES samsync.lookup_catalog(id),
    ADD COLUMN IF NOT EXISTS l3_escalation_lookup_id   uuid REFERENCES samsync.lookup_catalog(id),
    ADD COLUMN IF NOT EXISTS itxm_specialist_lookup_id uuid REFERENCES samsync.lookup_catalog(id);

-- Put everyone already assigned on the right list.
INSERT INTO samsync.lookup_catalog (category, code, display_name, sort_order)
SELECT DISTINCT 'IntelligenceAnalyst', 'user_' || u.id::text, u.full_name, 100
FROM samsync.account_profiles p
JOIN shared.users u ON u.id IN (p.sam_support_user_id, p.intel_analyst_user_id, p.l3_escalation_user_id)
ON CONFLICT (category, code) DO NOTHING;

INSERT INTO samsync.lookup_catalog (category, code, display_name, sort_order)
SELECT DISTINCT 'ItxmSpecialist', 'user_' || u.id::text, u.full_name, 100
FROM samsync.account_profiles p
JOIN shared.users u ON u.id = p.itxm_specialist_user_id
ON CONFLICT (category, code) DO NOTHING;

UPDATE samsync.account_profiles p
SET sam_support_lookup_id = l.id
FROM samsync.lookup_catalog l
WHERE p.sam_support_lookup_id IS NULL AND p.sam_support_user_id IS NOT NULL
  AND l.category = 'IntelligenceAnalyst' AND l.code = 'user_' || p.sam_support_user_id::text;

UPDATE samsync.account_profiles p
SET intel_analyst_lookup_id = l.id
FROM samsync.lookup_catalog l
WHERE p.intel_analyst_lookup_id IS NULL AND p.intel_analyst_user_id IS NOT NULL
  AND l.category = 'IntelligenceAnalyst' AND l.code = 'user_' || p.intel_analyst_user_id::text;

UPDATE samsync.account_profiles p
SET l3_escalation_lookup_id = l.id
FROM samsync.lookup_catalog l
WHERE p.l3_escalation_lookup_id IS NULL AND p.l3_escalation_user_id IS NOT NULL
  AND l.category = 'IntelligenceAnalyst' AND l.code = 'user_' || p.l3_escalation_user_id::text;

UPDATE samsync.account_profiles p
SET itxm_specialist_lookup_id = l.id
FROM samsync.lookup_catalog l
WHERE p.itxm_specialist_lookup_id IS NULL AND p.itxm_specialist_user_id IS NOT NULL
  AND l.category = 'ItxmSpecialist' AND l.code = 'user_' || p.itxm_specialist_user_id::text;

COMMIT;
