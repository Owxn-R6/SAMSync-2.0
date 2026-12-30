using System.Data;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Data;

// Issue #181: cheap change detection for the lists the app loads, used by the API's list cache and the browser's refresh.
public sealed partial class PostgresSamSyncRepository
{
    // Every table each list reads, name-only joins included.
    // KEEP IN STEP with the Get*Async methods behind each list and the keys in SamSyncDataProvider.tsx.
    public static readonly IReadOnlyDictionary<string, string[]> ListTables = new Dictionary<string, string[]>
    {
        ["accounts"] = ["shared.accounts", "samsync.account_profiles", "samsync.account_platforms", "samsync.lookup_catalog", "samsync.hot_customer_periods", "shared.users"],
        ["renewals"] = ["shared.account_renewals", "shared.renewal_products", "shared.accounts", "shared.users"],
        ["contacts"] = ["shared.contacts", "shared.connector_records", "samsync.activity_contacts", "samsync.account_activities"],
        ["account-products"] = ["shared.account_products", "shared.products", "shared.renewal_products", "shared.accounts"],
        ["consultancy"] = ["samsync.consultancy_projects", "samsync.consultancy_tasks", "samsync.sow_lines", "shared.accounts", "shared.users"],
        ["tasks"] = ["samsync.consultancy_tasks", "samsync.consultancy_projects", "samsync.sow_lines", "shared.users"],
        ["documents"] = ["samsync.documents", "samsync.document_recommendations", "samsync.consultancy_projects", "shared.accounts", "shared.users"],
        ["cases"] = ["shared.cases", "shared.case_summaries", "shared.vendor_case_links", "shared.contacts", "shared.accounts", "shared.users"],
        ["mappings"] = ["shared.account_identifiers", "shared.connector_records", "shared.platform_connections", "shared.accounts"],
        ["users"] = ["shared.users"],
        ["notes"] = ["shared.timeline_notes", "shared.users"],
    };

    // Read through refDb, so in demo mode they live in the live database (issue #319).
    private static readonly string[] ReferenceTables = ["samsync.lookup_catalog", "shared.products"];

    public async Task<IReadOnlyDictionary<string, long>?> GetDataVersionsAsync(CancellationToken ct = default)
    {
        if (!db.Database.IsNpgsql()) return null;
        var writes = await TableWritesAsync(db, ct);
        if (!ReferenceEquals(refDb, db))
        {
            var reference = await TableWritesAsync(refDb, ct);
            foreach (var t in ReferenceTables) writes[t] = reference.GetValueOrDefault(t);
        }
        return ListTables.ToDictionary(l => l.Key, l => l.Value.Sum(t => writes.GetValueOrDefault(t)));
    }

    /// <summary>
    /// PostgreSQL's own per-table write counters, whoever wrote (ORBIT, sync jobs, automation): one small query, no triggers.
    /// They reach the view up to a few seconds after a commit and reset when the server restarts; neither loses a change.
    /// </summary>
    private static async Task<Dictionary<string, long>> TableWritesAsync(SamSyncDbContext context, CancellationToken ct)
    {
        var connection = context.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened) await connection.OpenAsync(ct);
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT schemaname || '.' || relname, n_tup_ins + n_tup_upd + n_tup_del FROM pg_stat_user_tables WHERE schemaname IN ('shared', 'samsync')";
            var writes = new Dictionary<string, long>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) writes[reader.GetString(0)] = reader.GetInt64(1);
            return writes;
        }
        finally
        {
            if (opened) await connection.CloseAsync();
        }
    }
}
