-- =============================================================================
-- 026_case_customer_reference.sql
-- The customer's own reference on a case: ServiceNow's u_customer_reference, set by the ServiceNow sync.
-- KEEP IN STEP: the column also lives in backend/Admin.Api/Auth/AdminSchemaBootstrapService.cs.
-- Safe to run more than once.
-- =============================================================================

ALTER TABLE shared.cases
    ADD COLUMN IF NOT EXISTS customer_reference text;
