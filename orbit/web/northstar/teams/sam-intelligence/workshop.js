// Workshop mode: SAM Intelligence's monthly call with a customer, full screen, with decisions made live
/* ============================================================ THE WORKSHOP
   The customer sees this, so it never shows the service score, who's late or anything else about how Softcat is doing.
     saved   what they've saved in the last 12 months, each one confirmed by them
     risk    up to three things that need attention. With too few devices reporting, "trust" takes its place and no licence numbers are shown
     ending  software agreements ending soon, as they are today and then renewed smarter: the savings already found, taken out before they sign again
     decide  one decision at a time, then the date of the next workshop
     agreed  what was agreed, who has it and by when
   Finish saves it for everyone: the workshop is ticked off, each decision gets its owner and date, and the score moves on the analyst's own page. Leaving early keeps their place.
   The frame, headings and lists are Present's (present.js and present.css) */

// SAMPLE: everything in WS_DATA and WS_WORDS is made up, until ORBIT reads licences from Snow
// people: who the customer can give a job to · saved: [months ago, what, how much], oldest first, each confirmed by the customer · cost: what each agreement costs a year
const WS_DATA = {
  'Fabrikam Inc': { people: ['Priya Shah', 'Daniel Brooks'], saved: [[9, 'Microsoft 365 E3', 9600], [6, 'Creative Cloud', 7400], [3, 'Visio Plan 2', 5200], [1, 'Power BI Pro', 9200]], cost: { 'Microsoft Enterprise Agreement': 186000, 'Adobe VIP': 41200 } },
  'Contoso Ltd': { people: ['Sarah Jones', 'Tom Becker'], saved: [[10, 'Acrobat Pro', 6100], [4, 'Microsoft 365 E3', 12800]], cost: { 'Adobe VIP': 64000 } },
  Proseware: { people: ['Amira Khan', 'Josh Reid'], saved: [[8, 'Visio Plan 2', 4300], [2, 'Microsoft 365 E5', 11900]], cost: { 'VMware Enterprise Plus': 52000, 'Microsoft Enterprise Agreement': 148000 } },
  'Woodgrove Bank': { people: ['Helen Marsh', 'Omar Aziz'], saved: [[10, 'Oracle Database', 38000], [7, 'Microsoft 365 E5', 21500], [4, 'Creative Cloud', 8200], [1, 'IBM MQ', 14600]], cost: {} },
  'Adventure Works': { people: ['Leah Grant', 'Paul Whitley'], saved: [[7, 'Microsoft 365 E3', 5400], [2, 'Acrobat Pro', 2100]], cost: { 'Adobe VIP': 23500 } },
};
// Each product in the customer's words: [why it matters, the question, what goes in the notes]
const WS_WORDS = {
  'Adobe Acrobat Pro': ['Nobody has opened these licences for 90 days.', 'Renew Adobe with fewer Acrobat Pro licences?', 'Renew Adobe with fewer Acrobat Pro licences'],
  'Adobe Creative Cloud': ['Nobody has opened these licences for 90 days.', 'Hand back the unused Creative Cloud licences?', 'Hand back unused Creative Cloud licences'],
  'Microsoft 365 E5': ['These people only use what E3 already gives them.', 'Move them from E5 to E3?', "Move people who don't need E5 to E3"],
  'Visio Plan 2': ['Nobody has opened these licences for 90 days.', 'Take back the unused Visio licences?', 'Take back unused Visio licences'],
  'Microsoft 365 E3': ['These belong to people who have left or never sign in.', 'Take back the unused E3 licences?', 'Take back unused Microsoft 365 E3 licences'],
  'Oracle Java SE': ['Java is installed on servers with no licence on record. Oracle charges for every employee, so a small install can cost a lot.', "Remove Java where it isn't needed?", 'Check where Java is needed and remove the rest'],
  'Windows Server 2012': ['Microsoft ended support in October 2023, so these servers are harder to keep safe.', 'Plan the move off Windows Server 2012?', 'Plan the move off Windows Server 2012'],
  'Oracle WebLogic': ['Some paid-for options are switched on without a licence.', "Switch off the options you don't need?", 'Check which WebLogic options are switched on'],
};
const wsWords = (f) => WS_WORDS[f.what] && f.kind !== 'short' ? WS_WORDS[f.what] : f.kind === 'save' ? ["These licences aren't being used.", `Hand back the unused ${f.what} licences?`, `Hand back unused ${f.what} licences`]
  : f.kind === 'short' ? ["It's running in more places than you have licences for.", `Get a price for the ${f.what} licences you need?`, `Get a price for ${f.n} ${f.what} licences`] : ['It could cost you if nobody looks at it.', `Look into ${f.what}?`, `Look into ${f.what}`];
