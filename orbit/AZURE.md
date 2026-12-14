# ORBIT in Azure, next to SAMSync

**Made-up data only** until Softcat's security sign-off. Real Snow Atlas addresses are refused in the code (`RealConnections` in `OrbitStore.cs`).

## How it fits

| Container app | What's in it |
|---|---|
| `ca-orbit-api-dev` | ORBIT itself: the pages and the service (`orbit/`). Can't be reached from outside Azure |
| `ca-orbit-site-dev` | The front door (`orbit-frontend/`). Passes every request to the one above. Only opens on Softcat's VPN |

These are the same two the old ORBIT used, so the address hasn't changed. The old one is in GitHub's history.

- **Sign-in:** ORBIT's own sign-in page, with the same email and password as SAMSync.
- **Who can do what:** decided in ORBIT's People & access. Being an admin in SAMSync doesn't make somebody one in ORBIT.
- **Saving:** in SAMSync's PostgreSQL, in one row of `orbit.configurations` called `orbit.workspace`. ORBIT doesn't change the database's layout.
- **Outside `orbit`** it only records sign-ins: in `shared.local_credentials`, and in `shared.audit_log` marked `orbit`.

## Send an update

1. Push to a branch starting `orbit/`. GitHub checks it, tests it, and keeps both containers, tagged `sha-…`. Nothing goes live.
2. Look at the result under **Actions**.
3. Run the go-live script from the repository's folder, signed in to Azure (`az login`), with that tag:

```powershell
./infra/deploy-orbit-dev.ps1 -ResourceGroup <resource group> -Tag sha-1234567 -FirstAdmin <your SAMSync email>
```

`-FirstAdmin` is only needed the first time. To go back, run it again with the tag from before.

It copies the database connection and sign-in key from SAMSync's own app without showing them, and makes ORBIT's lock key the first time.

## Check it

1. On the VPN, the address opens ORBIT's sign-in page. Off the VPN, it doesn't open.
2. The first admin signs in with their SAMSync password and gets in. Anybody else is told to ask an admin.
3. In **People & access**, add one more person by email. They can now sign in.

If it says "ORBIT isn't ready yet", the reason is in `ca-orbit-api-dev`'s log. The first page can take up to a minute: Azure puts ORBIT to sleep when nobody is using it.

## Before real customers

- Softcat's security sign-off, the Snyk scan, and Softcat's own Azure and GitHub.
- A database sign-in of ORBIT's own. It uses SAMSync's main one for now, as the old ORBIT did. This is all it needs, and every test runs with exactly these:

```sql
GRANT USAGE ON SCHEMA shared, orbit TO orbit_app;
GRANT SELECT ON shared.users TO orbit_app;
GRANT SELECT, UPDATE ON shared.local_credentials TO orbit_app;
GRANT INSERT ON shared.audit_log TO orbit_app;
GRANT SELECT, INSERT, UPDATE ON orbit.configurations TO orbit_app;
```

- Key Vault: set `ORBIT_VAULT_KEY`, and give `mi-orbit-api-dev` **Key Vault Crypto Service Encryption User** on that one key. Connect the customers again afterwards.
- `SSL Mode=VerifyFull` in the database connection, so ORBIT also checks it's talking to the right one.
- Database backups we have practised restoring.
- Take the made-up customers out: `--build-arg DEMO=false`, and the ones in `web`. Anybody on the VPN can open the pages themselves before signing in, so they must never hold a real name.
- Then change `RealConnections`.
