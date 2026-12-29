# AI features for Sync and ORBIT

Design for issue #682. Ideas only: nothing here is built. "Sync" is SAM support and consultancy CRM. "ORBIT" is customer health and account management.

**Release rule:** every new AI feature ships behind its own admin switch, off by default, until the legal check on consent and retention (#580) clears. That includes features that only use rules and sums.

## 1. What exists today

There is one AI feature: **AI summaries of ServiceNow cases** (#141, `db/033`). ORBIT has no AI.

| Area | Today |
|---|---|
| Code | `backend/SamSync.Automation/CaseSummaries.cs`: a worker that runs every minute |
| Model | Azure OpenAI chat completions, managed identity (no keys). Connection set in the Admin console. The dev setup script deploys gpt-4o in Sweden Central |
| Prompt | One system prompt, fixed in code. Case text is wrapped in `<case_history>` tags and declared untrusted. No tools. The reply must match a strict JSON schema and is checked again in code (temperature 0.2, 800 output tokens) |
| Data sent | Short description, description (4,000 characters), and comments and work notes read from ServiceNow at that moment (24,000 characters, newest kept). Markup, quoted replies, sign-offs and disclaimers are cut. **Names of note authors, and anything typed in the text, are still sent** |
| Output | Work done, next actions, who it is waiting on, risk with a reason, key facts and a support category. The category is written to the case unless a person has set one |
| Control | Mode off, manual or automatic (seeded as manual, and idle until a connection exists). Daily call limit, seeded at 20, set by Admins and audited |
| Storage and logs | Only the latest summary is kept (`shared.case_summaries`); unchanged text is not sent again. Logs hold case ID, token counts and time taken. The audit log holds outcome, model and token counts, never case text |
| Retention | The retention job deletes the summary with its case, but is switched off until legal confirms periods (`docs/data-retention.md`) |

Related, but **not AI**:

- **Problems** (`db/096`): suggestions group open cases from two or more customers opened in the last 30 days, using word overlap, same category or same error code. A person accepts or dismisses each one.
- **ORBIT's Ask box** (`ask-rules.js`): plain rules; nothing typed leaves the page.
- **ORBIT health score**: rules in `TechHealth.cs`, explained by "Why this score?".

Open points from `docs/compliance/dpia-data-inventory-draft.md` and #141: whether a DPIA is needed; the processing region (development uses Sweden Central, application data is in North Europe); the supplier's abuse-monitoring retention; whether summarising counts as profiling; no evaluation set; Flexera cases not covered.

## 2. Principles

1. **Sums in code, words from the model.** Counts, trends, scores and anomalies come from SQL and rules. The model only words or groups them.
2. **A person approves every draft.** Nothing is sent automatically, and nothing is ever sent to ServiceNow.
3. **Explain everything.** Each signal shows its factors and links to the records behind it.
4. **Send as little as possible.** Replace names, email addresses and phone numbers with placeholders before any model call.
5. **One customer per prompt.** Cross-customer work uses cleaned problem text and IDs, never customer names, and its output never goes to a customer.
6. **No customer data in logs.** IDs, counts and timings only.
7. **Same permissions as the screen.** AI never shows a user something they could not open; finance values stay with finance roles.
8. **Demo and live data never mix**, as today.

## 3. Features

| # | Feature | App | Value | Effort | Needs a model? |
|---|---|---|---|---|---|
| 1 | Case trend analysis | Both | H | M | Optional |
| 2 | Problem tracking | Sync, ORBIT | H | M | Yes (matching) |
| 3 | Renewal and churn risk signals | ORBIT, Sync | H | M | No |
| 4 | Automatic case summaries | Sync | H | S | Yes |
| 5 | Customer summary | Both | H | M | Yes |
| 6 | Licence and device anomaly alerts | ORBIT, Sync | H | M | No |
| 7 | SOW and QBR drafting | Both | H | M | Yes |
| 8 | Follow-up email drafts | Sync | M | S | Yes |
| 9 | Similar solved cases | Sync | M | M | Yes (matching) |
| 10 | Plain-language search | Both | M | M | Yes |
| 11 | Meeting summaries | Both | M | L | Yes |

### 1. Case trend analysis

- **Problem:** nobody can quickly answer "what is driving cases at customer X?" or see a spike early.
- **Does:** volumes by category, product and customer over time; flags spikes using the existing spike settings (percentage of the 90-day average and a minimum count); lists what drove the change, with the cases. Optionally, a three-line monthly narrative written from the figures.
- **Data:** `shared.cases` (dates, category, product where known, priority, account).
- **UI:** extends the case analytics report; "Case drivers" card on the Sync account page and ORBIT customer page.
- **Human:** read only; narrative copied into a QBR only by a person.
- **Protection:** the model gets totals and category names only.
- **Measure:** spikes marked useful; time to answer the "customer X" question; share of cases uncategorised.

### 2. Problem tracking

- **Problem:** the same fault arrives from several customers in different words, and fixed problems come back.
- **Does:** adds meaning-based matching to today's rules. Clusters similar cases into suggested problems, suggests linking a new case to an open problem, and flags a resolved problem that is recurring.
- **Data:** case short descriptions, descriptions, summaries; `samsync.problems`, `problem_cases`, `problem_suggestions`.
- **UI:** Problems page suggestions; "Looks like problem …" banner on the case.
- **Human:** accept or dismiss; dismissed groups stay dismissed. No automatic linking.
- **Protection:** match on cleaned text; store vectors by case ID and delete or anonymise them with the case. Show "also seen at 3 customers" to permitted staff only, never in customer-facing text.
- **Measure:** acceptance rate against the current rules; days from first case to problem record.

### 3. Renewal and churn risk signals

- **Problem:** risk is noticed late, and a single unexplained number would not be trusted.
- **Does:** lists plain factors per renewal, for example "cases up 80% on the 90-day average", "no activity for 70 days", "champion quiet", "licence shortfall growing", "low survey score". **No new score.** It sits beside ORBIT's health score and follows the "Why this score?" pattern.
- **Data:** renewals, existing warning-sign settings, health score and weekly change, activities, survey scores, licence position drift.
- **UI:** ORBIT customer page and renewals list; Sync renewal workbench.
- **Human:** the account manager decides; can mark a factor "known" with a reason.
- **Protection:** account-level facts only; no profiling of individual contacts; survey comments excluded.
- **Measure:** share of lost or downgraded renewals that showed a factor 90 days before; factors marked wrong.

### 4. Automatic case summaries

- **Problem:** reading a long thread takes minutes; pressing "Summarise" per case means it often isn't done.
- **Does:** uses the existing automatic mode, adds Flexera cases, summarises newest and highest priority first within the limit, and marks stale summaries.
- **Data:** as in section 1.
- **UI:** top of the case page; one-line "waiting on" and risk in the case list.
- **Human:** advisory; users override the category.
- **Protection:** add placeholder replacement for author names, emails and phone numbers. Retention already covers the summary.
- **Measure:** share of open cases with a current summary; "useful / wrong" button; tokens per case.

### 5. Customer summary

- **Problem:** picking up an account means reading five tabs.
- **Does:** "Since last month" paragraph and open items, each line linked to its record. Refreshed overnight only when something changed.
- **Data:** case summaries, problems, renewals, activities, consultancy projects, promises, health changes.
- **UI:** top of the Sync account page and ORBIT customer page.
- **Human:** read only; "report wrong line".
- **Protection:** one account per prompt; roles instead of contact names; finance values left out; respects legal hold and anonymisation.
- **Measure:** use before calls; wrong-line reports per 100 summaries.

### 6. Licence and device anomaly alerts

- **Problem:** a drop in reporting devices or a jump in shortfall is found at the next review.
- **Does:** compares each reading with the customer's own recent range and alerts on unusual changes, saying what changed and by how much. Statistics, not a language model.
- **Data:** Snow Atlas readings, Snow License Manager (SLM) data where connected, `shared.licence_positions`, connector freshness (so a failed read is not reported as a fall).
- **UI:** note beside the ORBIT score; My day; Sync notifications.
- **Human:** acknowledge or snooze; any case is raised by a person. The score does not change.
- **Protection:** counts only; no device or user names.
- **Measure:** share of alerts acted on against snoozed; time from change to action.

### 7. SOW and QBR drafting

- **Problem:** Statements of Work (SOWs) and Quarterly Business Review (QBR) narratives are rewritten from scratch.
- **Does:** drafts chosen SOW sections from the project fields and template, and a QBR narrative from the QBR pack figures. Figures are inserted by code and checked against the source.
- **Data:** SOW lines and templates, consultancy projects, QBR pack, savings ledger (finance roles only).
- **UI:** "Draft" button in the document editor, per section.
- **Human:** shown as a suggestion; the author accepts or edits; existing SOW approval still applies.
- **Protection:** one account; no contact details; never use another customer's documents as examples.
- **Measure:** drafting time; how much of each draft survives.

### 8. Follow-up email drafts

- **Problem:** follow-ups after calls and case updates are slow or missed.
- **Does:** fills an email template with a short draft from the activity or case summary.
- **Data:** `samsync.email_templates`, activity notes, case summary.
- **UI:** "Draft follow-up" on an activity or case.
- **Human:** opens in the user's own mail client to edit and send. Sync never sends it.
- **Protection:** recipient added by the user; internal work notes excluded from customer drafts; suppressions still honoured.
- **Measure:** follow-ups logged within two working days; drafts discarded.

### 9. Similar solved cases

- **Problem:** the answer is often in an old case nobody remembers.
- **Does:** shows up to five closed cases like this one, with how each was resolved. Uses the same matching as feature 2, so no click is needed.
- **Data:** closed cases, close notes, product releases.
- **UI:** side panel on the case.
- **Human:** the analyst judges; nothing is copied automatically.
- **Protection:** other customers' names and identifiers removed from snippets; anonymised cases stay anonymised.
- **Measure:** suggestions opened; time to resolve where opened.

### 10. Plain-language search

- **Problem:** the Ask box only understands phrases someone has taught it.
- **Does:** when the rules give no answer, the model turns the question into the existing filters. ORBIT or Sync then runs them. The model writes no SQL and never sees results.
- **Data:** the question and the list of filters.
- **UI:** ORBIT Ask box; Sync search.
- **Human:** shows how the question was read, so it can be corrected.
- **Protection:** swap recognised customer and person names for placeholders first; do not log questions.
- **Measure:** share of questions answered; corrections after an answer.

### 11. Meeting summaries (after production)

- **Problem:** actions from calls are not written down.
- **Does:** drafts a summary and actions from a recording transcript.
- **Data:** Microsoft 365 transcripts. Depends on #22 and #532, both planned for after production.
- **UI:** the meeting in the calendar; accepted actions become tasks.
- **Human:** the organiser approves before anything is saved.
- **Protection:** needs attendee notice and consent, its own DPIA and a short transcript retention; do not keep recordings.
- **Measure:** meetings with approved notes within a day.

## 4. Avoid

- AI that needs a click per record before it is any use.
- Unexplained or black-box scores, and a second score competing with ORBIT's.
- Sending anything automatically: email, chat, case updates. Never anything to ServiceNow.
- Customer-facing chatbots.
- Ranking staff or individual contacts, or guessing people's mood.
- Letting the model write SQL, call tools or change records.
- Keeping prompts or raw threads "for later".

## 5. Shared plumbing

| Piece | What it is | Start from |
|---|---|---|
| AI service wrapper | One place for the connection, sign-in, retries, strict schema, placeholder replacement, per-feature switch, limit and audit row. Refuses demo data and switched-off features | `AzureOpenAiCaseSummarizer` |
| Prompt templates in Admin | Versioned, audited, with preview on made-up data. The safety wording and schema stay fixed in code | Email templates pattern |
| Usage and limit dashboard | Calls, tokens, estimated cost, failures and useful/wrong votes per feature; daily limit per feature and overall | The AI summaries card in Admin |
| Evaluation set | Made-up cases only (the repository is public): good output, unsupported cases, injected instructions, cross-customer leakage. Run before any prompt or model change | New |

## 6. Suggested build order

**Top three:**

1. **Case trend analysis.** Answers the owner's first ask, needs no case text to leave the platform and builds on an existing report.
2. **Problem tracking.** Extends working screens and rules. Build the AI wrapper and evaluation set here, and run the matching against today's rules before switching on.
3. **Renewal and churn risk signals.** High value, rules only, and every input already exists.

Then: automatic case summaries (4) and the usage dashboard; anomaly alerts (6); customer summary (5); SOW, QBR and email drafts (7, 8) with prompt templates; similar cases (9); plain-language search (10); meeting summaries (11) after production.

**Before any model-based feature goes to production:** #580 cleared, DPIA answered, processing region approved, supplier terms in place (#141).

**Decisions for the owner:** processing region; whether placeholder replacement is added to today's summaries first (recommended); the overall daily spend limit.
