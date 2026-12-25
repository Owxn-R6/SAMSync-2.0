-- =============================================================================
-- 141_sow_lines.sql
-- What a customer agreed to in a statement of work (SOW), and its history, on their consultancy project.
--   - samsync.sow_lines: one row for each thing that happened: signed, agreed, added later, left out and why, not included,
--     signed off. What was agreed is worked out from these rows, so there is no other copy to change.
--   - Rows can only be added. Nobody can change or delete one, not even the database's owner: a trigger refuses it. A mistake
--     is put right with a 'Taken back' row that points at it and says why, so both stay to be seen.
--   - Who typed it and when are always kept, and the database sets the time itself. The day it happened is typed.
--   - Who agreed it is a contact, never a typed name, so removing somebody's personal details (db/140) still works here
--     without changing a row.
-- Sync's API reads and adds. ORBIT and reports only read. Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

-- KEEP IN STEP: the kinds and types are also in SamSowLine (SowEntities.cs), SowCard.tsx and ORBIT's sow.js
CREATE TABLE IF NOT EXISTS samsync.sow_lines (
    id                    uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    -- No cascade on purpose: a project with a history can't be deleted from under it (Sync archives projects)
    project_id            uuid        NOT NULL REFERENCES samsync.consultancy_projects(id),
    kind                  text        NOT NULL CHECK (kind IN ('Signed', 'Agreed', 'Added', 'Left out', 'Not included', 'Signed off', 'Taken back')),
    item_type             text        NOT NULL DEFAULT '' CHECK (item_type IN ('', 'Devices', 'Extenders', 'Connector', 'Other')),
    item                  text        NOT NULL DEFAULT '' CHECK (char_length(item) <= 200),
    quantity              int         CHECK (quantity BETWEEN 1 AND 10000000),
    reason                text        NOT NULL DEFAULT '' CHECK (char_length(reason) <= 500),
    happened_on           date        NOT NULL,
    agreed_by_contact_id  uuid        REFERENCES shared.contacts(id),
    takes_back_id         uuid        REFERENCES samsync.sow_lines(id),
    recorded_at           timestamptz NOT NULL DEFAULT now(),
    recorded_by_user_id   uuid        NOT NULL REFERENCES shared.users(id),
    CONSTRAINT ck_sow_lines_item CHECK ((kind IN ('Signed', 'Signed off', 'Taken back')) = (item_type = '')),
    CONSTRAINT ck_sow_lines_name CHECK (item_type NOT IN ('Connector', 'Other') OR btrim(item) <> ''),
    CONSTRAINT ck_sow_lines_quantity CHECK (NOT (kind IN ('Agreed', 'Added') AND item_type IN ('Devices', 'Extenders')) OR quantity IS NOT NULL),
    CONSTRAINT ck_sow_lines_taken_back CHECK ((kind = 'Taken back') = (takes_back_id IS NOT NULL)),
    CONSTRAINT ck_sow_lines_reason CHECK (kind NOT IN ('Left out', 'Taken back') OR btrim(reason) <> '')
);
CREATE INDEX IF NOT EXISTS ix_sow_lines_project ON samsync.sow_lines (project_id, happened_on);
CREATE UNIQUE INDEX IF NOT EXISTS uq_sow_lines_taken_back ON samsync.sow_lines (takes_back_id) WHERE takes_back_id IS NOT NULL;

CREATE OR REPLACE FUNCTION samsync.sow_lines_only_grow() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'INSERT' THEN
        NEW.recorded_at := now();   -- when it was typed in is never up to whoever types it
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'The history of a statement of work can only be added to, never changed or deleted.' USING ERRCODE = 'restrict_violation';
END $$;

DROP TRIGGER IF EXISTS sow_lines_only_grow ON samsync.sow_lines;
CREATE TRIGGER sow_lines_only_grow BEFORE INSERT OR UPDATE OR DELETE ON samsync.sow_lines
    FOR EACH ROW EXECUTE FUNCTION samsync.sow_lines_only_grow();
DROP TRIGGER IF EXISTS sow_lines_never_emptied ON samsync.sow_lines;
CREATE TRIGGER sow_lines_never_emptied BEFORE TRUNCATE ON samsync.sow_lines
    FOR EACH STATEMENT EXECUTE FUNCTION samsync.sow_lines_only_grow();

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        REVOKE ALL ON samsync.sow_lines FROM role_samsync_api;
        GRANT SELECT, INSERT ON samsync.sow_lines TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        REVOKE ALL ON samsync.sow_lines FROM role_orbit_api;
        GRANT SELECT ON samsync.sow_lines TO role_orbit_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.sow_lines TO role_bi_ro;
    END IF;
END $$;

COMMIT;
