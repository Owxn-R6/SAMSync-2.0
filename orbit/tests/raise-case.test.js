// Checks the words in the cases ORBIT writes (raise-case.js) and the Ready to raise list (ready-to-raise.js) with a stand-in for the page. build.ps1 runs it: node tests/raise-case.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const orbit = path.join(__dirname, '..'), web = path.join(orbit, 'web', 'northstar'), read = (...f) => fs.readFileSync(path.join(orbit, ...f), 'utf8').replace(/^\uFEFF/, ''), eq = assert.deepStrictEqual;
const E = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
// A form that can be opened and read: what's in it comes from the page's own HTML
let form = null, sent = [];
const field = (id) => { const h = form ? form.innerHTML : '', at = h.indexOf(`id="${id}"`); if (at < 0) return null; const tag = h.slice(h.lastIndexOf('<', at)), txt = (s) => s.replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&amp;/g, '&');
  const value = tag.startsWith('<textarea') ? txt(/>([^]*?)<\/textarea>/.exec(tag)[1]) : tag.startsWith('<input') ? txt(/value="([^"]*)"/.exec(tag)[1]) : /<option(?: value="([^"]*)")?[^>]*selected[^>]*>([^<]*)/.exec(tag.slice(0, tag.indexOf('</select>'))) ? /<option[^>]*selected[^>]*>([^<]*)/.exec(tag)[1] : ((/<option value="([^"]*)"/.exec(tag) || /<option>([^<]*)/.exec(tag) || [])[1] || '');
  return (form.fields[id] = form.fields[id] || { value, focus() {} }); };
