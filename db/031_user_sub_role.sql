-- =============================================================================
-- 031_user_sub_role.sql
-- A user's sub-role within their team (for SAM Technical: Consultant or Support Analyst).
-- It describes their function only and grants no permissions. NULL means unassigned.
-- Run before deploying the apps that read it. Safe to run more than once.
-- =============================================================================

ALTER TABLE shared.users
    ADD COLUMN IF NOT EXISTS sub_role text;
