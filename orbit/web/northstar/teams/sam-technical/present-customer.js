// Present for one customer: where they are now, what we'd do with Softcat's help, and where they could be. The Present button on every customer's page opens it.
/* 18 Dec 2026: "this is them now, this is where they can be if they follow everything we suggest". present.js runs the slides; these are only what's on them.
   CAREFUL (Rob, 23 Dec 2026): customers never see how they score, or that they're scored at all. So the slides show what a customer can check for themselves: devices, connectors, agents and Extenders.
   The score is still worked out here (reachOf and reachPlan), because our own pages use it. tests/health-pack.test.js reads every slide */

const presentBtn = (c) => `<button class="btn" data-present="customer" data-c="${E(c.n)}">${ic('play')}Present</button>`;

// Which part of the score a fix belongs to, from its key in TechHealth.cs ("connector|Microsoft 365")
const fixPart = (f) => ({ coverage: 'coverage', arriving: 'arriving', extender: 'extenders', 'extender-release': 'extenders', connector: 'connectors', agents: 'agents' }[String(f.key || '').split('|')[0]]);
// A reading with everything we suggest done: { score, band, parts: [{ name, got, max, to }], low }. Null when there's no score to start from.
// Reporting goes up to the customer's own target and no further, because every device scanning every week isn't a fair promise. A part with nothing to fix stays as it is.
// KEEP IN STEP: the points are covPts() and the bands are rescore(), both in technical-health.js
function reachOf(x) {
  if (!x || x.score == null) return null;
  const low = x.reportingPct != null && x.reportingPct < x.target, has = new Set((x.fixes || []).map(fixPart));
  const parts = (x.parts || []).filter((p) => p.got != null).map((p) => ({ ...p, to: p.key === 'coverage' ? (low ? Math.max(p.got, covPts(x.target, x.target)) : p.got) : has.has(p.key) ? p.max : p.got }));
  // Nothing to fix means no change: the parts are rounded, so adding them up again could be a point out
  const max = parts.reduce((s, p) => s + p.max, 0), score = parts.some((p) => p.to > p.got) ? Math.max(x.score, evenRound((100 * parts.reduce((s, p) => s + p.to, 0)) / max)) : x.score;
  return { score, band: healthLvl(score), parts, low, raw: (100 * parts.reduce((s, p) => s + p.got, 0)) / max };
}
// A fix in words a customer would follow. Names of their own servers stay hidden while names are
function reachStep(f, x, named = !PR.anon) {
  const [k, rest = ''] = String(f.key || '').split('|'), num = (v) => v.toLocaleString('en-GB'), their = rest && named ? ` ${rest}` : '';
  if (k === 'coverage') return [`Get ${plural(Math.max(1, Math.ceil((x.devices * x.target) / 100) - x.reporting), 'more device').replace(/^\d+/, (n) => num(+n))} scanning`, 'Their reports miss anything on a device that has gone quiet'];
  if (k === 'arriving') return ['Get new inventory arriving again', 'Every report depends on fresh scans'];
  if (k === 'extender') return [`Get the Extender${their} running properly`, 'It passes their scans to Snow Atlas'];
  if (k === 'extender-release') return [`Update the Extender${their}`, 'Keeps it on a supported release'];
  if (k === 'connector') return [`Fix the ${rest} connector`, 'Brings its data back into their reports'];
  if (k === 'agents') return [f.title || 'Upgrade their Snow agents', rest === 'older' ? 'Puts every device on the current version' : 'Takes them off a version that is losing support'];
  if (k === 'housekeeping') return ['Clear out devices not seen for 90+ days', 'Keeps their estate tidy'];
  return [f.title || f.text, 'Worth putting right'];
}
// The plan, every job in it, biggest gain first, with the score after each step. Devices beyond the target are left out, as reachOf doesn't count them
function reachPlan(x, r, named) {
  const todo = (x.fixes || []).filter((f) => f.key !== 'coverage|unscanned').sort((a, b) => (b.points || 0) - (a.points || 0));
  let sum = r.raw, low = r.low;
  return todo.map((f, i) => { sum += f.points || 0; if (fixPart(f) === 'coverage') low = false;
    // Under their target a customer is held at amber, so the score can wait at 74 until that step is done
    const at = i === todo.length - 1 ? r.score : Math.max(x.score, Math.min(r.score, Math.round(sum), low ? 74 : 100)); return { t: reachStep(f, x, named), at, key: f.key || '', part: fixPart(f) || '' }; });
}

