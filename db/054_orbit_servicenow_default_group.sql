-- =============================================================================
-- 054_orbit_servicenow_default_group.sql (issue #21). Safe to run multiple times. Needs 051.
--   - platform.record_orbit_servicenow_request: a request with no assignment group gets the first one the ServiceNow
--     connector's cases dataset is filtered to. Still only ever 'NotSent'.
-- =============================================================================

BEGIN;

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
    v_group      text;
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

    -- With no group of its own, the first one the connector's cases dataset is filtered to
    -- KEEP IN STEP: the same pattern is in ServiceNowCaseFields.cs
    IF COALESCE(p_fields->>'assignment_group', '') = '' THEN
        SELECT btrim(split_part(substring(filter_config_json->>'query'
                   FROM '(?:^|\^)(?:OR|NQ)?assignment_group(?:\.name)?(?:=|IN)(?!javascript:)([^\^]+)'), ',', 1))
          INTO v_group
          FROM shared.connection_datasets
         WHERE connection_id = v_connection AND dataset_key = 'cases';
        IF v_group <> '' THEN
            p_fields := p_fields || jsonb_build_object('assignment_group', v_group);
        END IF;
    END IF;

    INSERT INTO platform.outbound_sync_jobs (id, connection_id, source_app, entity_table, entity_id, operation, idempotency_key, payload_json, status)
    VALUES (gen_random_uuid(), v_connection, 'orbit', 'orbit.case_requests', v_entity, 'Create', 'orbit:case:' || v_entity || ':create', p_fields, 'NotSent')
    ON CONFLICT (idempotency_key) DO UPDATE SET payload_json = EXCLUDED.payload_json, connection_id = EXCLUDED.connection_id
    RETURNING id INTO v_id;
    RETURN v_id;
END $$;

COMMIT;
