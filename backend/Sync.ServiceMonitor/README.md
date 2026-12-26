# Sync Service Monitor Agent

Lightweight Windows Service agent that checks host CPU/RAM/disk, configured Windows services, watched queue/error folders, and optional SQL Server database availability, then posts a heartbeat to Sync (`POST /api/servers/heartbeat`).

## Configuration

Copy `appsettings.example.json` to `appsettings.json` next to `Sync.ServiceMonitor.exe` (or set `Monitor__*` environment variables).

- `SyncBaseUrl`: Sync API base URL (must be `https://` unless `AllowInsecureHttpForDev` is `true`).
- `ClientId` / `ClientSecret`: API client credentials with the `servers:write` scope.
- `AccountId` + `ServerName` (or `ServerId`): identifies the server record in Sync.
- `Purpose`: one of `SLM`, `Snow Inventory Server`, `Snow DB`, `Snow Gateway`, `SIM`, `Snow Extender`.
- `Database`: optional; omit on SLM/Inventory nodes or configure with a read-only/minimal-privilege SQL connection string on the DB server (or from SLM as a remote probe when the DB server cannot run the agent).

## Publish and Install (PowerShell, Run as Administrator)

```powershell
# Publish self-contained or framework-dependent Windows x64 binary
dotnet publish backend/Sync.ServiceMonitor/Sync.ServiceMonitor.csproj -c Release -r win-x64 --self-contained false -o C:\Services\SyncServiceMonitor

# Copy appsettings.example.json to C:\Services\SyncServiceMonitor\appsettings.json and fill in real values

# Install and start the Windows Service
sc.exe create SyncServiceMonitor binPath= "C:\Services\SyncServiceMonitor\Sync.ServiceMonitor.exe" start= delayed-auto DisplayName= "Sync Service Monitor"
sc.exe description SyncServiceMonitor "Reports host, service, folder queue, and database health to Sync."
sc.exe start SyncServiceMonitor
```

## Uninstall (PowerShell, Run as Administrator)

```powershell
sc.exe stop SyncServiceMonitor
sc.exe delete SyncServiceMonitor
```
