# Add a user or change a role

## Symptoms

A new starter, a role change, a forgotten password or a leaver.

## Checks

Only an Admin can do this. In Admin console, Users, search first: the person may exist already or have a pending access request.

Roles: **Admin, Lead, Consultant, Support, CJT, ReadOnly**. Give the least that does the job. What each can do is in the Admin console under Docs, Features & roles. The list is fixed in code; a new role is a development change.

## Fix

| Task | Do |
|---|---|
| Add | Users, new user: name, work email, role (and sub-role where offered). The temporary password is shown once; send it by a private route |
| Approve a request | Users, access requests, approve with a role |
| Change role | Edit the user. They are signed out everywhere |
| Forgotten password or locked | Reset password |
| Leaver | Archive. They lose SAMSync and ORBIT |
| No Admin can sign in | Set the first-admin bootstrap settings (`Bootstrap__AdminEmails` and `AUTH_BOOTSTRAP_PASSWORD`) on `ca-samsync-api-dev`, as in `infra/README_AZURE_DEV.md`, then remove them. It only sets a password for accounts that have none |

## Verify

The person signs in, is asked to choose a new password, and sees what the role allows. The change appears in the Admin console's audit log.
