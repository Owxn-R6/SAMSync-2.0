-- 127_auto_engine_renewal_product_count.sql (issue #566). Safe to run more than once, on live and demo.
-- A second Snow Atlas reading whose licence quantity changed updates the licence count on the renewal's
-- product link (SnowAtlasAccountFill). db/073 granted the automation engine only SELECT and INSERT on
-- shared.renewal_products, so that save failed with "permission denied" and nothing from the reading was kept.
-- This lets it update that one column.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT UPDATE (license_count) ON shared.renewal_products TO role_auto_engine;
    END IF;
END $$;
