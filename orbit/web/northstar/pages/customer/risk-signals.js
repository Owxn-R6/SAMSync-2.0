// Renewal and churn risk signals (issue #682): plain reasons a renewal may be at risk, each with where its records are. Rules only, and no score of its own.
// About the account, never one person: no names, no survey comments. The thresholds are the warning signs' (Sync's admin console).
// KEEP IN STEP with RiskSignals.cs in Sync: the same rules, words and facts, so a factor marked as known in one app is hidden in the other

function riskFactors(c) {
  const r = c && c.ss && c.ss.risk; if (!r) return [];
  const d = c.ss.drivers, x = c.th || {}, s = x.surveys, today = Date.parse(ukDate.format(new Date())), ago_ = (day) => Math.round((today - Date.parse(day)) / 864e5), out = [];
  const add = (key, label, facts, tab) => out.push({ key, label, facts: String(facts), tab });
  if (d && d.spike) add('caseSpike', d.avg > 0 ? `Cases up ${Math.round((d.now / d.avg - 1) * 100)}% on the 90-day average` : `${d.now} cases this month, none in the 90 days before`, `${d.month}:${d.now}`, 'cases');
  // null: ORBIT can't read the activities, which isn't the same as there being none
  if (r.last != null && (!r.last || ago_(r.last) >= r.quietDays)) add('noActivity', r.last ? `No activity for ${ago_(r.last)} days` : 'No activity logged', r.last || 'never', 'timeline');
  if (r.champion && ago_(r.champion) >= r.championDays) add('championQuiet', `Champion quiet for ${ago_(r.champion)} days`, r.champion, 'summary');
  const drift = x.licenceDrift || [];
  if (drift.length) add('licenceShortfall', `Licence shortfall growing: ${[...drift].sort((a, b) => b.shortfall - b.was - (a.shortfall - a.was) || (a.publisher < b.publisher ? -1 : 1)).map((l) => `${l.publisher} +${l.shortfall - l.was}`).join(', ')}`,
    drift.map((l) => `${l.publisher}:${l.shortfall}`).sort().join(','), 'snowatlas');
  // Low: more detractors than promoters, or satisfaction under the middle of 1 to 5
  if (s) {
    const nps = s.npsAnswers ? s.nps : null, csat = s.csatAnswers ? Number(s.csat) : null, low = [nps != null && nps < 0 ? `NPS ${nps}` : '', csat != null && csat < 3 ? `CSAT ${csat.toFixed(1)} of 5` : ''].filter(Boolean);
    if (low.length) add('lowSurvey', `Low survey score: ${low.join(', ')}`, `${s.last}|${nps == null ? '' : nps}|${csat == null ? '' : csat.toFixed(1)}`, 'summary');
  }
  if (x.score != null && x.trend != null && x.trend <= -r.scoreDrop) add('scoreFalling', `ORBIT score down ${-x.trend} since last week`, x.score, 'summary');
  return out.filter((f) => !r.known.some(([k, facts]) => k === f.key && facts === f.facts));
}

// Only somebody with a renewal has signals to show
const riskShown = (c) => (c && c.ss && (c.ss.renews || (c.ss.deals || []).length) ? riskFactors(c) : []);
const riskBtn = (c) => { const n = riskShown(c).length; return n ? `<button class="btn sm q why-btn" data-risk="${E(c.n)}" aria-haspopup="dialog">${plural(n, 'risk signal')}</button>` : ''; };

const RISK_SEE = { caseSpike: 'See their cases', noActivity: 'See the timeline', championQuiet: 'See their contacts', licenceShortfall: 'See the licence position', lowSurvey: 'See the survey answers', scoreFalling: "See ORBIT's card" };
// The same dialog as "Why this score?" (health-parts.js). mark: the factor whose reason is being typed
function riskBody(c, mark) {
  const h = samsyncLink(c), may = jnMay('known');
  const row = (f) => `<li><div><b>${E(f.label)}</b></div>${h ? `<p><a href="${E(h)}?tab=${f.tab}" target="_blank" rel="noopener noreferrer">${RISK_SEE[f.key]} in Sync ↗</a></p>` : ''}${f.key === 'scoreFalling' ? '<button data-risk-why>Why this score?</button> ' : ''}${!may ? '' : mark === f.key
    ? `<form data-risk-save="${f.key}" data-facts="${E(f.facts)}"><label>Why is this known?<input name="reason" maxlength="500" required></label> <button>Save</button></form>`
    : `<button data-risk-mark="${f.key}" aria-label="${E(`Mark as known: ${f.label}`)}">Mark as known</button>`}</li>`;
  const list = riskShown(c);
  return `<header><h2 id="risk-h">Renewal risk signals: ${E(c.n)}</h2><button class="btn sm q" data-risk-x autofocus>Close</button></header>
    <p>Plain facts from their records, not a score. Mark one as known to hide it until the facts change.</p>${list.length ? `<ul>${list.map(row).join('')}</ul>` : '<p>Nothing to show.</p>'}`;
}
const riskDraw = (d, mark) => { d.innerHTML = riskBody(find(d.dataset.n), mark); d.querySelector('input')?.focus(); };
function riskOpen(c) {
  const d = document.createElement('dialog'); d.id = 'risk'; d.className = 'why hp'; d.dataset.n = c.n; d.setAttribute('aria-labelledby', 'risk-h'); d.innerHTML = riskBody(c);
  d.addEventListener('close', () => { d.remove(); document.querySelector(`[data-risk="${CSS.escape(c.n)}"]`)?.focus(); });
  document.body.append(d); d.showModal();
}
// On the way down, so a button inside a row of a list doesn't open the customer as well (start.js)
document.addEventListener('click', (e) => {
  const open = e.target.closest('[data-risk]'); if (open) { e.stopPropagation(); if (!document.getElementById('risk')) riskOpen(find(open.dataset.risk)); return; }
  const d = e.target.closest('#risk'); if (!d) return;
  if (e.target === d || e.target.closest('[data-risk-x]')) { d.close(); return; }
  if (e.target.closest('[data-risk-why]')) { const c = find(d.dataset.n); d.close(); whyOpen(c); return; }
  const m = e.target.closest('[data-risk-mark]'); if (m) riskDraw(d, m.dataset.riskMark);
}, true);
document.addEventListener('submit', async (e) => {
  const f = e.target.closest('[data-risk-save]'); if (!f) return; e.preventDefault();
  const d = f.closest('dialog'), reason = f.elements.reason.value.trim();
  if (reason && await jnSave('known', find(d.dataset.n), { factor: f.dataset.riskSave, facts: f.dataset.facts, reason }) && d.isConnected) riskDraw(d);
});