const wsVendor = (p) => (/^(Microsoft|SQL|Visio|Windows)/.test(p) ? 'Microsoft' : p.split(' ')[0]), wsGbp = (n) => '£' + n.toLocaleString('en-GB');
const wsDay = (iso) => svDate(iso).toLocaleDateString('en-GB', { weekday: 'long', day: 'numeric', month: 'long' }), wsName = () => `${svMonth()} workshop`;
// The dates to pick from: two, four and six weeks for a job, and midweek in four weeks' time for the next workshop
const wsBy = () => [14, 28, 42].map(svWork), wsMeet = () => [2, 3, 4].map((d) => { const x = svIn(28); x.setDate(x.getDate() - ((x.getDay() + 6) % 7) + d - 1); return svIso(x); });

/* ---------- the workshop that's open, and what's been decided ---------- */
// n whose · c the customer · w what's been decided · i and step where they are · full it's in full screen · cover something is hiding the page behind (wsCover) · bye it's just been finished
const WS = { open: false, n: '', c: null, w: null, deck: [], i: 0, step: 0, full: false, cover: '', bye: false };
// Unfinished ones on this screen, by month and customer, so nothing is lost if a save doesn't get through
const WSNOW = {}, wsKey = (n) => `${svIso().slice(0, 7)} ${n}`;
const wsHas = (c) => svHas(c) && !!WS_DATA[c.n] && SERVICE[c.n].gets.includes('workshop');
// list: the decisions, kept from the moment it opens so they don't change under them · picks: the answers, by decision, { yes, who, when } · next: the next workshop · held: finished
// was and now: the score before and after, for the analyst's page only. KEEP IN STEP: IsService in OrbitStore.cs
function wsState(n) { const kept = svKept(n).ws, k = wsKey(n); return kept && kept.held ? copy(kept) : WSNOW[k] || (WSNOW[k] = kept ? copy(kept) : { list: null, picks: {}, next: '', held: false, i: 0, step: 0 }); }
// Settled: they said no, or yes with a name and a date. A yes on its own isn't, and ORBIT never fills in a name or a date for them
const wsSet = (p) => !!p && (!p.yes || !!(p.who && p.when));
// The button on the customer's page. Anybody who can see the page can look at a finished one, but only people who can save it can hold one
function wsBtn(c, small) {
  if (!wsHas(c)) return ''; const w = svKept(c.n).ws, held = w && w.held; if (!held && !svCan()) return '';
  return `<button class="btn ${small ? 'sm ' : ''}${held || small ? 'q' : ''}" data-ws="${E(c.n)}" title="Open this first, then share your screen">${held ? 'See the workshop' : `${ic('play')}${w || WSNOW[wsKey(c.n)] ? 'Carry on with the workshop' : 'Start the workshop'}`}</button>`;
}
// The decisions: whatever has no owner or has gone past its date. With too few devices reporting there's only one, because the licence numbers aren't safe yet
const wsNeed = (r) => Math.ceil((r.c.th.devices * SV_SAFE) / 100) - r.c.th.reporting;
function wsList(r) {
  if (r.hold) return [{ k: 'dev', ask: `Get ${wsNeed(r)} more devices reporting?`, why: `You're at ${r.pct}%, and we need ${SV_SAFE}% before your licence numbers are safe to plan with.`, doing: `Get ${wsNeed(r)} more devices reporting to Snow`, tag: [`${r.pct}% reporting`, 'a'], save: 0 }];
  return r.bad.map((f) => { const w = wsWords(f), end = f.kind === 'save' && r.s.ends.find((e) => wsVendor(e[0]) === wsVendor(f.what));
    return { k: 'find|' + f.what, ask: w[1], why: w[0] + (end ? ` ${end[0]} ends on ${svDay(svIso(svIn(end[1])))}, so this is the time to do it.` : f.late ? " It's still open from before." : ''), doing: w[2], tag: svFind(f), save: f.kind === 'save' ? f.n : 0 }; });
}
function wsDeck(c, w) {
  const r = svRead(c), d = WS_DATA[c.n], risks = r.finds.filter((f) => f.kind !== 'save' && !f.left && !f.done).slice(0, 3); if (!w.list) w.list = wsList(r);
  return [
    { k: 'saved', t: 'Saved', mood: 'g', steps: 1, html: () => wsSaved(r, d, w) },
    ...(r.hold ? [{ k: 'trust', t: 'Your numbers', mood: 'a', steps: 1, html: () => wsTrust(r) }] : risks.length ? [{ k: 'risk', t: 'At risk', mood: 'a', steps: 1, html: () => wsRisk(risks) }] : []),
    ...(r.s.ends.length ? [{ k: 'ending', t: 'Ending soon', mood: 'p', steps: r.hold || !wsDeals(r, d).some((x) => x.off) ? 1 : 2, html: (s) => wsEnding(r, d, s) }] : []),
    { k: 'decide', t: 'Decide', mood: 'p', steps: w.list.length + 1, html: (s) => (s < w.list.length ? wsDecide(r, d, w, s) : wsNext(w)) },
    { k: 'agreed', t: 'Agreed', mood: 'g', steps: 1, html: () => wsAgreed(r, w) }];
}

