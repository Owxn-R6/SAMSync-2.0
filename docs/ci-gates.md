# CI gates on main (issue #39)

Nothing reaches main without passing every check below, and images are only published from main by `build-containers.yml` and `orbit-build.yml` (both re-run their tests first). `infra/deploy.ps1` only deploys an image tag that exists in GHCR, so what gets deployed has passed the same gates.

## What runs on every pull request to main

| Check name (exactly as GitHub shows it) | Workflow | What it does |
|---|---|---|
| `.NET build and tests` | samsync-ci.yml | Builds `SamSync.sln` with warnings as errors, runs every test against a `postgres:16` service, fails on vulnerable NuGet packages |
| `frontend lint, test and build` | samsync-ci.yml | `npm audit` (runtime, high), lint, Vitest, Vite build |
| `admin-frontend lint, test and build` | samsync-ci.yml | The same for the admin console |
| `Bicep lint and build` | samsync-ci.yml | `bicep lint` and `bicep build` of `infra/main.bicep`, every `.bicepparam`, and `infra/test-deploy.ps1` |
| `No secrets committed` | orbit-build.yml | No config, token or saved ORBIT files in the repository |
| `ORBIT's checks and tests` | orbit-build.yml | `orbit/build.ps1` against a throwaway PostgreSQL on the Windows runner, plus the shared sign-in lockout test |
| `Browser smoke tests` | e2e.yml | Both APIs and web apps against a seeded throwaway database, in Chromium |
| `CodeQL (csharp)` | security-scan.yml | CodeQL analysis |
| `CodeQL (javascript-typescript)` | security-scan.yml | CodeQL analysis |
| `Trivy filesystem scan` | security-scan.yml | Vulnerabilities, secrets and misconfiguration (HIGH/CRITICAL) in the repository |
| `Image build and scan (samsync-api)` | image-scan.yml | Builds the image, fails if it runs as root or has a fixable HIGH/CRITICAL vulnerability, keeps its SBOM |
| `Image build and scan (samsync-notifications)` | image-scan.yml | |
| `Image build and scan (samsync-automation)` | image-scan.yml | |
| `Image build and scan (samsync-flexera-cases)` | image-scan.yml | |
| `Image build and scan (samsync-site)` | image-scan.yml | |
| `Image build and scan (samsync-admin)` | image-scan.yml | |
| `Image build and scan (orbit-api)` | image-scan.yml | |
| `Image build and scan (orbit-site)` | image-scan.yml | |

`Dependency review` also runs but is warn-only, so it is not required.

None of these workflows has a `paths:` filter. A required check whose workflow doesn't start stays "Expected" forever and blocks the merge, so never add one to them. Renaming a job renames its check: update the ruleset in the same pull request.

## Branch rules for main

Two rulesets, because review and checks need different bypass rules:

1. **Main checks** (new): required status checks, branch up to date before merging, no force pushes, no deletion, and no new high-severity CodeQL alerts. **No bypass actors, admins included.** `gh pr merge --admin` cannot skip it.
2. **Main Protection** (exists, unchanged): one approving review, Copilot review on push, no force pushes, no deletion. Repository admins may bypass it for pull requests only (`bypass_mode: pull_request`).

Why: every pull request here is opened by the owner's account, and GitHub doesn't let an author approve their own pull request, so the review rule can never be met. That is why pull requests show `BLOCKED` / `REVIEW_REQUIRED`. The merge flow (`merge-queue.sh` / `merge-green.sh`) merges with `gh pr merge --merge --admin`, which bypasses the review rule as an admin. The checks are in a separate ruleset with no bypass, so that same `--admin` merge only succeeds when every required check passed on a branch that is up to date with main. The scripts already wait for green and update a `BEHIND` branch first, so they keep working unchanged. If main moves between the wait and the merge, GitHub refuses the merge; run the queue again.

To merge in an emergency while CI itself is broken, the owner sets "Main checks" to `disabled` in Settings > Rules, merges, and sets it back to `active`.

### Commands

```bash
R=Owxn-R6/SAMSync-2.0
gh api -X POST repos/$R/rulesets --input - <<'JSON'
{
  "name": "Main checks",
  "target": "branch",
  "enforcement": "active",
  "conditions": { "ref_name": { "include": ["~DEFAULT_BRANCH"], "exclude": [] } },
  "bypass_actors": [],
  "rules": [
    { "type": "deletion" },
    { "type": "non_fast_forward" },
    { "type": "required_status_checks", "parameters": {
        "strict_required_status_checks_policy": true,
        "do_not_enforce_on_create": false,
        "required_status_checks": [
          { "context": ".NET build and tests", "integration_id": 15368 },
          { "context": "frontend lint, test and build", "integration_id": 15368 },
          { "context": "admin-frontend lint, test and build", "integration_id": 15368 },
          { "context": "Bicep lint and build", "integration_id": 15368 },
          { "context": "No secrets committed", "integration_id": 15368 },
          { "context": "ORBIT's checks and tests", "integration_id": 15368 },
          { "context": "Browser smoke tests", "integration_id": 15368 },
          { "context": "CodeQL (csharp)", "integration_id": 15368 },
          { "context": "CodeQL (javascript-typescript)", "integration_id": 15368 },
          { "context": "Trivy filesystem scan", "integration_id": 15368 },
          { "context": "Image build and scan (samsync-api)", "integration_id": 15368 },
          { "context": "Image build and scan (samsync-notifications)", "integration_id": 15368 },
          { "context": "Image build and scan (samsync-automation)", "integration_id": 15368 },
          { "context": "Image build and scan (samsync-flexera-cases)", "integration_id": 15368 },
          { "context": "Image build and scan (samsync-site)", "integration_id": 15368 },
          { "context": "Image build and scan (samsync-admin)", "integration_id": 15368 },
          { "context": "Image build and scan (orbit-api)", "integration_id": 15368 },
          { "context": "Image build and scan (orbit-site)", "integration_id": 15368 }
        ] } },
    { "type": "code_scanning", "parameters": { "code_scanning_tools": [
        { "tool": "CodeQL", "security_alerts_threshold": "high_or_higher", "alerts_threshold": "errors" } ] } }
  ]
}
JSON
```

`integration_id` 15368 is GitHub Actions, so only a check from a workflow run can satisfy it. Check it worked: `gh api repos/$R/rules/branches/main` lists both rulesets' rules, and `gh pr checks <n> -R $R --required` on an open pull request lists the 18 checks.

Apply it only after this pull request is merged: before that, pull requests branched from an older main have no `Image build and scan (...)` checks and would wait for them forever (update their branch to fix).

## GitHub Environments for dev and prod

Deploys are run by hand with `infra/deploy.ps1`; no workflow deploys yet, so these rules take effect only once a deploy job declares `environment: dev` or `environment: prod`. Both only accept main, and need the owner's approval. Self-review is allowed because the owner is the only reviewer.

```bash
R=Owxn-R6/SAMSync-2.0
for env in dev prod; do
gh api -X PUT repos/$R/environments/$env --input - <<'JSON'
{
  "wait_timer": 0,
  "prevent_self_review": false,
  "reviewers": [ { "type": "User", "id": 32539288 } ],
  "deployment_branch_policy": { "protected_branches": true, "custom_branch_policies": false }
}
JSON
done
gh api repos/$R/environments --jq '.environments[] | {name, protection_rules}'
```

32539288 is the user id of the repository owner (`gh api users/Owxn-R6 --jq .id`).
