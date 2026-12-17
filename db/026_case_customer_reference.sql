-- =============================================================================
-- 026_case_customer_reference.sql
-- The customer's own reference on a case: ServiceNow's u_customer_ref, set by the ServiceNow sync.
-- Shown in the app as "Vendor Reference". Also adds the field to existing ServiceNow case datasets.
-- KEEP IN STEP: the column also lives in backend/Admin.Api/Auth/AdminSchemaBootstrapService.cs.
-- Safe to run more than once.
-- =============================================================================

ALTER TABLE shared.cases
    ADD COLUMN IF NOT EXISTS customer_reference text;

-- ServiceNow case datasets made before this field existed: sync it too (new ones get it from the catalog's defaults).
-- An empty list already means the catalog's defaults, so it is left alone.
UPDATE shared.connection_datasets d
   SET selected_fields_json = d.selected_fields_json || '["u_customer_ref"]'::jsonb,
       updated_at = now()
  FROM shared.platform_connections c
 WHERE c.id = d.connection_id
   AND c.platform_type = 'ServiceNow'
   AND d.dataset_key = 'cases'
   AND jsonb_array_length(d.selected_fields_json) > 0
   AND NOT d.selected_fields_json ? 'u_customer_ref';