/* ---------- 1. what we've saved you ---------- */
// What's been found but isn't one of today's decisions already has somebody on it
const wsGoing = (r, w) => r.finds.filter((f) => f.kind === 'save' && f.who && !f.left && !f.done && !w.list.some((x) => x.k === 'find|' + f.what)).reduce((t, f) => t + f.n, 0);
function wsSaved(r, d, w) {
  const all = d.saved.reduce((t, x) => t + x[2], 0), sum = (l) => l.reduce((t, x) => t + (x.save || 0), 0), wait = sum(w.list.filter((x) => !wsSet(w.picks[x.k]))), going = sum(w.list.filter((x) => wsSet(w.picks[x.k]) && w.picks[x.k].yes)) + wsGoing(r, w);
  const more = r.hold ? '' : [going && `<b>${wsGbp(going)}</b> more is agreed and under way`, wait && `<b>${wsGbp(wait)}</b> is waiting for you to decide today`].filter(Boolean).join(', and ');
  return `${psHead(`${E(r.c.n)} · ${wsName()}`, "What we've saved you")}<div class="ws-saved"><div><b class="display ws-huge">£<span data-count="${all}">0</span></b><p class="ws-under">saved in the last 12 months, all of it confirmed by you</p>${more ? `<p class="ws-more">${upper(more)}.</p>` : ''}</div><div class="card ws-chart">${wsChart(d.saved, all)}</div></div>`;
}
// The last 12 months as steps: each one is a saving, on top of the ones before. Every step is labelled, so there's nothing hidden behind a hover
function wsChart(saved, all) {
  const W = 640, H = 330, L = 6, R = 16, T = 58, B = 34, x = (m) => L + ((W - L - R) * m) / 12, y = (v) => H - B - ((H - T - B) * v) / all, now = new Date(); let sum = 0, line = `M${x(0)} ${y(0)}`, says = '';
  const month = (back) => new Date(now.getFullYear(), now.getMonth() - back, 1).toLocaleDateString('en-GB', { month: 'short' });
  saved.forEach(([ago, what, v], i) => { sum += v; const at = x(11 - ago + .5), last = i === saved.length - 1, tx = last ? W - R : at + 4; line += `H${at.toFixed(1)}V${y(sum).toFixed(1)}`;
    says += `<g class="ws-say" style="--i:${i}"><text x="${tx}" y="${(y(sum) - 29).toFixed(1)}" text-anchor="${last ? 'end' : 'start'}" class="v">+${wsGbp(v)}</text><text x="${tx}" y="${(y(sum) - 12).toFixed(1)}" text-anchor="${last ? 'end' : 'start'}">${E(what)}</text></g>`; });
  line += `H${W - R}`;
  return `<svg viewBox="0 0 ${W} ${H}" role="img" aria-label="Savings confirmed in the last 12 months: ${saved.map((s) => `${E(s[1])} ${wsGbp(s[2])}`).join(', ')}"><defs><linearGradient id="wsfill" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="var(--green)" stop-opacity=".32"/><stop offset="1" stop-color="var(--green)" stop-opacity="0"/></linearGradient></defs>
    <path d="${line}V${y(0)}H${x(0)}Z" fill="url(#wsfill)" class="ws-area"/><line x1="${x(0)}" x2="${W - R}" y1="${y(0)}" y2="${y(0)}" class="ws-base"/><path d="${line}" pathLength="1" class="ws-line"/><circle cx="${W - R}" cy="${y(all)}" r="5.5" class="ws-tip"/>${says}
    ${[11, 8, 5, 2].map((back, i) => `<text x="${x(i * 3)}" y="${H - 10}" class="ax">${month(back)}</text>`).join('')}<text x="${W - R}" y="${H - 10}" text-anchor="end" class="ax">${month(0)}</text></svg>`;
}

