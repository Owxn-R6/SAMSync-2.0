using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;

namespace Orbit.Api.Data;

/// <summary>
/// On PostgreSQL startup, ensures orbit.read_snapshots exists, applies the shared accounts
/// (shared.accounts + account_identifiers + samsync.account_profiles + orbit.engagement_snapshots),
/// and migrates DemoData/*.json route payloads into orbit.read_snapshots idempotently.
/// </summary>
public sealed class OrbitBootstrapService(
    IServiceScopeFactory scopeFactory,
    IWebHostEnvironment env,
    TimeProvider clock,
    ILogger<OrbitBootstrapService> logger) : IHostedService
{
    private const string EnsureSchemaAndSharedAccountsSql = """
        CREATE TABLE IF NOT EXISTS orbit.read_snapshots (
            route        text NOT NULL,
            query_key    text NOT NULL DEFAULT '_',
            payload_json jsonb NOT NULL,
            captured_at  timestamptz NOT NULL DEFAULT now(),
            source       text NOT NULL DEFAULT 'postgres',
            updated_at   timestamptz NOT NULL DEFAULT now(),
            PRIMARY KEY (route, query_key)
        );

        INSERT INTO shared.accounts (id, name, softcat_acct_code, primary_snow_id, is_lapsed, is_active)
        VALUES
            ('0bb17000-0000-4000-8000-000000000001', 'Contoso Pharma', 'DEMO-ORBIT-01', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000002', 'Fabrikam Bank', 'DEMO-ORBIT-02', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000003', 'Adatum Borough Council', 'DEMO-ORBIT-03', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000004', 'Proseware University', 'DEMO-ORBIT-04', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000005', 'Alpine Ski House', 'DEMO-ORBIT-05', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000006', 'Blue Yonder Airlines', 'DEMO-ORBIT-06', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000007', 'Margies Travel', 'DEMO-ORBIT-07', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000008', 'Tailwind Traders', 'DEMO-ORBIT-08', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000009', 'Contoso Motors Ltd', 'DEMO-ORBIT-09', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000010', 'University of Northwind', 'DEMO-ORBIT-10', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000011', 'Fabrikam Water Services', 'DEMO-ORBIT-11', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000012', 'Woodgrove Building Society', 'DEMO-ORBIT-12', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000013', 'Wide World University', 'DEMO-ORBIT-13', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000014', 'Litware Cleaning UK', 'DEMO-ORBIT-14', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000015', 'Contoso Retail', 'DEMO-ORBIT-15', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000016', 'Fabrikam Health', 'DEMO-ORBIT-16', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000017', 'Tailspin Councils', 'DEMO-ORBIT-17', NULL, false, true),
            ('0bb17000-0000-4000-8000-000000000018', 'Northwind Logistics', 'DEMO-ORBIT-18', NULL, false, true)
        ON CONFLICT (id) DO NOTHING;

        INSERT INTO samsync.account_profiles (account_id, customer_type, is_managed_service, device_count)
        VALUES
            ('0bb17000-0000-4000-8000-000000000001', 'Platform', true, 1284),
            ('0bb17000-0000-4000-8000-000000000002', 'Platform', true, 1284),
            ('0bb17000-0000-4000-8000-000000000003', 'Platform', true, 1284),
            ('0bb17000-0000-4000-8000-000000000004', 'Platform', true, 1284),
            ('0bb17000-0000-4000-8000-000000000005', 'Platform', true, 1284),
            ('0bb17000-0000-4000-8000-000000000006', 'Platform', true, 1284),
            ('0bb17000-0000-4000-8000-000000000007', 'Platform', true, 1284),
            ('0bb17000-0000-4000-8000-000000000008', 'Platform', true, 1284),
            ('0bb17000-0000-4000-8000-000000000009', 'Platform', true, 2350),
            ('0bb17000-0000-4000-8000-000000000010', 'Platform', true, 2350),
            ('0bb17000-0000-4000-8000-000000000011', 'Platform', true, 2350),
            ('0bb17000-0000-4000-8000-000000000012', 'Platform', true, 1340),
            ('0bb17000-0000-4000-8000-000000000013', 'Platform', true, 1340),
            ('0bb17000-0000-4000-8000-000000000014', 'Platform', true, 1340),
            ('0bb17000-0000-4000-8000-000000000015', 'Platform', true, 1125),
            ('0bb17000-0000-4000-8000-000000000016', 'Platform', true, 1125),
            ('0bb17000-0000-4000-8000-000000000017', 'Platform', true, 1758),
            ('0bb17000-0000-4000-8000-000000000018', 'Platform', true, 1757)
        ON CONFLICT (account_id) DO NOTHING;

        INSERT INTO shared.account_identifiers (account_id, identifier_type, identifier_value, external_name, site_scope, is_primary, mapping_status)
        VALUES
            ('0bb17000-0000-4000-8000-000000000001', 'orbit_legacy_key', 'atlas:contoso-pharma', 'Contoso Pharma', 'SnowAtlas', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000001', 'snow_atlas_slug', 'contoso-pharma', 'Contoso Pharma', 'SnowAtlas', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000002', 'orbit_legacy_key', 'atlas:fabrikam-bank', 'Fabrikam Bank', 'SnowAtlas', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000002', 'snow_atlas_slug', 'fabrikam-bank', 'Fabrikam Bank', 'SnowAtlas', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000003', 'orbit_legacy_key', 'atlas:adatum-council', 'Adatum Borough Council', 'SnowAtlas', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000003', 'snow_atlas_slug', 'adatum-council', 'Adatum Borough Council', 'SnowAtlas', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000004', 'orbit_legacy_key', 'atlas:proseware-uni', 'Proseware University', 'SnowAtlas', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000004', 'snow_atlas_slug', 'proseware-uni', 'Proseware University', 'SnowAtlas', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000005', 'orbit_legacy_key', 'atlas:alpine-ski-house', 'Alpine Ski House', 'SnowAtlas', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000005', 'snow_atlas_slug', 'alpine-ski-house', 'Alpine Ski House', 'SnowAtlas', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000006', 'orbit_legacy_key', 'atlas:blue-yonder-air', 'Blue Yonder Airlines', 'SnowAtlas', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000006', 'snow_atlas_slug', 'blue-yonder-air', 'Blue Yonder Airlines', 'SnowAtlas', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000007', 'orbit_legacy_key', 'atlas:margies-travel', 'Margies Travel', 'SnowAtlas', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000007', 'snow_atlas_slug', 'margies-travel', 'Margies Travel', 'SnowAtlas', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000008', 'orbit_legacy_key', 'atlas:tailwind-traders', 'Tailwind Traders', 'SnowAtlas', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000008', 'snow_atlas_slug', 'tailwind-traders', 'Tailwind Traders', 'SnowAtlas', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000009', 'orbit_legacy_key', 'spe:spe2:Contoso Motors Ltd', 'Contoso Motors Ltd', 'spe2', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000009', 'snow_slm_customer_name', 'spe2:Contoso Motors Ltd', 'Contoso Motors Ltd', 'spe2', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000010', 'orbit_legacy_key', 'spe:spe2:University of Northwind', 'University of Northwind', 'spe2', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000010', 'snow_slm_customer_name', 'spe2:University of Northwind', 'University of Northwind', 'spe2', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000011', 'orbit_legacy_key', 'spe:spe2:Fabrikam Water Services', 'Fabrikam Water Services', 'spe2', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000011', 'snow_slm_customer_name', 'spe2:Fabrikam Water Services', 'Fabrikam Water Services', 'spe2', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000012', 'orbit_legacy_key', 'spe:spe3:Woodgrove Building Society', 'Woodgrove Building Society', 'spe3', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000012', 'snow_slm_customer_name', 'spe3:Woodgrove Building Society', 'Woodgrove Building Society', 'spe3', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000013', 'orbit_legacy_key', 'spe:spe3:Wide World University', 'Wide World University', 'spe3', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000013', 'snow_slm_customer_name', 'spe3:Wide World University', 'Wide World University', 'spe3', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000014', 'orbit_legacy_key', 'spe:spe3:Litware Cleaning UK', 'Litware Cleaning UK', 'spe3', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000014', 'snow_slm_customer_name', 'spe3:Litware Cleaning UK', 'Litware Cleaning UK', 'spe3', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000015', 'orbit_legacy_key', 'spe:spe4:Contoso Retail', 'Contoso Retail', 'spe4', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000015', 'snow_slm_customer_name', 'spe4:Contoso Retail', 'Contoso Retail', 'spe4', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000016', 'orbit_legacy_key', 'spe:spe4:Fabrikam Health', 'Fabrikam Health', 'spe4', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000016', 'snow_slm_customer_name', 'spe4:Fabrikam Health', 'Fabrikam Health', 'spe4', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000017', 'orbit_legacy_key', 'spe:spe5:Tailspin Councils', 'Tailspin Councils', 'spe5', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000017', 'snow_slm_customer_name', 'spe5:Tailspin Councils', 'Tailspin Councils', 'spe5', false, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000018', 'orbit_legacy_key', 'spe:spe5:Northwind Logistics', 'Northwind Logistics', 'spe5', true, 'Mapped'),
            ('0bb17000-0000-4000-8000-000000000018', 'snow_slm_customer_name', 'spe5:Northwind Logistics', 'Northwind Logistics', 'spe5', false, 'Mapped')
        ON CONFLICT (identifier_type, identifier_value) DO NOTHING;

        INSERT INTO orbit.engagement_snapshots (account_id, snapshot_date, engagement_score, setup_depth_score, data_json)
        VALUES
            ('0bb17000-0000-4000-8000-000000000001', CURRENT_DATE, 27, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000002', CURRENT_DATE, 56, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000003', CURRENT_DATE, 95, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000004', CURRENT_DATE, 100, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000005', CURRENT_DATE, 27, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000006', CURRENT_DATE, 56, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000007', CURRENT_DATE, 95, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000008', CURRENT_DATE, 100, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000009', CURRENT_DATE, 94, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000010', CURRENT_DATE, 59, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000011', CURRENT_DATE, 90, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000012', CURRENT_DATE, 24, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000013', CURRENT_DATE, 94, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000014', CURRENT_DATE, 59, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000015', CURRENT_DATE, 90, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000016', CURRENT_DATE, 51, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000017', CURRENT_DATE, 100, 0, '{"source":"postgres"}'::jsonb),
            ('0bb17000-0000-4000-8000-000000000018', CURRENT_DATE, 53, 0, '{"source":"postgres"}'::jsonb)
        ON CONFLICT (account_id, snapshot_date) DO NOTHING;

        INSERT INTO shared.audit_log (actor_user_id, source_app, action, entity_schema, entity_table, entity_id, diff_json)
        SELECT NULL, 'orbit', 'seed.demo_accounts', 'shared', 'accounts', NULL, '{"source":"OrbitBootstrapService"}'::jsonb
        WHERE NOT EXISTS (SELECT 1 FROM shared.audit_log WHERE source_app = 'orbit' AND action = 'seed.demo_accounts');
        """;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var orbit = scope.ServiceProvider.GetService<OrbitDbContext>();
            var platform = scope.ServiceProvider.GetService<PlatformDbContext>();
            if (orbit is null || platform is null)
            {
                return;
            }

            // 1. Ensure orbit.read_snapshots and all 18 shared accounts + profiles exist idempotently
            var conn = orbit.Database.GetDbConnection();
            if (conn.State != ConnectionState.Open)
            {
                await conn.OpenAsync(cancellationToken);
            }
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = EnsureSchemaAndSharedAccountsSql;
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }

            // 2. Migrate any missing route snapshots from DemoData/*.json into orbit.read_snapshots
            var folder = Path.Combine(env.ContentRootPath, "DemoData");
            var seeded = 0;
            if (Directory.Exists(folder))
            {
                var capturedAt = clock.GetUtcNow();
                var metaFile = Path.Combine(folder, "_meta.json");
                if (File.Exists(metaFile))
                {
                    using var metaDoc = JsonDocument.Parse(await File.ReadAllTextAsync(metaFile, cancellationToken));
                    if (metaDoc.RootElement.TryGetProperty("capturedAt", out var at) &&
                        at.TryGetDateTimeOffset(out var when))
                    {
                        capturedAt = when;
                    }
                }

                var existingList = await orbit.ReadSnapshots.AsNoTracking()
                    .Select(r => new { r.Route, r.QueryKey })
                    .ToListAsync(cancellationToken);
                var existingKeys = new HashSet<(string Route, string QueryKey)>(
                    existingList.Select(x => (x.Route, x.QueryKey)));

                var now = clock.GetUtcNow();
                var toInsert = new List<OrbitReadSnapshot>();

                foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (string.Equals(name, "_meta", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var route = name.Replace('.', '/');
                    using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(file, cancellationToken));
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        var queryKey = DemoReadModel.NormaliseQuery(prop.Name);
                        if (!existingKeys.Add((route, queryKey)))
                        {
                            continue;
                        }

                        toInsert.Add(new OrbitReadSnapshot
                        {
                            Route = route,
                            QueryKey = queryKey,
                            PayloadJson = prop.Value.GetRawText(),
                            CapturedAt = capturedAt,
                            Source = "postgres",
                            UpdatedAt = now
                        });
                    }
                }

                if (toInsert.Count > 0)
                {
                    orbit.ReadSnapshots.AddRange(toInsert);
                    await orbit.SaveChangesAsync(cancellationToken);
                    seeded = toInsert.Count;
                }
            }

            var accountCount = await platform.Accounts.CountAsync(a => a.ArchivedAt == null, cancellationToken);
            var snapshotTotal = await orbit.ReadSnapshots.CountAsync(cancellationToken);
            logger.LogInformation(
                "ORBIT DB bootstrap complete: {Accounts} active shared account(s), {Seeded} snapshot(s) seeded into orbit.read_snapshots (total {Total}).",
                accountCount,
                seeded,
                snapshotTotal);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "OrbitBootstrapService encountered an error bootstrapping PostgreSQL shared accounts/snapshots.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
