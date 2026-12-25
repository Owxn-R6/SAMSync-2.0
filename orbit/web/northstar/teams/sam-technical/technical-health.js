// SAM Technical: the health score, each customer's own rules, and the health card
/* ============================================================ Technical health from ORBIT's engine (demo\Run-TechHealth.ps1
   writes data/tech-health.json). When it's there, SAM Technical and every customer page use the real scores and breakdowns. */
// TH is the health data once it has loaded: TH.customers is everyone with a score to show, worst first, and TH.generatedAt is the newest reading. Empty until then, so check it first
let TH = null;
// TH.base is the demo file as it came. Health read through a connection (HEALTH) wins when it's newer. Data can start arriving while consultants
// are still working: it's kept out of sight (c.held) until the Snow Atlas project is signed off
function linkTH() {
  if (!TH) return;
  const all = new Map(TH.base.map((x) => [x.name, x]));
  // Each newer reading keeps the demo file's ServiceNow link, cases and trend, because a Snow Atlas reading doesn't have them
  Object.entries(HEALTH).forEach(([n, x]) => { const b = all.get(n), c = find(n); if (b && b.checkedAt > x.checkedAt) return;
    const sn = b ? { serviceNowId: b.serviceNowId, serviceNowSysId: b.serviceNowSysId, serviceNowName: b.serviceNowName } : c && c.sn ? { serviceNowId: c.sn.id, serviceNowSysId: c.sn.sys, serviceNowName: c.sn.name } : {};
    // Until ORBIT has saved a week of its own scores, a demo customer keeps the made-up history from samplePast (book-health.js)
    const keepSample = x.past == null && b && b.samplePast ? { past: b.past, trend: x.trend ?? b.trend, samplePast: true } : {};
    all.set(n, { trend: b ? b.trend : null, cases: b ? b.cases : [], ...sn, ...x, name: n, ...keepSample }); });
  allCust().forEach((c) => { c.th = null; c.held = null; if (START.has(c)) c.t = START.get(c).t; });
  TH.customers = [];
  all.forEach((v, n) => { const c = find(n); if (!c || !c.plats.includes('Snow Atlas')) return; const x = copy(v);
    // Readings saved before 23 Dec 2026 call this part just Connectors
    (x.parts || []).forEach((p) => { if (p.key === 'connectors') p.name = 'SaaS and cloud connectors'; });
    // Being set up: keep it in c.held, and show no score until their project is signed off
    if (PROJ.some((p) => p.c === n && p.p === 'Snow Atlas')) { c.held = x; return; }
    c.th = x; if (x.score != null) c.t = x.score; TH.customers.push(x); });
  allCust().forEach(applyRules);
  TH.customers.sort((a, b) => (a.score ?? 999) - (b.score ?? 999));
  linkEng();   // engagement counts devices scanned too (every-team/engagement.js)
  TH.generatedAt = TH.customers.reduce((m, x) => (x.checkedAt > m ? x.checkedAt : m), '') || TH.generatedAt;
}
// Points for devices reporting, out of 40. On target is 30, 100% is 40, and half the target or less is 0.
// KEEP IN STEP: the same sum is in Score() in src/Orbit.Core/TechHealth.cs, and demo/TechHealth.psm1. The weights are there too
const covPts = (pct, t) => { const h = t / 2; return pct < t ? 30 * Math.max(0, (pct - h) / h) : 30 + (10 * (pct - t)) / Math.max(1, 100 - t); };
/* Each customer's own rules: the check-in target and the reporting window (how recently a device must have scanned to count). Set in the customer's
   settings. ORBIT's engine counts devices for every window, so the score is worked out again here with the same sums as src\Orbit.Core\TechHealth.cs. */