/* ---------- 2. what's at risk, or why there are no licence numbers this month ---------- */
const wsRisk = (l) => `${psHead('What needs your attention', l.length === 1 ? 'One thing to look at' : `${['', '', 'Two', 'Three'][l.length]} things to look at`)}<div class="ws-cards n${l.length}">${l.map((f, i) => { const [word, k] = svFind(f), w = wsWords(f); return `<div class="card ws-card ${k}" style="--i:${i}"><span class="pill ${k}">${word}</span><h3 class="display">${E(f.what)}</h3><p>${E(w[0])}</p><div><small>What we suggest</small><b>${E(w[2])}</b></div></div>`; }).join('')}</div>`;
const wsTrust = (r) => `${psHead('Before we talk about licences', 'Numbers you can trust')}<div class="ws-trust"><b class="display ws-huge"><span data-count="${r.pct}">0</span>%</b><p class="ws-under">of your ${r.c.th.devices.toLocaleString('en-GB')} devices are reporting</p><div class="ws-need"><i style="width:${r.pct}%"></i><em style="left:${SV_SAFE}%"><span>${SV_SAFE}%</span></em></div>
    <p class="ws-more">We need ${SV_SAFE}% before your licence numbers are safe to plan with. That's <b>${wsNeed(r)} more devices</b>, so we've left the numbers out this month.</p></div>`;

/* ---------- 3. what's ending soon, and renewing smarter ---------- */
// Each agreement with what's been found for that vendor. off: what comes out of the yearly cost · add: licences they're short of, which need a price
const wsDeals = (r, d) => r.s.ends.slice().sort((a, b) => a[1] - b[1]).map(([name, days]) => { const mine = r.finds.filter((f) => !f.left && !f.done && wsVendor(f.what) === wsVendor(name)), cuts = mine.filter((f) => f.kind === 'save'); return { name, days, cost: d.cost[name], cuts, add: mine.filter((f) => f.kind === 'short'), off: cuts.reduce((t, f) => t + f.n, 0) }; });
function wsEnding(r, d, step) {
  const l = wsDeals(r, d), cost = l.reduce((t, x) => t + x.cost, 0), off = r.hold ? 0 : l.reduce((t, x) => t + x.off, 0), now = step ? cost - off : cost, count = (to, from) => `£<span data-count="${to}" data-from="${from}">${from.toLocaleString('en-GB')}</span>`;
  const seg = off ? `<div class="seg ps-seg">${['As it is today', 'Renewed smarter'].map((t, i) => `<button data-wsstep="${i}" class="${i === step ? 'on' : ''}" aria-pressed="${i === step}">${t}</button>`).join('')}</div>` : '';
  const card = (x, i) => `<div class="card ws-deal" style="--i:${i}"><header><b>${E(x.name)}</b><span class="pill ${x.days <= 60 ? 'a' : ''}">${plural(x.days, 'day')} left</span></header><small>Ends on ${svDay(svIso(svIn(x.days)))}</small>
      <p class="ws-cost"><b class="display">${step ? count(x.cost - x.off, x.cost) : count(x.cost, 0)}</b> a year</p><div class="ws-meter"><i class="${step && x.off ? 'cut' : ''}" style="--to:${((x.cost - x.off) / x.cost).toFixed(4)}"></i></div>
      ${r.hold ? '' : `<ul class="${step ? '' : 'wait'}">${x.cuts.map((f) => `<li><b class="off">−${wsGbp(f.n)}</b>${E(f.what)}</li>`).join('')}${x.add.map((f) => `<li><b>+${f.n}</b>${E(f.what)} licences you're short of, priced separately</li>`).join('')}${x.cuts.length + x.add.length ? '' : '<li>Nothing to change</li>'}</ul>`}</div>`;
  return `${psHead(`${plural(l.length, 'agreement')} ending in the next ${SV_TELL} days`, "What's ending soon", seg)}
    <div class="ws-total"><b class="display">${step ? count(now, cost) : count(now, 0)}</b><span>a year in total${step && l.some((x) => x.add.length) ? ", before the licences you're short of" : ''}</span>${step ? `<span class="pill g">${wsGbp(off)} less a year</span>` : ''}</div><div class="ws-deals n${l.length}">${l.map(card).join('')}</div>`;
}