const parts = {}, part = (k) => (parts[k] = parts[k] || { dataset: {}, focus() {}, setAttribute() {}, querySelector: () => part('button'), isConnected: true, hidden: true });
const page = {
  E, console, S: {}, TH: null, REV: 0, BESIDE_SAMSYNC: false, ME: { name: 'Alex Reed', home: 'tech', team: 'Technical', raw: { raise: true } }, TEAMS: [{ k: 'tech', n: 'SAM Technical' }, { k: 'cjt', n: 'Customer Journey' }], custs: [],
  snHas: (c) => c.open || [], allCust: () => page.custs, find: (n) => page.custs.find((c) => c.n === n), canRaise: () => page.may, may: true, fromSamSync: (c) => !!c.ss, snLink: (k) => E(k.number), ssCaseLink: (k, s) => s, ago: () => '2d ago',
  custBadge: () => '', hotTag: () => '', avCol: () => '#fff', plural: (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`, toast: (m) => { page.said = m; }, quietDraw() {}, sync() {}, shut: () => { form = null; }, setTimeout: () => 0,
  api: async (m) => { sent.push(m); return page.ME.raw.notSent ? { ok: true, notSent: true } : { ok: true, rev: 1, before: 0, practice: true, case: { id: 'i' + sent.length, number: 'CS100000' + sent.length } }; },
  document: { addEventListener() {}, body: { appendChild(el) { form = el; } }, createElement: () => ({ dataset: {}, fields: {}, innerHTML: '' }), querySelector: (s) => (form ? part(s) : null), getElementById: (id) => (id === 'raisewrap' ? form : id === 'r-err' ? part(id) : field(id)) },
};
vm.createContext(page);
for (const f of ['pages/customer/fixes.js', 'teams/sam-technical/raise-case.js', 'teams/sam-technical/ready-to-raise.js']) vm.runInContext(fs.readFileSync(path.join(web, f), 'utf8'), page, { filename: f });
const run = (code, more) => { Object.assign(page, more); return vm.runInContext(code, page); }, plain = (v) => JSON.parse(JSON.stringify(v));
const demo = JSON.parse(read('web', 'data', 'tech-health.json')), who = (x, more) => ({ n: x.name, th: x, contacts: [['Priya Shah', 'IT Asset Manager']], ...more }), draft = (c, f) => plain(run('caseDraft(c0, f0)', { c0: c, f0: f }));

/* ---------- every kind of problem, and what a customer must never be told ---------- */
// The problems, and the words each one gets, are in case-words.json, because ORBIT's service writes the same cases when it raises one by itself. KEEP IN STEP: CaseWords.cs, which AutoRaiseTests.cs checks against the same file.
// Changed the words here on purpose? Run node tests/raise-case.test.js --write, read what changed in the file, then change CaseWords.cs to match
const SAME = JSON.parse(read('tests', 'case-words.json')), reading = (more) => ({ ...SAME.reading, score: 66, band: 'amber', parts: [], ...more }), fix = (key, text, level = 'red', title = text) => ({ key, text, title, level, points: 11 });
const EVERY = SAME.examples.map((v) => [v.say, v.reading, fix(v.problem.key, v.problem.text, v.problem.level)]), named = (v) => [v.contact === undefined ? SAME.contact : v.contact].filter(Boolean).map((n) => [n, 'IT Asset Manager']);
const HEALTH = /health|score|\bband\b|\bpoints?\b|\b(?:red|amber|green)\b|\d ?\/ ?100|critical/i, OURS = /\btarget\b|70%|below/i, EMPTY = /\?|unknown|undefined|\bnull\b|\bNaN\b|\[object|never|\bnot reporting\b|—|Invalid Date|: *\n|: *$/im;
const right = (d, say, c) => {
  for (const [part, text] of [['subject', d.short], ['message', d.msg], ['notes', d.desc]]) assert(!HEALTH.test(text), `${say}: their health is in the ${part}: ${HEALTH.exec(text)}`);
  for (const [part, text] of [['subject', d.short], ['message', d.msg]]) { assert(!OURS.test(text), `${say}: our target is in the ${part}`); assert(!EMPTY.test(text), `${say}: the ${part} says something ORBIT doesn't know: ${EMPTY.exec(text)}`); }
  assert(!run('HUSH').test(d.short + d.msg + d.desc), `${say}: the check when somebody presses Raise would stop ORBIT's own words`);
  assert(/^(Hi \S+|Hello),\n\n/.test(d.msg) && d.msg.includes("\n\nWhat we'll do\n") && d.msg.includes('\n\nWhat we need from you\n') && d.msg.endsWith('\n\nRaised from ORBIT by Alex Reed, SAM Technical, Softcat.'), `${say}: laid out like all the others`);
  assert(d.short.endsWith(` – ${c.n}`) && d.short.length <= 160 && d.msg.length <= 4000 && d.kind !== 'Snow Atlas', `${say}: a subject of its own, and short enough for ServiceNow`);
};
const SIGNED = '\n\nRaised from ORBIT by Alex Reed, SAM Technical, Softcat.', NOTED = /\nRaised from ORBIT by Alex Reed \(SAM Technical\) on \d{1,2} \w{3,4} \d{4}, \d\d:\d\d\.$/;
SAME.examples.forEach((v, i) => { const [say, more, f] = EVERY[i], c = who(reading(more), { contacts: named(v) }), d = draft(c, f); right(d, say, c);
  // The last line of each says who raised it, so it's the only part that isn't the same
  assert(d.msg.endsWith(SIGNED) && NOTED.test(d.desc), `${say}: signed`);
  const words = { subject: d.short, category: d.kind, priority: d.priority, contact: d.contact, message: d.msg.slice(0, -SIGNED.length).split('\n'), notes: d.desc.replace(NOTED, '').split('\n') };
  if (process.argv.includes('--write')) v.words = words; else eq(words, v.words, `${say}: the words in case-words.json`); });
if (process.argv.includes('--write')) { const j = JSON.stringify, list = (l) => `[\n${l.map((s) => `        ${j(s)}`).join(',\n')} ]`;
  fs.writeFileSync(path.join(__dirname, 'case-words.json'), `{\n  "about": ${j(SAME.about)},\n  "reading": ${j(SAME.reading)},\n  "contact": ${j(SAME.contact)},\n  "examples": [\n${SAME.examples.map((v) => `    { "say": ${j(v.say)},${v.contact === undefined ? '' : ` "contact": ${j(v.contact)},`}\n      "reading": ${j(v.reading)},\n      "problem": ${j(v.problem)},
      "words": { "subject": ${j(v.words.subject)}, "category": ${j(v.words.category)}, "priority": ${j(v.words.priority)}, "contact": ${j(v.words.contact)},\n      "message": ${list(v.words.message)},\n      "notes": ${list(v.words.notes)} } }`).join(',\n')}\n  ]\n}\n`); }
demo.customers.forEach((x) => x.fixes.forEach((f) => { const c = who(x); right(draft(c, f), `${x.name} ${f.key}`, c); }));
// A kind of problem TechHealth.cs can find, but this file has no words for, would send the customer something vague
const engine = read('src', 'Orbit.Core', 'TechHealth.cs'), kinds = [...new Set([...engine.replace(/Has\([^"]*"[^"]*"\)/g, '').matchAll(/"([a-z][a-z-]*)\|/g)].map((m) => m[1]))].sort(), tried = [...new Set(EVERY.map((v) => v[2].key.split('|')[0]))].sort();
eq(kinds, tried, 'every kind of problem in TechHealth.cs has its words here, and is tried above');

/* ---------- the facts ---------- */
const of = (say) => { const [, more, f] = EVERY.find((v) => v[0] === say); return draft(who(reading(more)), f); }, has = (d, ...l) => l.forEach((s) => assert(d.msg.includes(s), `the message says "${s}":\n${d.msg}`));
has(of('one with a warning'), 'Hi Priya,', 'Status: Running with warning', 'Last heartbeat: 12 Dec 2026, 19:20', "Release it's on: 25.4.0", 'Latest release: 26.2.0');
has(of('a failed connector'), 'Connector: Azure (Production)', 'What it says: Connection failure: 401 Unauthorized', 'Last sync: 10 Dec 2026, 00:20');
has(of('agents losing support'), 'Agent 6.8: 160 devices', 'Agent to install: Snow agent 26.1', 'support ends 31 Dec 2026'); assert(!/in 19 days|Unix/.test(of('agents losing support').msg), 'a date, not a count of days that is wrong by tomorrow, and not the Unix ones');
has(of('agents out of support'), '1 of your devices is on'); has(of('older agents'), 'Agent 7.4: 153 devices', 'Agent 7.2: 197 devices');
has(of('coverage'), 'Active devices: 923', 'Heard from in the last 7 days: 526 (56%)', 'Not heard from: 397'); assert(of('coverage').desc.includes('Our target: 70%'), 'our own notes may keep the target');
has(of('nothing arriving'), 'Nothing new for: 4 days', 'Extender NW-EXT-MAN: Running, last heartbeat 12 Dec 2026, 19:20');
assert(!/Status|heartbeat|release/i.test(of('one ORBIT knows nothing about').msg), 'a fact ORBIT does not have is left out');
eq([['red', '2 - High'], ['amber', '3 - Moderate'], ['info', '4 - Low']].map(([l]) => draft(who(reading()), fix('coverage|inventory', 'x', l)).priority), ['2 - High', '3 - Moderate', '4 - Low'], 'the worse it is, the higher the priority');
eq([draft(who(reading()), EVERY[13][2]).contact, draft(who(reading(), { contacts: [] }), EVERY[13][2]).contact], ['Priya Shah', ''], 'the draft names their contact, with no form open');
assert(draft(who(reading(), { contacts: [] }), EVERY[13][2]).msg.startsWith('Hello,\n'), 'nobody to name: a proper greeting, never "Hi there"');
page.ME.home = 'cjt'; assert(draft(who(reading()), EVERY[13][2]).msg.endsWith('Alex Reed, Customer Journey, Softcat.'), 'and signed by the team that raised it'); page.ME.home = 'tech';

/* ---------- the form ---------- */
(async () => {
  const c = who(reading({ serviceNowSysId: 's1', serviceNowName: 'Northwind Traders', serviceNowId: 'ACC1', fixes: [EVERY[13][2]] }), { contacts: [], open: [{ number: 'CS0000009', title: 'Reports are <b>late</b>', issue: '' }] });
  run('TH = t0', { t0: { customers: [c.th] }, custs: [c] }); run("openRaise('Northwind Traders', 'coverage|inventory')");
  assert(form.innerHTML.includes('No contact yet') && !form.innerHTML.includes('id="r-contact"'), 'the form says when there is no contact, instead of an empty box');
  assert(form.innerHTML.includes('Who spotted this first?') && !/class="on" data-first/.test(form.innerHTML) && form.dataset.spotted === '' && form.innerHTML.includes('a case of their own open'), 'they have a case of their own open, so it asks who spotted it and never answers for you');
  assert(form.innerHTML.includes('CS0000009') && form.innerHTML.includes('Reports are &lt;b&gt;late&lt;/b&gt;'), 'with their open cases to check against');
  run("doRaise('Northwind Traders', 'coverage|inventory')"); eq([sent.length, part('r-err').textContent], [0, 'Say who spotted this first.'], 'and it can not be raised until somebody has');
  c.open = [{ number: 'CS0000010', title: 'Ours', issue: 'connector|A' }]; run("openRaise('Northwind Traders', 'coverage|inventory')");
  assert(/class="on" data-first="us"/.test(form.innerHTML) && form.innerHTML.includes('Team Day counts'), 'with none of their own open, ORBIT found it, so it starts with us and says why it matters');
  run("doRaise('Northwind Traders', 'coverage|inventory')"); await new Promise(setImmediate);
  eq([sent[0].op, sent[0].first, sent[0].contact, sent[0].priority], ['case.raise', 'us', '', '2 - High'], 'and sends the answer');
  // "The customer told us", and words somebody typed that give their health away
  run('RAISED["Northwind Traders"] = {}'); run("openRaise('Northwind Traders', 'coverage|inventory')"); form.dataset.spotted = 'customer'; field('r-msg').value += '\nYour Technical Health is 66/100';
  run("doRaise('Northwind Traders', 'coverage|inventory')"); eq([sent.length, part('r-err').hidden], [1, false], 'their health can not be typed back in');
  field('r-msg').value = 'Hello, one device is on a 10/100 Mbps link.'; run("doRaise('Northwind Traders', 'coverage|inventory')"); await new Promise(setImmediate); eq([sent.length, sent[1].first], [2, 'customer'], 'and other words are fine');

  /* ---------- ready to raise ---------- */
  const fx = (key, level, points) => ({ key, level, points, text: key, title: key }), cust = (n, sn, ...fixes) => who(reading({ name: n, serviceNowSysId: sn, fixes }));
  const many = [cust('Small', 's', fx('connector|A', 'amber', 2)), cust('NoId', '', fx('coverage|inventory', 'red', 40)), cust('Fine', 's', fx('housekeeping|old90', 'info', 0)),
    cust('Ten', 's', ...Array.from({ length: 10 }, (_, i) => fx('connector|' + i, i === 7 ? 'red' : 'amber', i))), cust('Worst', 's', fx('coverage|inventory', 'red', 27)), ...['P', 'Q', 'R'].map((n) => cust(n, 's', fx('agents|older', 'amber', 1)))];
  run('TH = t0', { t0: { customers: many.map((v) => v.th) }, custs: many });
  eq(plain(run('readyCustomers().map((r) => [r.c.n, r.fixes.length])')), [['Worst', 1], ['Ten', 10], ['Small', 1], ['P', 1], ['Q', 1], ['R', 1], ['NoId', 1]], 'worst first, one row each however many problems, notes left out, and one with no ServiceNow ID last');
  const top = (h) => h.split('<div class="rsub"')[0], card = run('readyCard()');
  assert(card.includes('16 cases ready to raise') && card.includes('At 7 customers') && (card.match(/class="cl-row"/g) || []).length === 5 && card.includes('Show all 7 customers'), 'the count, five rows, then the rest');
  assert(card.includes('10 problems, the worst first') && !card.includes('rsub'), 'several problems are one row');
  const open = run("S.ropen = 'Ten', readyCard()"); eq([(top(open).match(/class="cl-row"/g) || []).length, (open.match(/data-ready="Ten"/g) || []).length], [2, 10], 'which opens to all of them'); assert(open.indexOf('data-rk="connector|7"') < open.indexOf('data-rk="connector|9"'), 'red before amber');
  assert(!/raise all/i.test(open), 'there is no way to raise them all at once');
  eq([run("readyNext('Worst', 'coverage|inventory')"), run("readyNext('Ten', 'connector|7')"), run("readyNext('R', 'agents|older')")], ['Ten\nconnector|7', 'Ten\nconnector|9', ''], 'the next one down, and never one that can not be raised');
  // One that has a case leaves the list. So does one that was saved for review next to SAMSync, where ORBIT has no case to show
  run("openRaise('Worst', 'coverage|inventory', true)"); assert(!('first' in form.dataset) && !('ready' in form.dataset), "the form isn't labelled like its own buttons, or a click anywhere in it would count as one"); run("doRaise('Worst', 'coverage|inventory')"); await new Promise(setImmediate);
  assert(!run('readyCustomers()').some((r) => r.c.n === 'Worst') && part('#raisewrap .rmodal').innerHTML.includes('Open the next one') && part('#raisewrap .rmodal').innerHTML.includes('data-rk="connector|7"'), 'raising one offers the next');
  page.ME.raw.notSent = true; assert(run('readyCard()').includes('Nothing is sent to ServiceNow yet'), 'next to SAMSync the list says nothing is sent'); form = null;
  run("openRaise('Small', 'connector|A', true)"); assert(form.innerHTML.includes('Nothing is sent to ServiceNow yet'), 'and so does the form');
  run("doRaise('Small', 'connector|A')"); await new Promise(setImmediate); assert(part('#raisewrap .rmodal').innerHTML.includes('Saved for Small') && !run('readyCustomers()').some((r) => r.c.n === 'Small'), 'and it is called saved, not raised');

  /* ---------- the ones ORBIT raised by itself, and the ones only saved for review ---------- */
  const ss = cust('Beside', 's', fx('connector|A', 'red', 5), fx('connector|B', 'red', 4), fx('connector|C', 'red', 3)); ss.ss = { asked: [{ issue: 'connector|A', at: 'x', auto: true }, { issue: 'connector|B', at: 'x', auto: false }] };
  run('TH = t0', { t0: { customers: [ss.th] }, custs: [ss] }); const note = (key) => plain(run('caseNote(c0, k0)', { c0: ss, k0: key }));
  eq([note('connector|A'), note('connector|B'), note('connector|C')], [['Raised automatically by ORBIT and saved for review 2d ago. Not sent to ServiceNow yet', ''], ['Saved for review 2d ago. Not sent to ServiceNow yet', ''], null], 'What to fix says a problem is on the list, and whether ORBIT put it there by itself');
  eq(plain(run('readyCustomers()[0].fixes.map((f) => f.key)')), ['connector|C'], 'and Ready to raise leaves those out, even after the page is opened again');
  run("openRaise('Beside', 'connector|A')"); assert(form.innerHTML.includes('This one takes its place.'), 'somebody can still raise their own, and the form says it replaces the one saved'); form = null;
  eq([run('raisedBy({ auto: true })'), run('raisedBy({ issue: "x" })')], ['raised automatically by ORBIT', 'raised from ORBIT'], 'a case says which it was too');
  assert(run('caseLine({ number: "CS1", state: "New", auto: true })')[0].includes('raised automatically by ORBIT'), 'also in What to fix');
  page.may = false; eq(run('readyCard()'), '', 'nobody who can not raise a case sees the list');
  console.log('Case wording and Ready to raise checks passed');
})().catch((e) => { console.error(e); process.exit(1); });
