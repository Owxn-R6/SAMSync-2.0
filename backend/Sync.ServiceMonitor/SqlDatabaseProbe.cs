using System.Data;
using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace Sync.ServiceMonitor;

public interface IDatabaseProbe
{
    Task<DatabaseStatusPayload?> ProbeAsync(DatabaseProbeOptions? options, CancellationToken ct);
}

public sealed class SqlDatabaseProbe : IDatabaseProbe
{
    public async Task<DatabaseStatusPayload?> ProbeAsync(DatabaseProbeOptions? options, CancellationToken ct)
    {
        if (options is null || string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return null;
        }

        var timeout = Math.Clamp(options.TimeoutSeconds, 1, 30);
        var requested = (options.Databases ?? [])
            .Select(d => d?.Trim())
            .Where(d => !string.IsNullOrEmpty(d))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToArray();

        var sw = Stopwatch.StartNew();
        try
        {
            var csb = new SqlConnectionStringBuilder(options.ConnectionString) { ConnectTimeout = timeout };
            await using var conn = new SqlConnection(csb.ConnectionString);
            await conn.OpenAsync(ct);

            await using var cmd = conn.CreateCommand();
            cmd.CommandTimeout = timeout;

            if (requested.Length > 0)
            {
                var paramNames = new string[requested.Length];
                for (var i = 0; i < requested.Length; i++)
                {
                    var paramName = $"@db{i}";
                    paramNames[i] = paramName;
                    cmd.Parameters.Add(new SqlParameter(paramName, SqlDbType.NVarChar, 128) { Value = requested[i] });
                }
                cmd.CommandText = $"SELECT name, state_desc FROM sys.databases WHERE name IN ({string.Join(", ", paramNames)})";
            }
            else
            {
                cmd.CommandText = "SELECT name, state_desc FROM sys.databases WHERE name = DB_NAME()";
            }

            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                found[reader.GetString(0)] = reader.GetString(1);
            }

            sw.Stop();
            var latencyMs = (int)sw.ElapsedMilliseconds;
            var checks = new List<DatabaseCheckPayload>();

            if (requested.Length > 0)
            {
                foreach (var dbName in requested)
                {
                    var state = found.TryGetValue(dbName, out var s) ? s : "MISSING";
                    checks.Add(new DatabaseCheckPayload(dbName, state));
                }
            }
            else
            {
                foreach (var kv in found)
                {
                    checks.Add(new DatabaseCheckPayload(kv.Key, kv.Value));
                }
            }

            var anyNotOnline = checks.Any(c => !string.Equals(c.State, "ONLINE", StringComparison.OrdinalIgnoreCase));
            var status = anyNotOnline ? "Red" : latencyMs >= 1000 ? "Amber" : "Green";
            return new DatabaseStatusPayload(true, latencyMs, status, null, checks);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            sw.Stop();
            return new DatabaseStatusPayload(false, (int)sw.ElapsedMilliseconds, "Red", FormatSafeError(ex), []);
        }
    }

    private static string FormatSafeError(Exception ex) => ex switch
    {
        SqlException sqlEx => $"SQL probe failed (error {sqlEx.Number}).",
        TimeoutException or OperationCanceledException => "SQL probe timed out.",
        ArgumentException => "SQL probe configuration is invalid.",
        _ => "SQL probe failed."
    };
}
