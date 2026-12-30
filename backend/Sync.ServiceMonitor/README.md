# Sync Service Monitor Agent

Lightweight Windows Service agent (`SyncServiceMonitor`) that checks host CPU/RAM/disk, configured Windows services, watched queue/error folders, and optional SQL Server database availability, then posts a heartbeat to Sync (`POST /api/servers/heartbeat`).

Includes a companion **Sync Service Monitor Configurator** desktop app (`Sync.ServiceMonitor.Configurator.exe`) and a self-contained **WiX v5 `.msi` installer** (`backend/Sync.ServiceMonitor.Installer`) with embedded configuration screens.

## Build the Windows Installer (`.msi`)

On Windows with the .NET 11 SDK (or automatically via `.github/workflows/service-monitor-msi.yml`):

```powershell
./backend/Sync.ServiceMonitor.Installer/build-msi.ps1 -Configuration Release -Version 2.0.0
```

Output: `backend/Sync.ServiceMonitor.Installer/artifacts/SyncServiceMonitor-win-x64.msi` (self-contained `win-x64` — target servers do **not** need .NET 11 pre-installed).

## Interactive Install

Download the installer from the admin console (**Connections > Server monitor**) or directly from the [latest release](https://github.com/Owxn-R6/SAMSync-2.0/releases/download/service-monitor-latest/SyncServiceMonitor-win-x64.msi).

Double-click `SyncServiceMonitor-win-x64.msi` (requires Administrator):
1. Choose installation folder (`C:\Program Files\Sync Service Monitor\` by default).
2. **Sync Connection & Server Identity**: Recommended: in Sync, open the server in Estate health, choose **Monitor setup file**, and give the installer the file's full path. It holds the server's own sign-in (heartbeat only, this server only) and everything else, so nothing below needs typing. Delete the file afterwards. Or enter `SyncBaseUrl`, `ClientId`, masked `ClientSecret` (give the client the `servers:heartbeat` scope, "Server Heartbeat"; `servers:write` also works), `ServerName`, `ServerId` (works for both **Dedicated** and shared **SPE** servers), and optional `AccountId`.
3. **Server Role & Monitoring Defaults**: Select the server type (`SLM`, `Snow Inventory Server`, `Snow DB`, `Snow Gateway`, `SIM`, `Snow Extender`), optionally auto-detect matching Snow/SQL services and queue folders, and optionally enable the SQL Server database probe.
4. On completion, leave **Open Sync Service Monitor Configurator** checked to pick exact local Windows services, browse folders, test SQL connectivity, and send a live test heartbeat.

## Silent Install (SCCM / Intune / GPO / PowerShell)

```powershell
msiexec /i SyncServiceMonitor-win-x64.msi /qn `
  SYNC_BASE_URL="https://sync.example.com" `
  CLIENT_ID="cli-replace-with-client-id" `
  CLIENT_SECRET="REPLACE_WITH_CLIENT_SECRET" `
  SERVER_NAME="SC-SPE2-SLM01" `
  SERVER_ID="00000000-0000-0000-0000-000000000000" `
  PURPOSE="SLM" `
  APPLY_PRESET="1" `
  INTERVAL_SECONDS="300"
```

Or pass only `CONFIG_FILE="C:\temp\sync-monitor-SERVER.json"`, the file from Sync's **Monitor setup file** button. What the file says wins over the properties above. To import it after installing, use **Import setup file** in the Configurator.

## Upgrade

Run the newer `.msi` over the old one (`msiexec /i SyncServiceMonitor-win-x64.msi /qn`). It keeps the server's settings: they only change when you also pass `CONFIG_FILE` or `CLIENT_ID`.

## Updates and settings from Sync

After each heartbeat the service asks Sync for an update or new settings (only a server's own sign-in gets them).

- **Settings** (check-in interval, role, watched services and folders) are validated, then saved to `config.json`. Sign-in and database are never changed.
- **Updates** install only if the release is signed by a key built into the agent (`update-keys.json`), the file matches the signed size and hash, and the version is higher. The service downloads to `C:\ProgramData\Sync\ServiceMonitor\updates` (SYSTEM and Administrators only) and a one-time SYSTEM task runs the MSI from a copy of the agent.
- If the new version does not reach Sync within 10 minutes, the previous version and `config.json` are put back. The first self-update has no earlier installer kept, so it is reported as failed and left installed.
- Logs: `updater.log` and `msiexec.log` in the updates folder. `KEEP_SETTINGS=1` makes the MSI leave `config.json` alone.

## Configuration & Security

- Stored at `C:\ProgramData\Sync\ServiceMonitor\config.json` (preserved across `.msi` upgrades) with NTFS ACLs locked down to `SYSTEM` and `Administrators`.
- `ClientSecret` and `Database.ConnectionString` are encrypted at rest with **Windows DPAPI (`DataProtectionScope.LocalMachine`)** using the `dpapi:` prefix.
- Reconfigure any time from the Start Menu (**Sync Service Monitor Configurator**) or **Modify** in Windows Apps & Features. The service hot-reloads `config.json` automatically on the next tick or immediately via **Save & Restart Service**.
- If installed silently without credentials yet, the Windows Service logs a warning and waits cleanly until configuration is saved in the Configurator.
- Legacy `appsettings.json` next to `Sync.ServiceMonitor.exe` (copied from `appsettings.example.json`) and `Monitor__*` environment variables are still supported when `config.json` is absent.

## Uninstall

Uninstall **Sync Service Monitor** from Windows Apps & Features, or run:

```powershell
msiexec /x SyncServiceMonitor-win-x64.msi /qn
```
