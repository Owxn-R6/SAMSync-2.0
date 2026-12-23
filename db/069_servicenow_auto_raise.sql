-- =============================================================================
-- 069_servicenow_auto_raise.sql (issue #21). Safe to run multiple times. Needs 054. Run before the new code.
--   - platform.record_orbit_servicenow_request, replacing 054's. Still only ever 'NotSent':
--       * a problem that comes back after its earlier case has closed gets a new request. Until then there is one per problem.
--       * the customer, assignment group, assignee and contact become ServiceNow ids when exactly one stored record has that
--         name. Otherwise the name stays, and the field is listed in the payload's not_matched.
--   - platform.servicenow_auto_raise: whether and when ORBIT may add requests by itself, one row per ServiceNow connection,
--     set in the Admin console. No row means off. ORBIT can only read it.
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
    v_key        text := 'orbit:case:' || v_entity || ':create';
    v_last       record;
    v_group      text;
    v_field      text;
    v_name       text;
    v_ids        text[];
    v_unmatched  text[] := '{}';
    v_id         uuid;
BEGIN
    -- Two customers with the same name: neither is picked
    SELECT min(a.id::text)::uuid, min(a.servicenow_account_id) INTO v_account, v_sn_account
      FROM shared.accounts a WHERE a.name = p_customer AND a.archived_at IS NULL
    HAVING count(*) = 1;

    -- The same choice of connection as SAMSync's own requests: the customer's own first
    SELECT c.id INTO v_connection
      FROM shared.platform_connections c
     WHERE c.archived_at IS NULL AND c.platform_type = 'ServiceNow' AND (c.account_id IS NULL OR c.account_id = v_account)
     ORDER BY (c.account_id IS NOT DISTINCT FROM v_account) DESC, c.is_enabled DESC, c.created_at
     LIMIT 1;
    IF v_connection IS NULL THEN
        RAISE EXCEPTION 'Add a ServiceNow connection in the Admin console first.';
    END IF;

    -- The latest request for this problem
    SELECT j.id, j.status, COALESCE(j.external_id, '') AS external_id INTO v_last
      FROM platform.outbound_sync_jobs j
     WHERE j.source_app = 'orbit' AND j.entity_table = 'orbit.case_requests' AND j.entity_id = v_entity AND j.operation = 'Create'
     ORDER BY j.created_at DESC
     LIMIT 1;
    IF FOUND THEN
        IF v_last.status = 'Succeeded' OR v_last.external_id <> '' THEN
            -- Sent. A new request only once its case is known to have closed; one not brought in yet counts as open
            IF NOT EXISTS (SELECT 1 FROM shared.cases c
                            WHERE v_last.external_id <> '' AND v_last.external_id IN (c.servicenow_case_id, c.case_number) AND NOT c.is_active) THEN
                RETURN v_last.id;
            END IF;
            -- Named after the request it follows, so two people asking at once still make one
            v_key := v_key || ':after:' || v_last.id;
        ELSIF v_last.status = 'Processing' THEN
            RETURN v_last.id;
        ELSE
            v_id := v_last.id;
        END IF;
    END IF;

    -- With no group of its own, the first one the connector's cases dataset is filtered to
    -- KEEP IN STEP: the same pattern is in ServiceNowCaseFields.cs
    IF COALESCE(p_fields->>'assignment_group', '') = '' THEN
        SELECT btrim(split_part(substring(d.filter_config_json->>'query'
                   FROM '(?:^|\^)(?:OR|NQ)?assignment_group(?:\.name)?(?:=|IN)(?!javascript:)([^\^]+)'), ',', 1))
          INTO v_group
          FROM shared.connection_datasets d WHERE d.connection_id = v_connection AND d.dataset_key = 'cases';
        IF v_group <> '' THEN
            p_fields := p_fields || jsonb_build_object('assignment_group', v_group);
        END IF;
    END IF;

    -- Names become ids. A matched name is kept beside its id (contact_name and so on) for whoever checks the list
    p_fields := p_fields || jsonb_build_object('account', p_customer);
    FOREACH v_field IN ARRAY ARRAY['account', 'assignment_group', 'assigned_to', 'contact'] LOOP
        v_name := btrim(COALESCE(p_fields->>v_field, ''));
        CONTINUE WHEN v_name = '' OR v_name ~ '^[0-9a-f]{32}$';

        IF v_field = 'account' THEN
            v_ids := array_remove(ARRAY[NULLIF(btrim(v_sn_account), '')], NULL);
        ELSIF v_field = 'contact' THEN
            -- Only this customer's own people: the same name at another customer is somebody else
            SELECT array_agg(DISTINCT c.servicenow_contact_id) INTO v_ids
              FROM shared.contacts c
             WHERE c.account_id = v_account AND c.archived_at IS NULL AND c.servicenow_contact_id <> ''
               AND lower(btrim(c.full_name)) = lower(v_name);
        ELSE
            SELECT array_agg(DISTINCT x.id) INTO v_ids
              FROM (SELECT (r.payload_json->v_field)->>'value' AS id
                      FROM shared.connector_records r
                     WHERE r.connection_id = v_connection AND r.dataset_key = 'cases' AND r.archived_at IS NULL
                       AND lower(btrim((r.payload_json->v_field)->>'display_value')) = lower(v_name)
                    UNION ALL
                    SELECT u.servicenow_user_id
                      FROM shared.users u
                     WHERE v_field = 'assigned_to' AND u.is_active AND u.archived_at IS NULL
                       AND lower(btrim(u.full_name)) = lower(v_name)) x
             WHERE x.id <> '';
        END IF;

        IF cardinality(v_ids) = 1 THEN
            p_fields := p_fields || jsonb_build_object(v_field, v_ids[1], v_field || '_name', v_name);
        ELSE
            v_unmatched := array_append(v_unmatched, v_field);
        END IF;
    END LOOP;
    IF cardinality(v_unmatched) > 0 THEN
        -- Text, like every other field: ServiceNowCodes.cs reads a payload as plain text values
        p_fields := p_fields || jsonb_build_object('not_matched', array_to_string(v_unmatched, ', '));
    END IF;

    -- Not sent yet: the same request, with the latest words. Checked again here, in case it started sending since it was looked up
    IF v_id IS NOT NULL THEN
        UPDATE platform.outbound_sync_jobs SET payload_json = p_fields, connection_id = v_connection
         WHERE id = v_id AND status NOT IN ('Processing', 'Succeeded');
        RETURN v_id;
    END IF;

    INSERT INTO platform.outbound_sync_jobs (id, connection_id, source_app, entity_table, entity_id, operation, idempotency_key, payload_json, status)
    VALUES (gen_random_uuid(), v_connection, 'orbit', 'orbit.case_requests', v_entity, 'Create', v_key, p_fields, 'NotSent')
    ON CONFLICT (idempotency_key) DO UPDATE SET payload_json = EXCLUDED.payload_json, connection_id = EXCLUDED.connection_id
    RETURNING id INTO v_id;
    RETURN v_id;
END $$;

REVOKE ALL ON FUNCTION platform.record_orbit_servicenow_request(text, text, jsonb) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION platform.record_orbit_servicenow_request(text, text, jsonb) TO role_orbit_api;

CREATE TABLE IF NOT EXISTS platform.servicenow_auto_raise (
    connection_id            uuid PRIMARY KEY REFERENCES shared.platform_connections(id) ON DELETE CASCADE,
    is_on                    boolean NOT NULL DEFAULT false,
    -- Only problems found after this are raised. Set again each time it's switched on, or made to cover more while on
    switched_on_at           timestamptz,
    switched_on_by_user_id   uuid REFERENCES shared.users(id),
    all_customers            boolean NOT NULL DEFAULT true,
    account_ids              uuid[] NOT NULL DEFAULT '{}',   -- the chosen customers when all_customers is false
    include_amber            boolean NOT NULL DEFAULT false, -- false: red problems only
    -- The part before the "|" of an ORBIT problem's key. KEEP IN STEP: ServiceNowAutoRaise.AllKinds, and Key in ORBIT's TechHealth.cs
    kinds                    text[] NOT NULL DEFAULT ARRAY['extender', 'extender-release', 'connector', 'agents', 'coverage', 'arriving']
                             CHECK (kinds <@ ARRAY['extender', 'extender-release', 'connector', 'agents', 'coverage', 'arriving']),
    readings_before_raising  int NOT NULL DEFAULT 2 CHECK (readings_before_raising BETWEEN 1 AND 10),
    max_per_customer_per_day int NOT NULL DEFAULT 2 CHECK (max_per_customer_per_day BETWEEN 1 AND 10),
    max_per_day              int NOT NULL DEFAULT 10 CHECK (max_per_day BETWEEN 1 AND 50),
    updated_at               timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id       uuid REFERENCES shared.users(id),
    CHECK (NOT is_on OR switched_on_at IS NOT NULL)
);

GRANT SELECT, INSERT, UPDATE ON platform.servicenow_auto_raise TO role_admin_api;
GRANT SELECT ON platform.servicenow_auto_raise TO role_orbit_api;

COMMIT;
