-- =============================================================================
-- 095_vendor_case_links.sql (issue #484). Safe to run more than once.
--   shared.vendor_case_links: a vendor case (e.g. Flexera) linked by hand to a customer case, where the Vendor Reference
--   (shared.cases.customer_reference, db/026) doesn't already link them. Links found from the reference are worked out
--   when the cases are read and never stored. Nothing here is sent to ServiceNow or Flexera.
--   Separate from problem records' case links (issue #485).
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS shared.vendor_case_links (
    vendor_case_id      uuid        NOT NULL REFERENCES shared.cases(id) ON DELETE CASCADE,
    customer_case_id    uuid        NOT NULL REFERENCES shared.cases(id) ON DELETE CASCADE,
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    PRIMARY KEY (vendor_case_id, customer_case_id),
    CONSTRAINT ck_vendor_case_links_two_cases CHECK (vendor_case_id <> customer_case_id)
);

CREATE INDEX IF NOT EXISTS ix_vendor_case_links_customer_case ON shared.vendor_case_links (customer_case_id);

GRANT SELECT, INSERT, DELETE ON shared.vendor_case_links TO role_samsync_api;
GRANT SELECT ON shared.vendor_case_links TO role_orbit_api, role_admin_api;

COMMIT;