/* ---------- 4. decisions, one at a time ---------- */
const wsPick = (on, k, v, l) => `<button class="ws-chip" data-wspick="${k}" data-v="${E(v)}" aria-pressed="${on}">${E(l)}</button>`;
const wsDateBox = (k, v) => `<input class="ws-in" type="date" data-wsin="${k}" min="${svIso()}" aria-label="Another date" value="${E(v)}">`;
function wsDecide(r, d, w, s) {
  const x = w.list[s], p = w.picks[x.k], who = [...d.people, r.who], by = wsBy();
  return `${psHead(`Decision ${s + 1} of ${w.list.length}`, E(x.ask))}<p class="ws-why"><span class="pill ${E(x.tag[1])}">${E(x.tag[0])}</span>${E(x.why)}</p>
    <div class="ws-ans"><button data-wsans="1" class="yes" aria-pressed="${!!(p && p.yes)}">Yes, let's do it</button><button data-wsans="" aria-pressed="${!!(p && !p.yes)}">No, leave it</button></div>
    <div class="ws-then">${!p ? '' : p.yes ? `<div class="card ws-plan"><div><h3>Who will do it?</h3><div class="ws-chips">${who.map((v) => wsPick(p.who === v, 'who', v, v === r.who ? `${v}, Softcat` : v)).join('')}<input class="ws-in" data-wsin="who" placeholder="Someone else" aria-label="Someone else" maxlength="60" value="${who.includes(p.who) ? '' : E(p.who)}"></div></div>
        <div><h3>By when?</h3><div class="ws-chips">${by.map((v) => wsPick(p.when === v, 'when', v, svDay(v))).join('')}${wsDateBox('when', by.includes(p.when) ? '' : p.when)}</div></div></div>`
      : `<p class="ws-note">We'll write down that you decided to leave it, so it doesn't come back every month.</p>`}</div>`;
}
function wsNext(w) { const l = wsMeet(); return `${psHead('Last one', 'When shall we meet next?')}<div class="ws-ans three">${l.map((v) => `<button data-wsnext="${v}" aria-pressed="${w.next === v}">${wsDay(v)}</button>`).join('')}</div><p class="ws-other">Or another day ${wsDateBox('next', l.includes(w.next) ? '' : w.next)}</p>`; }

/* ---------- 5. what we agreed ---------- */
const wsSay = (w, x) => { const p = w.picks[x.k]; return !p ? ['open', 'Still to decide'] : !p.yes ? ['no', 'You decided to leave it'] : wsSet(p) ? ['yes', `${p.who}, by ${svDay(p.when)}`] : ['open', p.who ? `Yes, with ${p.who}. Still needs a date` : p.when ? `Yes, by ${svDay(p.when)}. Still needs a name` : 'Yes. Still needs a name and a date']; };
function wsAgreed(r, w) {
  const all = wsGoing(r, w) + w.list.filter((x) => x.save && wsSet(w.picks[x.k]) && w.picks[x.k].yes).reduce((t, x) => t + x.save, 0);
  return `${psHead(`${E(r.c.n)} · ${wsName()}`, 'What we agreed')}<div class="card ps-list ws-agreed"><ol>${w.list.map((x, i) => { const [k, say] = wsSay(w, x); return `<li style="--i:${i}" class="${k}"><span class="ws-mark">${k === 'yes' ? '✓' : k === 'no' ? '–' : '?'}</span><div><b>${E(x.doing)}</b><small>${E(say)}</small></div>${x.save ? `<span class="pill g">${wsGbp(x.save)}</span>` : ''}</li>`; }).join('')}
      <li style="--i:${w.list.length}" class="${w.next ? 'yes' : 'open'}"><span class="ws-mark">${w.next ? '✓' : '?'}</span><div><b>Next workshop</b><small>${w.next ? wsDay(w.next) : 'Still to decide'}</small></div></li></ol></div>
    <div class="ws-sum">${all && !r.hold ? `<p><b>${wsGbp(all)}</b> of savings now has an owner and a date.</p>` : '<span></span>'}<button class="btn q" data-wscopy="${E(r.c.n)}">Copy the notes</button></div>`;
}
// The notes as plain text, to paste into an email. Nothing is sent from here
function wsNotes(n) {
  const w = WS.open ? WS.w : wsState(n), on = svKept(n).did.call || svIso(); return [`${n}: ${wsName()}, ${svDay(on)} ${on.slice(0, 4)}`, '', 'What we agreed', ...(w.list || []).map((x) => `- ${x.doing}: ${wsSay(w, x)[1]}`), '', `Next workshop: ${w.next ? wsDay(w.next) : 'still to decide'}`].join('\n');
}

