// SAM Intelligence's service score: is a managed customer getting what they pay for?
/* ============================================================ THE SERVICE SCORE, out of 100
   It's about what Softcat does for a customer, so it sits beside technical health and is never mixed with it. Technical health is still the only health score.
   Four parts. Anything a customer's agreement doesn't include leaves its points out too, and the rest is scaled to 100.
     lic   Licences up to date    30   this month's purchases entered 15 · main vendors set up 10 · agreements have an end date 5
     elp   Licence position       25   the share of agreed vendors with one that's new enough for what they bought
     rep   Report and call        25   the monthly report sent 15 · the monthly call or workshop held 10. With a second report in the agreement: 10, 5 and 10
     act   Renewals and actions   20   the customer was told SV_TELL days before a software agreement ends 10 · shortfalls and savings have an owner and aren't late 10
   What's found never lowers it. Only leaving it with nobody on it does.
   Waiting on the customer doesn't count either way for SV_WAIT days. After that it counts again, so asking once can't hide it.
   Too few devices reporting puts the report on hold. That doesn't lower the score, but they were promised a report, so the score stops at SV_CAP until one goes out.
   The points are proposed: SAM Intelligence still has to agree them. TO CHANGE ONE: change it here and in svHow (service-page.js). tests/service-score.test.js checks the rules above */
const SV_PARTS = [['lic', 'Licences up to date', 30], ['elp', 'Licence position', 25], ['rep', 'Report and call', 25], ['act', 'Renewals and actions', 20]];
const SV_WORDS = { r: 'Falling behind', a: 'Nearly there', g: 'On track' };
// SAFE: licence numbers need this share of devices reporting · CAP: the most they can score while the report is on hold, one below green · TELL: days before a software agreement ends · WAIT: days
const SV_SAFE = 70, SV_CAP = 74, SV_TELL = 90, SV_WAIT = 30;

/* ---------- days. Kept as 2026-12-22, and shown as 22 December ---------- */
const svIso = (d = new Date()) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
const svDate = (iso) => new Date(iso + 'T12:00:00'), svDay = (iso) => svDate(iso).toLocaleDateString('en-GB', { day: 'numeric', month: 'long' });
const svIn = (days) => { const d = new Date(); d.setHours(12, 0, 0, 0); d.setDate(d.getDate() + days); return d; };
// The same, moved on to Monday when it lands on a weekend
const svWork = (days) => { const d = svIn(days), w = d.getDay(); if (w === 6 || !w) d.setDate(d.getDate() + (w ? 2 : 1)); return svIso(d); };
const svAgo = (iso) => Math.round((svDate(svIso()) - svDate(iso)) / 864e5);
// This month's name, or one before it
const svMonth = (back = 0) => { const d = new Date(); return new Date(d.getFullYear(), d.getMonth() - back, 1).toLocaleDateString('en-GB', { month: 'long' }); };

