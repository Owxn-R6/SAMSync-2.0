-- 162_contact_permission_spellings.sql
-- Issue #726: contact permissions saved with different case or spacing are rewritten to the allowed value
-- (AccountItemValidation.CanonicalPermission does the same to new ones). Other values are left as they are
-- and counted in the notice, with the contacts that have none (ServiceNow sync saves none). Safe to run again.
BEGIN;

DO $$
DECLARE
    allowed constant text[] := ARRAY['Viewer', 'Viewer with reports', 'User', 'Administrator', 'System Administrator', 'Licensing Administrator'];
    changed bigint;
    unknown bigint;
    unset bigint;
BEGIN
    UPDATE shared.contacts c
       SET account_permission = a.value
      FROM unnest(allowed) AS a(value)
     WHERE lower(regexp_replace(c.account_permission, '\s', '', 'g')) = lower(replace(a.value, ' ', ''))
       AND c.account_permission <> a.value;
    GET DIAGNOSTICS changed = ROW_COUNT;

    SELECT count(*) FILTER (WHERE account_permission <> ALL (allowed)), count(*) FILTER (WHERE account_permission IS NULL)
      INTO unknown, unset
      FROM shared.contacts;

    RAISE NOTICE 'Contact permissions: % normalised, % unknown left as they are, % with none.', changed, unknown, unset;
END $$;

COMMIT;