/* ============================================================ OPENING, MOVING AND FINISHING */
// focus: what to put the cursor back on, when the screen is drawn again because of something they pressed
function wsDraw(dir = 1, focus) {
  const box = document.getElementById('wsstage'), s = WS.deck[WS.i], w = WS.w, last = WS.i === WS.deck.length - 1; if (!box) return;
  box.innerHTML = `<div class="ps ${dir ? '' : 'still'}" style="--dir:${dir}">${s.html(WS.step)}</div>`; if (dir) box.scrollTop = 0; prCount(box); if (!w.held) Object.assign(w, { i: WS.i, step: WS.step });
  const el = document.getElementById('workshop'); el.dataset.mood = s.mood; el.querySelectorAll('[data-wsgo]').forEach((b) => { const on = +b.dataset.wsgo === WS.i; b.classList.toggle('on', on); b.setAttribute('aria-current', on ? 'step' : 'false'); });
  el.querySelector('[data-wsback]').disabled = !WS.i && !WS.step; el.querySelector('[data-wsfwd]').textContent = !last ? 'Next' : w.held ? 'Close' : 'Finish the workshop';
  if (w.held) box.querySelectorAll('.ws-ans button, .ws-plan button, input').forEach((b) => { b.disabled = true; }); if (focus) box.querySelector(focus)?.focus({ preventScroll: true });
}
function wsFwd() { const s = WS.deck[WS.i]; if (WS.step < s.steps - 1) { WS.step++; wsDraw(s.k === 'ending' ? 0 : 1); } else if (WS.i < WS.deck.length - 1) { WS.i++; WS.step = 0; wsDraw(1); } }
function wsBack() { if (WS.step > 0) { WS.step--; wsDraw(WS.deck[WS.i].k === 'ending' ? 0 : -1); } else if (WS.i > 0) { WS.i--; WS.step = WS.deck[WS.i].steps - 1; wsDraw(-1); } }
const wsFull = (el) => { if (el.requestFullscreen && !document.fullscreenElement) el.requestFullscreen().then(() => { WS.full = true; }).catch(() => {}); };
function openWorkshop(n) {
  const c = find(n); if (WS.open || !c || !wsHas(c)) return; const w = wsState(n); if (!w.held && !svCan()) return;
  // Their place, unless there's less to show than there was when they left
  const deck = wsDeck(c, w), i = w.held ? deck.length - 1 : Math.min(w.i || 0, deck.length - 1), step = w.held ? 0 : Math.min(w.step || 0, deck[i].steps - 1); Object.assign(WS, { open: true, n, c, w, deck, i, step, full: false, cover: '', bye: false });
  const el = document.createElement('div'); el.id = 'workshop'; el.className = 'pr ws'; el.setAttribute('role', 'dialog'); el.setAttribute('aria-modal', 'true'); el.setAttribute('aria-label', `${n}: ${wsName()}`);
  el.innerHTML = `<div class="ws-light" aria-hidden="true"><i class="g"></i><i class="a"></i><i class="p"></i></div><header class="pr-top">${wm()}<span class="pr-t">${E(n)}<small>${wsName()} · sample numbers</small></span><button class="btn q sm pr-x" data-wsclose="1" aria-label="Leave the workshop">${ic('x')}</button></header>
    <main class="pr-stage" id="wsstage" aria-live="polite"></main>
    <footer class="pr-foot"><nav class="seg" aria-label="Parts of the workshop">${deck.map((s, x) => `<button data-wsgo="${x}">${s.t}</button>`).join('')}</nav><span class="pr-hint">${WS_HINT}</span><button class="btn q" data-wsback="1">Back</button><button class="btn" data-wsfwd="1">Next</button></footer>`;
  document.body.appendChild(el); document.body.classList.add('pr-open'); root.inert = true;   // inert: nothing on the page behind can be reached with the keyboard
  wsFull(el); wsDraw(); el.querySelector('[data-wsfwd]').focus();
}
function closeWorkshop() {
  if (!WS.open) return; const { n, bye } = WS; Object.assign(WS, { open: false, bye: false }); document.getElementById('workshop')?.remove(); document.body.classList.remove('pr-open'); root.inert = false; if (document.fullscreenElement && document.exitFullscreen) document.exitFullscreen().catch(() => {});
  WS.full = false; const b = document.querySelector('.cl-top [data-ws]'), c = find(n); if (b && c && S.cust === n) { b.outerHTML = wsBtn(c); document.querySelector('.cl-top [data-ws]')?.focus({ preventScroll: true }); }
  if (bye) wsReveal(n);
}
// Signing out: the next person starts with nothing of theirs. Used by leave() in sign-in.js
function wsForget() { WS.bye = false; closeWorkshop(); Object.keys(WSNOW).forEach((k) => delete WSNOW[k]); }

/* ---------- the cover ----------
   THE RULE (Rob, 22 Dec 2026): the customer never sees the service score. The analyst's page behind has it, so nothing goes straight back there.
   Every way out (finishing, the cross, Esc, coming out of full screen) shows this first, and only its Close button takes it away */
