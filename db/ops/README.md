# One-off operations scripts

Run these by hand. They are not migrations and are not part of `apply-db.ps1`.

## `servicenow-test-cleanup.sql`

This script removes everything that a ServiceNow test connection brought into the dev database. That includes the accounts, contacts and cases it created, the ServiceNow identifiers, the audit rows, the raw connector records, the encrypted secret and the connection itself. Rows that existed before the test and were only updated are counted, not deleted.

It does a dry run by default. To delete for real:

```powershell
psql "<dev connection string>" -c "SET sn_cleanup.commit = 'on'" -f db/ops/servicenow-test-cleanup.sql
```

### Safe read-only test against a production ServiceNow

1. Add the connection with **Is enabled** off, and leave its account empty. Each dataset is pulled into a new account unless an account already has its ServiceNow ID.
2. Add the datasets in this order, each with a filter that limits it to ONE account:
   - `accounts`: `{"query":"number=ACC0000000"}`
   - `contacts`: `{"query":"account.number=ACC0000000"}`
   - `cases`: `{"query":"account.number=ACC0000000"}`, with the direction left on **Inbound (read only)**
3. Enable the connection, then use **Poll** on each dataset in the order above.
4. When you are done, run the cleanup script.

SAMSync only writes cases back to ServiceNow when the connection is enabled and its `cases` dataset is enabled and set to Bidirectional or Outbound.