const BAND_WORD = { g: 'Healthy', a: 'Needs attention', r: 'Critical' };
// The titles, in the product owner's words (18 Dec 2026). Their name is in them, so the line above says what it was read from
const pcHead = (title) => psHead('Snow Atlas', title);
const PC_HELP = "With Softcat's help";
// The slides. A customer ORBIT can't read yet gets the same three, with the aim instead of their own numbers
function customerDeck(n) {
  const x = () => (find(n) || {}).th, sc = () => reachOf(x());
  return [
    { k: 'cnow', t: 'Now', steps: 1, html: () => (sc() ? pcNow(n, x(), sc()) : pcStart(n)) },
    ...(sc() && packLast(n) ? [{ k: 'csince', t: 'Since last time', steps: 1, html: () => pcSince(n, x()) }] : []),
    { k: 'cplan', t: PC_HELP, steps: 1, html: () => (sc() ? pcPlan(n, x(), sc()) : pcSetup(n)) },
    { k: 'cnext', t: "What's possible", steps: 1, html: () => (sc() ? pcNext(n, x(), sc()) : pcAim(n)) }];
}

// What a customer can check for themselves: [what, now in words, now %, then in words, then %]. A part that wasn't read is left out. then is with everything ORBIT found put right, and devices go no further than their own target
function pcLines(x) {
  const out = [], pct = x.reportingPct == null ? null : repPct(x), co = hpCons(x), okc = co.filter((q) => q.k === 'g').length, a = hpAgents(x), ex = hpExts(x).filter((e) => e.k !== 'no'), oke = ex.filter((e) => e.k === 'g').length, share = (n, all) => Math.floor((100 * n) / all), read = (k) => thPart(x, k).got != null;
  if (pct != null) { const to = Math.max(pct, x.target); out.push(['Devices checking in', pct + '%', pct, to + '%', to]); }
  if (co.length && read('connectors')) out.push(['Connectors working', `${okc} of ${co.length}`, share(okc, co.length), `${co.length} of ${co.length}`, 100]);
  if (a.n && read('agents')) out.push(['Agents where they should be', share(a.good, a.n) + '%', share(a.good, a.n), '100%', 100]);
  if (ex.length && read('extenders')) out.push([`${ex.length > 1 ? 'Extenders' : 'Extender'} up to date`, `${oke} of ${ex.length}`, share(oke, ex.length), `${ex.length} of ${ex.length}`, 100]);
  return out;
}
const pcShow = (x, then) => `<div class="card pc-parts">${pcLines(x).map(([t, a, p, b, q], i) => { const k = then || p >= 90 || p >= q ? 'g' : p < 50 ? 'r' : 'a'; return `<div class="pc-part" style="--i:${i}"><div><b>${t}</b><span class="${k}">${then && a !== b ? `<s>${a}</s>` : ''}${then ? b : a}</span></div><div class="thbar"><i class="fill ${k}" style="width:${then ? q : p}%"></i></div></div>`; }).join('')}</div>`;
// 1. Now
const pcNow = (n, x) => `${pcHead(`Where ${prWho(n)} are now`)}${pcShow(x)}`;
// Since the last review pack (review-pack.js): what happened to each job that was agreed
function pcSince(n, x) {
  const s = packSince(n, x), say = { done: ['g', 'Done'], open: ['a', 'Still to do'], unknown: ['', 'Couldn\'t check'] }, done = s.items.filter((i) => i.state === 'done').length;
  return `${pcHead(`${prWho(n)} since last time`)}<div class="card ps-list pc-plan"><h3>${s.items.length ? `${done} of ${plural(s.items.length, 'job')} done since ${packDay(s.at)}` : `Since ${packDay(s.at)}`}</h3>${s.items.length ? `<ol>${s.items.map((i, k) => `<li style="--i:${k}"><span class="pc-n">${i.state === 'done' ? '✓' : k + 1}</span><div><b>${PR.anon && /Extender/.test(i.what) ? 'An Extender job' : E(i.what)}</b></div><span class="pill ${say[i.state][0]}">${say[i.state][1]}</span></li>`).join('')}</ol>` : '<p class="ps-none">Nothing needed fixing last time.</p>'}</div>`;
}
// What each kind of problem needs from the customer, in a few words. The whole of it is in the case (caseSays in raise-case.js). TO ADD: a new kind of problem in TechHealth.cs needs its line here
const PC_NEED = { connector: (i) => `Somebody who looks after the ${i} sign-in`, coverage: () => 'Somebody to check the devices that have gone quiet', agents: () => 'A time to roll out the new agents', extender: (i) => `Somebody who looks after the server ${i || 'their Extender'} runs on`, 'extender-release': () => 'A day that suits for the Extender update', arriving: () => 'Their Extender servers switched on and online', housekeeping: () => 'A look down the list of old devices' };
// 2. The plan: what we'll do, and what we need from them. Every job is in it
function pcPlan(n, x, r) {
  const rows = reachPlan(x, r), need = [...new Set(rows.map((s) => { const [k, i = ''] = s.key.split('|'); return PC_NEED[k] && PC_NEED[k](k === 'extender' && PR.anon ? '' : i); }).filter(Boolean))], list = (l) => `<ol>${l.map(([b, s], i) => `<li style="--i:${i}"><span class="pc-n">${i + 1}</span><div><b>${E(b)}</b>${s ? `<small>${E(s)}</small>` : ''}</div></li>`).join('')}</ol>`;
  return `${pcHead(PC_HELP)}${rows.length ? `<div class="pc-two"><div class="card ps-list pc-plan"><h3>What we'll do</h3>${list(rows.map((s) => s.t))}</div><div class="card ps-list pc-plan"><h3>What we need from them</h3>${need.length ? list(need.map((t) => [t])) : '<p class="ps-none">Nothing for now.</p>'}</div></div>` : '<div class="card ps-list pc-plan"><p class="ps-none">Nothing needs fixing. We keep watching, and tell them the moment something slips.</p></div>'}`;
}
// What changes across their estate: [what, now, then]. The review pack uses these too
function pcFacts(x, r) {
  const num = (v) => Number(v).toLocaleString('en-GB'), s = x.agentSupport || {}, end = (s.ending || 0) + (s.unsupported || 0), ag = r.parts.find((p) => p.key === 'agents'), pct = (p, v) => Math.floor((100 * v) / p.max);
  const bad = (k) => (x.fixes || []).filter((f) => fixPart(f) === k && f.level !== 'info').length;
  const facts = [];
  if (x.reporting != null && x.devices) facts.push(['Devices reporting', num(x.reporting), num(r.low ? Math.ceil((x.devices * x.target) / 100) : x.reporting)]);
  if (ag) facts.push(['On a current agent', pct(ag, ag.got) + '%', pct(ag, ag.to) + '%']);
  if (end) facts.push(['Devices losing agent support', num(end), '0']);
  if (bad('connectors')) facts.push(['Connectors to fix', num(bad('connectors')), '0']);
  if (bad('extenders')) facts.push(['Extender problems', num(bad('extenders')), '0']);
  return facts.slice(0, 4);
}
// 3. Where that gets them
const pcNext = (n, x) => { const more = pcLines(x).some((l) => l[1] !== l[3]); return `${pcHead(more ? `Where ${prWho(n)} could be` : `${prWho(n)} are already there`)}${pcShow(x, true)}<p class="pc-how">${more ? "From today's reading, with everything ORBIT found put right." : "From today's reading."}</p>`; };

