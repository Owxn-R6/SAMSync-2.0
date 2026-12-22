# Rotate the signing key and connector encryption key

Do this on a schedule, when someone with access leaves, or straight away if a key may have leaked. Never print a key.

Make a new value (used by both sections):

```powershell
. .\infra\secret-args.ps1
$bytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create(); $rng.GetBytes($bytes); $rng.Dispose()
$key = [Convert]::ToBase64String($bytes)
```

Restarting an app's active revision, needed after changing a secret:

```powershell
function Restart-App($app) {
    $rev = az containerapp revision list -g $rg -n $app --query "[?properties.active].name | [0]" -o tsv
    az containerapp revision restart -g $rg -n $app --revision $rev
}
```

## Signing key (`AUTH_SIGNING_KEY`)

**Effect:** everyone is signed out of all three apps, and API client access tokens stop working until the client asks for a new one.

**Checks:** which apps hold it (expected: SAMSync API, Admin console, ORBIT API). The values must be identical.

```powershell
foreach ($app in (az containerapp list -g $rg --query "[].name" -o tsv)) {
    if (az containerapp secret list -g $rg -n $app --query "[?name=='auth-signing-key'].name" -o tsv) { $app }
}
```

**Fix:**

```powershell
$apps = 'ca-samsync-api-dev', 'ca-admin-dev', 'ca-orbit-api-dev'
try { foreach ($app in $apps) { az containerapp secret set -g $rg -n $app --secrets "auth-signing-key=$(New-SecretArg $key)" -o none } }
finally { Remove-SecretArgFiles; $key = $null }
foreach ($app in $apps) { Restart-App $app }
```

**Verify:** an old browser session is asked to sign in; signing in works on all three apps and switching between them does not ask again.

## Connector encryption key (`CONNECTOR_ENCRYPTION_KEY`)

**Effect:** every saved connection credential becomes unreadable and must be **entered again**. Have them all to hand before you start. (Apps set up with `KEY_VAULT_URL` keep secrets in Key Vault instead; rotate them there.)

**Checks:** list the connections (query in [connector-failure.md](connector-failure.md)).

**Fix:**

```powershell
$apps = 'ca-admin-dev', 'ca-auto-engine-dev', 'ca-notify-engine-dev'
try {
    $arg = "connector-encryption-key=$(New-SecretArg $key)"
    foreach ($app in $apps) { az containerapp secret set -g $rg -n $app --secrets $arg -o none }
    az containerapp job secret set -g $rg -n job-flexera-cases-dev --secrets $arg -o none
} finally { Remove-SecretArgFiles; $key = $null }
foreach ($app in $apps) { Restart-App $app }
```

Then re-enter each credential in the Admin console and press **Test**.

**Verify:** every connection tests successfully, one poll succeeds, a test email or chat alert arrives, and the next Flexera case job run succeeds.