const WS_HINT = '← → to move · Esc leaves and keeps your place';
function wsCover(title, text, back) {
  document.activeElement?.blur(); const el = document.getElementById('workshop'), fwd = el.querySelector('[data-wsfwd]'), bk = el.querySelector('[data-wsback]'); WS.cover = back ? 'left' : 'done';
  el.classList.add('bye'); el.classList.toggle('hold', !!back); el.dataset.mood = back ? 'p' : 'g'; el.querySelector('.pr-hint').textContent = 'Stop sharing your screen before you close this'; bk.disabled = false; bk.textContent = back ? 'Close' : 'Back'; fwd.textContent = back || 'Close';
  document.getElementById('wsstage').innerHTML = `<div class="ps ws-bye"><h2 class="display">${title}</h2><p>${text}</p></div>`; fwd.focus({ preventScroll: true });
}
const wsSee = (w) => (w.next ? `See you on ${wsDay(w.next)}.` : "We'll be in touch to set the next date.");
function wsLeave() {
  const { n, w } = WS; if (WS.cover) return; if (w.held) { wsCover('Thank you', wsSee(w), 'Go back'); return; } wsCover('Paused', "We'll pick up where we left off.", 'Carry on');
  // Anything they've decided is kept for whoever carries on. Just having looked isn't worth saving
  if (Object.keys(w.picks).length || w.next) { const now = copy(w); wsKeep(n, (v) => { if (!v.ws || !v.ws.held) v.ws = now; }, `${n}: your place in the workshop is saved`); }
}
function wsResume() { const el = document.getElementById('workshop'); WS.cover = ''; el.classList.remove('bye', 'hold'); el.querySelector('.pr-hint').textContent = WS_HINT; el.querySelector('[data-wsback]').textContent = 'Back'; wsFull(el); wsDraw(0); }

/* ---------- finishing ---------- */
// change: what to do to the saved copy. If somebody else saved something about this customer during the call, it's done again on top of theirs, so nobody's work is lost
async function wsKeep(n, change, said) {
  for (let i = 0; i < 2; i++) { const v = svKept(n); change(v); SVKEPT[n] = v; keep('service', n, v); if (await saved(said, false)) return true; await sync(); }
  const had = (SAVED.service || {})[n]; if (had) SVKEPT[n] = copy(had); else delete SVKEPT[n]; return false;   // back to what's really saved
}
// The workshop is ticked off, and each decision gets its owner and date. The customer is still watching, so a thank-you comes first and the page with the score on it stays hidden until they close this
async function wsFinish() {
  const { n, c, w } = WS, today = svIso(), done = { ...copy(w), held: true };
  const change = (v) => {
    done.was = svRead(c, v).score;   // read here, so anything somebody else did during the call isn't counted as the workshop's
    w.list.forEach((x) => { const p = w.picks[x.k]; if (!wsSet(p) || !x.k.startsWith('find|')) return; v.own[x.k.slice(5)] = p.yes ? { who: p.who, by: p.when } : { left: today }; });
    v.did.call = today; v.next = w.next; v.ws = done; done.now = svRead(c, v).score;
  };
  WS.bye = true; wsCover('Thank you', wsSee(w)); const ok = await wsKeep(n, change, `${n}'s workshop is saved`);
  if (ok) { delete WSNOW[wsKey(n)]; return; }
  // Not saved, so it's still here to carry on with. Refreshing would lose it, and that's what ORBIT usually says to do when it can't be reached. If they've signed out since, there's nothing to say
  WS.bye = false; if (!S.in) return; toast(`Not saved yet. What ${n} decided is still on this screen, so don't refresh. Carry on with the workshop, then finish it again.`); if (!WS.open) quietDraw();
}
// The analyst's page comes back, and the score moves while they watch
function wsReveal(n) {
  const c = find(n), w = c && svKept(n).ws, here = () => S.cust === n && document.getElementById('svpanel') && document.querySelector('.sv-page .cl-tabs'); if (!w || !w.held || !here()) return; svDraw();
  setTimeout(() => { const tabs = here(); if (!tabs) return; svMoved(c, w.was); const told = document.querySelector('#svpanel .cl-told'); if (told) told.textContent = '';
    if (document.querySelector('.ws-done')) return; tabs.insertAdjacentHTML('beforebegin', wsDone(c)); if (!calm()) document.querySelector('.ws-done').animate([{ opacity: 0, transform: 'translateY(-8px)' }, { opacity: 1, transform: 'none' }], { duration: 420, easing: EASE }); }, calm() ? 0 : 320);
}
// The card on the customer's page afterwards. The score is here because only Softcat sees this page
function wsDone(c) {
  const w = svKept(c.n).ws; if (!w || !w.held) return ''; const yes = w.list.filter((x) => wsSet(w.picks[x.k])).length, left = w.list.length - yes;
  const says = [yes && `${plural(yes, 'decision')} saved`, left && `${left} still to decide`].filter(Boolean);
  return `<div class="ws-done" role="status"><span class="ws-mark">✓</span><span><b>${svMonth()}'s workshop is done${w.now > w.was ? `, and the score went from ${w.was} to ${w.now}` : ''}.</b> ${says.length ? `${upper(andList(says))}.` : ''}${w.next ? ` The next one is on ${wsDay(w.next)}.` : ''}</span><button class="btn sm q" data-wscopy="${E(c.n)}">Copy the notes</button></div>`;
}

