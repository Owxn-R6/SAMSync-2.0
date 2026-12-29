// The one page to read before a meeting with a customer (29 Dec 2026, issue 676). Read-only, from what ORBIT already has for their page
/* It opens over the page the way a review pack does (showPack in review-pack.js), so Escape, printing and focus work the same.
   It's OURS: it has their score in it, so it's never for the customer. Everything typed is made safe with E */

// The next meeting that's booked or planned and not held yet, or nothing
const briefNext = (c) => jnMeets(c).filter((m) => !m.held && m.d >= 0).sort((a, b) => a.d - b.d || (a.time || '99').localeCompare(b.time || '99'))[0] || null;
const briefBtn = (c) => (briefNext(c) ? `<button type="button" class="btn q" data-brief="${E(c.n)}">Meeting brief</button>` : '');

const BRIEF_CSS = `.mb{box-sizing:border-box;width:760px;max-width:100%;padding:32px;background:#fff;color:#1c1b22;font:15px/1.5 "Segoe UI",system-ui,sans-serif;overflow-wrap:anywhere}
.mb h1{margin:0;font-size:26px}.mb h2{margin:22px 0 6px;padding-bottom:4px;border-bottom:1px solid #ddd9e3;font-size:17px;break-after:avoid}.mb h3{margin:10px 0 2px;font-size:15px;break-after:avoid}
.mb p{margin:4px 0}.mb ul{margin:4px 0;padding-left:20px}.mb li{margin:3px 0;break-inside:avoid}.mb small{display:block;color:#56525f;font-size:13px}@media print{.mb{width:auto;padding:0}}`;
const briefSec = (id, title, body) => `<section aria-labelledby="mb-${id}"><h2 id="mb-${id}">${title}</h2>${body}</section>`;
const briefList = (l, none) => (l.length ? `<ul>${l.map((t) => `<li>${t}</li>`).join('')}</ul>` : `<p>${none}</p>`);

