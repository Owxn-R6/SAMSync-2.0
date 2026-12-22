-- =============================================================================
-- ServiceNow test cleanup (dev only, run by hand, NOT part of apply-db.ps1)
--
-- Removes everything a ServiceNow test connection brought into the database:
--   * cases, contacts and accounts the connector CREATED (found through shared.audit_log)
--   * the ServiceNow identifiers it added to shared.account_identifiers
--   * the audit rows that carry ServiceNow names and numbers
--   * the connection itself, which also deletes its datasets, raw connector records,
--     encrypted secret, test logs and any outbound jobs (ON DELETE CASCADE)
--
-- Rows that already existed and were only UPDATED by the connector are not deleted.
-- They are counted in the output so you can check them.
--
-- It finds the ServiceNow connection by itself and stops if there isn't exactly one.
--
-- DRY RUN by default: it prints what it would delete and then rolls everything back.
-- To delete for real, run this first in the same session:
--     SET sn_cleanup.commit = 'on';
-- psql example (PowerShell). Leave the password out of the connection string: psql asks for it.
--     psql "host=<server>.postgres.database.azure.com dbname=samsync_orbit_dev user=pgadmin sslmode=require" -c "SET sn_cleanup.commit = 'on'" -f db/ops/servicenow-test-cleanup.sql
-- =============================================================================

DO $$
DECLARE
    v_conn          uuid;
    v_conn_name     text;
    v_conn_count    int;
    v_commit        boolean := coalesce(current_setting('sn_cleanup.commit', true), '') = 'on';
    v_cases         int;
    v_contacts      int;
    v_identifiers   int;
    v_accounts      int;
    v_records       int;
    v_audit         int;
    v_upd_accounts  int;
    v_upd_contacts  int;
    v_upd_cases     int;
BEGIN
    SELECT count(*) INTO v_conn_count FROM shared.platform_connections WHERE platform_type = 'ServiceNow';
    IF v_conn_count <> 1 THEN
        RAISE EXCEPTION 'Expected exactly one ServiceNow connection, found %. Nothing was changed.', v_conn_count;
    END IF;
    SELECT id, connection_name INTO v_conn, v_conn_name FROM shared.platform_connections WHERE platform_type = 'ServiceNow';
    RAISE NOTICE 'ServiceNow connection: % (%)', v_conn_name, v_conn;

    -- What the connector created, according to its own audit trail
    CREATE TEMP TABLE sn_created ON COMMIT DROP AS
        SELECT entity_table, entity_id
        FROM shared.audit_log
        WHERE source_app = 'automation'
          AND action IN ('AccountCreatedFromConnector', 'ContactCreatedFromConnector', 'CaseCreatedFromConnector')
          AND diff_json->>'connectionId' = v_conn::text
          AND entity_id IS NOT NULL;

    SELECT count(DISTINCT entity_id) INTO v_upd_accounts FROM shared.audit_log
        WHERE action = 'AccountUpdatedFromConnector' AND diff_json->>'connectionId' = v_conn::text
          AND entity_id NOT IN (SELECT entity_id FROM sn_created);
    SELECT count(DISTINCT entity_id) INTO v_upd_contacts FROM shared.audit_log
        WHERE action = 'ContactUpdatedFromConnector' AND diff_json->>'connectionId' = v_conn::text
          AND entity_id NOT IN (SELECT entity_id FROM sn_created);
    SELECT count(DISTINCT entity_id) INTO v_upd_cases FROM shared.audit_log
        WHERE action = 'CaseUpdatedFromConnector' AND diff_json->>'connectionId' = v_conn::text
          AND entity_id NOT IN (SELECT entity_id FROM sn_created);

    DELETE FROM shared.cases
        WHERE id IN (SELECT entity_id FROM sn_created WHERE entity_table = 'cases');
    GET DIAGNOSTICS v_cases = ROW_COUNT;

    DELETE FROM shared.contacts
        WHERE id IN (SELECT entity_id FROM sn_created WHERE entity_table = 'contacts');
    GET DIAGNOSTICS v_contacts = ROW_COUNT;

    -- ServiceNow identifiers: on accounts it created, or carrying a sys_id or number it pulled
    DELETE FROM shared.account_identifiers
        WHERE identifier_type IN ('servicenow_account_id', 'servicenow_acct_number')
          AND (account_id IN (SELECT entity_id FROM sn_created WHERE entity_table = 'accounts')
               OR identifier_value IN (
                    SELECT external_id FROM shared.connector_records WHERE connection_id = v_conn AND dataset_key = 'accounts'
                    UNION
                    SELECT payload_json->>'number' FROM shared.connector_records
                        WHERE connection_id = v_conn AND dataset_key = 'accounts' AND payload_json->>'number' IS NOT NULL));
    GET DIAGNOSTICS v_identifiers = ROW_COUNT;

    DELETE FROM shared.accounts
        WHERE id IN (SELECT entity_id FROM sn_created WHERE entity_table = 'accounts');
    GET DIAGNOSTICS v_accounts = ROW_COUNT;

    SELECT count(*) INTO v_records FROM shared.connector_records WHERE connection_id = v_conn;

    -- Audit rows from this connection hold ServiceNow names and numbers, so they go too
    DELETE FROM shared.audit_log
        WHERE source_app = 'automation' AND diff_json->>'connectionId' = v_conn::text;
    GET DIAGNOSTICS v_audit = ROW_COUNT;

    -- Cascades to datasets, connector records, the encrypted secret, test logs and outbound jobs
    DELETE FROM shared.platform_connections WHERE id = v_conn;

    RAISE NOTICE 'Deleted: % case(s), % contact(s), % account(s), % identifier(s), % raw record(s), % audit row(s), 1 connection.',
        v_cases, v_contacts, v_accounts, v_identifiers, v_records, v_audit;
    IF v_upd_accounts + v_upd_contacts + v_upd_cases > 0 THEN
        RAISE WARNING 'Not deleted, because they existed before the test and were only updated: % account(s), % contact(s), % case(s). Check them by hand.',
            v_upd_accounts, v_upd_contacts, v_upd_cases;
    END IF;

    IF NOT v_commit THEN
        RAISE EXCEPTION 'DRY RUN: nothing was deleted. Run SET sn_cleanup.commit = ''on''; first to delete for real.';
    END IF;
END
$$;
