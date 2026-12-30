-- 167: mapping a ServiceNow account makes its import due now (PostgresSamSyncRepository.Mappings.cs), which needs this one column.
-- Without it the save fails since the apps got their own logins (087). Safe to run again.
GRANT UPDATE (last_polled_at) ON shared.connection_datasets TO role_samsync_api;
