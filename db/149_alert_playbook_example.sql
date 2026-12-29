-- =============================================================================
-- 149_alert_playbook_example.sql
-- Issue #656: two example alerts with a checklist, for an Admin to switch on.
--   - "Recovery" and "Renewal prep" playbooks, added to the list in shared.app_settings (key account_playbooks).
--   - The rule "Health fell below amber → recovery playbook", OFF: when a customer's ORBIT band changes to red it starts
--     Recovery.
--   - The rule "Renewal in 90 days → renewal-prep playbook", OFF: starts Renewal prep on the first "renewal.due" of a
--     renewal (90 days left; daysLeft over 60 leaves out the later 60, 30, 14 and 7 day ones).
-- Ordinary rules, so an Admin can change or delete them.
-- A playbook and its rule are left out if a playbook already uses the name (names must be unique) or there are already 50.
-- Safe to run more than once. No new grants.
-- =============================================================================

BEGIN;

INSERT INTO shared.app_settings (key, value) VALUES ('account_playbooks', '[]')
ON CONFLICT (key) DO NOTHING;

WITH example(playbook) AS (VALUES ('{"id":"6560a000-0000-4000-8000-000000000001","name":"Recovery","tasks":[
        {"name":"Review what pulled the health score down","dueDays":1,"assignTo":"SamSupport"},
        {"name":"Call the customer","dueDays":3,"assignTo":"SamSupport"},
        {"name":"Agree a recovery plan with the customer","dueDays":10,"assignTo":"SamSupport"},
        {"name":"Check the health score again","dueDays":30,"assignTo":"SamSupport"}]}'::jsonb))
UPDATE shared.app_settings
SET value = (value::jsonb || jsonb_build_array(playbook))::text, updated_at = now()
FROM example
WHERE key = 'account_playbooks'
  AND jsonb_array_length(value::jsonb) < 50
  AND NOT EXISTS (SELECT 1 FROM jsonb_array_elements(value::jsonb) p
                  WHERE p->>'id' = playbook->>'id' OR lower(btrim(p->>'name')) = lower(playbook->>'name'));

WITH example(playbook) AS (VALUES ('{"id":"6560a000-0000-4000-8000-000000000003","name":"Renewal prep","tasks":[
        {"name":"Check licence use against what is up for renewal","dueDays":7,"assignTo":"SamSupport"},
        {"name":"Review the renewal with the customer","dueDays":21,"assignTo":"SamSupport"},
        {"name":"Confirm the quote and the decide-by date","dueDays":45,"assignTo":"SamSupport"}]}'::jsonb))
UPDATE shared.app_settings
SET value = (value::jsonb || jsonb_build_array(playbook))::text, updated_at = now()
FROM example
WHERE key = 'account_playbooks'
  AND jsonb_array_length(value::jsonb) < 50
  AND NOT EXISTS (SELECT 1 FROM jsonb_array_elements(value::jsonb) p
                  WHERE p->>'id' = playbook->>'id' OR lower(btrim(p->>'name')) = lower(playbook->>'name'));

-- A rule is added only when its playbook is there
INSERT INTO platform.automation_rules
    (id, name, description, trigger_type, trigger_event_type, conditions_json, actions_json, is_enabled, is_built_in, created_by_email)
SELECT r.id::uuid, r.name, r.description, 'Event', r.event, r.conditions::jsonb,
    format('[{"type":"start_playbook","playbookId":"%s"}]', r.playbook_id)::jsonb, false, false, 'system@samsync'
FROM (VALUES
    ('6560a000-0000-4000-8000-000000000002', '6560a000-0000-4000-8000-000000000001',
     'Health fell below amber → recovery playbook',
     'When a customer''s ORBIT band changes to red, starts the Recovery playbook on them: tasks for their SAM Support owner, and the Leads are told when there is none. Not again while that playbook is still open. Off until an Admin turns it on.',
     'orbit.health_changed',
     '{"filter":{"op":"and","items":[{"field":"newBand","operator":"eq","value":"red"},{"field":"bandChanged","operator":"eq","value":true}]}}'),
    ('6560a000-0000-4000-8000-000000000004', '6560a000-0000-4000-8000-000000000003',
     'Renewal in 90 days → renewal-prep playbook',
     'When one of a customer''s renewals comes within 90 days, starts the Renewal prep playbook on them: tasks for their SAM Support owner, and the Leads are told when there is none. Not again while that playbook is still open. Off until an Admin turns it on.',
     'renewal.due',
     '{"filter":{"op":"and","items":[{"field":"daysLeft","operator":"gt","value":60}]}}')
) AS r(id, playbook_id, name, description, event, conditions)
WHERE EXISTS (SELECT 1 FROM shared.app_settings s, jsonb_array_elements(s.value::jsonb) p
              WHERE s.key = 'account_playbooks' AND p->>'id' = r.playbook_id)
ON CONFLICT (id) DO NOTHING;

COMMIT;
