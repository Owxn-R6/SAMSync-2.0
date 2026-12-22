-- Session revocation: the session cookie carries this number, and signing out, a password change or reset, a role change
-- or deactivation adds one, so older cookies are refused. Existing cookies carry none, which counts as 0.
-- Apply BEFORE deploying the code that reads it, to the live database and the demo one. Safe to run again.
ALTER TABLE shared.users ADD COLUMN IF NOT EXISTS session_version integer NOT NULL DEFAULT 0;
