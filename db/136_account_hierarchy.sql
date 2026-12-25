-- =============================================================================
-- 136_account_hierarchy.sql (issue #556). Safe to run more than once. Run before the new code (every app maps the columns).
--   shared.accounts.parent_account_id     the account's parent, for a group of related customers. Optional. The Sync API
--                                          refuses a loop, more than 5 levels, and a deleted (archived) parent.
--   shared.contacts.reports_to_contact_id  who the contact reports to, on the same account, for a simple org chart. Optional.
--                                          The Sync API refuses a loop and a contact on another account.
-- Sync sets both by hand; the ServiceNow sync never reads or writes them, and nothing goes back to ServiceNow.
-- No new grants: the apps' table grants on shared.accounts and shared.contacts cover new columns (ORBIT can read both,
-- db/056, so it can group customers by parent).
-- =============================================================================

BEGIN;

ALTER TABLE shared.accounts ADD COLUMN IF NOT EXISTS parent_account_id uuid REFERENCES shared.accounts(id) ON DELETE SET NULL;
ALTER TABLE shared.accounts DROP CONSTRAINT IF EXISTS ck_accounts_parent_not_self;
ALTER TABLE shared.accounts ADD CONSTRAINT ck_accounts_parent_not_self CHECK (parent_account_id <> id);
CREATE INDEX IF NOT EXISTS ix_accounts_parent ON shared.accounts (parent_account_id) WHERE parent_account_id IS NOT NULL;

ALTER TABLE shared.contacts ADD COLUMN IF NOT EXISTS reports_to_contact_id uuid REFERENCES shared.contacts(id) ON DELETE SET NULL;
ALTER TABLE shared.contacts DROP CONSTRAINT IF EXISTS ck_contacts_reports_to_not_self;
ALTER TABLE shared.contacts ADD CONSTRAINT ck_contacts_reports_to_not_self CHECK (reports_to_contact_id <> id);
CREATE INDEX IF NOT EXISTS ix_contacts_reports_to ON shared.contacts (reports_to_contact_id) WHERE reports_to_contact_id IS NOT NULL;

COMMIT;
