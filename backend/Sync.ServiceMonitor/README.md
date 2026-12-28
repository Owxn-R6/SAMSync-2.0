# Sync Service Monitor Agent

Lightweight Windows Service agent (`SyncServiceMonitor`) that checks host CPU/RAM/disk, configured Windows services, watched queue/error folders, and optional SQL Server database availability, then posts a heartbeat to Sync (`POST /api/servers/heartbeat`).

Includes a companion **Sync Service Monitor Configurator** desktop app (`Sync.ServiceMonitor.Configurator.exe`) and a self-contained **WiX v5 `.msi` installer** (`backend/Sync.ServiceMonitor.Installer`) with embedded configuration screens.

## Build the Windows Installer (`.msi`)

On Windows with the .NET 10 SDK (or automatically via `.github/workflows/service-monitor-msi.yml`):

```powershell
./backend/Sync.ServiceMonitor.Installer/build-msi.ps1 -Configuration Release -Version 2.0.0
```

Output: `backend/Sync.ServiceMonitor.Installer/artifacts/SyncServiceMonitor-win-x64.msi` (self-contained `win-x64` — target servers do **not** need .NET 10 pre-installed).

## Interactive Install

Download the installer from the admin console (**Connections > Server monitor**) or directly from the [latest release](https://github.com/Owxn-R6/SAMSync-2.0/releases/download/service-monitor-latest/SyncServiceMonitor-win-x64.msi).

Double-click `SyncServiceMonitor-win-x64.msi` (requires Administrator):
1. Choose installation folder (`C:\Program Files\Sync Service Monitor\` by default).
2. **Sync Connection & Server Identity**: Optionally point to a `.json` setup file downloaded from Sync, or enter `SyncBaseUrl`, `ClientId`, masked `ClientSecret` (give the client the `servers:heartbeat` scope, "Server Heartbeat"; `servers:write` also works), `ServerName`, `ServerId` (works for both **Dedicated** and shared **SPE** servers), and optional `AccountId`.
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

Or pass `CONFIG_FILE="C:\temp\server-sync-monitor.json"` exported from Sync's **Download Agent Config** button on the Server drawer or Estate Health page.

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
