-- =============================================================================
-- 050_drop_orbit_read_snapshots.sql
-- Issue #23. orbit.read_snapshots (db/009) fed the old ORBIT's screens from demo
-- blobs. ORBIT was rebuilt in orbit/ and nothing reads or writes the table now.
-- Safe to run multiple times.
-- =============================================================================

DROP TABLE IF EXISTS orbit.read_snapshots;