// SAMPLE: everything in SERVICE is made up, until ORBIT reads licences from Snow and SAMSync says what each customer's agreement includes.
// It only shows for a customer ORBIT has under the same name. Days are counted from today, so it never goes out of date
// level: what their service is called · gets: what theirs includes: setup (main vendors set up in Snow), workshop (instead of a briefing call), log (shortfalls and savings followed up), second (a second report)
// every: months between licence positions (left out: not bought) · was: last month's score · ren: days until their service with Softcat renews · spare: spare licences Snow shows, when following them up isn't included
// vendors: [name, fully set up in Snow, months since their licence position (null: not agreed), what's missing]
// ends: software agreements ending in the next 90 days: [name, days left, the customer has been told]
// finds: [what, kind (short, save or risk), how many or how much, who has it, days until it's due (below 0: late)]
const SERVICE = {
  'Fabrikam Inc': { level: 'Intelligence', gets: ['setup', 'workshop', 'log'], every: 12, was: 70, who: 'Marcus Lee', buy: 'in', agr: [48, 48], report: 1, call: 0, ren: 96, ends: [['Microsoft Enterprise Agreement', 71, 1], ['Adobe VIP', 55, 1]],
    vendors: [['Microsoft', 1, 3], ['Adobe', 1, 14], ['Oracle', 0, 5, '3 licences have no metric'], ['IBM', 0, null, '7 licences have no product matched']],
    finds: [['Adobe Acrobat Pro', 'save', 6800], ['Oracle Java SE', 'risk', 0, 'Marcus Lee', -14], ['SQL Server Standard', 'short', 12, 'Marcus Lee', 17], ['Microsoft 365 E5', 'save', 14200, 'Marcus Lee', 24], ['Visio Plan 2', 'save', 3100, 'Marcus Lee', 31]] },
  'Contoso Ltd': { level: 'Intelligence', gets: ['setup', 'workshop', 'second'], every: 6, was: 52, who: 'Marcus Lee', buy: 'no', agr: [40, 52], report: 0, second: 0, call: 1, ren: 24, ends: [['Adobe VIP', 33, 1]],
    vendors: [['Microsoft', 1, 4], ['Adobe', 1, 8], ['Oracle', 0, null, '4 licences have no agreement']],
    finds: [['Microsoft 365 E3', 'short', 120], ['Oracle Database EE', 'risk', 0], ['Adobe Acrobat Pro', 'save', 18400, 'Marcus Lee', 17]] },
  Proseware: { level: 'Intelligence', gets: ['setup', 'workshop', 'log'], every: 12, was: 41, who: 'Nina Ward', buy: 'in', agr: [30, 61], report: 0, call: 1, ren: 100, ends: [['VMware Enterprise Plus', 41, 0], ['Microsoft Enterprise Agreement', 83, 1]],
    vendors: [['Microsoft', 1, 6], ['Oracle', 0, 17, '9 licences have no metric'], ['VMware', 0, 13, 'Nothing entered yet']],
    finds: [['VMware vSphere', 'short', 34], ['Oracle Database EE', 'short', 6, 'Nina Ward', -21], ['Windows Server 2012', 'risk', 0], ['Microsoft 365 E3', 'save', 21600, 'Nina Ward', 21]] },
  'Woodgrove Bank': { level: 'Intelligence', gets: ['setup', 'workshop', 'log'], every: 6, was: 95, who: 'Nina Ward', buy: 'in', agr: [74, 74], report: 1, call: 1, ren: 211, ends: [],
    vendors: [['Microsoft', 1, 2], ['Oracle', 1, 4], ['IBM', 1, 5], ['Adobe', 1, 1]],
    finds: [['IBM Db2', 'short', 4], ['Microsoft 365 E5', 'save', 32500, 'Nina Ward', 24], ['Oracle WebLogic', 'risk', 0, 'Nina Ward', 28], ['Adobe Creative Cloud', 'save', 7400, 'Nina Ward', 38]] },
  'Tailspin Toys': { level: 'Reports only', gets: [], every: 12, was: 66, who: 'Marcus Lee', buy: 'in', agr: [14, 14], report: 1, call: 1, ren: 115, ends: [['Adobe VIP', 38, 0]], vendors: [['Microsoft', 1, 5], ['Adobe', 1, 15]], spare: 4900 },
  'Northwind Traders': { level: 'Reports only', gets: [], was: 60, who: 'Nina Ward', buy: 'none', agr: [12, 20], report: 0, call: 0, ren: 240, ends: [] },
  'Wide World Importers': { level: 'Reports only', gets: [], was: 40, who: 'Marcus Lee', buy: 'no', agr: [22, 22], report: 0, call: 1, ren: 178, ends: [['Microsoft Enterprise Agreement', 74, 1]], spare: 11200 },
  'Adventure Works': { level: 'Intelligence', gets: ['setup', 'workshop', 'second'], every: 6, was: 96, who: 'Nina Ward', buy: 'none', agr: [31, 31], report: 1, second: 1, call: 1, ren: 305, ends: [['Adobe VIP', 62, 1]], vendors: [['Microsoft', 1, 3], ['Adobe', 1, 5]], finds: [['Adobe Acrobat Pro', 'save', 2600, 'Nina Ward', 21]] },
};
// A sample customer is managed until somebody unticks it in their settings, the same as a real one, and then their score goes. CSET0 is what settings start from (services-and-people.js)
Object.entries(SERVICE).forEach(([n, s]) => { if (!CSET0[n]) { CSET0[n] = { intel: true, intelName: s.who, cjt: false }; CSET[n] = { ...CSET0[n] }; } });
const svHas = (c) => !!SERVICE[c.n] && isManaged(c), svCusts = () => allCust().filter(svHas);

