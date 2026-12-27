// Works out what somebody means when they type in the Ask box, and the answer. The box itself is in search.js
/* ============================================================ UNDERSTANDING A QUESTION (22 Dec 2026)
   Plain rules, no AI. It all happens on this page: nothing that's typed is sent, saved or logged anywhere.
     askParse(text)     turns the words into the customers they name and a list of filters
     askAnswer(text)    the answer: { a the sentence, b a second line, l the customers behind it, why and num what each row says, acts buttons }, or null when it doesn't know
   Every answer is worked out from what ORBIT already has on screen somewhere, so it can't disagree with the pages, and somebody only gets answers from the teams they can see.
   TO TEACH IT SOMETHING: copy a line in askRules. They're tried from the top, each one takes its words out of the question, and what's left goes to the next, so the most specific go first.
   If AI is ever added, it should only choose the filters: ORBIT still works out the answer. Never send customer names to an outside AI without Softcat's sign-off */

const askList = (l, w = 'and') => (l.length < 2 ? l.join('') : `${l.slice(0, -1).join(', ')} ${w} ${l[l.length - 1]}`);
const askScore = (c) => (scored(c) ? c.th.score : null), askDevs = (c) => (c.th && c.th.devices) || c.dev || null;
const askSpan = (n, u) => n * ({ d: 1, w: 7, m: 30 }[u[0]]), askNum = (s) => +s.replace(/,/g, '');
const MONTHS = ['january', 'february', 'march', 'april', 'may', 'june', 'july', 'august', 'september', 'october', 'november', 'december'];
// A job of this kind waiting at a customer: coverage, connector, extender, arriving, agents or housekeeping (the first part of a fix's key). name: which one
const askJob = (kind, name) => (c) => ((c.th && c.th.fixes) || []).some((f) => { const [k, ...r] = String(f.key || '').split('|'); return k === kind && (kind !== 'coverage' || r[0] !== 'unscanned') && (!name || r.join('|').toLowerCase().includes(name)); });
// How far a score has moved, since Monday or since the 1st. Null when ORBIT hasn't got a score that old
const askMoved = (c, month) => (scored(c) ? (month ? sinceMonth(c.th) : sinceWeek(c.th)) : null);
const askRenews = (c) => { const d = renewsIn(c); return d == null || d < 0 ? null : d; };

