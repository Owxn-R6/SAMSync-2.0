// SAM Technical: the nightly Data Update Job check for SLM / SPE customers
/* ============================================================ DUJ: SLM / SPE customers are on Snow License Manager, where the Data Update Job has to run
   each night or everything after it is out of date. It belongs to the SITE: some customers have their own server, others share an SPE site.
   Sample until ORBIT reads the sites. Same fields as the current ORBIT's script (GET /duj/: State, LastStartTime, LastExecutionTime, IsRunning). */
// SLM: the platform name exactly as it is in platforms.js. DAY: one day in milliseconds, which is how dates are counted here
const SLM = 'SLM / SPE', DAY = 864e5;
/* The daily check: 9am UK time, every day, summer and winter. A DUJ is fine if it has started since the 9am before, so last night's run has to be there */
// The most recent 9am in the UK. Worked out through the time zone and not a fixed hour, so it's still right when the clocks change, and on a PC set to another country
// Making a date formatter is slow, and these run for every customer on every click (the menu counts Team actions), so each kind is made once and kept
const UKF = {};
const ukFmt = (o) => { const k = JSON.stringify(o); return UKF[k] || (UKF[k] = new Intl.DateTimeFormat('en-GB', { timeZone: 'Europe/London', ...o })); };
let NINE = { at: 0, v: 0 };   // the answer, kept for the minute it was asked in
function ukNine(now = Date.now()) {
  const min = Math.floor(now / 6e4); if (NINE.at === min) return NINE.v;
  const f = ukFmt({ year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });
  const gap = (t) => { const p = Object.fromEntries(f.formatToParts(t).map((x) => [x.type, +x.value])); return { p, off: Date.UTC(p.year, p.month - 1, p.day, p.hour, p.minute) - Math.floor(t / 6e4) * 6e4 }; };
  const nine = (t) => { const { p } = gap(t), guess = Date.UTC(p.year, p.month - 1, p.day, 9); return guess - gap(guess).off; };
  const today = nine(now), v = today <= now ? today : nine(now - DAY); NINE = { at: min, v }; return v;
}
const ukTime = (t, o) => ukFmt(o).format(new Date(t));
const checkDay = () => (ukTime(ukNine(), { dateStyle: 'short' }) === ukTime(Date.now(), { dateStyle: 'short' }) ? 'today' : 'yesterday');
// SAMPLE: from here to DUJ_SITES. TO MAKE IT REAL: replace siteOf and DUJ_SITES with what ORBIT reads, and leave dujOf alone: its rules are the real ones
const lastNight = (days) => new Date(ukNine() - 8 * 36e5 - days * DAY);   // sample runs start at 1am
const siteOf = (c) => { const h = [...c.n].reduce((s, ch) => s + ch.charCodeAt(0), 0); return h % 2 ? `SPE site ${(h % 3) + 1}` : c.n; };   // sample: the real site comes from Sources
const ownBad = (CUST.find((c) => c.plats.includes(SLM) && siteOf(c) === c.n) || {}).n;
const DUJ_SITES = { [ownBad]: { state: 'Failed', days: 0, took: '0h 14m' }, 'SPE site 2': { state: 'Finished', days: 1, took: '1h 52m' } };   // every other site ran normally
// One customer's DUJ: say the words for it, ok whether it's fine, shared whether other customers are on the same site, kase its case if there is one. Nothing back if they aren't on SLM / SPE
function dujOf(c) {
  if (BESIDE_SAMSYNC || c.added || !c.plats.includes(SLM)) return null;   // the DUJ status is all sample, so none of it shows next to SAMSync
  const site = siteOf(c), d = DUJ_SITES[site] || { state: 'Finished', days: 0, took: `1h ${10 + (site.length % 5) * 7}m` };
  const start = lastNight(d.days), recent = start > ukNine() - DAY, failed = /fail|abort|cancel/i.test(d.state);
  return { ...d, start, site, shared: site !== c.n, ok: !failed && recent, say: failed ? 'DUJ failed' : recent ? 'DUJ ran' : 'DUJ not run', kase: openRaised('site:' + site)[0],
    when: ukTime(start, { weekday: 'short', day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) };
}
const dujCusts = () => CUST.map((c) => ({ c, d: dujOf(c) })).filter((x) => x.d);
// Everyone on the same site, because one broken DUJ affects them all
const onSite = (site, all = dujCusts()) => all.filter((x) => x.d.site === site).map((x) => x.c.n);
// On the customer's page
function dujCard(c) {
  const d = dujOf(c); if (!d) return ''; const others = onSite(d.site).length - 1;
  return `<section class="card reveal" style="--i:1"><div class="card-h"><span class="tdot" style="background:${PLAT[SLM]}"></span><h3>Data Update Job (DUJ)</h3><small>DUJ checked ${checkDay()} at 9am${smp()}</small><span class="sp"><span class="pill ${d.ok ? 'g' : 'r'}">${d.say}</span></span></div>
    <div class="dujf"><div><small>Last started</small><b>${d.when}</b></div><div><small>Took</small><b>${d.took}</b></div><div><small>Result</small><b>${d.state}</b></div><div><small>Runs on</small><b>${d.shared ? d.site : 'Their own server'}</b></div></div>
    ${d.ok ? '' : `<div class="testrow">${d.kase ? `<span class="pill">${E(d.kase.number)} · ${E(d.kase.state)}</span>` : canRaise() ? `<button class="btn sm" data-dujraise="${E(d.site)}">Raise internal case</button>` : ''}<span class="muted">Their figures are out of date until it runs.${others > 0 ? ` ${others} other customer${others === 1 ? ' is' : 's are'} on this site, so one case covers them all.` : ''}</span></div>`}</section>`;
}
// On SAM Technical: problems on show, the rest folded
function dujList() {
  const all = dujCusts(), bad = all.filter((x) => !x.d.ok), ok = all.filter((x) => x.d.ok);
  const row = ({ c, d }) => `<button class="trow" data-c="${E(c.n)}" data-open="1"><span class="pill ${d.ok ? 'g' : 'r'}">${d.say}</span><b>${E(c.n)}</b><span class="tags"><i>${d.shared ? d.site : 'Own server'}</i>${d.kase ? `<i>${E(d.kase.number)} raised</i>` : ''}</span><span class="tpct">last started ${d.when}</span><span class="chev">›</span></button>`;
  return `${bad.map(row).join('')}${ok.length ? `<button class="tfold" data-dujfold="1" aria-expanded="${!!S.dok}"><span class="dot g"></span>DUJ ran for ${ok.length === 1 ? (bad.length ? 'the other customer' : '1 customer') : `${bad.length ? 'the other' : 'all'} ${ok.length} customers`}<span class="chev ${S.dok ? 'open' : ''}">›</span></button>${S.dok ? ok.map(row).join('') : ''}` : ''}`;
}
const dujSection = () => !dujCusts().length ? '' : `<section class="wsec dujsec reveal" style="--i:4"><h3>SLM / SPE<small>Data Update Jobs (DUJ) checked ${checkDay()} at 9am${smp('sample data')}</small></h3><div class="card tcard" id="dujlist">${dujList()}</div></section>`;
// Team actions: one row per site with a problem, because one case fixes it for everyone on that site
const dujActions = (raised) => { const all = dujCusts(); return [...new Set(all.filter((x) => !x.d.ok && !!x.d.kase === raised).map((x) => x.d.site))].map((site) => { const on = onSite(site, all), d = all.find((x) => x.c.n === on[0]).d, k = d.kase;
  return { c: on[0], t: d.say, src: PLAT[SLM], s: (k ? `ServiceNow ${k.number} · ` : '') + (d.shared ? `${site} · affects ${on.length} customer${on.length === 1 ? '' : 's'}` : 'Own server'), who: k ? k.assignedTo : '', pill: [`Last started ${d.when.split(',')[0]}`, 'r'] }; }); };
document.addEventListener('click', (e) => {
  if (e.target.closest('[data-dujfold]')) { S.dok = !S.dok; document.getElementById('dujlist').innerHTML = dujList(); }
  const r = e.target.closest('[data-dujraise]'); if (!r) return;
  // Same rule as today's ORBIT: a DUJ problem is an internal case for the team, one per site, with no customer on it
  const site = r.dataset.dujraise, d = dujCusts().find((x) => x.d.site === site).d; r.disabled = true;
  sendCase('site:' + site, 'duj', { title: `${d.say} – ${site}`, kind: 'SLM / SPE · Data Update Job', priority: '2 - High', group: 'SAM Technical', assign: ME.name, notes: `${d.say}. Last started ${d.when}, took ${d.took}, result ${d.state}.\nRaised from ORBIT by ${ME.name} (SAM Technical).` }).then((k) => { if (k) quietDraw(); else r.disabled = false; });
});
/* Telling SAM Technical: a line at the top of their team page. Not on the Briefing, and no Windows notifications (12 Dec 2026) */
// Counted by site, not by customer, so a shared site isn't counted several times
function dujCheck() {
  const sites = [...new Map(dujCusts().map((x) => [x.d.site, x.d])).values()], bad = sites.filter((d) => !d.ok), ran = sites.length - bad.length;
  return { bad, n: sites.length, head: bad.length ? `${ran} of ${plural(sites.length, 'Data Update Job')} ran` : sites.length === 1 ? 'The Data Update Job (DUJ) ran' : `All ${sites.length} Data Update Jobs ran`, sub: bad.length ? bad.map((d) => `${d.site}: ${d.say.replace('DUJ ', '')}`).join(' · ') : 'Every SLM / SPE customer is up to date' };
}
const dujStrip = () => { const k = dujCheck(); if (!k.n) return '';
  return `<button class="dujstrip reveal" style="--i:2" data-dujgo="1"><span class="dot ${k.bad.length ? 'r' : 'g'}"></span><span><b>${k.head}</b><small>${E(k.sub)}</small></span><time>DUJ checked ${checkDay()} at 9am${smp()}</time><span class="chev">›</span></button>`; };
const openDuj = () => document.querySelector('.dujsec')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
document.addEventListener('click', (e) => { if (e.target.closest('[data-dujgo]')) openDuj(); });