/* ---------- what people have said is done, saved for everyone ---------- */
// SVKEPT: by customer, filled by hydrate() in shared/saving.js. KEEP IN STEP: IsService in OrbitStore.cs, which refuses anything else
//   m     the month it's about, 2026-12
//   did   what's been ticked, and the day: buy, buy.none (nothing was bought), buy.wait (the customer's been asked), report, second, call, elp|a vendor, ren|an agreement
//   own   what was found, by name: { who, by } somebody has it · { left } the customer decided to leave it, and when · { done } and when
//   next  the day of the next workshop, or ''
//   ws    the month's workshop (workshop.js): { list, picks, next, held, was, now }, or null
const SVKEPT = {};
// A new month starts with nothing ticked. What goes on longer than a month stays: owners, licence positions, renewals, and purchases the customer's been asked for
function svKept(n) {
  const v = SVKEPT[n] || {}, m = svIso().slice(0, 7), same = v.m === m;
  return { m, did: Object.fromEntries(Object.entries(v.did || {}).filter(([k]) => same || /^((elp|ren)\||buy\.wait$)/.test(k))), own: { ...v.own }, next: v.next || '', ws: (same && v.ws) || null };
}
// WHO MAY SAVE IT. KEEP IN STEP: SaveEntry in OrbitStore.cs, which decides
const svCan = () => !ME.view && (ME.admin || ME.home === 'intel' || ME.home === 'cjt');
const svSave = (n, v) => { SVKEPT[n] = v; keep('service', n, v); return saved(`${n} saved`, false); };

/* Reads one customer: every item with its points, and every job with what doing it is worth. kept: what's been ticked, or what it would be
   item: k, part, name, max, got, note · na: why it isn't counted
   job:  k, t the problem, w the small line, d the detail, add its points, tick a person can say it's done, late days late, short one word for lists
         alts other answers, as [button, what's kept] · done: the day it was ticked · wait: asked the customer, so it isn't counted for now */
