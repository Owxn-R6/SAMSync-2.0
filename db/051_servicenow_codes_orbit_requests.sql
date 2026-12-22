-- =============================================================================
-- 051_servicenow_codes_orbit_requests.sql (issue #21). Safe to run multiple times. Run before the new code.
--   - platform.servicenow_code_mappings: SAMSync label to ServiceNow code, edited in the Admin console. Starts empty.
--   - platform.record_orbit_servicenow_request: the only way ORBIT can add to the outbound list, and only as 'NotSent'.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS platform.servicenow_code_mappings (
    field text NOT NULL CHECK (field IN ('category', 'subcategory', 'state', 'priority')),
    label text NOT NULL,
    code  text NOT NULL,
    PRIMARY KEY (field, label)
);

GRANT SELECT, INSERT, UPDATE, DELETE ON platform.servicenow_code_mappings TO role_admin_api;
GRANT SELECT ON platform.servicenow_code_mappings TO role_samsync_api;

-- SECURITY DEFINER: ORBIT gets no rights on the queue itself, so it can never add anything the engine would send
CREATE OR REPLACE FUNCTION platform.record_orbit_servicenow_request(p_customer text, p_issue text, p_fields jsonb)
RETURNS uuid
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
DECLARE
    v_account    uuid;
    v_sn_account text;
    v_connection uuid;
    v_entity     uuid := md5(p_customer || chr(10) || p_issue)::uuid;
    v_id         uuid;
BEGIN
    SELECT id, servicenow_account_id INTO v_account, v_sn_account
      FROM shared.accounts WHERE name = p_customer AND archived_at IS NULL LIMIT 1;

    -- The same choice of connection as SAMSync's own requests: the customer's own first
    SELECT id INTO v_connection
      FROM shared.platform_connections
     WHERE archived_at IS NULL AND platform_type = 'ServiceNow' AND (account_id IS NULL OR account_id = v_account)
     ORDER BY (account_id IS NOT DISTINCT FROM v_account) DESC, is_enabled DESC, created_at
     LIMIT 1;
    IF v_connection IS NULL THEN
        RAISE EXCEPTION 'Add a ServiceNow connection in the Admin console first.';
    END IF;

    IF COALESCE(v_sn_account, '') <> '' THEN
        p_fields := p_fields || jsonb_build_object('account', v_sn_account);
    END IF;

    INSERT INTO platform.outbound_sync_jobs (id, connection_id, source_app, entity_table, entity_id, operation, idempotency_key, payload_json, status)
    VALUES (gen_random_uuid(), v_connection, 'orbit', 'orbit.case_requests', v_entity, 'Create', 'orbit:case:' || v_entity || ':create', p_fields, 'NotSent')
    ON CONFLICT (idempotency_key) DO UPDATE SET payload_json = EXCLUDED.payload_json, connection_id = EXCLUDED.connection_id
    RETURNING id INTO v_id;
    RETURN v_id;
END $$;

REVOKE ALL ON FUNCTION platform.record_orbit_servicenow_request(text, text, jsonb) FROM PUBLIC;
GRANT USAGE ON SCHEMA platform TO role_orbit_api;
GRANT EXECUTE ON FUNCTION platform.record_orbit_servicenow_request(text, text, jsonb) TO role_orbit_api;

COMMIT;
