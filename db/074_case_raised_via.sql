-- =============================================================================
-- 074_case_raised_via.sql (issue #439)
-- "Raised via" on every case: where it was raised. shared.cases.raised_via, one of
--   SAMSync | ORBIT | ServiceNowCustomer | ServiceNowTeam | Vendor | Unknown
-- Set by SAMSync when it makes a case, by the Flexera job (Vendor) and by the ServiceNow sync
-- (rule: CaseOrigin.ForServiceNow in backend/SamSyncOrbit.SharedData/Entities/SharedEntities.cs).
-- Backfills existing cases with the same rule, from data already stored. Never a guess: Unknown when unsure.
-- Also reads ServiceNow's contact_type (the case's channel) on existing ServiceNow case datasets. Read only.
-- Run before the new code (the apps map the column). Safe to run more than once: only rows still Unknown are filled in.
-- =============================================================================

BEGIN;

ALTER TABLE shared.cases
    ADD COLUMN IF NOT EXISTS raised_via text NOT NULL DEFAULT 'Unknown';

ALTER TABLE shared.cases
    DROP CONSTRAINT IF EXISTS ck_cases_raised_via;

ALTER TABLE shared.cases
    ADD CONSTRAINT ck_cases_raised_via
    CHECK (raised_via IN ('SAMSync', 'ORBIT', 'ServiceNowCustomer', 'ServiceNowTeam', 'Vendor', 'Unknown'));

-- Vendor: Flexera Community and vendor-email cases
UPDATE shared.cases
   SET raised_via = 'Vendor'
 WHERE raised_via = 'Unknown'
   AND case_source IN ('Flexera', 'VendorEmail');

-- SAMSync: made in SAMSync (case_source Internal until the ServiceNow sync finds it by number, so the audit log too)
UPDATE shared.cases c
   SET raised_via = 'SAMSync'
 WHERE c.raised_via = 'Unknown'
   AND (c.case_source = 'Internal'
        OR EXISTS (SELECT 1 FROM shared.audit_log l
                    WHERE l.source_app = 'samsync' AND l.action = 'CaseCreated'
                      AND l.entity_table = 'cases' AND l.entity_id = c.id));

-- ORBIT: ORBIT's own request for it (as SamSyncCustomers.YearOrbit links them), or ServiceNow's correlation_id ORBIT|<problem>
UPDATE shared.cases c
   SET raised_via = 'ORBIT'
 WHERE c.raised_via = 'Unknown'
   AND c.case_source = 'ServiceNow'
   AND (EXISTS (SELECT 1 FROM platform.outbound_sync_jobs j
                 WHERE j.source_app = 'orbit' AND j.external_id IN (c.servicenow_case_id, c.case_number))
        OR EXISTS (SELECT 1 FROM shared.connector_records r
                    WHERE r.platform_type = 'ServiceNow' AND r.dataset_key = 'cases' AND r.external_id = c.servicenow_case_id
                      AND COALESCE(r.payload_json -> 'correlation_id' ->> 'value', r.payload_json ->> 'correlation_id') LIKE 'ORBIT|%'));

-- ServiceNow: our team: opened by someone who is a SAMSync user
UPDATE shared.cases c
   SET raised_via = 'ServiceNowTeam'
 WHERE c.raised_via = 'Unknown'
   AND c.case_source = 'ServiceNow'
   AND EXISTS (SELECT 1 FROM shared.users u
                WHERE u.archived_at IS NULL AND u.servicenow_user_id = c.servicenow_opened_by_id);

-- ServiceNow: customer: opened by a customer contact (contact_type isn't stored yet; the sync fills those in as it reads it)
UPDATE shared.cases c
   SET raised_via = 'ServiceNowCustomer'
 WHERE c.raised_via = 'Unknown'
   AND c.case_source = 'ServiceNow'
   AND EXISTS (SELECT 1 FROM shared.contacts ct WHERE ct.servicenow_contact_id = c.servicenow_opened_by_id);

CREATE INDEX IF NOT EXISTS ix_cases_raised_via
    ON shared.cases (raised_via)
    WHERE archived_at IS NULL;

-- ServiceNow case datasets made before contact_type was read: read it too (new ones get it from the catalog's defaults).
-- An empty list already means the catalog's defaults, so it is left alone.
UPDATE shared.connection_datasets d
   SET selected_fields_json = d.selected_fields_json || '["contact_type"]'::jsonb,
       updated_at = now()
  FROM shared.platform_connections c
 WHERE c.id = d.connection_id
   AND c.platform_type = 'ServiceNow'
   AND d.dataset_key = 'cases'
   AND jsonb_array_length(d.selected_fields_json) > 0
   AND NOT d.selected_fields_json ? 'contact_type';

COMMIT;
