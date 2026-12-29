-- =============================================================================
-- 149_alert_playbook_example.sql
-- Issue #656: an example alert with a checklist, for an Admin to switch on.
--   - A "Recovery" playbook, added to the list in shared.app_settings (key account_playbooks).
--   - The rule "Health fell below amber → recovery playbook", OFF: when a customer's ORBIT band changes to red it starts
--     that playbook. An ordinary rule, so an Admin can change or delete it.
-- No renewal-prep example: "renewal.due" is only raised from 90 days before the end date, so nothing can start at 120.
-- Both are left out if a playbook already uses the name (names must be unique) or there are already 50.
-- Safe to run more than once. No new grants.
-- =============================================================================

BEGIN;

INSERT INTO shared.app_settings (key, value) VALUES ('account_playbooks', '[]')
ON CONFLICT (key) DO NOTHING;

UPDATE shared.app_settings
SET value = (value::jsonb || '[{"id":"6560a000-0000-4000-8000-000000000001","name":"Recovery","tasks":[
        {"name":"Review what pulled the health score down","dueDays":1,"assignTo":"SamSupport"},
        {"name":"Call the customer","dueDays":3,"assignTo":"SamSupport"},
        {"name":"Agree a recovery plan with the customer","dueDays":10,"assignTo":"SamSupport"},
        {"name":"Check the health score again","dueDays":30,"assignTo":"SamSupport"}]}]'::jsonb)::text,
    updated_at = now()
WHERE key = 'account_playbooks'
  AND jsonb_array_length(value::jsonb) < 50
  AND NOT EXISTS (SELECT 1 FROM jsonb_array_elements(value::jsonb) p
                  WHERE p->>'id' = '6560a000-0000-4000-8000-000000000001' OR lower(btrim(p->>'name')) = 'recovery');

INSERT INTO platform.automation_rules
    (id, name, description, trigger_type, trigger_event_type, conditions_json, actions_json, is_enabled, is_built_in, created_by_email)
SELECT '6560a000-0000-4000-8000-000000000002',
    'Health fell below amber → recovery playbook',
    'When a customer''s ORBIT band changes to red, starts the Recovery playbook on them: tasks for their SAM Support owner, and the Leads are told when there is none. Not again while that playbook is still open. Off until an Admin turns it on.',
    'Event', 'orbit.health_changed',
    '{"filter":{"op":"and","items":[{"field":"newBand","operator":"eq","value":"red"},{"field":"bandChanged","operator":"eq","value":true}]}}',
    '[{"type":"start_playbook","playbookId":"6560a000-0000-4000-8000-000000000001"}]',
    false, false, 'system@samsync'
WHERE EXISTS (SELECT 1 FROM shared.app_settings s, jsonb_array_elements(s.value::jsonb) p
              WHERE s.key = 'account_playbooks' AND p->>'id' = '6560a000-0000-4000-8000-000000000001')
ON CONFLICT (id) DO NOTHING;

COMMIT;
