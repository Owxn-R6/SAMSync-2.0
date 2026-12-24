-- =============================================================================
-- 086_escalation_working_hours.sql (issue #150, owner decisions 24 Dec). Safe to run more than once.
-- The built-in "escalations.check" rule now escalates open ServiceNow cases with no response from a person within a limit
-- of working hours (Mon-Fri 09:00-17:30 UK, without bank holidays): P1 4, P2 8.5 (one day), P3 and P4 25.5 (three days).
-- HOT customers' cases get half. Admins edit these in the console (Automation, the rule's "If" section).
--   - Replaces the old day settings (caseStaleDays, hotNoteDays, escalateAfterDays) with the new defaults, keeping any filter
--     and any hour settings already there.
--   - Checks every 15 minutes instead of daily, unless an admin already changed the schedule.
-- =============================================================================

BEGIN;

UPDATE platform.automation_rules
   SET conditions_json = '{"p1Hours":4,"p2Hours":8.5,"p3Hours":25.5,"p4Hours":25.5,"automatedUsers":["system","guest"]}'::jsonb
                         || (conditions_json - 'caseStaleDays' - 'hotNoteDays' - 'escalateAfterDays'),
       name = 'Case Response Escalation',
       description = 'Tells the Leads of the owner''s team when an open ServiceNow case has had no response from a person within its limit (working hours by priority, half for HOT customers).',
       updated_at = now()
 WHERE is_built_in AND job_key = 'escalations.check'
   AND NOT conditions_json ? 'p1Hours';

UPDATE platform.automation_rules
   SET schedule_interval_minutes = 15, updated_at = now()
 WHERE is_built_in AND job_key = 'escalations.check'
   AND schedule_interval_minutes = 1440 AND schedule_cron IS NULL;

COMMIT;