// The same three for a customer we haven't read yet. No number of theirs is shown, because there isn't one
const pcTarget = (n) => { const c = find(n); return c ? ruleOf(c).target : 70; };
const pcList = (rows) => `<div class="card ps-list pc-plan"><ol>${rows.map((s, i) => `<li style="--i:${i}"><span class="pc-n">${i + 1}</span><div><b>${s[0]}</b><small>${s[1]}</small></div></li>`).join('')}</ol></div>`;
const pcStart = (n) => `${pcHead(`Where ${prWho(n)} are now`)}<div class="card ps-list"><h3>No reading yet</h3><p class="ps-none">${inSetup(find(n)) ? "They're still being set up. This fills in once that's signed off." : "ORBIT isn't reading their estate yet. Once it is, this fills in."}</p></div>`;
const pcSetup = (n) => `${pcHead(PC_HELP)}${pcList([['Connect their estate', 'Snow Atlas, set up in the admin console'], ['Take a first reading', 'Devices reporting, Extenders, connectors and agent versions'], ['Fix what matters most first', 'ORBIT finds every problem, and we start with the worst'], ['Keep it running well', 'ORBIT spots anything that slips, and we pick it up']])}`;
const pcAim = (n) => `${pcHead(`Where ${prWho(n)} could be`)}<div class="pc-facts">${[['Devices reporting', pcTarget(n) + '%+'], ['Devices losing agent support', '0'], ['Connectors to fix', '0']].map(([l, b], i) => `<div class="card pc-fact won" style="--i:${i}"><span>${l}</span><div><b class="display">${b}</b></div></div>`).join('')}</div><p class="pc-how">This is what good looks like, not a forecast. Their own appear after the first reading.</p>`;
