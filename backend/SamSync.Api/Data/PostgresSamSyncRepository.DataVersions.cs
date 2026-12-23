using System.Data;
using Microsoft.EntityFrameworkCore;

namespace SamSync.Api.Data;

// Issue #181: cheap change detection for the lists the app reloads in the background.
public sealed partial class PostgresSamSyncRepository
{
    // The tables each list reads. shortcut: joins used only for a display name (shared.users, shared.accounts) are left out,
    // because sign-ins and syncs touch them all the time; the app still revalidates every list every 10 minutes for those.
    // KEEP IN STEP with the Get*Async methods behind each list and the keys in SamSyncDataProvider.tsx.
    public static readonly IReadOnlyDictionary<string, string[]> ListTables = new Dictionary<string, string[]>
    {
        ["accounts"] = ["shared.accounts", "samsync.account_profiles", "samsync.lookup_catalog", "samsync.hot_customer_periods"],
        ["renewals"] = ["shared.account_renewals", "shared.renewal_products"],
        ["contacts"] = ["shared.contacts", "shared.connector_records"],
        ["account-products"] = ["shared.account_products", "shared.products", "shared.renewal_products"],
        ["consultancy"] = ["samsync.consultancy_projects"],
        ["tasks"] = ["samsync.consultancy_tasks", "samsync.consultancy_projects"],
        ["documents"] = ["samsync.documents", "samsync.document_recommendations", "samsync.consultancy_projects"],
        ["cases"] = ["shared.cases", "shared.case_summaries", "shared.contacts"],
        ["mappings"] = ["shared.account_identifiers", "shared.connector_records", "shared.platform_connections"],
        ["users"] = ["shared.users"],
        ["notes"] = ["shared.timeline_notes"],
    };

    public async Task<IReadOnlyDictionary<string, long>?> GetDataVersionsAsync(CancellationToken ct = default)
    {
        if (!db.Database.IsNpgsql()) return null;
        // PostgreSQL's own per-table write counters: one small query, no triggers or schema change. They lag a commit by up
        // to a few seconds and reset when the server restarts; either only costs one extra reload.
        var connection = db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened) await connection.OpenAsync(ct);
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT schemaname || '.' || relname, n_tup_ins + n_tup_upd + n_tup_del FROM pg_stat_user_tables WHERE schemaname IN ('shared', 'samsync')";
            var writes = new Dictionary<string, long>();
            await using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct)) writes[reader.GetString(0)] = reader.GetInt64(1);
            }
            return ListTables.ToDictionary(l => l.Key, l => l.Value.Sum(t => writes.GetValueOrDefault(t)));
        }
        finally
        {
            if (opened) await connection.CloseAsync();
        }
    }
}
