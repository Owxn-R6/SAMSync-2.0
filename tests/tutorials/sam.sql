-- A little made-up work for the video's signed-in person, so "My work" and the bell aren't empty. DEMO database only,
-- after the demo seeds.
UPDATE shared.cases SET assigned_user_id = md5('tutorial-sam')::uuid
WHERE id IN (md5('demo-case-1-1')::uuid, md5('demo-case-2-1')::uuid, md5('demo-case-6-1')::uuid);

UPDATE samsync.consultancy_projects SET consultant_user_id = md5('tutorial-sam')::uuid WHERE id = md5('demo-sow-project-3')::uuid;
UPDATE samsync.consultancy_tasks SET assigned_user_id = md5('tutorial-sam')::uuid WHERE project_id = md5('demo-sow-project-3')::uuid;

INSERT INTO platform.notifications (recipient_user_id, source_app, event_type, title, message, deep_link_url, created_at)
VALUES
    (md5('tutorial-sam')::uuid, 'samsync', 'CaseAssigned', 'A case was assigned to you', 'Audit extract shows servers twice, Fabrikam Bank', '/cases', now() - interval '2 hours'),
    (md5('tutorial-sam')::uuid, 'samsync', 'TaskDue', 'A task is due today', 'Set up Entra ID connector, Proseware University', '/consultancy?tab=tasks', now() - interval '1 day');
