namespace Sync.ServiceMonitor;

/// <summary>
/// Runs as SYSTEM from a copy of the agent (--apply-update). Installs, waits for the new version to reach Sync, and
/// otherwise puts the last good one back. Each step is written down first so a reboot resumes it.
/// </summary>
public sealed class Updater(
    UpdateFiles files,
    IUpdateSystem system,
    IReadOnlyDictionary<string, string> keys,
    string configPath,
    TimeProvider? clock = null)
{
#if MONITOR_TEST_BUILD
    public static readonly TimeSpan HealthWait = TimeSpan.FromSeconds(90);
#else
    public static readonly TimeSpan HealthWait = TimeSpan.FromMinutes(10);
#endif

    private const string Unhealthy = "The new version did not reach Sync.";
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private bool _rollingBack;

    public async Task RunAsync()
    {
        files.Ensure();
        using var only = files.TryLock();
        if (only is null) return;

        var state = files.Read<UpdateState>(files.State);
        if (state is not { State: UpdateStates.Installing, PreviousVersion: { } previous })
        {
            system.DeleteUpdaterTask();
            return;
        }

        try
        {
            await ApplyAsync(state, previous);
        }
        catch (Exception ex)
        {
            // Before Finish, which deletes update.msi
            if (_rollingBack) await EnsureInstalledAsync();
            if (ex is InvalidDataException)
            {
                Finish(state, UpdateStates.Failed, ex.Message);
                return;
            }

            Log(ex);
            Finish(state, UpdateStates.Failed, "The updater hit an unexpected error.");
            system.StartService();
        }
    }

    /// <summary>
    /// A rollback that went wrong may have left no monitor at all. Install a verified one: the earlier version, else the
    /// new one. Where a monitor is still installed this changes nothing (Windows Installer refuses the lower version).
    /// </summary>
    private async Task EnsureInstalledAsync()
    {
        foreach (var (msi, offer) in new[] { (files.LastGoodMsi, files.LastGoodOffer), (files.Msi, files.Offer) })
        {
            try
            {
                var release = files.Read<UpdateOffer>(offer) ?? throw new InvalidDataException("The release details are missing.");
                using var held = UpdateFiles.OpenVerified(msi, release, keys, out _);
                if (Succeeded(await InstallAsync(msi))) break;
            }
            catch (Exception ex)
            {
                Log(ex);
            }
        }

        system.StartService();
    }

    private void Log(Exception ex)
    {
        try
        {
            File.AppendAllText(files.Log, $"{_clock.GetUtcNow():O} {ex}{Environment.NewLine}");
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Logging must never stop the recovery
        }
    }

    private async Task ApplyAsync(UpdateState state, string previous)
    {
        _rollingBack = state.Phase == UpdatePhases.RollingBack;
        var offer = files.Read<UpdateOffer>(files.Offer) ?? throw new InvalidDataException("The downloaded release is missing.");

        if (state.Phase == UpdatePhases.Staged)
        {
            using (UpdateFiles.OpenVerified(files.Msi, offer, keys, out var manifest))
            {
                if (manifest.Version != state.Version || !UpdateFiles.IsHigher(manifest.Version, previous))
                    throw new InvalidDataException("The offered version is not higher than the installed one.");
            }

            File.Copy(configPath, files.ConfigBackup, overwrite: true);
            state = Move(state, UpdatePhases.Installing);
        }

        if (state.Phase == UpdatePhases.Installing)
        {
            int exit;
            using (UpdateFiles.OpenVerified(files.Msi, offer, keys, out _))
            {
                exit = await InstallAsync(files.Msi);
            }

            if (!Succeeded(exit))
            {
                // Windows Installer has already put the old version back
                system.StartService();
                Finish(state, UpdateStates.Failed, $"The installer ended with code {exit}.");
                return;
            }

            state = Move(state, UpdatePhases.Waiting);
        }

        if (state.Phase == UpdatePhases.Waiting)
        {
            system.StartService();
            if (await HealthyAsync(state))
            {
                File.Copy(files.Msi, files.LastGoodMsi, overwrite: true); // a copy, so a reboot here can repeat it
                files.Write(files.LastGoodOffer, offer);
                Finish(state, UpdateStates.Healthy, null);
                return;
            }

            if (!HasLastGood(previous))
            {
                Finish(state, UpdateStates.Failed, $"{Unhealthy} There is no earlier installer to go back to.");
                return;
            }

            state = Move(state, UpdatePhases.RollingBack);
            _rollingBack = true;
        }

        if (state.Phase == UpdatePhases.RollingBack)
        {
            await RollBackAsync(state, previous);
        }
    }

    private async Task RollBackAsync(UpdateState state, string previous)
    {
        var good = files.Read<UpdateOffer>(files.LastGoodOffer) ?? throw new InvalidDataException("The earlier installer is missing.");
        using var held = UpdateFiles.OpenVerified(files.LastGoodMsi, good, keys, out var manifest);
        if (manifest.Version != previous) throw new InvalidDataException("The earlier installer is not the version that was running.");

        // Windows Installer will not install over a higher version, so remove the new one first
        var removed = await MsiAsync("/x", files.Msi);
        if (!Succeeded(removed) && removed != 1605 /* not installed: resumed after removing it */)
        {
            throw new InvalidDataException($"{Unhealthy} Removing it ended with code {removed}.");
        }

        try
        {
            File.Copy(files.ConfigBackup, configPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The monitor is removed at this point: putting it back matters more
            Log(ex);
        }

        var exit = await InstallAsync(files.LastGoodMsi);
        if (!Succeeded(exit))
        {
            throw new InvalidDataException($"{Unhealthy} Putting the old version back ended with code {exit}.");
        }

        system.StartService();
        Finish(state, UpdateStates.RolledBack, Unhealthy);
    }

    private bool HasLastGood(string previous)
    {
        try
        {
            var good = files.Read<UpdateOffer>(files.LastGoodOffer);
            if (good is null || !File.Exists(files.LastGoodMsi)) return false;
            using var _ = UpdateFiles.OpenVerified(files.LastGoodMsi, good, keys, out var manifest);
            return manifest.Version == previous;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private async Task<bool> HealthyAsync(UpdateState state)
    {
        var deadline = _clock.GetUtcNow() + HealthWait;
        while (true)
        {
            var mark = files.Read<HealthMark>(files.Healthy);
            if (mark is not null && mark.Version == state.Version && mark.At >= state.StartedAt) return true;
            if (_clock.GetUtcNow() >= deadline) return false;
            await system.DelayAsync(TimeSpan.FromSeconds(5));
        }
    }

    private Task<int> InstallAsync(string msi) => MsiAsync("/i", msi, "KEEP_SETTINGS=1");

    private async Task<int> MsiAsync(string action, string msi, params string[] properties)
    {
        for (var attempt = 0; ; attempt++)
        {
            var exit = system.Msiexec([action, msi, "/qn", "/norestart", "/l*", files.MsiLog, .. properties]);
            if (exit != 1618 /* another installation is running */ || attempt >= 20) return exit;
            await system.DelayAsync(TimeSpan.FromSeconds(30));
        }
    }

    // 3010 and 1641 mean "done, restart wanted". We never restart a customer's server.
    private static bool Succeeded(int exit) => exit is 0 or 3010 or 1641;

    private UpdateState Move(UpdateState state, string phase)
    {
        state = state with { Phase = phase };
        files.Write(files.State, state);
        return state;
    }

    private void Finish(UpdateState state, string outcome, string? error)
    {
        files.Write(files.State, state with { State = outcome, Error = error, Phase = null, Reported = false });
        File.Delete(files.Offer);
        File.Delete(files.Msi);
        system.DeleteUpdaterTask();
    }
}