// One filter: f who it lets through · say the words for it, for many customers and for one · by which way round to list them · none what to say when it's nobody · team only for people who can see that team, and sample data
const askF = (f, many, one, more) => ({ f, say: [many, one], ...more });
const ASK_BAD = '(?:\\s+(?:problems?|issues?|errors?|faults?|broken|stopped|failing|down|offline|not working|not syncing))*', ASK_APP = 'microsoft 365|m365|office 365|adobe|azure|crm|vmware|salesforce|servicenow|openshift';
const askRen = (f, w) => askF((c) => { const d = askRenews(c); return d != null && f(d); }, `renew ${w}`, `renews ${w}`, { by: 'renews' });
// What a sample customer has that ORBIT can't read for real yet
const askSample = (f, many, one, team) => askF((c) => CUST.includes(c) && f(c), many, one, { team, sample: true });
const askRules = [
  [/\bflexera\s+(?:cases?|tickets?)\b/, () => askF((c) => (fxOpen(c).length || ((c.ss && c.ss.vcases) || []).length) > 0, 'have an open Flexera case', 'has an open Flexera case', { cases: true })],
  [/\b(over|more than|above|at least|under|below|less than|fewer than)\s+([\d,]+)\s*(?:devices|machines|computers)\b/, (m) => { const n = askNum(m[2]), up = /over|more|above|least/.test(m[1]), w = `${up ? 'more' : 'fewer'} than ${n.toLocaleString('en-GB')} devices`; return askF((c) => { const d = askDevs(c); return d != null && (up ? d > n : d < n); }, `have ${w}`, `has ${w}`); }],
  [/\brenew\w*\s+(?:is |are |due |in |during |by )*(this|next)\s+(month|quarter|year)\b/, (m) => { const q = m[2] === 'quarter', of = (d) => d.getFullYear() * 12 + (m[2] === 'year' ? 0 : q ? Math.floor(d.getMonth() / 3) * 3 : d.getMonth()), want = of(new Date()) + (m[1] === 'next' ? (m[2] === 'year' ? 12 : q ? 3 : 1) : 0); return askRen((d) => of(new Date(Date.now() + d * DAY)) === want, `${m[1]} ${m[2]}`); }],
  [new RegExp(`\\brenew\\w*\\s+(?:in|during)\\s+(${MONTHS.join('|')})\\b`), (m) => askRen((d) => d < 366 && MONTHS[new Date(Date.now() + d * DAY).getMonth()] === m[1], `in ${m[1][0].toUpperCase()}${m[1].slice(1)}`)],
  [/\b(?:renew(?:s|ing|als?)?|up for renewal|contracts? end(?:s|ing)?)\b(?:\s+(?:due|coming up|coming|is|are|soon|within|in|under|the|next|less than)\b)*(?:\s*(\d+)\s*(days?|weeks?|months?))?/, (m) => { const n = m[1] ? askSpan(+m[1], m[2]) : 90; return askRen((d) => d <= n, `in the next ${m[1] ? `${m[1]} ${m[2]}` : '90 days'}`); }],
  [/\b(?:score|scoring|scores|health)?\s*(?:is\s+|of\s+)?(over|more than|above|under|below|less than)\s+(\d{1,3})\b(?!\s*(?:k|%|days?|weeks?|months?))/, (m) => { const up = /over|more|above/.test(m[1]), n = +m[2]; return askF((c) => askScore(c) != null && (up ? askScore(c) > n : askScore(c) < n), `score ${up ? 'over' : 'under'} ${n}`, `scores ${up ? 'over' : 'under'} ${n}`); }],
  [/\b(?:hot|escalated|on fire)\b/, () => askF((c) => !!hotOf(c), 'are HOT', 'is HOT', { hot: true })],
  [new RegExp(`\\b(?:broken\\s+|stopped\\s+|failed\\s+|failing\\s+)?(${ASK_APP})?\\s*connectors?\\b${ASK_BAD}`), (m) => { const a = (m[1] || '').replace(/m365|office 365/, 'microsoft 365'); const w = `${/^[aeiou]/.test(a) ? 'an' : 'a'} ${a ? `${askApp(a)} ` : ''}connector problem`; return askF(askJob('connector', a), `have ${w}`, `has ${w}`, { kind: 'connector' }); }],
  [new RegExp(`\\b(${ASK_APP})\\b${ASK_BAD}`), (m) => { const a = m[1].replace(/m365|office 365/, 'microsoft 365'); return askF(askJob('connector', a), `have a problem with ${askApp(a)}`, `has a problem with ${askApp(a)}`, { kind: 'connector' }); }],
  [new RegExp(`\\b(?:offline\\s+|broken\\s+|stopped\\s+)?extenders?\\b${ASK_BAD}`), () => askF((c) => askJob('extender')(c) || askJob('extender-release')(c), 'have an Extender that needs looking at', 'has an Extender that needs looking at', { kind: 'extender' })],
  [/\b(?:devices?\s+)?(?:not|aren'?t|stopped)\s+(?:reporting|scanning|checking in)\b|\b(?:low|poor|bad) (?:coverage|reporting)\b|\b(?:missing|quiet) devices\b|\bunder (?:their |the )?target\b/, () => askF(askJob('coverage'), "have too many devices that aren't reporting", "has too many devices that aren't reporting", { kind: 'coverage' })],
  [/\bagents?\s+(?:version\s+)?(\d+)(?:\.x)?\b/, (m) => askF((c) => ((c.th && c.th.agentVersions) || []).some((v) => String(v.version || '').startsWith(`${m[1]}.`)) || askJob('agents', `${m[1]}.`)(c), `have devices on agent ${m[1]}`, `has devices on agent ${m[1]}`, { kind: 'agents' })],
  [/\b(?:old|older|outdated|out of date|unsupported)\s+agents?\b|\bagents?(?: versions?| upgrades?)?\b/, () => askF(askJob('agents'), 'have devices on an older agent', 'has devices on an older agent', { kind: 'agents' })],
  [/\b(?:late|missing|no|old) (?:inventory|scans?|data)\b/, () => askF(askJob('arriving'), 'have inventory arriving late', 'has inventory arriving late', { kind: 'arriving' })],
  [/\breports?\s+(?:is |are |that are )?(?:blocked|on hold)\b|\bblocked\s+reports?\b/, () => askF((c) => svHas(c) && svRead(c).hold, 'have their report on hold', 'has their report on hold', { team: 'intel', sample: true })],
  [/\breports?\s+(?:is |are |that are )?ready(?: to (?:send|go))?\b|\bready reports?\b/, () => askF((c) => svHas(c) && svRead(c).open.some((j) => j.k === 'report'), 'have a report ready to send', 'has a report ready to send', { team: 'intel', sample: true })],
  [/\b(?:managed(?: service)?s?|on intelligence)\b/, () => askF(isManaged, 'have the Intelligence managed service', 'has the Intelligence managed service')],
  [/\b(?:licen[cs]e positions?|elps?|positions?)\b(?:\s+(?:is|are|due|late|overdue|in|within|the|next)\b)*(?:\s*(\d+)\s*(days?|weeks?|months?))?/, (m) => { const n = m[1] ? askSpan(+m[1], m[2]) : 60; return askRen((d) => d <= n, `in the next ${m[1] ? `${m[1]} ${m[2]}` : '60 days'}, so an ELP is due`); }],
  [/\b(?:(?:gone|going) quiet|quiet|silent|disengaged|low engagement|not heard from|haven'?t heard from)\b/, () => (jnOn() ? askF(jnQuiet, "haven't been spoken to for too long", "hasn't been spoken to for too long", { team: 'cjt', none: 'Everybody has been spoken to when they should have been.' }) : askSample((c) => c.e < 55, 'are going quiet', 'is going quiet', 'cjt'))],
  [/\b(?:needs?|due|owed|book) (?:a )?(?:calls?|qbrs?|reviews?)\b/, () => askF((c) => { const j = jnJob(c); return !!j && j.b[1] === 'book'; }, 'need a call booked', 'needs a call booked', { team: 'cjt', none: 'Nobody needs a call booked.' })],
  [/\b(?:wast(?:e|ing|ed)|sav(?:e|ings?)|overspend(?:ing)?)\b(?:\s+(?:the most|money|on|in|cloud|most))*/, () => askSample((c) => c.save > 0, 'could save money at renewal', 'could save money at renewal', 'finops')],
  [/\b(?:slow|crashing|poor experience|bad experience)\b(?:\s+(?:devices|laptops|apps))?/, () => askSample((c) => c.plats.includes('Aternity') && dx(c) < 60, 'have a poor device experience', 'has a poor device experience', 'dex')],
  [/\b(dropped|dropping|fell|falling|gone down|went down|declin(?:ed|ing)|worse|slipp(?:ed|ing)|improved|improving|improves?|drops?|falls?|better|recovered|gone up|went up)\b(?:\s+(?:in|over|the|last|past|this|since))*(?:\s*(week|month))?/, (m) => { const up = /impr|better|recov|up$/.test(m[1]), month = m[2] === 'month', w = `${up ? 'improved' : 'dropped'} this ${month ? 'month' : 'week'}`; return askF((c) => { const d = askMoved(c, month); return d != null && (up ? d > 0 : d < 0); }, w, w, { by: month ? 'month' : 'week' }); }],
  [/\b(?:critical|red|in trouble|terrible|awful)\b/, () => askF((c) => scored(c) && thBand(c.th) === 'r', 'are critical', 'is critical')],
  [/\b(?:amber|needs? attention)\b/, () => askF((c) => scored(c) && thBand(c.th) === 'a', 'need attention', 'needs attention')],
  [/\b(?:problems?|issues?|unhealthy|struggling|broken|at risk|trouble)\b/, () => askF((c) => scored(c) && thBand(c.th) !== 'g', 'have problems', 'has problems')],
  [/\b(?:healthy|green|doing well)\b/, () => askF((c) => scored(c) && thBand(c.th) === 'g', 'are healthy', 'is healthy')],
  [/\b(?:open\s+)?(?:cases?|tickets?)\b/, () => askF((c) => casesOpen(c) > 0, 'have an open case', 'has an open case', { cases: true })],
  [/\b(?:unassigned|nobody (?:looks after|is set)|no account manager)\b/, () => askF((c) => unassigned().includes(c), 'have nobody set to look after them', 'has nobody set to look after them', { none: 'Every Sync customer has somebody looking after them.' })],
  [/\b(?:in set ?up|being set up|onboarding|new customers?)\b/, () => askF(inSetup, 'are being set up', 'is being set up')],
  [/\b(?:no|without(?: a)?) (?:health )?score\b|\b(?:not measured|unmeasured|not connected|unread)\b/, () => askF((c) => !scored(c), 'have no health score yet', 'has no health score yet', { none: 'Every customer has a health score.' })],
  [/\b(worst|lowest|bottom|best|highest|top)\b(?:\s+(\d+))?/, (m) => { const up = /best|high|top/.test(m[1]), n = Math.min(50, +(m[2] || 5)), l = allCust().filter(scored).sort((a, b) => (up ? -1 : 1) * worstFirst(a, b)).slice(0, n); return askF((c) => l.includes(c), `have the ${up ? 'highest' : 'lowest'} scores`, `has the ${up ? 'highest' : 'lowest'} score`, { by: up ? 'best' : '' }); }],
];
const askApp = (a) => ({ 'microsoft 365': 'Microsoft 365', crm: 'CRM', vmware: 'VMware', servicenow: 'ServiceNow', openshift: 'OpenShift' }[a] || a[0].toUpperCase() + a.slice(1));
// "not", "without" and so on in front of a filter turn it round
const ASK_NOT = /\b(?:not|aren'?t|isn'?t|don'?t|doesn'?t|without|except(?: for)?|excluding)\s+(?:a |an |any |on |in |have |having |using )*$/;
const askFlip = (x) => ({ f: (c) => !x.f(c), say: x.say.map((s, i) => (/^(are|is) /.test(s) ? s.replace(/^(are|is) /, "$1n't ") : /^has /.test(s) ? s.replace('has ', "doesn't have ") : /^(dropped|improved)/.test(s) ? `${i ? "hasn't" : "haven't"} ${s}` : /^could /.test(s) ? s.replace('could ', "couldn't ") : i ? `doesn't ${s.replace(/^(\w+?)s\b/, '$1')}` : `don't ${s}`)), none: `Every customer ${x.say[1]}.`, team: x.team, sample: x.sample });
// What people call each platform. A vendor's name means any of its platforms
const askPlats = [[/\bsnow atlas\b|\batlas\b/, 'Snow Atlas'], [/\bflexera one\b/, 'Flexera One'], [/\bit visibility\b|\bitv\b/, 'IT Visibility'], [/\bflexera cco\b|\bcco\b|\bcloud costs?\b/, 'Flexera CCO'], [/\bslm(?:\s*\/\s*spe)?\b|\bspe\b|\bsnow licen[cs]e manager\b/, 'SLM / SPE'], [/\bxensam\b/, 'Xensam'], [/\b(?:riverbed\s+)?aternity(?:\s+dex)?\b|\briverbed\b/, 'Aternity'], [/\bflexera\b/, 'Flexera']];
// Ordinary words in a question that aren't somebody's name, so they're not reported back as words it didn't know
const ASK_STOP = new Set("a about account accounts across all along also am an and any anyone anything are as at back be been before by can check client clients companies company compare contact contacts could currently customer customers did do does doing each else end ever every everybody everyone find fix focus for from get gets give go going got had has have having haven't he health hello help her hey hi how i if in into is it it's its job jobs just know last latest like list little look looking looks made main make manager managers many me month most much my name named names need needing needs next no nobody not now number of ok okay on one ones open or orbit other our out over people person phone please pm present priorities priority pull quarter quick really report right run say score scores see seen she should show sit so some soon speak start status still tell than thank thanks that the their them then there these they thing things this those time to today together tomorrow total under up urgent us use versus vs want was way we week weeks well were what what's when where which while who who's whose why will with within work working would year yet you your 's to-do devices device machines computers average consultant consultants score's happened happening wrong change changed changes call email talk look after backup renewal review pack slides generate create build main first left amount how's average".split(' '));

/* ---------- who they mean ---------- */
const askCore = (n) => n.toLowerCase().replace(/[’`]/g, "'").replace(/[^a-z0-9&' ]+/g, ' ').replace(/\b(?:ltd|limited|plc|llp|inc|corp|corporation|group|holdings|uk)\b/g, ' ').replace(/\s+/g, ' ').trim();
// Is this whole word, or words, in the question?
const askHas = (q, w) => { for (let i = q.indexOf(w); w && i >= 0; i = q.indexOf(w, i + 1)) if (!/[\w]/.test(q[i - 1] || ' ') && !/[\w]/.test(q[i + w.length] || ' ')) return i; return -1; };
// First words that are ordinary words too, or that lots of companies share. They need more of the name than that
const ASK_DULL = new Set('the first new royal north south east west great national british united global general london city university college school council trust digital home next one direct express central international european american bank wide adventure health group green red amber hot best top'.split(' '));
// How many letters are different, for a name with a typing slip
function askSlip(a, b) { let p = Array.from({ length: b.length + 1 }, (_, i) => i); for (let i = 1; i <= a.length; i++) { const q = [i]; for (let j = 1; j <= b.length; j++) q[j] = Math.min(p[j] + 1, q[j - 1] + 1, p[j - 1] + (a[i - 1] === b[j - 1] ? 0 : 1)); p = q; } return p[b.length]; }

// Turns the words into { full the whole question, names customers they mean, maybe customers it could be, f filters, plats, lost words it didn't know, mine }
function askParse(raw) {
  const full = ` ${raw.slice(0, 200).toLowerCase().replace(/[’`]/g, "'").replace(/[?!.;:](?!\d)/g, ' ').replace(/,(?!\d)/g, ' ').replace(/\s+/g, ' ').trim()} `, o = { full, f: [], names: [], maybe: [], lost: [] }; let q = full; const cut = (m) => { q = q.replace(m, ' '); }, all = allCust();
  // Whole names first, longest first, so "Contoso Retail" isn't taken for "Contoso"
  all.map((c) => [c, c.n.toLowerCase(), askCore(c.n)]).sort((a, b) => b[1].length - a[1].length).forEach(([c, n, core]) => { const two = core.split(' ').slice(0, 2).join(' '), w = [n, core, two].find((x, i) => x && (i < 1 || x.includes(' ')) && askHas(q, x) >= 0); if (w) { o.names.push(c); cut(w); } });
  const no = (m) => q.slice(0, m.index + m[0].search(/\S/)).match(ASK_NOT), take = (m, x) => { const n = no(m); o.f.push(n ? askFlip(x) : x); cut(m[0]); if (n) cut(n[0].trim()); };
  const plats = []; let first = true;
  for (const [re, mk] of askRules) { const m = q.match(re); if (m) { const x = mk(m); if (!x.team || ME.areas.includes(x.team)) take(m, x); } if (first) { first = false; for (const [p, k] of askPlats) { const y = q.match(p); if (!y) continue; const v = VENDORS.find((z) => z[0] === k), on = v ? v[3] : [k], say = v ? k : k === 'Aternity' ? 'Riverbed Aternity DEX' : k; if (no(y)) take(y, askF((c) => c.plats.some((z) => on.includes(z)), `are on ${say}`, `is on ${say}`)); else { plats.push([on, say]); cut(y[0]); } } } }
  if (plats.length) { const on = plats.flatMap((p) => p[0]), say = askList(plats.map((p) => p[1]), 'or'); o.f.push(askF((c) => c.plats.some((p) => on.includes(p)), `are on ${say}`, `is on ${say}`)); }
  // A person or "mine", turned round when "not", "without" and so on come before it
  const named = (w, x) => { const n = q.slice(0, askHas(q, w)).match(ASK_NOT); o.f.push(n ? askFlip(x) : x); cut(w); if (n) cut(n[0].trim()); };
  // Softcat people, by their whole name, or their first name when there's only one of them
  const who = [[amList(), (c) => c.am, 'account manager'], [[...new Set(all.map(alignedTo).filter(Boolean))], alignedTo, 'consultant'], [[...new Set(all.map(jnPerson).filter(Boolean))], jnPerson, 'Customer Journey contact']], firsts = who.flatMap(([l]) => l).map((n) => n.split(' ')[0].toLowerCase());
  for (const [l, of, job] of who) for (const n of l) { const w = n.toLowerCase(), f = w.split(' ')[0], hit = askHas(q, w) >= 0 ? w : f.length > 2 && !ASK_STOP.has(f) && new Set(l.filter((x) => x.toLowerCase().startsWith(`${f} `))).size === 1 && firsts.filter((x) => x === f).length === 1 && askHas(q, f) >= 0 ? f : ''; if (hit) named(hit, askF((c) => of(c) === n, `have ${n} as their ${job}`, `has ${n} as their ${job}`)); }
  // People at the customer
  for (const c of all) for (const p of c.contacts || []) { const w = String(p[0] || '').toLowerCase(); if (w.includes(' ') && askHas(q, w) >= 0) named(w, askF((x) => (x.contacts || []).some((y) => y[0] === p[0]), `have ${p[0]} as a contact`, `has ${p[0]} as a contact`)); }
  const mine = q.match(/\b(?:my|mine)\b|\bi look after\b/); if (mine) { o.mine = true; named(mine[0], askF((c) => myRoles(c).length > 0, 'are yours', 'is yours', { none: "You aren't set to look after any customers yet." })); }
  // What's left: the first word of a name, a name with a slip in it, or a word it doesn't know
  for (const w of q.split(' ').filter((x) => x && !/^[\d&£%-]+$/.test(x))) { const word = w.replace(/'s?$/, '').replace(/^'/, ''); if (!word || ASK_STOP.has(word)) continue; const by = (f) => all.filter((c) => { const x = askCore(c.n).split(' ')[0]; return !ASK_DULL.has(x) && f(x); });
    let hit = word.length > 2 && !ASK_DULL.has(word) ? by((x) => x === word) : []; if (!hit.length && word.length > 5) hit = by((x) => x.length > 5 && askSlip(word, x) <= (word.length > 6 ? 2 : 1)); hit = hit.filter((c) => !o.names.includes(c));
    if (hit.length === 1) o.names.push(hit[0]); else if (hit.length) o.maybe.push(...hit); else if (!o.names.length) o.lost.push(word); }
  return o;
}

/* ---------- the answer ---------- */
const askDay = (d) => new Date(Date.now() + d * DAY).toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: d > 300 ? 'numeric' : undefined });
const askPill = (t, k = '') => `<span class="pill sc ${k}">${t}</span>`, askLeft = (d) => askPill(plural(d, 'day'), d <= 30 ? 'r' : d <= 60 ? 'a' : 'g');
// Most urgent first: a low score, HOT, and a renewal coming up
const askRank = (c) => (scored(c) ? 100 - c.th.score : 0) + (hotOf(c) ? 35 : 0) + (askRenews(c) == null ? 0 : askRenews(c) <= 60 ? 25 : askRenews(c) <= 90 ? 12 : 0);
const askActs = (c) => (scored(c) ? `${presentBtn(c)}${packHealth(c)}` : '');
// Customer Journey's reports (journey-report.js), the one they asked for first
const askReps = (c, is) => { if (!askCj(c)) return ''; const l = jnRepKinds(c), k = l.find((x) => is({ health: /\b(health|tickets?|cases?)\b/, eng: /\bengagement\b/, qbr: /\b(qbr|quarter\w*)\b/, imp: /\b(implementation|project|set ?up)\b/ }[x])) || l[0]; return [k, ...l.filter((x) => x !== k)].map((x, i) => jnBtn(c, [JN_REP[x][0], 'report', x], i ? 'btn q' : 'btn')).join(''); };
const askCj = (c) => !!c.ss && jnOn() && ME.areas.includes('cjt');

function askAnswer(raw) {
  const o = askParse(raw), is = (r) => r.test(o.full);
  if (o.names.length === 1 && !o.maybe.length) return askOne(o.names[0], is);
  if (o.names.length > 1) { const l = o.names.slice(0, 6).sort(worstFirst), s = l.filter(scored); return { a: s.length ? `${askList(s.map((c) => `${E(c.n)} scores ${c.th.score}`))}.` : `${askList(l.map((c) => E(c.n)))} have no health score yet.`, b: s.length > 1 ? `${E(s[0].n)} needs the most help.` : '', l }; }
  if (o.maybe.length) return { a: 'Which one do you mean?', b: '', l: [...new Set(o.maybe)].sort((a, b) => a.n.localeCompare(b.n)) };
  // One report on every customer (health-pack.js)
  if (is(/\b(reports?|packs?)\b/) && is(/\b(everyone|everybody|(every|each) customer|all (?:of )?(?:the |our |my )?customers|whole team)\b/) && allCust().some(scored)) return { a: 'The report on every customer is ready.', b: "Who needs help first, and why. It's for us only.", l: [], acts: '<button class="btn" data-hpack="">Open the report</button>' };
  // A team's name on its own opens that team
  const T = TEAMS.find((t) => ME.areas.includes(t.k) && [t.n, t.n.replace(/^SAM /, ''), t.k].some((n) => o.full.trim().replace(/^(?:go to|open|show me|show|the)\s+/, '').replace(/\s+(?:team|page)$/, '') === n.toLowerCase()));
  if (T) return { a: E(T.n), b: E(T.job || ''), l: [], acts: `<button class="btn" data-team-go="${T.k}">Open ${E(T.n)}</button>` };
  const pool = allCust().filter((c) => o.f.every((f) => f.f(c))), left = o.lost.length ? `ORBIT left out “${E(askList(o.lost.slice(0, 3)))}”, because it doesn't know what that means. ` : '', sample = o.f.some((f) => f.sample) ? 'This is sample data for now. ' : '';
  // What first?
  if (is(/\b(first|priorit\w*|focus|urgent|most important|should i|to do|start|needs? (?:help|me|us))\b/) && !o.lost.length) {
    // Asked with nothing else in the question, it's the same list as Do first on Home (home-brief.js)
    const j = o.f.length ? [] : hbJobs().slice(0, 3), end = (t) => E(String(t).replace(/[.?!]+$/, '')); if (j.length) return { a: `Start with ${E(j[0].n)}. ${end(j[0].t)}.`, b: `${j[0].s ? `${end(j[0].s)}.` : ''}${j[1] ? ` Then ${E(askList(j.slice(1).map((x) => x.n)))}.` : ''}`.trim(), l: j.map((x) => find(x.n)), why: (c) => (j.find((x) => x.n === c.n) || {}).t || whyThem(c) };
    const own = o.f.length ? pool : allCust().filter((c) => myRoles(c).length), l = (own.length ? own : pool).filter((c) => askRank(c) > 25).sort((a, b) => askRank(b) - askRank(a)).slice(0, 3), c = l[0]; if (!c) return { a: 'Nothing is urgent.', b: 'Everybody ORBIT can measure is healthy, and nobody is HOT.', l: [] };
    const f = scored(c) && topFix(c.th), d = askRenews(c), bits = [scored(c) && `scores ${c.th.score}`, hotOf(c) && 'is HOT', d != null && d <= 90 && `renews in ${plural(d, 'day')}`].filter(Boolean);
    return { a: `Start with ${E(c.n)}.${f ? ` ${E(fixJob(f, c.th)[0])}.` : ''}`, b: `${bits.length ? `It ${askList(bits)}.` : ''}${l[1] ? ` Then ${E(askList(l.slice(1).map((x) => x.n)))}.` : ''}`, l, hot: true };
  }
  if (is(/\bwhat(?:'s| has| is)? (?:changed|new|happened|moved)\b|\bnews\b/) && !o.f.length) {
    // Since yesterday: the same list as on Home
    if (is(/\b(yesterday|today|overnight)\b/)) { const n = hbNews(); return { a: n.length ? `${plural(n.length, 'customer')} ${n.length === 1 ? 'has' : 'have'} news since ${hbSince()}.` : `Nothing has changed since ${hbSince()}.`, b: n[0] ? `${E(n[0].n)}: ${E(n[0].t)}.` : '', l: n.map((x) => find(x.n)), why: (c) => (n.find((x) => x.n === c.n) || {}).t || whyThem(c) }; }
    const l = movedMost(); return { a: l.length ? `${E(l[0].n)} moved the most this week.` : 'No scores have moved this week.', b: '', l, num: (c) => askChange(askMoved(c)) }; }
  if (!o.f.length && (o.lost.length || !is(/\b(average|how many|everyone|everybody|(?:list|show|all)(?: me)?(?: the| our)?(?: all)?(?: the| our)? customers)\b/))) return null;
  const n = pool.length, doing = askList(o.f.map((f) => f.say[n === 1 ? 1 : 0])), all = o.f.length ? `${plural(n, 'customer')} ${doing}` : `There ${n === 1 ? 'is 1 customer' : `are ${n} customers`}`, by = (o.f.find((f) => f.by) || {}).by, S1 = pool.filter(scored);
  const feed = o.f.some((f) => f.cases) && SAMFEED && !casesShared() ? "Sync isn't sharing its cases with ORBIT yet, so only ones raised here count. " : '';
  if (!n) { const best = o.f.length > 1 && o.f.map((f) => [f, allCust().filter((c) => o.f.every((g) => g === f || g.f(c))).length]).sort((a, b) => b[1] - a[1])[0]; return { a: o.f.length > 1 ? 'No customers match all of that.' : E(o.f[0].none || `No customers ${o.f[0].say[0]}.`), b: `${left}${feed}${best && best[1] ? `Without “${E(best[0].say[0])}” there ${best[1] === 1 ? 'is 1' : `are ${best[1]}`}. ` : ''}${sample}`, l: [] }; }
  if (is(/\baverage\b/) && S1.length) { const low = [...S1].sort(worstFirst)[0]; return { a: `The average score is ${Math.round(S1.reduce((s, c) => s + c.th.score, 0) / S1.length)}.`, b: `${left}Across ${plural(S1.length, 'customer')} with a score. ${E(low.n)} is the lowest, at ${low.th.score}.`, l: S1.sort(worstFirst) }; }
  const l = pool.sort(by === 'renews' ? (a, b) => askRenews(a) - askRenews(b) : by === 'week' || by === 'month' ? (a, b) => Math.abs(askMoved(b, by === 'month')) - Math.abs(askMoved(a, by === 'month')) : by === 'best' ? (a, b) => -worstFirst(a, b) : o.f.some((f) => f.hot) ? (a, b) => HOT_RANK[hotRag(hotOf(a) || {})] - HOT_RANK[hotRag(hotOf(b) || {})] || worstFirst(a, b) : worstFirst), c = l[0];
  const kind = (o.f.find((f) => f.kind) || {}).kind, low = [...S1].sort(worstFirst)[0], more = by === 'renews' ? `${E(c.n)} is first, on ${askDay(askRenews(c))}.` : by === 'week' || by === 'month' ? `${E(c.n)} moved the most, by ${plural(Math.abs(askMoved(c, by === 'month')), 'point')}.` : by === 'best' ? `${E(c.n)} is top, at ${c.th.score}.` : low && n > 1 ? `${E(low.n)} has the lowest score, at ${low.th.score}.` : '';
  return { a: `${E(all)}.`, b: `${left}${feed}${more} ${sample}`.trim(), l, hot: o.f.some((f) => f.hot), num: by === 'renews' ? (x) => askLeft(askRenews(x)) : by === 'week' || by === 'month' ? (x) => askChange(askMoved(x, by === 'month')) : undefined,
    // Asked about one kind of problem? Say that one, not their biggest
    why: kind ? (x) => { const f = ((x.th && x.th.fixes) || []).find((y) => String(y.key).startsWith(kind) && y.key !== 'coverage|unscanned'); return f ? fixWrong(f, x.th) : whyThem(x); } : undefined };
}
const askChange = (d) => askPill(`${d > 0 ? '+' : '−'}${Math.abs(d)}`, d > 0 ? 'g' : 'r');

// A question about one customer. is: does the question have these words in it?
function askOne(c, is) {
  const n = E(c.n), x = c.th, l = [c], f = scored(c) && topFix(x), jobs = scored(c) ? toFix(x) : [], d = askRenews(c), main = (c.contacts || [])[0], back = (c.contacts || []).find((p) => p[4]), con = alignedTo(c);
  const well = f ? `${E(fixWrong(f, x))}.` : scored(c) ? 'Nothing needs fixing.' : '';
  if (askCj(c) && is(/\b(when|next|last|book|arrange|schedule|move)\b.*\b(calls?|meetings?|qbrs?|reviews?|sessions?|spoken?|speak)\b/)) { const e = jnNext(c), s = jnLast(c); return { a: e && !e.idea ? `The next ${E(jnKind(e.kind))} with ${n} is ${e.d < 2 ? jnDay(e.d).toLowerCase() : `on ${jnLong(e.d)}`}${e.time ? ` at ${e.time}` : ', with no time yet'}.` : `Nothing is booked with ${n}.`, b: s ? `They last spoke ${jnBack(-s.d)}.` : 'Nobody has written up a call with them yet.', l, acts: jnBtn(c, e && !e.idea ? [e.time ? 'Move it' : 'Book it', 'book', e.id] : ['Book a call', 'book'], 'btn') + jnBtn(c, ['Write one up', 'write'], 'btn q') }; }
  if (is(/\bhealth packs?\b|\btechnical health\b.*\b(reports?|packs?)\b|\b(reports?|packs?)\b.*\btechnical health\b/)) return scored(c) ? { a: `The health pack for ${n} is ready.`, b: "Open it, then choose whether it's for us or for them.", l, acts: packHealth(c, 'btn') } : { a: `${n} has no reading yet, so there's nothing to put in a pack.`, b: '', l };
  if (is(/\b(present|slides|reports?|review|pack|qbr)\b/)) { const reps = askReps(c, is); if (reps) return { a: `Here are the reports for ${n}.`, b: "Open one, then choose the dates and whether it's for us or for them.", l, acts: reps + askActs(c) }; }
  if (is(/\b(present|slides|report|review|pack|qbr)\b/)) return scored(c) ? { a: `Two ways to show ${n} how they're doing.`, b: "Present opens their slides. Health pack is a page to print or send, for us or for them.", l, acts: askActs(c) } : { a: `${n} has no health score yet, so there's nothing to present.`, b: '', l };
  if (is(/\b(who|who's|contacts?|looks? after|account manager|speak|call|email|consultant|backup)\b/)) return { a: c.am && c.am !== NOAM ? `${E(c.am)} looks after ${n}${con ? `, with ${E(con)} as the consultant` : ''}.` : con ? `${E(con)} is the consultant for ${n}. No account manager is set.` : `Nobody is set to look after ${n} yet.`, b: (main ? `Speak to ${E(main[0])}${main[1] ? `, ${E(main[1])},` : ''} there.${back && back !== main ? ` ${E(back[0])} is the backup.` : ''}` : "ORBIT hasn't got a contact there yet.") + (jnPerson(c) ? ` ${E(jnPerson(c))} looks after them for Customer Journey.` : ''), l };
  if (is(/\b(when|renew\w*|contract)\b/)) return { a: d == null ? `ORBIT hasn't got a renewal date for ${n}.` : `${n} renews in ${plural(d, 'day')}, on ${askDay(d)}.`, b: CUST.includes(c) ? 'This is sample data for now.' : '', l };
  if (is(/\b(cases?|tickets?)\b/)) { const k = casesOpen(c); return { a: k == null ? `Sync isn't sharing its cases with ORBIT, so it can't say for ${n}.` : k ? `${n} has ${plural(k, 'open case')}.` : `${n} has no open cases.`, b: k ? "They're under Cases on their page." : '', l }; }
  if (is(/\b(?:devices?|computers|machines)\b/) && askDevs(c)) return { a: `${n} has ${askDevs(c).toLocaleString('en-GB')} devices.`, b: x && x.reportingPct != null ? `${Math.floor(x.reportingPct)}% of them have reported in the last ${x.days || 7} days.` : '', l };
  if (is(/\b(platforms?|using|products?)\b/)) return { a: c.plats.length ? `${n} is on ${E(askList(c.plats))}.` : `${n} has no platforms set yet.`, b: '', l };
  if (is(/\b(fix|first|improve|raise|next|should)\b/) && scored(c)) return f ? { a: `${E(fixJob(f, x)[0])}.`, b: `That takes ${n} from ${x.score} to ${scoreWith(x, [f.key]).score}.`, l } : { a: `Nothing to fix. ${n} scores ${x.score}.`, b: '', l };
  if (is(/\b(why|drop\w*|wrong|problems?|issues?|happen\w*|chang\w*|red|amber|critical)\b/) && scored(c)) { const m = askMoved(c); return { a: jobs.length ? `${n} is at ${x.score} because of ${plural(jobs.length, 'problem')}.` : `Nothing is wrong at ${n}. They score ${x.score}.`, b: `${well}${m ? ` The score is ${m > 0 ? 'up' : 'down'} ${Math.abs(m)} this week.` : ''}`, l }; }
  if (!scored(c)) return { a: `${n} has no health score yet.`, b: `${c.am && c.am !== NOAM ? `${E(c.am)} looks after them.` : ''}${d != null ? ` They renew in ${plural(d, 'day')}.` : ''}`, l };
  return { a: `${n} scores ${x.score}: ${BAND_WORD[thBand(x)].toLowerCase()}.`, b: `${well}${d != null ? ` They renew in ${plural(d, 'day')}.` : ''}`, l };
}

// Whose scores have moved the most since Monday, up or down. Also what the Live pill shows under "This week" (live-pill.js)
const movedMost = (l = allCust()) => l.filter((c) => askMoved(c)).sort((a, b) => Math.abs(askMoved(b)) - Math.abs(askMoved(a)) || worstFirst(a, b)).slice(0, 3);

// Only little words so far, such as "who" or "the": they're still typing
const askMore = (raw) => { const o = askParse(raw); return !o.lost.length && !o.f.length && !o.names.length; };

// No answer: is it part of somebody's name? Customers first, then the people there
function askFind(raw) {
  const w = raw.trim().toLowerCase(), l = w.length < 2 ? [] : allCust().filter((c) => c.n.toLowerCase().includes(w) || (c.contacts || []).some((p) => String(p[0]).toLowerCase().includes(w)) || (c.am || '').toLowerCase().includes(w)), at = (c) => (c.n.toLowerCase().startsWith(w) ? 0 : (c.contacts || []).some((p) => ` ${String(p[0]).toLowerCase()}`.includes(` ${w}`)) ? 1 : c.n.toLowerCase().includes(w) ? 2 : 3);
  return { l: l.sort((a, b) => at(a) - at(b) || a.n.localeCompare(b.n)), why: (c) => { const p = !c.n.toLowerCase().includes(w) && (c.contacts || []).find((x) => String(x[0]).toLowerCase().includes(w)); return p ? `${p[0]}${p[1] ? `, ${p[1]}` : ''}` : whyThem(c); } };
}
