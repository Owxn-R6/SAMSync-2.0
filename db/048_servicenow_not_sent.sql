-- =============================================================================
-- 048_servicenow_not_sent.sql (issue #21). Safe to run multiple times. Run before the new code.
--   - Outbound ServiceNow requests can be kept as 'NotSent': stored for review, never picked up by the engine.
--   - Anything still queued for ServiceNow becomes 'NotSent'.
--   - Removes the placeholder servicenow.cases job, which only moved a watermark.
-- =============================================================================

ALTER TABLE platform.outbound_sync_jobs DROP CONSTRAINT IF EXISTS ck_outbound_sync_jobs_status;
ALTER TABLE platform.outbound_sync_jobs ADD CONSTRAINT ck_outbound_sync_jobs_status
    CHECK (status IN ('Pending', 'Processing', 'Succeeded', 'Failed', 'DeadLetter', 'NotSent'));

UPDATE platform.outbound_sync_jobs j
   SET status = 'NotSent'
  FROM shared.platform_connections c
 WHERE c.id = j.connection_id
   AND c.platform_type = 'ServiceNow'
   AND j.status IN ('Pending', 'Processing', 'Failed');

DELETE FROM platform.automation_rules WHERE job_key = 'servicenow.cases' AND is_built_in;
DELETE FROM platform.sync_watermarks WHERE integration_name = 'servicenow.cases';
