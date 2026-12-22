// Present for one customer: where they are now, what we'd do with Softcat's help, and where they could be. The Present button on every customer's page opens it.
/* 18 Dec 2026: "this is them now, this is where they can be if they follow everything we suggest". present.js runs the slides; these are only what's on them.
   The score they could reach is never a guess: it's their own reading scored again with the fixes ORBIT has found put right (reachOf). */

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
  if (k === 'coverage') return [`Get ${plural(Math.max(1, Math.ceil((x.devices * x.target) / 100) - x.reporting), 'more device').replace(/^\d+/, (n) => num(+n))} scanning`, `Reaches the ${x.target}% reporting target`];
  if (k === 'arriving') return ['Get new inventory arriving again', 'Every report depends on fresh scans'];
  if (k === 'extender') return [`Get the Extender${their} running properly`, 'It passes their scans to Snow Atlas'];
  if (k === 'extender-release') return [`Update the Extender${their}`, 'Keeps it on a supported release'];
  if (k === 'connector') return [`Fix the ${rest} connector`, 'Brings its data back into their reports'];
  if (k === 'agents') return [f.title || 'Upgrade their Snow agents', rest === 'older' ? 'Puts every device on the current version' : 'Takes them off a version that is losing support'];
  if (k === 'housekeeping') return ['Clear out devices not seen for 90+ days', 'Keeps their estate tidy, with no effect on the score'];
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

// A big score ring. was: where it starts from, for the last slide
function pcGauge(v, label, under, was = 0) {
  const r = 88, len = 2 * Math.PI * r, k = healthLvl(v), at = (s) => len * (1 - s / 100);
  return `<div class="ps-gauge"><svg class="ps-ring" viewBox="0 0 200 200" aria-hidden="true"><circle cx="100" cy="100" r="${r}" class="trk"/>${arc(100, r, k, v, 'val', `style="--len:${len};--from:${at(was)};--to:${at(v)};--rc:${col(k)}"`)}</svg>
    <div><b class="display" data-count="${v}" data-from="${was}">${was}</b><span>${label}</span>${under}</div></div>`;
}
const BAND_WORD = { g: 'Healthy', a: 'Needs attention', r: 'Critical' };
const pcBand = (v) => `<span class="pill ${healthLvl(v)}">${BAND_WORD[healthLvl(v)]}</span>`;

// The titles, in the product owner's words (18 Dec 2026). Their name is in them, so the line above says what's being scored
const pcHead = (title) => psHead('Technical health', title);
const PC_HELP = "With Softcat's help";
// The slides. A customer ORBIT can't score yet gets the same three, with the aim instead of a number
function customerDeck(n) {
  const x = () => (find(n) || {}).th, sc = () => reachOf(x());
  return [
    { k: 'cnow', t: 'Now', steps: 1, html: () => (sc() ? pcNow(n, x(), sc()) : pcStart(n)) },
    ...(sc() && packLast(n) ? [{ k: 'csince', t: 'Since last time', steps: 1, html: () => pcSince(n, x()) }] : []),
    { k: 'cplan', t: PC_HELP, steps: 1, html: () => (sc() ? pcPlan(n, x(), sc()) : pcSetup(n)) },
    { k: 'cnext', t: "What's possible", steps: 1, html: () => (sc() ? pcNext(n, x(), sc()) : pcAim(n)) }];
}