// KEEP IN STEP: the windows counted in Snapshot() in SnowAtlas.cs. A new one has to be counted there before it can be chosen here
const WINDOWS = [7, 14, 30];
// Customers with their own rules, by name: { target, days }. Nobody here uses the standard 70% in 7 days, unless the reading came with its own
const RULES = {};
const evenRound = (v) => { const f = Math.floor(v), d = v - f; return Math.abs(d - 0.5) < 1e-9 ? f + (f % 2) : Math.round(v); };   // the engine rounds halves to even
// The rules in force for a customer: their own if set, otherwise what came with the reading
const ruleOf = (c) => { const x = c.th || c.held, b = (x && x.base) || { target: x ? x.target : 70, days: (x && x.days) || 7 }; return { target: b.target, days: b.days, ...RULES[c.n] }; };
// KEEP IN STEP: Rescore() in TechHealth.cs. ORBIT saves that score, and SAMSync shows it, so the two have to give the same number.
// Works the score out again for different rules. x is changed, so pass a copy if it's only to look (see tgtPreview in settings.js). x.base keeps the original rules, so they can be put back
function rescore(x, r) {
  x.base = x.base || { target: x.target, days: x.days || 7, trend: x.trend, past: x.past };
  const n = x.seen ? x.seen[r.days] : r.days === (x.days || 7) ? x.reporting : null, cov = (x.parts || []).find((p) => p.key === 'coverage');
  if (n == null || !x.devices || !cov || cov.got == null) return x;
  const pct = (100 * n) / x.devices, got = covPts(pct, r.target), low = pct < r.target, whole = Math.floor(pct), num = (v) => v.toLocaleString('en-GB');
  Object.assign(x, { reporting: n, days: r.days, target: r.target, reportingPct: evenRound(pct * 10) / 10 });
  Object.assign(cov, { got: evenRound(got * 10) / 10, note: `${whole}% of ${num(x.devices)} active devices reporting (target ${r.target}%)` });
  // Parts that couldn't be measured are left out and the rest scaled up to 100. With under 40 points measurable there's no score at all
  const on = x.parts.filter((p) => p.got != null), max = on.reduce((s, p) => s + p.max, 0); let score = max >= 40 ? evenRound((100 * on.reduce((s, p) => s + p.got, 0)) / max) : null;
  // Never green while they're under their own target, however good the rest is. 75 and 50 are the bands, as in TechHealth.cs
  x.capped = score != null && low && score >= 75; if (x.capped) score = 74;
  x.score = score; x.band = score == null ? 'unknown' : score >= 75 ? 'green' : score >= 50 ? 'amber' : 'red';
  const pts = (v) => evenRound((v * 100) / max), rest = (x.fixes || []).filter((f) => !/^coverage\|/.test(f.key || ''));
  // The coverage problem is made again here, so it keeps when ORBIT found it (since, from Found in OrbitStore.cs), even if the target goes past it and back
  x.found = { ...x.found, ...Object.fromEntries((x.fixes || []).filter((f) => /^coverage\|/.test(f.key || '') && f.since).map((f) => [f.key, f.since])) };
  const since = (key) => (x.found[key] ? { since: x.found[key] } : {});
  if (low) rest.unshift({ text: `Only ${whole}% of devices are reporting, under the ${r.target}% target: get ${num(Math.ceil((x.devices * r.target) / 100) - n)} more devices scanning.`, level: 'red', points: pts(30 - got), key: 'coverage|inventory', title: `Inventory coverage ${whole}% is below the ${r.target}% target`, ...since('coverage|inventory') });
  else if (pct < 100) rest.unshift({ text: `${num(x.devices - n)} active devices haven't scanned in ${r.days} days.`, level: 'info', points: pts(40 - got), key: 'coverage|unscanned', title: `Devices not scanning in the last ${r.days} days`, ...since('coverage|unscanned') });
  x.fixes = rest.sort((a, b) => b.points - a.points);
  // The arrow compares with last week, so it only makes sense while the rules are the same
  const same = r.target === x.base.target && r.days === x.base.days;   // last week's score used different rules otherwise
  x.trend = same ? x.base.trend : null; x.past = same ? x.base.past : null;
  return x;
}
function applyRules(c) { const x = c.th || c.held; if (!x || (!RULES[c.n] && !x.base)) return; rescore(x, ruleOf(c)); if (c.th && x.score != null) c.t = x.score; }
// Going back to the standard rules removes the saved ones, so this customer follows the standard again if it ever changes
function saveRules() {
  const t = document.getElementById('tgt'), w = document.getElementById('rwin'), c = t && find(S.set); if (!c || t.disabled) return;
  const x = c.th || c.held, b = (x && x.base) || { target: x ? x.target : 70, days: (x && x.days) || 7 }, r = { target: +t.value, days: +w.value };
  if (r.target === b.target && r.days === b.days) { if (!RULES[c.n]) return; delete RULES[c.n]; } else if (RULES[c.n] && RULES[c.n].target === r.target && RULES[c.n].days === r.days) return; else RULES[c.n] = r;
  keep('rules', c.n, RULES[c.n] || null); if (x) { rescore(x, r); if (c.th && x.score != null) c.t = x.score; }
}
// The band as a colour key: g, a or r
const thBand = (x) => ({ green: 'g', amber: 'a', red: 'r' }[x.band] || '');
const thScore = (x) => (x.score == null ? '<span class="pill">Not measured</span>' : `<span class="pill ${thBand(x)} sc">${x.score}</span>`);
const thPart = (x, k) => (x.parts || []).find((p) => p.key === k) || {};
// Each Extender by name, coloured by the state TechHealth.ExtenderState() gave it, with the words too so it isn't colour alone
const TH_HOST = { green: ['g', 'running'], amber: ['a', 'running with errors'], red: ['r', 'not running'] };
const thHosts = (x) => (x.extenders || []).filter((e) => TH_HOST[e.state]).map((e) => `<span class="pill ${TH_HOST[e.state][0]}">${E(e.name || 'Extender')}: ${TH_HOST[e.state][1]}</span>`).join(' ');
// Issue #548: publishers whose licence shortfall has grown in about four weeks, from Sync's licence positions. Next to the score, never part of it
const thDriftSays = (d) => `${d.publisher}: ${d.shortfall.toLocaleString('en-GB')} licences short, up ${(d.shortfall - d.was).toLocaleString('en-GB')} since ${new Date(d.since).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', timeZone: 'UTC' })}`;
const thDrift = (x) => (x.licenceDrift || []).map((d) => ` <span class="pill a" title="${E(thDriftSays(d))}">Licence drift: ${E(d.publisher)} +${(d.shortfall - d.was).toLocaleString('en-GB')}</span>`).join('');
// Issue #553: the customer's NPS (promoters minus detractors, -100 to 100) and CSAT over 12 months, from Sync's contacts. Next to the score, never part of it
const thSurveySays = (s) => [s.npsAnswers ? `NPS ${s.nps > 0 ? '+' : ''}${s.nps} from ${s.npsAnswers} answer${s.npsAnswers === 1 ? '' : 's'}` : '', s.csatAnswers ? `CSAT ${Number(s.csat).toFixed(1)} of 5 from ${s.csatAnswers} answer${s.csatAnswers === 1 ? '' : 's'}` : ''].filter(Boolean).join(', ') + ` in the last 12 months, newest ${new Date(s.last).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' })}`;
const thSurvey = (x) => { const s = x.surveys; if (!s || !(s.npsAnswers || s.csatAnswers)) return ''; return ` <span class="pill${s.npsAnswers ? (s.nps < 0 ? ' r' : s.nps >= 30 ? ' g' : ' a') : ''}" title="${E(thSurveySays(s))}. Not part of the score">${s.npsAnswers ? `NPS ${s.nps > 0 ? '+' : ''}${s.nps}` : `CSAT ${Number(s.csat).toFixed(1)}`}</span>`; };
// Issue #172: what the latest Snow Atlas reading says, one item per thing it measures, in TechHealth's own words (each part's note).
// Never part of the score and no new thresholds: an item needs attention when TechHealth.cs raised a red or amber problem for it (its fix keys), is noted for an info one
const TH_ATLAS = [['coverage', ['coverage|']], ['arriving', ['arriving|']], ['extenders', ['extender|', 'extender-release|']], ['connectors', ['connector|']], ['agents', ['agents|']]];
const thAtlas = (x) => {
  if (!(x.parts || []).length) return [];
  const mark = (keys) => { const l = (x.fixes || []).filter((f) => keys.some((k) => (f.key || '').startsWith(k))).map((f) => f.level); return l.some((v) => v === 'red' || v === 'amber') ? 'attention' : l.includes('info') ? 'noted' : 'OK'; };
  const items = TH_ATLAS.map(([k, keys]) => { const p = thPart(x, k); return p.note ? { says: p.note, mark: p.got == null ? 'not measured' : mark(keys) } : null; }).filter(Boolean);
  if (x.old90 > 0) items.push({ says: `${x.old90.toLocaleString('en-GB')} devices not seen for 90+ days`, mark: mark(['housekeeping|old90']) });
  return items;
};
const thAtlasSays = (items) => items.map((i) => `${i.says}: ${i.mark}`).join('; ');
const thAtlasPill = (x) => { const items = thAtlas(x), n = items.filter((i) => i.mark === 'attention').length; return items.length ? ` <span class="pill ${n ? 'a' : 'g'}" title="${E(thAtlasSays(items))}. Not part of the score">Snow Atlas: ${n ? `${n} to look at` : 'OK'}</span>` : ''; };
// The table on SAM Technical's page: [heading, what to show]. x is the customer's reading
const thCols = [['Technical health', (x) => thScore(x) + (x.trend ? ` <small class="trend ${x.trend > 0 ? 'up' : 'down'}">${x.trend > 0 ? '▲' : '▼'}${Math.abs(x.trend)}</small>` : '') + thDrift(x) + thSurvey(x) + thAtlasPill(x)],
  ['Reporting / target', (x) => (x.reportingPct == null ? '—' : `${bar(Math.floor(x.reportingPct))} <small style="color:var(--muted)">/ ${x.target}%</small>`)],
  ['Extenders', (x) => thHosts(x) || thPart(x, 'extenders').note || '—'], ['SaaS and cloud connectors', (x) => thPart(x, 'connectors').note || '—'],
  ['Agents', (x) => { const s = x.agentSupport || {}, end = (s.ending || 0) + (s.unsupported || 0), p = thPart(x, 'agents'); return p.got == null ? (p.note || '—') : `${Math.floor((100 * p.got) / p.max)}% current${end ? ` <span class="pill r">${end.toLocaleString('en-GB')} end of support</span>` : ''}`; }]];