function briefHealth(c, v) {
  const x = c.th; if (!x || x.score == null) return '<p>No health score yet.</p>';
  return `<p><b>${x.score} out of 100</b>, ${BAND_WORD[healthLvl(x.score)].toLowerCase()}${x.samplePast ? ' (sample history)' : ''}.</p><p>${E(whyWeek(c, v))}</p>`;
}
// Highest priority first ("1 - Critical"), then the longest open
function briefCases(c) {
  const n = casesOpen(c); if (n == null) return "<p>Sync isn't sharing cases with ORBIT, so it can't say.</p>";
  const rank = (k) => parseInt(k.priority, 10) || 9;
  const l = ssOpenSn(c).concat(c.ss.vcases || []).sort((a, b) => rank(a) - rank(b) || String(a.opened || '9').localeCompare(String(b.opened || '9')));
  const top = l.slice(0, 5).map((k) => `<b>${E(k.number || '')}</b> ${E(k.title || '')}<small>${[k.priority, k.state, k.opened && `opened ${ago(k.opened)}`].filter(Boolean).map(E).join(' · ')}</small>`);
  return `<p><b>${plural(n, 'open case')}</b>${n > top.length ? `. The ${top.length} to know about` : ''}</p>${top.length ? briefList(top, '') : ''}`;
}
function briefProjects(c) {
  if (!(SAMFEED && SAMFEED.access && SAMFEED.access.projects)) return "<p>ORBIT can't see consultancy projects here.</p>";
  return briefList(PROJ.filter((p) => p.c === c.n).map((p) => `<b>${E(p.scope || p.work || 'Project')}</b>: ${E(stage(p))}<small>${[p.who || 'No consultant yet', p.due && `due ${projDay(p.due)}`, p.wait && `waiting for ${p.wait}`].filter(Boolean).map(E).join(' · ')}</small>`), 'No open project.');
}
function briefRenewal(c) {
  const d = jnD(c.ss && c.ss.renews); if (d == null) return '<p>ORBIT has no renewal date for them.</p>';
  return `<p><b>${jnYear(d)}</b>, ${d < 0 ? `${plural(-d, 'day')} ago` : d ? `in ${plural(d, 'day')}` : 'today'}.</p>`;
}
// The last review pack's jobs, checked against today's reading, then what was written up at QBRs. Anything not finished is carried forward
function briefActions(c) {
  const last = (PACKS[c.n] || [])[0], since = last && packSince(c.n, c.th || {}, c.th ? last : { ...last, plan: last.plan.map((p) => ({ ...p, part: p.part || '?' })) });
  const items = since ? since.items : [], todo = items.filter((i) => i.state !== 'done'), done = items.filter((i) => i.state === 'done');
  const pack = !last ? '<p>No review pack saved yet.</p>' : `<p>From the review pack of ${packDay(last.at)}.</p><h3>Still to do</h3>${briefList(todo.map((i) => `${E(i.what)}${i.state === 'unknown' ? " (couldn't check)" : ''}`), 'Nothing left from it.')}${done.length ? `<h3>Done since</h3>${briefList(done.map((i) => E(i.what)), '')}` : ''}`;
  const spoke = jnSpoke(c).filter((s) => s.d <= 0).sort((a, b) => b.d - a.d), qbr = spoke.find((s) => s.kind === 'QBR'), owed = spoke.filter((s) => s.next && !s.done);
  const said = (s) => `${E(s.outcome || s.summary || s.kind)}<small>${E(s.kind)}, ${jnYear(s.d)}${s.next && !s.done ? ` · due ${jnYear(jnD(s.next))}${s.nextWho ? `, ${E(s.nextWho)}` : ''}` : ''}</small>`;
  return `${pack}${qbr && !owed.includes(qbr) ? `<h3>Agreed at the last QBR</h3>${briefList([said(qbr)], '')}` : ''}${owed.length ? `<h3>Follow-ups not finished</h3>${briefList(owed.map(said), '')}` : ''}`;
}
function briefHtml(c, v) {
  const m = briefNext(c);
  return `<style>${BRIEF_CSS}</style><main class="mb"><header><h1>${E(c.n)}</h1><p>${m ? `<b>${E(m.kind)}</b>, ${jnLong(m.d)}${m.time ? ` at ${E(m.time)}` : ', no time yet'}${m.people ? `, with ${E(m.people)}` : ''}` : 'No meeting booked'}</p><small>For Softcat only. Not to send to the customer.</small></header>
    ${briefSec('health', 'Health', briefHealth(c, v))}${briefSec('cases', 'Open cases', briefCases(c))}${briefSec('project', 'Consultancy project', briefProjects(c))}${briefSec('renewal', 'Renewal', briefRenewal(c))}${briefSec('actions', 'Actions from the last review', briefActions(c))}</main>`;
}
let BRIEFING = false;
async function openBrief(n) {
  const c = find(n); if (!c || BRIEFING) return; BRIEFING = true;
  // Their saved scores say which check moved the score since last week
  const r = c.th && c.th.score != null ? await api({ op: 'history', key: n }).finally(() => { BRIEFING = false; }) : {}; BRIEFING = false;
  if (r.code === 'signin') return;
  const last = (PACKS[n] || [])[0];
  showPack(n, briefHtml(c, r.ok ? { hist: r.days || [] } : { miss: "ORBIT couldn't read their earlier scores." }), 'Meeting brief',
    `${last ? `<button class="btn q" data-packopen="${E(last.id)}" data-c="${E(n)}">Open review pack</button>` : ''}<button class="btn q" data-briefpage="${E(n)}">Open their page</button>`);
}
document.addEventListener('click', (e) => {
  const b = e.target.closest('[data-brief]'); if (b) { openBrief(b.dataset.brief); return; }
  const p = e.target.closest('[data-briefpage]'); if (p) { closePack(); if (S.cust !== p.dataset.briefpage) go(() => { S.cust = p.dataset.briefpage; }); }
});
