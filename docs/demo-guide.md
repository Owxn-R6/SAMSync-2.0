# Presenter's guide: the demo data

Everything below is made up. Dates move with the day the data is loaded.

## The working day before
Reset the demo on the working day before you show it ([runbook](runbooks/demo-reset.md)), then restart the admin console so the document templates load.

## Just before you start
The apps, and the PDF service, stay awake 07:00 to 19:00 UK, Monday to Friday. Outside those hours the first page is slow and the first PDF takes about a minute.

1. Open Sync and sign in.
2. Open ORBIT and click through Home, My day and Customers.
3. In Sync, open any document and press **Generate Draft PDF** once.

## The six stories
| Story | Customer | What to show |
|---|---|---|
| HOT, being recovered | Blue Yonder Airlines | HOT tab; notes going from Red to Amber; Plan tab with the Recovery playbook; the escalated case and its publisher case |
| Healthy, near renewal | Proseware University | Renewals tab (decide-by date, staying); Plan tab with the savings ledger and Renewal prep; the annual healthcheck |
| Project running out of time | Alpine Ski House | Consultancy tab: hours left and the "Licence manager rebuild" project marked **May run out of time**; its case conversations |
| Vendor audit | Contoso Pharma | Plan tab: the Oracle audit and its dates; Reporting, **Open vendor audits** |
| New customer | Lamna Healthcare | Consultancy tab: project made from the signed statement of work; its SOW and draft build sheet |
| Red server | Caledonia Health Group | Red banner on the customer, **View server** (stopped service, CPU and memory history); HOT tab |

## A 45 minute order
| Minutes | Where | Click |
|---|---|---|
| 0 to 5 | Home | Team view: HOT, renewals to watch, at risk |
| 5 to 12 | HOT Customers, then Blue Yonder | Open a case, read its notes |
| 12 to 18 | Caledonia, then Estate Health | View server; the estate diagram |
| 18 to 24 | Proseware | Renewals, Plan |
| 24 to 30 | Alpine Ski House, then Consultancy | Projects and tasks |
| 30 to 36 | Lamna, then Documents | SOW, build sheet, a healthcheck preview |
| 36 to 40 | Reporting, **Quarterly**, then Cases | Headline row, Worth knowing (press a line), See the detail on Services gained and lost, then PDF |
| 40 to 45 | ORBIT | My day, Customers, Customer Journey |

## Worth knowing
- The quarterly report has two years of history (`demo_seed_quarterly.sql`): seven customers who left with reasons, one new one (Relecloud Media) beside Lamna, services added and dropped, past projects and HOT spells. Fabrikam Bank shows as "ended, waiting to see". Quarterly shows Admins, Leads and CJT only.
- Contoso Pharma's audit is also on the Reporting page.
- Home and ORBIT count 23 customers and the quarterly report 22: one has no contract dates, and the report says so.
- A customer shows "Health not scored yet" until ORBIT has read it.
- Product Releases are made-up samples, not a publisher's release notes.

## Pages to steer clear of
These work, but have nothing to show until their platforms are connected:
- ORBIT: Aternity DEX and FinOps (every page), and Intelligence, **Service score** and **Overview**.
- Sync, Estate Health: the **Snow SLM Customers** card. The demo has no Snow License Manager readings, so every customer on it needs attention. The Snow Atlas card is fine.
