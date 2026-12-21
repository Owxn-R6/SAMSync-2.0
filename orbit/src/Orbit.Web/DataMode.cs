// Issue #140: whether ORBIT shows the live database or the separate demo one, as set in the admin console.
// The switch lives in the LIVE database (shared.app_settings, row data_mode). Signing in always uses live.
// If it can't be read, or it says demo and there's no demo database, ORBIT shows nothing rather than live data.
// KEEP IN STEP: backend/SamSyncOrbit.SharedData/DataMode.cs reads the same row for SAMSync.
using System;
using Npgsql;

public sealed class DataMode
{
    public const string Live = "live", Demo = "demo";
    readonly NpgsqlDataSource live;
    readonly TimeSpan cacheFor;
    readonly object gate = new object();
    string mode; DateTime readAt;

    public DataMode(NpgsqlDataSource live, TimeSpan? cacheFor = null) { this.live = live; this.cacheFor = cacheFor ?? TimeSpan.FromSeconds(5); }

    // "live" or "demo", or null when it can't be told
    public string Now()
    {
        lock (gate)
        {
            if (mode != null && DateTime.UtcNow - readAt < cacheFor) return mode;
            mode = null;
            try
            {
                using (var cmd = live.CreateCommand("SELECT value FROM shared.app_settings WHERE key = 'data_mode'"))
                {
                    var value = cmd.ExecuteScalar() as string;
                    if (value == Live || value == Demo) { mode = value; readAt = DateTime.UtcNow; }
                }
            }
            catch (Exception e) when (e is NpgsqlException || e is InvalidOperationException || e is TimeoutException) { }
            return mode;
        }
    }
}
