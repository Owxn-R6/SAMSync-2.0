using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace Sync.ServiceMonitor;

/// <summary>What the heartbeat says about an update.</summary>
public sealed record UpdateReport(string Version, string State, string? Error);

/// <summary>The service's half of an update: download, verify, then hand over to the updater because the MSI stops the service.</summary>
public sealed class UpdateAgent(
    UpdateFiles files,
    IUpdateSystem system,
    IReadOnlyDictionary<string, string> keys,
    string installedVersion,
    ILogger logger,
    TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private bool _ready;

    public string InstalledVersion => installedVersion;

    /// <summary>The download in progress, if any. It runs beside the heartbeats.</summary>
    public Task Current { get; private set; } = Task.CompletedTask;

    private bool Ready()
    {
        if (_ready) return true;
        try
        {
            files.Ensure();
            return _ready = true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The update folder cannot be secured; updates are off.");
            return false;
        }
    }

    /// <summary>An update is being installed, so the updater is waiting to hear that a heartbeat got through.</summary>
    public bool Installing => TryReadState() is { State: UpdateStates.Installing };

    // Monitoring carries on whatever state the update files are in
    private UpdateState? TryReadState()
    {
        if (!Ready()) return null;
        try
        {
            return files.Read<UpdateState>(files.State);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not read the update state.");
            return null;
        }
    }

    public UpdateReport? Report()
    {
        var state = TryReadState();
        // "downloading" with no download running is left over from a restart: the next offer starts it again
        if (state is null || state.Reported || (state.State == UpdateStates.Downloading && Current.IsCompleted)) return null;
        return new UpdateReport(state.Version, state.State, state.Error);
    }

    /// <summary>Sync accepted a heartbeat: this tells a waiting updater that the new version works.</summary>
    public void HeartbeatAccepted(UpdateReport? sent)
    {
        if (!Ready()) return;
        try
        {
            files.Write(files.Healthy, new HealthMark(installedVersion, _clock.GetUtcNow()));

            // A finished state is told once. Repeating "failed" would undo an admin's Retry.
            var state = files.Read<UpdateState>(files.State);
            if (sent is not null && state is { Reported: false }
                && sent.State is UpdateStates.Healthy or UpdateStates.RolledBack or UpdateStates.Failed
                && sent.State == state.State && sent.Version == state.Version)
            {
                files.Write(files.State, state with { Reported = true });
            }

            Recover();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not record the update state.");
        }
    }

    /// <summary>Picks up an update that a crash or reboot left half done.</summary>
    private void Recover()
    {
        var state = files.Read<UpdateState>(files.State);
        if (state is not { State: UpdateStates.Installing }) return;

        var age = _clock.GetUtcNow() - state.StartedAt;
        if (age < TimeSpan.FromMinutes(5)) return;
        using (var idle = files.TryLock())
        {
            if (idle is null) return; // the updater is at work
        }

        // The lock is free again before the task starts, or the updater could find it taken and leave
        if (age < TimeSpan.FromHours(2))
        {
            try
            {
                system.RunUpdaterTask();
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not restart the updater.");
            }
        }

        files.Write(files.State, state with { State = UpdateStates.Failed, Error = "The update did not finish.", Phase = null, Reported = false });
        system.DeleteUpdaterTask();
    }

    private bool Busy() => !Current.IsCompleted || files.Read<UpdateState>(files.State) is { State: UpdateStates.Installing };

    public void Offer(UpdateOffer offer, IUpdateClient client, CancellationToken ct)
    {
        if (!Ready() || !UpdateManifest.IsVersion(offer.Version) || Busy()) return;

        UpdateManifest manifest;
        try
        {
            manifest = UpdateFiles.VerifyOffer(offer, keys);
            if (!UpdateFiles.IsHigher(manifest.Version, installedVersion))
                throw new InvalidDataException("The offered version is not higher than the installed one.");
        }
        catch (InvalidDataException ex)
        {
            logger.LogWarning("Refused update {Version}: {Reason}", offer.Version, ex.Message);
            Set(offer.Version, UpdateStates.Failed, ex.Message);
            return;
        }

        Set(manifest.Version, UpdateStates.Downloading, null);
        Current = Task.Run(() => DownloadAndStartAsync(offer, manifest, client, ct), CancellationToken.None);
    }

    private async Task DownloadAndStartAsync(UpdateOffer offer, UpdateManifest manifest, IUpdateClient client, CancellationToken ct)
    {
        var failure = "The update could not be prepared.";
        try
        {
            // The updater holds this lock while it installs: never change its files under it
            using (var idle = files.TryLock())
            {
                if (idle is null) throw new IOException("An update is already running.");

                File.Delete(files.PartialMsi);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromMinutes(30));
                await using (var target = new FileStream(files.PartialMsi, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    await client.DownloadMsiAsync(manifest.Version, target, manifest.MsiSize, timeout.Token);
                }

                File.Move(files.PartialMsi, files.Msi, overwrite: true);
                UpdateFiles.OpenVerified(files.Msi, offer, keys, out _).Dispose();
                files.Write(files.Offer, offer);
            }

            files.Write(files.State, new UpdateState(
                manifest.Version, UpdateStates.Installing, null, _clock.GetUtcNow(), UpdatePhases.Staged, installedVersion));
            failure = "The updater could not be started.";
            system.StartUpdater();
        }
        catch (InvalidDataException ex)
        {
            logger.LogWarning("Refused update {Version}: {Reason}", manifest.Version, ex.Message);
            Discard();
            Set(manifest.Version, UpdateStates.Failed, ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or HttpIOException)
        {
            // A network fault is not the release's fault: forget it and take the next offer
            logger.LogWarning(ex, "Could not download update {Version}.", manifest.Version);
            Discard();
            File.Delete(files.State);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Update {Version} failed.", manifest.Version);
            Discard();
            Set(manifest.Version, UpdateStates.Failed, failure);
        }
    }

    private void Discard()
    {
        try
        {
            File.Delete(files.PartialMsi);
            File.Delete(files.Msi);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not delete a rejected download.");
        }
    }

    private void Set(string version, string state, string? error) =>
        files.Write(files.State, new UpdateState(version, state, error, _clock.GetUtcNow()));
}
