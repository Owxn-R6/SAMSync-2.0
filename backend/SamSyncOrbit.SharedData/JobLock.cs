using System.Collections.Concurrent;
using Npgsql;

namespace SamSyncOrbit.SharedData;

/// <summary>Issue #27: lets only one replica at a time run a named job.</summary>
public interface IJobLock
{
    /// <summary>Dispose the result to release. With <paramref name="wait"/> false, returns null if someone else holds the lock.</summary>
    Task<IAsyncDisposable?> AcquireAsync(string job, bool wait, CancellationToken ct);
}

/// <summary>No database: there is only this process to keep apart.</summary>
public sealed class LocalJobLock : IJobLock
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();

    public async Task<IAsyncDisposable?> AcquireAsync(string job, bool wait, CancellationToken ct)
    {
        var gate = _gates.GetOrAdd(job, _ => new SemaphoreSlim(1, 1));
        return await gate.WaitAsync(wait ? Timeout.Infinite : 0, ct) ? new Release(gate) : null;
    }

    private sealed class Release(SemaphoreSlim gate) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            gate.Release();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// A PostgreSQL session advisory lock on its own unpooled connection, so closing it (or losing it) always releases the lock.
/// shortcut: a connection that drops mid-job frees the lock while the job carries on; use a lease with fencing if that bites.
/// </summary>
public sealed class PostgresJobLock(string connectionString) : IJobLock
{
    private readonly string _connectionString =
        new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false, KeepAlive = 30 }.ConnectionString;

    public async Task<IAsyncDisposable?> AcquireAsync(string job, bool wait, CancellationToken ct)
    {
        var conn = new NpgsqlConnection(_connectionString);
        try
        {
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(wait
                ? "SELECT pg_advisory_lock(hashtextextended(@job, 0)) IS NOT NULL"
                : "SELECT pg_try_advisory_lock(hashtextextended(@job, 0))", conn);
            cmd.CommandTimeout = wait ? 0 : 30;
            cmd.Parameters.AddWithValue("job", job);
            if (await cmd.ExecuteScalarAsync(ct) is true) return conn;
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
        await conn.DisposeAsync();
        return null;
    }
}
