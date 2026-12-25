// Issue #565: the admin console's Scheduled jobs page. ORBIT's timed pass over the stored readings records each run in the LIVE
// database (platform.scheduled_job_state, db/126), and the page's Run now leaves an ask there that ORBIT takes within a minute.
// One pass at a time: a Run now while the timer's pass is going (or the other way round) is skipped, never run twice.
// Recording never stops the pass: before db/126 it just isn't recorded. Never an error's text, which could name a customer.
// KEEP IN STEP: backend/SamSyncOrbit.SharedData/ScheduledJobState.cs writes the same rows for Sync.
using System;
using System.Threading;
using Npgsql;

public sealed class ScheduledJob
{
    public const string StoredReadingsKey = "orbit.stored-readings";
    readonly NpgsqlDataSource live;
    readonly string key;
    int busy;

    public ScheduledJob(NpgsqlDataSource live, string key) { this.live = live; this.key = key; }

    // True once per ask from the admin console: taking it clears it, so two copies of ORBIT never both run it
    public bool Asked()
    {
        try { using (var cmd = live.CreateCommand("UPDATE platform.scheduled_job_state SET run_requested_at = NULL WHERE job_key = $1 AND run_requested_at IS NOT NULL")) { cmd.Parameters.AddWithValue(key); return cmd.ExecuteNonQuery() > 0; } }
        catch (Exception e) when (e is NpgsqlException || e is InvalidOperationException || e is TimeoutException) { return false; }
    }

    // Runs the pass unless one is already going (false). pass says whether it went well
    public bool Run(Func<bool> pass)
    {
        if (Interlocked.Exchange(ref busy, 1) == 1) return false;
        try
        {
            Write("INSERT INTO platform.scheduled_job_state AS s (job_key, last_started_at, last_status) VALUES ($1, now(), 'running') ON CONFLICT (job_key) DO UPDATE SET last_started_at = now(), last_finished_at = NULL, last_status = 'running', last_message = NULL", null);
            bool ok = false;
            try { ok = pass(); }
            finally { Write("UPDATE platform.scheduled_job_state SET last_finished_at = now(), last_status = $2, last_message = $3 WHERE job_key = $1", ok ? "succeeded" : "failed"); }
            return true;
        }
        finally { Volatile.Write(ref busy, 0); }
    }

    void Write(string sql, string status)
    {
        try
        {
            using (var cmd = live.CreateCommand(sql))
            {
                cmd.Parameters.AddWithValue(key);
                if (status != null) { cmd.Parameters.AddWithValue(status); cmd.Parameters.AddWithValue(status == "failed" ? (object)"ORBIT couldn't finish taking in the stored readings. ORBIT's log has the reason." : DBNull.Value); }
                cmd.ExecuteNonQuery();
            }
        }
        catch (Exception e) when (e is NpgsqlException || e is InvalidOperationException || e is TimeoutException) { }
    }
}