// How a customer's score is made up, on their page: the five parts with their points, then their agent versions. What to fix is the list above it (fixTab in pages/customer/customer-page.js)
function thMade(c) {
  const x = c.th, when = x.checkedAt ? new Date(x.checkedAt).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) : '';
  return `<div class="th"><p class="cl-about">${E(x.platform || 'Snow Atlas')}${when ? `, checked ${when}` : ''}. ${x.target}% of devices should check in within ${x.days || 7} days.${x.serviceNowId ? ` ServiceNow account ${E(x.serviceNowId)}.` : ''}${TH && TH.demo ? ' Demo data.' : ''}</p>
    ${x.capped ? `<p class="thnote">Held at amber: reporting is under this customer's ${x.target}% target.</p>` : ''}
    ${(x.licenceDrift || []).map((d) => `<p class="thnote">Licence drift (not part of the score): ${E(thDriftSays(d))}.</p>`).join('')}
    ${thSurvey(x) ? `<p class="thnote">Customer feedback (not part of the score): ${E(thSurveySays(x.surveys))}.</p>` : ''}
    ${thAtlas(x).length ? `<p class="thnote">Snow Atlas (not part of the score): ${E(thAtlasSays(thAtlas(x)))}.</p>` : ''}
    <div class="thparts">${(x.parts || []).map(thBar).join('')}</div>
    ${(x.agentVersions || []).length ? `<div class="thfix"><h4>Snow agent versions${x.agentsChecked ? ` · ${x.agentsChecked.toLocaleString('en-GB')} devices read` : ''}</h4><table class="agt">${x.agentVersions.map((v) => `<tr class="${v.support}"><td><b>${E(v.version)}</b></td><td>${v.devices.toLocaleString('en-GB')}</td><td><div class="thbar"><i class="fill ${v.support === 'supported' ? (v.current === 'current' ? 'g' : 'a') : 'r'}" style="width:${v.pct}%"></i></div></td><td>${v.pct}%</td><td>${v.support === 'supported' ? (v.current === 'current' ? '<span class="pill g">Current</span>' : v.current === 'one behind' ? '<span class="pill a">One behind</span>' : '<span class="pill a">Old</span>') : `<span class="pill r">${v.support === 'ending' ? 'End of life' : 'Out of support'}</span>`}<small>${E(v.support === 'supported' ? '' : v.supportLabel.replace(/^(End of life|Out of support) ?/, '').replace(/^s/, 'S'))}</small></td></tr>`).join('')}</table></div>` : ''}</div>`;
}
