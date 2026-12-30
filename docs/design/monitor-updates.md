# Service Monitor: remote updates and settings

Goal: an admin updates the Service Monitor and changes its settings from the admin console, without connecting to each server.

Owner decisions (30 Dec 2026): each release is approved by an admin, test group first, then everyone. Installs 20:00-06:00 Europe/London
unless "Install now". On for every customer, with a switch to turn one off. Pushable settings: check-in interval, role, watched
services, watched folders. Sign-ins and SQL connection strings are never pushed, returned or shown.

## Trust
- CI on main signs a manifest with an ECDSA P-256 key held in Azure Key Vault (never exported). The agent holds the public keys.
- Sync and the admin console can only choose between signed releases. They can't make one, so taking them over doesn't give code on servers.
- Fails closed: with no public key in the build, an unknown key, a bad signature, a wrong hash/size/product, or a version that isn't
  higher than the installed one, nothing is installed and the reason is reported.
- Agents talk only to Sync, outbound HTTPS. Only a sign-in bound to one server (db/158) can ask for updates, and only for that server.

## Manifest (UTF-8 JSON; the exact bytes are signed)
{"schema":1,"product":"Sync.ServiceMonitor","version":"2.1.57","commit":"<sha>","msiSha256":"<64 lower hex>","msiSize":123,"builtAt":"<UTC ISO>"}
Signature: ECDSA P-256 with SHA-256, IEEE P1363 (r||s, what Key Vault returns), base64.
Release assets on service-monitor-latest: SyncServiceMonitor-win-x64.msi, monitor-manifest.json, monitor-manifest.sig.json
({"keyId":"...","signature":"<base64>"}).
Shared code: backend/Sync.ServiceMonitor/UpdateManifest.cs (parse + verify, no dependencies outside the BCL) and
backend/Sync.ServiceMonitor/update-keys.json ([{"keyId":"...","publicKeyPem":"..."}], [] until the key exists), embedded in the agent.
Admin.Api links both files into its own build. BUILDER A owns both. Signature:
  namespace Sync.ServiceMonitor;
  public sealed record UpdateManifest(int Schema, string Product, string Version, string Commit, string MsiSha256, long MsiSize, DateTimeOffset BuiltAt)
  { public static UpdateManifest Verify(byte[] manifest, string keyId, byte[] signature, IReadOnlyDictionary<string,string> publicKeyPems); } // throws InvalidDataException with a plain reason
  public static class UpdateKeys { public static IReadOnlyDictionary<string,string> Load(); } // from the embedded resource named "update-keys.json"

## Sync API (JSON, camelCase)
POST /api/servers/heartbeat gains optional fields (old agents omit them):
  agentVersion "2.1.57"; settingsRevision int (0 = never pushed); intervalSeconds int;
  update {version, state: "downloading"|"installing"|"healthy"|"rolledBack"|"failed", error (max 200, no paths or secrets)};
  settingsError string|null (max 200)
  A finished state (healthy, rolledBack, failed) is sent until one heartbeat carrying it is accepted, then update is null.
  update null or missing = no change: Sync keeps the last state and error, never clears them. Only Retry clears a failure (and a new
  version's own state replaces it). The agent keeps no block list of its own: if Sync offers a version again after Retry, it tries again.
  Sync ignores a finished state for a version that isn't the one it last offered to that server.
GET /api/servers/monitor-update?version=<installed>&settingsRevision=<n>  (policy ServersHeartbeat AND a server-bound sign-in, else 403)
  200 {"update": null | {"version","manifest":"<base64 bytes>","keyId","signature"},
       "settings": null | {"revision":n,"intervalSeconds":300,"purpose":"SLM","services":["..."],"folders":[{"path":"...","isErrorFolder":false}]}}
  update is null unless the release is offered to this server right now (rules below). settings is null unless revision > the one sent.
GET /api/servers/monitor-update/<version>/msi  (same auth) streams the file only while that version is offered to this server, else 404.
Sync decides the window; the agent installs what it is offered.

## Offer rules (one pure, tested function)
Offered when: the release is Testing and the server is in the test group, or it is Released; and it isn't Paused; and the version is
higher than the installed one; and no customer on the server (account or server_accounts) is switched off; and this server hasn't
failed or rolled back this version since the last Retry; and it's inside the window or the server has Install now.
Only one release is current. Approving a newer one replaces it.
Released needs at least one test server healthy on that version.

## Agent
After each heartbeat, ask for updates (skip quietly when the server answers 403/404: an old Sync).
Settings: validate strictly (interval 60-3600; known role; max 50 services, max 20 folders; folders are absolute local drive paths, never UNC or
device paths, no ".."), save through MonitorConfigStore keeping sign-in and database untouched, report the revision. Invalid = keep the old, report settingsError.
Update: download to C:\ProgramData\Sync\ServiceMonitor\updates (SYSTEM and Administrators only) with a size cap from the manifest, verify
signature, hash and version, then hand over to a one-time SYSTEM scheduled task that runs a COPY of the exe with --apply-update, because the MSI
stops the service. The updater re-verifies the file, keeps a copy of config.json and the last good MSI, runs msiexec /qn /norestart, and waits up to
10 minutes for the new version to log a heartbeat that Sync accepted (a small state file). If not: put back the last good MSI and config.json,
and report rolledBack. With no last good MSI kept (first update), report failed and leave the new version installed.
MSI: a KEEP_SETTINGS=1 property skips ApplyInstallConfig, so a rollback (uninstall + install) never writes defaults.
Exit codes 0, 3010 and 1641 are success; never reboot. Only one update at a time. Survives a reboot in the middle.

## Admin console (admins only): Connections > Server monitor
Release: current version, "Check for new release" (the Admin API downloads the three assets from the fixed GitHub URL, verifies, stores the MSI
in the private blob container monitor-releases by version, never overwriting), Approve for test group, Release to everyone, Pause/Resume.
Servers: version, update state and error, settings revision applied/pending, test group tick, Install now, Retry, "Needs a manual install" when no version is reported.
Settings: edit one server, or several at once (only the fields you choose change). Shows what the server reports now beside what is pending.
The console pushes a check-in interval of 60 to 600 seconds only: a monitor goes Amber after 15 minutes without a check-in, so a longer one could look unhealthy. The agent still accepts up to 3600.
Customers: updates on/off.
Every action goes in shared.audit_log. Off while the console is on demo data.