function svRead(c, kept = svKept(c.n)) {
  const s = SERVICE[c.n], { did, own } = kept, items = [], jobs = [], gets = (k) => s.gets.includes(k), call = gets('workshop') ? 'workshop' : 'briefing call';
  const pct = c.th && c.th.reportingPct != null ? Math.floor(c.th.reportingPct) : null, hold = pct != null && pct < SV_SAFE;
  // One item. todo: the jobs that would finish it. Its points are what it has already, and those of any job that's been ticked
  const item = (k, part, name, max, has, note, todo = []) => {
    todo.forEach((j) => { j.done = j.done || did[j.k]; jobs.push(j); });
    const got = has + todo.filter((j) => j.done).reduce((n, j) => n + j.add, 0); items.push({ k, part, name, max, got: Math.min(max, got), note: todo.length && todo.every((j) => j.done) ? todo[0].said || `Ticked off on ${svDay(todo[0].done)}` : note });
  };
  const skip = (k, part, name, na) => items.push({ k, part, name, na });

  const asked = did['buy.wait'] ? svAgo(did['buy.wait']) : -1, bought = did.buy || did['buy.none'], sent = "Anything bought outside Softcat has to come from the customer.";
  if (s.buy === 'no' && !bought && asked >= 0 && asked < SV_WAIT) { skip('buy', 'lic', 'Purchases entered', 'waiting on the customer'); jobs.push({ k: 'buy', wait: 1, t: 'Waiting for their purchases', w: `Asked on ${svDay(did['buy.wait'])}. Not counted for ${SV_WAIT} days`, d: sent, add: 15, alts: [["They've sent them", 'buy']] }); }
  else item('buy', 'lic', 'Purchases entered', 15, s.buy === 'no' ? 0 : 15, s.buy === 'none' ? 'Nothing was bought' : s.buy === 'in' ? 'Everything they bought is in Snow' : 'Not entered yet',
    s.buy === 'no' ? [{ k: 'buy', done: bought, said: did['buy.none'] && 'Nothing was bought', t: "Their purchases haven't been entered", w: asked >= SV_WAIT ? `Asked ${asked} days ago, so it counts again` : 'Due 12 days ago', d: `Softcat orders arrive by themselves. ${sent}`, add: 15, tick: 1, late: 12, short: 'purchases', act: 'Entering them', alts: [["I've asked the customer", 'buy.wait'], ['Nothing was bought', 'buy.none']] }] : []);
  if (gets('setup')) { const v = s.vendors, no = v.filter((x) => !x[1]);
    item('set', 'lic', 'Main vendors set up', 10, (10 * (v.length - no.length)) / v.length, `${v.length - no.length} of ${v.length} fully set up in Snow`,
      no.length ? [{ k: 'set', t: `${andList(no.map((x) => x[0]))} ${no.length === 1 ? "isn't" : "aren't"} fully set up`, w: 'Read from Snow each night', d: `${no.map((x) => `${x[0]}: ${x[3].charAt(0).toLowerCase()}${x[3].slice(1)}`).join('. ')}. ORBIT sees it's done the next morning, so there's nothing to tick.`, add: (10 * no.length) / v.length }] : []); }
  else skip('set', 'lic', 'Main vendors set up', "not in their agreement");
  { const [has, all] = s.agr, n = all - has;
    item('agr', 'lic', 'Agreements have an end date', 5, (5 * has) / all, `${has} of ${all}`, n ? [{ k: 'agr', t: `${plural(n, 'agreement')} ${n === 1 ? 'has' : 'have'} no end date`, w: 'Read from Snow each night', d: "Without one, ORBIT can't warn anybody before it ends.", add: (5 * n) / all }] : []); }

  // One that's been ticked is new again, until it's as old as the one it replaced was allowed to get
  const age = (x) => (did['elp|' + x[0]] ? Math.floor(svAgo(did['elp|' + x[0]]) / 30.4) : x[2]);
  if (s.every) { const v = s.vendors.filter((x) => x[2] != null), old = v.filter((x) => x[2] >= s.every), good = v.filter((x) => age(x) < s.every).length;
    item('elp', 'elp', 'Licence positions in date', 25, (25 * (v.length - old.length)) / v.length, `${good} of ${v.length} vendors under ${s.every} months old`,
      old.map((x) => ({ k: 'elp|' + x[0], t: `${x[0]}'s licence position is ${x[2]} months old`, w: `Their agreement has a new one every ${s.every} months`, d: "Build a new one from this month's Snow data and send it to the customer.", add: 25 / v.length, tick: 1, act: 'A new one' }))); }
  else skip('elp', 'elp', 'Licence positions in date', "not in their agreement");

  const most = gets('second') ? 10 : 15;
  if (hold) skip('report', 'rep', 'Monthly report', 'on hold, with SAM Technical');
  else item('report', 'rep', 'Monthly report', most, s.report ? most : 0, s.report ? 'The last one went out on time' : "The last one hasn't gone out",
    s.report ? [] : [{ k: 'report', t: "The monthly report hasn't gone out", w: 'Due 7 days ago', d: `${pct == null ? 'Check enough devices are reporting first, so the licence numbers are safe to send.' : `Enough devices are reporting (${pct}%), so the licence numbers are safe to send.`}`, add: most, tick: 1, late: 7, short: 'report', act: 'Sending it' }]);
  // It's news, not licence numbers, so it doesn't need enough devices reporting
  if (gets('second')) item('second', 'rep', 'Second report', 5, s.second ? 5 : 0, s.second ? 'The last one was sent' : "The last one wasn't sent",
    s.second ? [] : [{ k: 'second', t: "The second report wasn't sent", w: 'Due 23 days ago', d: 'Their agreement includes a second, shorter report each month.', add: 5, tick: 1, late: 23, short: 'second report', act: 'Sending the next one' }]);
  item('call', 'rep', `Monthly ${call}`, 10, s.call ? 10 : 0, did.call ? `Held on ${svDay(did.call)}` : s.call ? 'The last one was held' : 'The last one was missed',
    s.call ? [] : [{ k: 'call', said: did.call && `Held on ${svDay(did.call)}`, t: `No ${call} for two months`, w: 'The last one was missed', d: `Holding the next ${call} gets the points back.`, add: 10, tick: 1, late: 22, short: call, act: 'Holding the next one' }]);

  { const e = s.ends, no = e.filter((x) => !x[2]);
    if (!e.length) skip('ren', 'act', 'Told about renewals', `no software agreements end in the next ${SV_TELL} days`);
    else item('ren', 'act', 'Told about renewals', 10, (10 * (e.length - no.length)) / e.length, `Told about ${e.length - no.filter((x) => !did['ren|' + x[0]]).length} of ${e.length} ending in the next ${SV_TELL} days`,
      no.map((x) => ({ k: 'ren|' + x[0], t: `Their ${x[0]} ends in ${x[1]} days`, w: "They haven't been told", d: `Tell them ${SV_TELL} days before, so there's time to check what they still need.`, add: 10 / e.length, tick: 1, late: SV_TELL - x[1], short: 'renewal', act: 'Telling them' }))); }
  const today = svIso(), finds = (s.finds || []).map(([what, kind, n, who, due], i) => { const o = own[what] || (who ? { who, by: svWork(due) } : {}); return { i, what, kind, n, who: o.who || '', by: o.by || '', left: o.left || '', done: o.done || '', late: !!o.by && o.by < today }; });
  const bad = finds.filter((f) => !f.left && !f.done && (!f.who || f.late));
  if (!gets('log')) skip('acts', 'act', 'Shortfalls and savings followed up', 'not in their agreement');
  else item('acts', 'act', 'Shortfalls and savings followed up', 10, finds.length ? (10 * (finds.length - bad.length)) / finds.length : 10, `${finds.length - bad.length} of ${finds.length} have an owner and are on time`,
    bad.length ? [{ k: 'acts', t: `${bad.length} of ${finds.length} findings ${bad.length === 1 ? 'needs' : 'need'} somebody`, w: 'No owner yet, or past their date', d: 'Finding a shortfall never lowers the score. Leaving it with nobody on it does.', add: (10 * bad.length) / finds.length, go: 'money', act: 'Sorting that' }] : []);

  const used = items.filter((x) => !x.na), got = used.reduce((n, x) => n + x.got, 0), max = used.reduce((n, x) => n + x.max, 0), raw = Math.round((100 * got) / max), at = (v) => Math.min(hold ? SV_CAP : 100, Math.round((100 * v) / max)), score = at(got);
  jobs.forEach((j) => (j.gain = j.wait ? 0 : j.done ? score - at(got - j.add) : at(got + j.add) - score));
  jobs.sort((a, b) => !!a.wait - !!b.wait || b.add - a.add);
  return { c, s, kept, who: (CSET[c.n] || {}).intelName || s.who, gets, age, pct, hold, call, items, jobs, open: jobs.filter((j) => !j.done && !j.wait), finds, bad, got, max, raw, score, capped: raw > score, band: healthLvl(score) };
}
const andList = (l) => (l.length < 2 ? l.join('') : `${l.slice(0, -1).join(', ')} and ${l[l.length - 1]}`);
const upper = (s) => s.charAt(0).toUpperCase() + s.slice(1);
const svAll = () => svCusts().map((c) => svRead(c)).sort((a, b) => a.score - b.score || a.c.n.localeCompare(b.c.n));
// A part's points, for the bars. Empty when nothing in it applies to this customer
const svPart = (r, k) => { const l = r.items.filter((x) => x.part === k), on = l.filter((x) => !x.na); return on.length ? { got: on.reduce((n, x) => n + x.got, 0), max: on.reduce((n, x) => n + x.max, 0), l } : { l }; };
// What a job is worth, beside it
const svPts = (r, j) => (j.wait ? 'Waiting' : j.gain ? `+${j.gain}` : r.hold && r.score >= SV_CAP ? 'On hold' : '+0');
// Something found, in words
const svFind = (f) => (f.left ? ['Leaving it', ''] : f.done ? ['Done', ''] : f.kind === 'short' ? [`${f.n} short`, 'r'] : f.kind === 'save' ? [`£${f.n.toLocaleString('en-GB')} to save`, 'g'] : ['Risk', 'a']);
const svWho = (f) => (f.done ? `Done on ${svDay(f.done)}` : f.left ? `They decided to leave it on ${svDay(f.left)}` : !f.who ? 'Nobody has it yet' : f.late ? `${f.who}, was due ${svDay(f.by)}` : `${f.who}, by ${svDay(f.by)}`);
// What's still to come from what was found. Shown beside the score, never in it
const svMoney = (l) => { const sum = (k) => l.filter((f) => f.kind === k && !f.left && !f.done).reduce((n, f) => n + f.n, 0); return { save: sum('save'), short: sum('short') }; };
