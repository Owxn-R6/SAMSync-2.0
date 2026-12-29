-- 160: lets the admin console hand open work to somebody else when a user moves team (Users page): the owner or assignee
-- columns 068 and 116 don't already cover, and nothing else. Safe to run again.
GRANT UPDATE (assigned_user_id, updated_at, updated_by_user_id) ON shared.cases TO role_admin_api;
GRANT SELECT, UPDATE (qbr_owner_user_id, updated_at, updated_by_user_id) ON samsync.account_plans TO role_admin_api;
GRANT SELECT, UPDATE (owner_user_id, updated_at, updated_by_user_id) ON samsync.account_plan_items TO role_admin_api;
GRANT SELECT, UPDATE (owner_user_id, updated_at, updated_by_user_id) ON samsync.account_savings TO role_admin_api;
GRANT SELECT, UPDATE (owner_user_id, updated_at, updated_by_user_id) ON samsync.problems TO role_admin_api;
GRANT UPDATE (follow_up_owner_user_id, follow_up_owner, updated_at, updated_by_user_id) ON samsync.account_activities TO role_admin_api;
