# ORBIT

Softcat's internal platform for customer health, cases and projects across the SAM teams.

This copy uses made-up data only. ORBIT has no connection forms or keys of its own: platforms are connected in the admin console (Connections), and ORBIT scores the Snow Atlas readings the connector platform stores.

**Want to change something?** Open a team from `open-code` in Visual Studio Code. `All teams` shows every team, then the shared pages and the engine.

## What's here

| Folder | What it is |
|---|---|
| `src/Orbit.Core` | The service: accounts, access, saving, the Snow Atlas reader and the health score. Nothing in it depends on Windows, so it can move to Azure `Json.cs`, `SnowAtlas.cs`, `TechHealth.cs`, `AgentSystems.cs`, `MadeUpAtlas.cs` and `agent-lifecycle.json` are also compiled into `backend/SamSyncOrbit.SnowAtlas` for the Admin console, so run `dotnet build SamSync.sln` and its tests when you change them |
| `src/Orbit.Desktop` | The window people open. Shows the pages |
| `src/Orbit.Web` | The Azure version: the same pages and rules in a browser, with SAMSync's sign-in and database |
| `web` | The pages. Each team has its own folder in `web/northstar/teams` |
| `open-code` | Opens one team's code, or everyone's, in Visual Studio Code |
| `tests/Orbit.Tests` | Every check, on throwaway data |
| `tests/ask-rules.test.js` | How the search bar picks out customers. `build.ps1` runs it, and stops if Node.js isn't installed |
| `tests/ask-answers.test.js` | Everything the search bar can answer and do. It asks every question on the list in `ask-do.js`, and checks nothing is saved or sent |
| `tests/service-score.test.js` | SAM Intelligence's service score, and what a customer can see in a workshop. Run the same way |
| `tests/team-day.test.js` | SAM Technical's Team Day: every sum behind it, and every slide for every period. Run the same way |
| `tests/raise-case.test.js` | The words in every case ORBIT writes, that none says how a customer scores, and the Ready to raise list. Run the same way |
| `tests/case-words.json` | Made-up problems and the exact words for each. The page and the service are both checked against it |
| `tests/technical-health.test.js` | Working the score out again on the page keeps when ORBIT found each problem. Run the same way |
| `tests/customer-health.test.js` | SAM Technical's Customer health lists every Flexera customer, with a score or without, and says why there's none. Run the same way |
| `tests/sow.test.js` | What a customer agreed to in their SOW, compared fairly with what's there: nothing ORBIT couldn't read is ever called missing. Run the same way |
| `tests/health-pack.test.js` | Reads the whole of a customer's health pack and every Present slide, for every kind of problem: they never see a score. Run the same way |
| `tests/technical-actions.test.js` | SAM Technical's Team actions: who has what, and what's waiting. Run the same way |
| `tests/ahead.test.js` | What's coming for a customer, on Over time: a fall is only carried on when it's real, a rise never is, and no customer can see it. Run the same way |
| `tests/monday.test.js` | The Monday meeting: the right week on any day, who's stuck and why, jobs that carry over until they're ticked off, and no customer's name when names are hidden. Run the same way |
| `tests/phone.test.js` | ORBIT on a phone: a laptop can't be changed by it, every page is still there, and swiping does what the buttons do. Run the same way |
| `tests/trailer.test.js` | The trailer: it opens, plays and closes, for admins only, and the film is one every browser can play and GitHub will take. Run the same way |
| `tests/logos.test.js` | How a customer's logo fills its tile, whatever kind of picture was uploaded. Run the same way |
| `tests/samsync-page.test.js` | Next to SAMSync: no made-up customers, cases or demo health, and SAMSync's open projects decide who is being set up. Run the same way |
| `tests/how-it-flows.test.js` | How ORBIT works: it only says ORBIT reads what it really does, and only those send lights. Run the same way |
| `tests/team-tables.test.js` | Service score, Licence positions, and what each team's pages are called. Run the same way |
| `tests/customer-list.test.js` | Customers: who's there and in what order, the filters, the search, and that scores are lit. Run the same way |
| `tests/places.test.js` | Back, Forward, refreshing and links: the right page, never one somebody can't see, and no customer's name in an address. Run the same way |
| `tests/light.test.js` | The moving light is drawn in every browser that can draw it, with or without a graphics chip, and comes back by itself. Run the same way |
| `tools/Orbit.DevServer` | Shows the pages in a browser while working on them |
| `demo` | The made-up Snow Atlas and ServiceNow, and the scripts that make the demo data |
| `vendor` | Microsoft's WebView2 and Npgsql (which talks to the database), so building doesn't need the internet |

## Build

Needs the .NET 11 developer kit (SDK) on Windows. This checks the page, runs every test and puts the desktop app in `app` and the Azure version in `app-azure`. Add `-AzureOnly` while ORBIT is open:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The build stops on any warning, including .NET's full set of security checks.

GitHub runs the same build on every change (`.github/workflows/orbit-build.yml`, at the top of the repository), then packs the container (`Dockerfile`). The database tests need a PostgreSQL to use and fail without one: run `../scripts/test-env.ps1` first (see `../docs/testing.md`). To see the Azure version on a PC, run `tools/Orbit.DevServer` with an email address at the end.

To put it in Azure, see `AZURE.md`.

To run ORBIT, a PC needs the .NET 11 Desktop Runtime (included in the SDK) and Microsoft Edge WebView2 (part of Windows 11).

## Rules

- Never put a real key, a customer's name or saved data in this folder.
- Who can do what is decided in `OrbitStore.cs`, never only in the page.
- Every fix or new rule gets a test.
- A team's code goes in that team's folder. A new file also goes in the list in `web/northstar/index.html`: the order matters, and `start.js` stays last.
- The health score is worked out in both `TechHealth.cs` and SAM Technical's `technical-health.js`. Change both.
- The words in a case are in SAM Technical's `raise-case.js`, and in `CaseWords.cs` for the ones ORBIT raises by itself. Change both.
- There's only one health score. ORBIT works it out, with the customer's own target, and saves it. SAMSync shows that saved score and never works out its own.
- There's one ORBIT for laptops and phones. How a page looks on a phone is in `web/northstar/styles/33-phone.css`, all inside one `@media`, so it can't change the laptop version. Look at a new page at 375 wide before it goes in.
- Never edit the `app` folder: every build replaces it.
- Comments use the same words throughout, so you can search for them: `SAMPLE:` is still made up, `TO ADD` and `TO CHANGE` say how, `KEEP IN STEP` means something elsewhere has to match, `CAREFUL` is easy to get wrong.
