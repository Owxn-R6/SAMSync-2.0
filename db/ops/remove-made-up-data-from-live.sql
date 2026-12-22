-- =============================================================================
-- Remove made-up data from the LIVE database (issue #140, run by hand, NOT part of apply-db.ps1)
--
-- Before #140, apply-db.ps1 put the made-up seed data (003_seed_dev_data.sql, 007_orbit_seed_demo.sql) into the
-- live dev database. It now lives only in the demo database. This removes it from live:
--   * the 21 made-up customers (fixed ids from 003 and 007). Deleting an account also deletes, or unlinks, the
--     rows that hang off it (profiles, renewals, contacts, projects, documents, ORBIT rows) through ON DELETE CASCADE.
--     Their cases, identifiers, servers, generated files and snapshots are deleted first; any other connection or
--     raw connector record on them is only unlinked
--   * 003's two sample products, unless a real account uses them
--   * 003's sample notification
--   * 003's six sample staff (@dev.example) are ARCHIVED, not deleted, because audit rows may point at them
-- Lookup values (platforms, statuses) are kept: real accounts use them.
--
-- DRY RUN by default: prints what it would remove, then rolls back. To remove for real, in the same session:
--     SET demo_cleanup.commit = 'on';
-- psql example (PowerShell). Leave the password out of the connection string: psql asks for it.
--     psql "host=<server>.postgres.database.azure.com dbname=samsync_orbit_dev user=pgadmin sslmode=require" -c "SET demo_cleanup.commit = 'on'" -f db/ops/remove-made-up-data-from-live.sql
-- =============================================================================

BEGIN;

DO $$
DECLARE
    v_accounts uuid[] := ARRAY[
        '33333333-3333-3333-3333-333333333101', '33333333-3333-3333-3333-333333333102', '33333333-3333-3333-3333-333333333103'
    ]::uuid[] || ARRAY(SELECT ('0bb17000-0000-4000-8000-0000000000' || lpad(n::text, 2, '0'))::uuid FROM generate_series(1, 18) n);
    v_users uuid[] := ARRAY(SELECT ('11111111-1111-1111-1111-1111111111' || lpad(n::text, 2, '0'))::uuid FROM generate_series(1, 6) n);
    v_found int;
    v_n int;
BEGIN
    IF current_database() LIKE '%demo%' THEN
        RAISE EXCEPTION 'This is the demo database (%). This script is for the live one.', current_database();
    END IF;

    SELECT count(*) INTO v_found FROM shared.accounts WHERE id = ANY (v_accounts);
    RAISE NOTICE 'Made-up customers found: % of 21', v_found;
    SELECT count(*) INTO v_n FROM shared.accounts WHERE id = ANY (v_accounts) AND softcat_acct_code NOT LIKE 'ACCT-%' AND softcat_acct_code NOT LIKE 'DEMO-ORBIT-%';
    IF v_n > 0 THEN
        RAISE EXCEPTION '% account(s) with a made-up id have an unexpected account code. Stopping so nothing real is removed.', v_n;
    END IF;

    SELECT count(*) INTO v_n FROM shared.cases WHERE account_id = ANY (v_accounts);
    RAISE NOTICE '  their cases: %', v_n;
    SELECT count(*) INTO v_n FROM shared.account_renewals WHERE account_id = ANY (v_accounts);
    RAISE NOTICE '  their renewals: %', v_n;
    SELECT count(*) INTO v_n FROM samsync.consultancy_projects WHERE account_id = ANY (v_accounts);
    RAISE NOTICE '  their projects: %', v_n;

    DELETE FROM platform.notifications WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b101';
    -- These only unlink (ON DELETE SET NULL) when an account goes, so remove the made-up rows first.
    DELETE FROM shared.cases WHERE account_id = ANY (v_accounts);
    DELETE FROM shared.account_identifiers WHERE account_id = ANY (v_accounts);
    DELETE FROM samsync.master_servers WHERE account_id = ANY (v_accounts);
    DELETE FROM platform.generated_files WHERE account_id = ANY (v_accounts);
    DELETE FROM shared.document_snapshots WHERE account_id = ANY (v_accounts);
    DELETE FROM shared.platform_connections WHERE id IN ('66666666-6666-6666-6666-666666666101', '66666666-6666-6666-6666-666666666102');
    -- Any other connection or raw connector record on these accounts is just unlinked, never deleted.
    DELETE FROM shared.accounts WHERE id = ANY (v_accounts);
    GET DIAGNOSTICS v_n = ROW_COUNT;
    RAISE NOTICE 'Customers removed: %', v_n;

    DELETE FROM shared.products p
    WHERE p.id IN ('77777777-7777-7777-7777-777777777101', '77777777-7777-7777-7777-777777777102')
      AND NOT EXISTS (SELECT 1 FROM shared.account_products ap WHERE ap.product_id = p.id);
    GET DIAGNOSTICS v_n = ROW_COUNT;
    RAISE NOTICE 'Sample products removed: %', v_n;

    UPDATE shared.users SET is_active = false, archived_at = COALESCE(archived_at, now()), updated_at = now()
    WHERE id = ANY (v_users) AND email LIKE '%@dev.example';
    GET DIAGNOSTICS v_n = ROW_COUNT;
    RAISE NOTICE 'Sample staff archived: %', v_n;
    DELETE FROM shared.local_credentials WHERE user_id = ANY (v_users);
END $$;

-- Dry run: this error aborts the transaction, so the COMMIT below only rolls back.
DO $$
BEGIN
    IF current_setting('demo_cleanup.commit', true) IS DISTINCT FROM 'on' THEN
        RAISE EXCEPTION 'DRY RUN: nothing was removed. Run SET demo_cleanup.commit = ''on''; first to remove for real.';
    END IF;
END $$;

COMMIT;