// 1. Now: the score, its five parts and what's holding it back
function pcNow(n, x, r) {
  const bars = r.parts.map((p, i) => `<div class="pc-part" style="--i:${i}"><div><b>${E(p.name)}</b><small>${E(p.note || '')}</small></div><div class="thbar"><i class="fill ${lvl((100 * p.got) / p.max)}" style="width:${(100 * p.got) / p.max}%"></i></div></div>`).join('');
  return `${pcHead(`Where ${prWho(n)} are now`)}<div class="ps-grid">${pcGauge(x.score, 'technical health today', pcBand(x.score))}<div class="card pc-parts">${bars}</div></div>`;
}
// Since the last review pack (review-pack.js): the score then and now, and what happened to each job that was agreed
function pcSince(n, x) {
  const s = packSince(n, x), say = { done: ['g', 'Done'], open: ['a', 'Still to do'], unknown: ['', 'Couldn\'t check'] }, done = s.items.filter((i) => i.state === 'done').length;
  return `${pcHead(`${prWho(n)} since last time`)}<div class="card ps-list pc-plan"><h3>${packDay(s.at)} ${pill(s.was)} → today ${pill(x.score)}${s.items.length ? ` · ${done} of ${plural(s.items.length, 'job')} done` : ''}</h3>${s.items.length ? `<ol>${s.items.map((i, k) => `<li style="--i:${k}"><span class="pc-n">${i.state === 'done' ? '✓' : k + 1}</span><div><b>${PR.anon && /Extender/.test(i.what) ? 'An Extender job' : E(i.what)}</b></div><span class="pill ${say[i.state][0]}">${say[i.state][1]}</span></li>`).join('')}</ol>` : '<p class="ps-none">Nothing needed fixing last time.</p>'}</div>`;
}
// 2. The plan: each job, and the score once it's done
function pcPlan(n, x, r) {
  const rows = reachPlan(x, r);
  return `${pcHead(PC_HELP)}<div class="card ps-list pc-plan">${rows.length ? `<ol><li class="pc-start" style="--i:0"><span class="pc-n"></span><div><b>Today</b></div>${pill(x.score)}</li>${rows.map((s, i) => `<li style="--i:${i + 1}"><span class="pc-n">${i + 1}</span><div><b>${E(s.t[0])}</b><small>${E(s.t[1])}</small></div>${pill(s.at)}</li>`).join('')}</ol>` : '<p class="ps-none">Nothing needs fixing. We keep watching, and tell them the moment something slips.</p>'}</div>`;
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
// 3. Where that gets them: the new score, and what changes across their estate
function pcNext(n, x, r) {
  const up = r.score - x.score;
  const card = ([l, a, b], i) => `<div class="card pc-fact ${a === b ? '' : 'won'}" style="--i:${i}"><span>${l}</span><div>${a === b ? '' : `<s>${a}</s><i>→</i>`}<b class="display">${b}</b></div></div>`;
  const bars = r.parts.map((p, i) => `<div class="pc-part" style="--i:${i}"><div><b>${E(p.name)}</b></div><div class="thbar"><i class="fill ${lvl((100 * p.to) / p.max)}" style="width:${(100 * p.to) / p.max}%"></i>${p.to - p.got > 0.5 ? `<em style="left:${(100 * p.got) / p.max}%" title="Where they are today"></em>` : ''}</div></div>`).join('');
  return `${pcHead(up ? `Where ${prWho(n)} could be` : `${prWho(n)} are already there`)}<div class="ps-grid">${pcGauge(r.score, up ? 'technical health, with all of it done' : 'technical health', up ? `<span class="pill g">▲ ${up} from today</span>` : pcBand(r.score), up ? x.score : 0)}
    <div><div class="pc-facts">${pcFacts(x, r).map(card).join('')}</div><div class="card pc-parts slim">${bars}${r.parts.some((p) => p.to - p.got > 0.5) ? '<p class="ps-none pc-key"><em></em>Where they are today</p>' : ''}</div></div></div>
    <p class="pc-how">${up ? `From today's reading, with every fix ORBIT has found put right${r.low ? ` and reporting at their ${x.target}% target` : ''}.` : "From today's reading."}</p>`;
}

// The same three for a customer with no score yet. No number is shown, because there's nothing to work one out from
const pcTarget = (n) => { const c = find(n); return c ? ruleOf(c).target : 70; };
const pcList = (rows) => `<div class="card ps-list pc-plan"><ol>${rows.map((s, i) => `<li style="--i:${i}"><span class="pc-n">${i + 1}</span><div><b>${s[0]}</b><small>${s[1]}</small></div></li>`).join('')}</ol></div>`;
const pcStart = (n) => `${pcHead(`Where ${prWho(n)} are now`)}<div class="card ps-list"><h3>No health score yet</h3><p class="ps-none">${inSetup(find(n)) ? "They're still being set up. Their score appears once that's signed off." : "ORBIT isn't reading their estate yet. Once it is, their first score appears here."}</p></div>`;
const pcSetup = (n) => `${pcHead(PC_HELP)}${pcList([['Connect their estate', 'Snow Atlas, set up in the admin console'], ['Take a first reading', 'Devices reporting, Extenders, connectors and agent versions'], ['Fix what matters most first', 'ORBIT lists every problem and what fixing it is worth'], ['Keep it healthy', 'ORBIT spots anything that slips, and we pick it up']])}`;
const pcAim = (n) => `${pcHead(`Where ${prWho(n)} could be`)}<div class="pc-facts">${[['Technical health', '75+'], ['Devices reporting', pcTarget(n) + '%+'], ['Devices losing agent support', '0'], ['Connectors to fix', '0']].map(([l, b], i) => `<div class="card pc-fact won" style="--i:${i}"><span>${l}</span><div><b class="display">${b}</b></div></div>`).join('')}</div><p class="pc-how">These are the marks of a healthy customer, not a forecast. Theirs appears after the first reading.</p>`;