/* ---------- clicks, typing and keys ---------- */
function wsAnswer(change, focus) { const w = WS.w; if (w.held) return; change(w, WS.deck[WS.i].k === 'decide' && w.list[WS.step]); wsDraw(0, focus); }
document.addEventListener('click', (e) => {
  const t = e.target, on = (k) => t.closest(`[data-${k}]`), start = on('ws'), copied = on('wscopy');
  if (start) { openWorkshop(start.dataset.ws); return; }
  if (copied) { const say = (words) => { copied.textContent = words; setTimeout(() => { if (copied.isConnected) copied.textContent = 'Copy the notes'; }, 1800); }; Promise.resolve().then(() => navigator.clipboard.writeText(wsNotes(copied.dataset.wscopy))).then(() => say('Copied'), () => say("Couldn't copy")); return; }
  if (!WS.open || !t.closest('#workshop')) return;
  const jump = on('wsgo'), step = on('wsstep'), ans = on('wsans'), pick = on('wspick'), next = on('wsnext');
  if (jump) { const to = +jump.dataset.wsgo, dir = to >= WS.i ? 1 : -1; WS.i = to; WS.step = 0; wsDraw(dir); }
  else if (step) { WS.step = +step.dataset.wsstep; wsDraw(0, `[data-wsstep="${WS.step}"]`); }
  else if (ans) { const yes = !!ans.dataset.wsans; wsAnswer((w, x) => { const p = w.picks[x.k]; w.picks[x.k] = !yes ? { yes } : p && p.yes ? p : { yes, who: '', when: '' }; }, `[data-wsans="${ans.dataset.wsans}"]`); }
  else if (pick) wsAnswer((w, x) => { w.picks[x.k][pick.dataset.wspick] = pick.dataset.v; }, `[data-wspick="${pick.dataset.wspick}"][data-v="${CSS.escape(pick.dataset.v)}"]`);
  else if (next) wsAnswer((w) => { w.next = next.dataset.wsnext; }, `[data-wsnext="${next.dataset.wsnext}"]`);
  else if (on('wsback')) { if (WS.cover) closeWorkshop(); else wsBack(); }
  // detail over 1 is a double click: it mustn't finish and then close
  else if (on('wsfwd')) { if (WS.cover === 'left') wsResume(); else if (!WS.cover && WS.i < WS.deck.length - 1) wsFwd(); else if (e.detail > 1) return; else if (WS.cover) closeWorkshop(); else if (WS.w.held) wsLeave(); else wsFinish(); }
  else if (on('wsclose')) wsLeave();
});
// Somebody not on the list, or another date. The screen isn't drawn again here: this runs as they click the next thing, and drawing would lose that click
document.addEventListener('change', (e) => {
  const k = WS.open && e.target.dataset && e.target.dataset.wsin, w = k && WS.w; if (!k || w.held) return; const v = e.target.value.trim(), ok = k === 'who' || (v >= svIso() && v < svIso(svIn(730))) ? v : '';   // a date that's gone, or years away, is a slip
  if (k === 'next') w.next = ok; else w.picks[w.list[WS.step].k][k] = ok;
  document.querySelectorAll(`#wsstage [data-wspick="${k}"], #wsstage [data-ws${k}]`).forEach((b) => b.setAttribute('aria-pressed', (b.dataset.v || b.dataset.wsnext) === ok));
});
// While it's open the workshop has the keyboard to itself. Typing in a box is left alone
document.addEventListener('keydown', (e) => {
  if (!WS.open) return; e.stopImmediatePropagation(); const k = e.key; if (e.target.matches?.('input') && k !== 'Escape') { if (k === 'Enter') e.target.blur(); return; }
  if (WS.cover) { if (k === 'Escape') e.preventDefault(); return; }
  if (k === 'ArrowRight' || k === 'PageDown') wsFwd(); else if (k === 'ArrowLeft' || k === 'PageUp') wsBack(); else if (k === 'Escape') wsLeave(); else return; e.preventDefault();
}, true);
document.addEventListener('fullscreenchange', () => { if (!document.fullscreenElement && WS.full && WS.open) { WS.full = false; wsLeave(); } });
