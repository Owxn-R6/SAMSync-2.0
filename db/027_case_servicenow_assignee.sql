-- =============================================================================
-- 027_case_servicenow_assignee.sql
-- Who ServiceNow has a case assigned to, kept on the case even when that person has no SAMSync user yet:
--   - servicenow_assigned_to_id:   ServiceNow's assigned_to (a sys_user sys_id), set by the ServiceNow sync.
--   - servicenow_assigned_to_name: their name in ServiceNow, shown until they are linked to a SAMSync user.
-- assigned_user_id is filled in from shared.users.servicenow_user_id, here and on every ServiceNow case poll.
-- Backfills both from the cases the sync has already staged.
-- KEEP IN STEP: the columns also live in backend/Admin.Api/Auth/AdminSchemaBootstrapService.cs.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE shared.cases
    ADD COLUMN IF NOT EXISTS servicenow_assigned_to_id   text,
    ADD COLUMN IF NOT EXISTS servicenow_assigned_to_name text;

CREATE INDEX IF NOT EXISTS ix_cases_servicenow_assigned_to_id
    ON shared.cases (servicenow_assigned_to_id)
    WHERE servicenow_assigned_to_id IS NOT NULL;

UPDATE shared.cases c
   SET servicenow_assigned_to_id   = NULLIF(r.payload_json -> 'assigned_to' ->> 'value', ''),
       servicenow_assigned_to_name = NULLIF(r.payload_json -> 'assigned_to' ->> 'display_value', '')
  FROM shared.connector_records r
 WHERE r.platform_type = 'ServiceNow'
   AND r.dataset_key = 'cases'
   AND r.external_id = c.servicenow_case_id
   AND c.servicenow_assigned_to_id IS NULL;

UPDATE shared.cases c
   SET assigned_user_id = u.id
  FROM shared.users u
 WHERE c.assigned_user_id IS NULL
   AND u.archived_at IS NULL
   AND u.servicenow_user_id = c.servicenow_assigned_to_id;

COMMIT;
