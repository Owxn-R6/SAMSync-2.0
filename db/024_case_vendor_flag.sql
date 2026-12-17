-- =============================================================================
-- 024_case_vendor_flag.sql
-- "Is Vendor Case" on shared.cases, and when ServiceNow last updated a case.
--   - is_vendor_case: true for a case raised with a vendor (today: Flexera Community cases,
--     which the Flexera case job saves with case_source 'Flexera'). A vendor case has no
--     ServiceNow ID or "Updated On SN", and SAMSync never pushes it to ServiceNow.
--   - servicenow_updated_at: ServiceNow's sys_updated_on for the case, set by the ServiceNow
--     sync. Shown as "Updated On SN" on the case page.
-- Existing Flexera and vendor-email cases are marked as vendor cases.
-- KEEP IN STEP: the columns also live in backend/Admin.Api/Auth/AdminSchemaBootstrapService.cs.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE shared.cases
    ADD COLUMN IF NOT EXISTS is_vendor_case        boolean     NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS servicenow_updated_at timestamptz;

UPDATE shared.cases
   SET is_vendor_case = true
 WHERE is_vendor_case = false
   AND case_source IN ('Flexera', 'VendorEmail')
   AND servicenow_case_id IS NULL;

-- A vendor case never carries a ServiceNow ID. (Linking a ServiceNow case to a vendor case later uses parent_case_id.)
ALTER TABLE shared.cases
    DROP CONSTRAINT IF EXISTS ck_cases_vendor_not_servicenow;

ALTER TABLE shared.cases
    ADD CONSTRAINT ck_cases_vendor_not_servicenow
    CHECK (NOT is_vendor_case OR servicenow_case_id IS NULL);

CREATE INDEX IF NOT EXISTS ix_cases_is_vendor_case
    ON shared.cases (is_vendor_case)
    WHERE archived_at IS NULL;

COMMIT;
