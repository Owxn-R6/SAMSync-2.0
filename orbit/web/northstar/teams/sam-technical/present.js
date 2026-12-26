// SAM Technical: Present, full-screen slides for the stand-up, started from the Technical health card (book-health.js).
/* 15 Dec 2026: brought over from the old ORBIT, redesigned in ORBIT's new look. Four slides:
   Today (the book's score and who changed band), Most improved (this week, then this month), ServiceNow cases (this month, then this week)
   One fix, many customers, Agents by operating system, and Engagement (today, then the renewal radar). → or a click moves on, ← goes back, A hides names (Customer A, B, C), Esc leaves.
   26 Dec 2026: the new look. ORBIT's moving light is behind every slide, with Back and Next at the bottom, as on Team Day. A customer's slides follow the mock-up: their name, one thing at a time, nothing else. */

// deck: the slides being shown, the team's (PR_SLIDES), one customer's (present-customer.js) or Team Day's (team-day.js). day: true for Team Day, where only its own buttons and the keys change the slide
// who: the customer whose slides they are, or ''
const PR = { deck: [], day: false, who: '', open: false, i: 0, step: 0, anon: false, full: false, back: null };
// Each slide: k (its look), t (its name in the footer), steps (→ goes through these first), html(step)
const PR_SLIDES = [
  { k: 'today', t: 'Today', steps: 1, html: () => psToday() },
  { k: 'up', t: 'Most improved', steps: 2, html: (s) => psImproved(s) },
  { k: 'cases', t: 'ServiceNow cases', steps: 2, html: (s) => psCases(s) },
  { k: 'fix', t: 'One fix, many customers', steps: 1, html: () => psFix() },
  { k: 'agents', t: 'Agents', steps: 1, html: () => psAgents() },
  { k: 'eng', t: 'Engagement', steps: 2, html: (s) => psEng(s) }];

// A customer's name, or Customer A, B ... AA when names are hidden. Letters follow the names in A to Z order, so a customer keeps its letter
function prWho(n) {
  if (!PR.anon) return E(n);
  // Everyone Present can show: the scored customers, and the ones on the Engagement slide
  let k = [...new Set((TH ? TH.customers : []).map((x) => x.name).concat(CUST.map((c) => c.n)))].sort((a, b) => a.localeCompare(b)).indexOf(n) + 1, s = '';
  if (k < 1) return 'A customer';
  while (k > 0) { k--; s = String.fromCharCode(65 + (k % 26)) + s; k = Math.floor(k / 26); }
  return 'Customer ' + s;
}
// When this week (Monday) or this month (the 1st) began, here
const prStart = (month) => { const n = new Date(); return month ? new Date(n.getFullYear(), n.getMonth(), 1) : new Date(n.getFullYear(), n.getMonth(), n.getDate() - ((n.getDay() + 6) % 7)); };
const prSince = (month) => 'Since ' + prStart(month).toLocaleDateString('en-GB', month ? { day: 'numeric', month: 'long' } : { weekday: 'long', day: 'numeric', month: 'long' });
// ServiceNow writes times in UTC without the T and Z
const prTime = (s) => (s ? new Date(s.replace(' ', 'T') + 'Z') : null);
// Everything here uses ORBIT's own look (15 Dec 2026: "stick to the new orbit theming for everything"): eyebrow, display, card, seg, pill and btn
const psHead = (eyebrow, title, extra = '') => `<header class="ps-h"><div class="eyebrow tc">${eyebrow}</div><h2 class="display">${title}</h2>${extra}</header>`;
// This week / This month, for the slides with two steps. step is which one is showing
const psSeg = (labels, step) => `<div class="seg ps-seg">${labels.map((l, i) => `<button data-prstep="${i}" class="${i === step ? 'on' : ''}">${l}</button>`).join('')}</div>`;
const pill = (v) => `<span class="pill ${healthLvl(v)} sc">${v}</span>`;

// 1. Today: the book's average as a ring, the three bands with their change since Monday, and who moved band
function psToday() {
  const b = bookSums(), v = b.avg || 0, r = 88, len = 2 * Math.PI * r;
  // Each band's count against Monday, from the customers who moved
  const chg = { red: 0, amber: 0, green: 0 }, name = { r: 'red', a: 'amber', g: 'green' };
  b.all.forEach((x) => { if (bandMove(x)) { chg[name[healthLvl(x.past.week)]]--; chg[x.band]++; } });
  const tile = ([k, l, d]) => { const c = chg[k], good = k === 'green' ? c > 0 : k === 'red' ? c < 0 : null;
    return `<div class="card ps-band ${d}"><b class="display" data-count="${b[k]}">0</b><span>${l}</span><small class="${c ? (good ? 'good' : good === false ? 'bad' : '') : ''}">${b.week == null ? 'No week to compare yet' : c ? `${c > 0 ? '+' : '−'}${Math.abs(c)} since Monday` : 'Same as Monday'}</small></div>`; };
  const who = (list) => (list.length ? list.map((x) => `<span class="ps-mover">${prWho(x.name)}${pill(x.past.week)}<i>→</i>${pill(x.score)}</span>`).join('') : '');
  return `${psHead(new Date().toLocaleDateString('en-GB', { weekday: 'long', day: 'numeric', month: 'long' }), 'Technical health today')}
    <div class="ps-grid">
      <div class="ps-gauge"><svg class="ps-ring" viewBox="0 0 200 200" aria-hidden="true"><circle cx="100" cy="100" r="${r}" class="trk"/>${arc(100, r, healthLvl(v), v, 'val', `style="--len:${len};--to:${len * (1 - v / 100)};--rc:${col(healthLvl(v))}"`)}</svg>
        <div><b class="display" data-count="${v}">0</b><span>average across ${plural(b.all.length, 'customer')}</span>${deltaChip(b.week)}</div></div>
      <div><div class="ps-bands">${TBANDS.map(tile).join('')}</div>
        <div class="ps-movers"><div class="card"><h4><span class="up">▲</span> Moved up a band</h4>${who(b.up) || '<p class="ps-none">Nobody this week</p>'}</div><div class="card"><h4><span class="down">▼</span> Moved down a band</h4>${who(b.down) || '<p class="ps-none">Nobody this week</p>'}</div></div></div>
    </div>`;
}

// 2. Most improved, and who slipped: step 0 since Monday, step 1 since the 1st
function psImproved(step) {
  const month = step === 1, d = month ? sinceMonth : sinceWeek, was = (x) => (month ? x.past.month : x.past.week), rows = TH.customers.filter((x) => d(x) != null);
  const up = rows.filter((x) => d(x) > 0).sort((a, b) => d(b) - d(a)).slice(0, 5), down = rows.filter((x) => d(x) < 0).sort((a, b) => d(a) - d(b)).slice(0, 5);
  const max = Math.max(1, ...up.concat(down).map((x) => Math.abs(d(x))));
  const row = (x, i) => `<li style="--i:${i}"><span class="ps-rank">${i + 1}</span><b>${prWho(x.name)}</b><span class="ps-from">${pill(was(x))}<i>→</i>${pill(x.score)}</span><span class="ps-amt ${d(x) > 0 ? 'up' : 'down'}"><i class="fill ${d(x) > 0 ? 'g' : 'r'}" style="--w:${Math.abs(d(x)) / max}"></i><b>${d(x) > 0 ? '+' : '−'}${Math.abs(d(x))}</b></span></li>`;
  const list = (h, l, cls, none) => `<div class="card ps-col ${cls}"><h3>${h}</h3>${l.length ? `<ol>${l.map(row).join('')}</ol>` : `<p class="ps-none">${none}</p>`}</div>`;
  const when = month ? 'this month' : 'this week';
  return `${psHead('Technical health', 'Most improved', psSeg(['This week', 'This month'], step) + `<span class="ps-since">${prSince(month)}${rows.length ? '' : ' · ORBIT starts comparing once it has scores from before then'}</span>`)}
    <div class="ps-two">${list('Went up', up, 'up', `No scores went up ${when}.`)}${list('Slipped', down, 'down', `No scores went down ${when}.`)}</div>`;
}

// 3. SAM Technical's ServiceNow cases: step 0 this month, step 1 this week. Closed means closed, resolved or cancelled
const CASE_DONE = /^(closed|resolved|cancel)/i;
function psCases(step) {
  const month = step === 0, since = prStart(month);
  const all = snCases();
  const open = all.filter((c) => !CASE_DONE.test(c.state || '')), opened = all.filter((c) => prTime(c.openedAt) >= since), closed = all.filter((c) => CASE_DONE.test(c.state || '') && prTime(c.updatedAt) >= since);
  const p1 = open.filter((c) => /^1/.test(c.priority || '')).length, oldest = open.slice().sort((a, b) => String(a.openedAt).localeCompare(String(b.openedAt))).slice(0, 5);
  // With names hidden, a case's title can still give the customer away (Extender names), so it shows the kind of problem instead
  const title = (c) => (PR.anon ? E(c.issue ? fixGroup(c.issue).label : 'Case') : E(c.title || ''));
  const stat = (v, l, s, cls = '') => `<div class="card ps-stat ${cls}"><b class="display" data-count="${v}">0</b><span>${l}</span><small>${s}</small></div>`;
  return `${psHead('SAM Technical', 'ServiceNow cases', psSeg(['This month', 'This week'], step) + `<span class="ps-since">${prSince(month)}</span>`)}
    <div class="ps-stats">${stat(opened.length, 'Opened', month ? 'this month' : 'this week')}${stat(closed.length, 'Closed', month ? 'this month' : 'this week', 'g')}${stat(open.length, 'Open now', p1 ? `${p1} critical` : 'none critical', p1 ? 'r' : '')}</div>
    <div class="card ps-list ps-cases"><h3>Waiting longest</h3>${oldest.length ? `<ol>${oldest.map((c, i) => `<li style="--i:${i}"><span class="ps-num">${E(c.number || '')}</span><b>${prWho(c.cust)}</b><span class="ps-ttl">${title(c)}</span><span class="ps-age">${ago(c.openedAt)}</span></li>`).join('')}</ol>` : '<p class="ps-none">No open cases.</p>'}</div>`;
}

// 4. One fix, many customers: problems shared by more than one customer, worst spread first, plus agents losing support.
// A problem's key from TechHealth.cs ("connector|Microsoft 365") grouped so the same kind of problem counts once per customer
function fixGroup(key, title) {
  const [k, rest = ''] = String(key || '').split('|');
  if (k === 'coverage') return { id: 'coverage', label: 'Below their check-in target' };
  if (k === 'arriving') return { id: 'arriving', label: 'No new inventory arriving' };
  if (k === 'extender-release') return { id: k, label: 'Snow Extenders on an older release' };
  if (k === 'extender') return { id: k, label: 'Snow Extenders stopped or warning' };
  if (k === 'connector') return { id: key, label: `${rest} connector failing or late` };
  if (k === 'agents') return rest === 'older' ? { id: key, label: 'Snow agents behind the current version' } : { id: key, label: `Snow agent ${rest} at end of support` };
  return { id: key || title, label: title || key };
}
function psFix() {
  const g = new Map();
  TH.customers.forEach((x) => (x.fixes || []).filter((f) => f.level !== 'info').forEach((f) => {
    const k = fixGroup(f.key, f.title), e = g.get(k.id) || { ...k, who: new Set(), pts: 0 }; e.who.add(x.name); e.pts += f.points || 0; g.set(k.id, e); }));
  const shared = [...g.values()].filter((e) => e.who.size > 1).sort((a, b) => b.who.size - a.who.size || b.pts - a.pts).slice(0, 5);
  const eos = TH.customers.map((x) => ({ x, n: ((x.agentSupport || {}).ending || 0) + ((x.agentSupport || {}).unsupported || 0) })).filter((o) => o.n);
  const devices = eos.reduce((s, o) => s + o.n, 0);
  const names = (set) => { const l = [...set]; return l.slice(0, 4).map(prWho).join(' · ') + (l.length > 4 ? ` +${l.length - 4} more` : ''); };
  return `${psHead('Where one fix goes furthest', 'One fix, many customers')}
    <div class="card ps-list ps-fixes"><h3>Shared problems</h3>${shared.length ? `<ol>${shared.map((e, i) => `<li style="--i:${i}"><b class="ps-big display" data-count="${e.who.size}">0</b><div><b>${E(e.label)}</b><span class="ps-who">${names(e.who)}</span></div><small>${e.pts} score points</small></li>`).join('')}</ol>` : '<p class="ps-none">No problem affects more than one customer right now.</p>'}</div>
    ${devices ? `<div class="card ps-eos"><b class="display" data-count="${devices}">0</b><div><span>devices on Snow agents at or past end of support</span><small>across ${eos.length} customer${eos.length === 1 ? '' : 's'}</small></div></div>` : ''}`;
}

// 5. Agents: every customer's devices together, a line for each operating system, the ones with most to upgrade first. The words and colours are the ones on a customer's page (health-parts.js)
function prSystems(list) {
  const by = new Map(); let who = 0;
  list.filter((x) => (x.agentSystems || []).length).forEach((x) => { who++; hpAgents(x).l.forEach((s) => { const e = by.get(s.name) || { name: s.name, best: s.best, n: 0, move: 0, d: {} }; e.n += s.n; e.move += s.move; s.vs.forEach((v) => { e.d[v.k] = (e.d[v.k] || 0) + v.d; }); by.set(s.name, e); }); });
  const l = [...by.values()].sort((a, b) => b.move - a.move || b.n - a.n || a.name.localeCompare(b.name));
  return { who, l, n: l.reduce((s, e) => s + e.n, 0), move: l.reduce((s, e) => s + e.move, 0) };
}
function psAgents() {
  const a = prSystems(TH.customers), num = (v) => v.toLocaleString('en-GB'), show = a.l.slice(0, 6), rest = a.l.length - show.length;
  if (!a.l.length) return `${psHead('Snow agents', 'Agents by operating system')}<div class="card ps-list"><p class="ps-none">ORBIT hasn't read which operating systems the devices are on yet.</p></div>`;
  return `${psHead('Snow agents', 'Agents by operating system', `<span class="ps-since">${a.move ? `${num(a.move)} of ${num(a.n)} devices to upgrade` : `All ${num(a.n)} devices are where they should be`}, across ${plural(a.who, 'customer')}</span>`)}
    <div class="card ps-list ps-agents"><ol>${show.map((e, i) => `<li style="--i:${i}"><div><b>${E(e.name)}</b>${e.best ? `<small>Newest it can run: ${E(e.best)}</small>` : ''}</div>${hpSplit(HP_KEY.map(([k]) => [k, e.d[k] || 0]).filter((v) => v[1]))}<span class="${e.move ? 'a' : 'g'}">${e.move ? `${num(e.move)} to upgrade` : 'All good'}</span></li>`).join('')}</ol>
      <p class="ps-key">${HP_KEY.map(([k, t]) => `<span><i class="k-${k}"></i>${t}</span>`).join('')}${rest ? `<em>${plural(rest, 'more system')} with less to do</em>` : ''}</p></div>`;
}

// 6. Engagement (eng-view.js): step 0 the platform's engagement today, step 1 the renewal radar, full size.
// The platform is the one picked on SAM Technical's Engagement page, or Snow Atlas
const prEngPlat = () => { const T = TEAMS.find((t) => t.k === 'tech'); return T && T.eng.includes(S.ep) && ENG_HOW[S.ep] ? S.ep : 'Snow Atlas'; };
function psEng(step) {
  const p = prEngPlat(), b = engSums(engRows(p)), v = b.avg || 0, r = 88, len = 2 * Math.PI * r;
  const head = psHead(`${E(p)} engagement`, step ? 'Renewal radar' : 'Engagement today', psSeg(['Today', 'Renewal radar'], step));
  if (step) return `${head}${engRadar(b.rows, prWho, true)}`;
  const chg = { r: 0, a: 0, g: 0 }; b.rows.forEach((x) => { if (engMove(x)) { chg[healthLvl(x.past.week)]--; chg[x.g.band]++; } });
  const tile = (k, i) => { const c = chg[k], good = k === 'g' ? c > 0 : k === 'r' ? c < 0 : null;
    return `<div class="card ps-band ${k}"><b class="display" data-count="${b[k]}">0</b><span>${ENG_WORDS[i]}</span><small class="${c ? (good ? 'good' : good === false ? 'bad' : '') : ''}">${c ? `${c > 0 ? '+' : '−'}${Math.abs(c)} since Monday` : 'Same as Monday'}</small></div>`; };
  const risk = b.risk.slice().sort((x, y) => x.c.ren - y.c.ren);
  return `${head}
    <div class="ps-grid">
      <div class="ps-gauge"><svg class="ps-ring" viewBox="0 0 200 200" aria-hidden="true"><circle cx="100" cy="100" r="${r}" class="trk"/>${arc(100, r, healthLvl(v), v, 'val', `style="--len:${len};--to:${len * (1 - v / 100)};--rc:${col(healthLvl(v))}"`)}</svg>
        <div><b class="display" data-count="${v}">0</b><span>average across ${plural(b.rows.length, 'customer')}</span>${deltaChip(b.week)}</div></div>
      <div><div class="ps-bands">${RBANDS.map(tile).join('')}</div>
        <div class="card ps-eos ps-risk"><b class="display" data-count="${risk.length}">0</b><div><span>${risk.length === 1 ? 'renewal' : 'renewals'} ${engRiskWord(b)}: renewing in 90 days, not yet engaged</span>
          ${risk.length ? `<div class="ps-riskwho">${risk.slice(0, 5).map((x) => `<span class="ps-mover">${prWho(x.c.n)}${pill(x.g.score)}<i>${plural(x.c.ren, 'day')}</i></span>`).join('')}</div>` : '<small>Nobody right now</small>'}</div></div></div>
    </div>`;
}

// Numbers count up when a slide appears (not for people who asked for less motion)
function prCount(root) {
  const still = matchMedia('(prefers-reduced-motion: reduce)').matches;
  root.querySelectorAll('[data-count]').forEach((el) => {
    const to = Number(el.dataset.count) || 0, from = Number(el.dataset.from) || 0; if (still || !to) { el.textContent = to.toLocaleString('en-GB'); return; }
    const t0 = performance.now(), f = (now) => { const k = Math.min(1, (now - t0) / 1100); el.textContent = Math.round(from + (to - from) * (1 - Math.pow(1 - k, 4))).toLocaleString('en-GB'); if (k < 1 && el.isConnected) requestAnimationFrame(f); };
    requestAnimationFrame(f);
  });
}
function prDraw(dir = 1) {
  const st = document.getElementById('prstage'); if (!st) return;
  const s = PR.deck[PR.i];
  st.innerHTML = `<div class="ps ps-${s.k}" style="--dir:${dir}">${s.html(PR.step)}</div>`;
  document.querySelectorAll('[data-prgo]').forEach((b) => b.classList.toggle('on', +b.dataset.prgo === PR.i));
  document.getElementById('prn').textContent = `${PR.i + 1} / ${PR.deck.length}`;
  prCount(st); if (PR.day) tdDrawn(dir); else prDrawn(dir);
}
const prLast = () => PR.i === PR.deck.length - 1 && PR.step === PR.deck[PR.i].steps - 1;
// After every slide that isn't Team Day's: where they are, what the two buttons say, and the light. The buttons are never drawn again, so the keyboard stays where it was
function prDrawn(dir) {
  const w = document.getElementById('present'), back = w.querySelector('[data-prback]'), next = w.querySelector('[data-prnext]'), at = document.activeElement;
  w.querySelectorAll('.pr-nav button').forEach((b, i) => { b.classList.toggle('done', i < PR.i); if (i === PR.i) b.setAttribute('aria-current', 'step'); else b.removeAttribute('aria-current'); });
  back.disabled = !PR.i && !PR.step; next.textContent = prLast() ? 'Finish' : 'Next'; if (at === back && back.disabled) next.focus();
  if (PR.who) w.querySelector('.pr-who').innerHTML = prWho(PR.who);   // hiding names hides this one too
  tdLight(true); if (dir) { const r = (dir > 0 ? next : back).getBoundingClientRect(); lightRipple(r.left + r.width / 2, r.top); }
}
// The light behind these slides: the team's two colours, or ORBIT's own for a customer. CAREFUL: never a customer's health colour, because they'd see how they score
const prMood = () => { const T = teamOf('tech'); return PR.who ? { a: LIGHT.a, b: LIGHT.b, k: .4, sh: .5 + PR.i * .3, fr: LIGHT_SHAPES[0][1], mv: 1 } : { a: T.c, b: T.c2, k: .5, sh: .5 + PR.i * .3, fr: LIGHT_SHAPES[T.fl][1], mv: LIGHT_MOVES[T.sp][1] }; };
// The top and the bottom. A customer sees their own name, not ours, and a dot for each slide
const prTop = (who) => (who ? '<span class="pr-who"></span>' : `${wm()}<span class="pr-t">SAM Technical<small>Technical health and engagement${TH && TH.demo ? ' · sample data' : ''}</small></span>`);
const prFoot = (who) => { const nav = `<nav class="pr-nav ${who ? 'pr-dots' : 'td-steps'}" aria-label="Slides">${PR.deck.map((s, i) => `<button data-prgo="${i}" title="${E(s.t)}" aria-label="${E(s.t)}">${who ? '' : s.t}</button>`).join('')}</nav>`, back = '<button class="btn q pr-go" data-prback="1">Back</button>', next = '<button class="btn pr-go" data-prnext="1">Next</button>', n = `<span class="pr-n${who ? ' sr' : ''}" id="prn"></span>`; return who ? back + nav + n + next : nav + n + back + next; };
function prNext() { const s = PR.deck[PR.i]; if (PR.step < s.steps - 1) PR.step++; else if (PR.i < PR.deck.length - 1) { PR.i++; PR.step = 0; } else return; prDraw(1); }
function prPrev() { if (PR.step > 0) PR.step--; else if (PR.i > 0) { PR.i--; PR.step = PR.deck[PR.i].steps - 1; } else return; prDraw(-1); }
function prAnon() { PR.anon = !PR.anon; const b = document.querySelector('[data-pranon]'); if (b) b.setAttribute('aria-pressed', PR.anon); prDraw(0); }

// from: the slide to start on ('eng' from the Engagement page), or 'day' for Team Day. who: a customer's name, to show their own slides instead of the team's
function openPresent(from, who) {
  if (PR.open || (who ? !find(who) : !TH)) return;
  const day = from === 'day'; if (day) tdLoad();   // starts reading its numbers. The first slide shows while they're on their way
  PR.deck = day ? tdDeck() : who ? customerDeck(who) : PR_SLIDES;
  Object.assign(PR, { open: true, day, who: who || '', i: Math.max(0, PR.deck.findIndex((s) => s.k === from)), step: 0, back: document.activeElement });
  const w = document.createElement('div');
  w.id = 'present'; w.className = day ? 'pr td' : `pr px${who ? ' to' : ''}`; w.setAttribute('role', 'dialog'); w.setAttribute('aria-modal', 'true'); w.setAttribute('aria-label', who ? 'Present: ' + who : day ? 'Team Day: SAM Technical' : 'Present: SAM Technical');
  const T = TEAMS.find((t) => t.k === 'tech'); if (T) w.style.setProperty('--tc', T.c);
  w.innerHTML = `<header class="pr-top">${day ? `${tdDuo()}<span class="pr-t">SAM Technical<small>Team Day</small></span>${tdPeriod()}` : prTop(who)}
      <button class="btn q sm pr-anon" data-pranon="1" aria-pressed="${PR.anon}">Hide names<kbd>A</kbd></button>${who ? packBtn(find(who), 'btn q sm') : ''}<button class="btn q sm pr-x" data-prclose="1" aria-label="Leave Present">${ic('x')}</button></header>
    <main class="pr-stage" id="prstage" aria-live="polite"></main>
    <footer class="pr-foot">${day ? tdFoot() : prFoot(who)}</footer>`;
  document.body.appendChild(w); document.body.classList.add('pr-open');
  if (w.requestFullscreen) w.requestFullscreen().then(() => { PR.full = true; }).catch(() => {});
  prDraw(); if (day) w.tabIndex = -1; (day ? w : w.querySelector('[data-prnext]')).focus();   // Team Day moves on to its Next button once there's somewhere to go (tdDrawn)
}
function closePresent() {
  if (!PR.open) return; PR.open = false; tdLight(false);   // the light goes back behind ORBIT
  document.getElementById('present')?.remove(); document.body.classList.remove('pr-open');
  if (document.fullscreenElement && document.exitFullscreen) document.exitFullscreen().catch(() => {});
  PR.full = false; if (PR.back && PR.back.isConnected) PR.back.focus();
}

document.addEventListener('click', (e) => {
  const t = e.target;
  const pres = t.closest('[data-present]'); if (pres) { openPresent(pres.dataset.present, pres.dataset.c); return; }
  if (!PR.open || !t.closest('#present')) return;
  const go = t.closest('[data-prgo]'); if (go) { const to = +go.dataset.prgo; const dir = to >= PR.i ? 1 : -1; PR.i = to; PR.step = 0; prDraw(dir); return; }
  const st = t.closest('[data-prstep]'); if (st) { const to = +st.dataset.prstep; const dir = to >= PR.step ? 1 : -1; PR.step = to; prDraw(dir); return; }
  if (t.closest('[data-prback]')) { prPrev(); return; }
  if (t.closest('[data-prnext]')) { if (prLast()) closePresent(); else prNext(); return; }
  if (t.closest('[data-pranon]')) { prAnon(); return; }
  if (t.closest('[data-prclose]')) { closePresent(); return; }
  if (t.closest('#prstage') && !PR.day) prNext();
});
// While Present is open it has the keyboard to itself. Enter and Space still press a focused button
document.addEventListener('keydown', (e) => {
  if (!PR.open) return;
  const k = e.key; if ((k === 'Enter' || k === ' ') && e.target.closest && e.target.closest('button')) return;
  let used = true;
  if (k === 'ArrowRight' || k === 'ArrowDown' || k === ' ' || k === 'PageDown' || k === 'Enter') prNext();
  else if (k === 'ArrowLeft' || k === 'ArrowUp' || k === 'PageUp' || k === 'Backspace') prPrev();
  else if (k === 'a' || k === 'A') prAnon();
  else if (k === 'Home') { PR.i = 0; PR.step = 0; prDraw(-1); }
  else if (k === 'Escape') closePresent();
  else used = false;
  if (used) { e.preventDefault(); e.stopImmediatePropagation(); }
}, true);
// Leaving full screen (Esc does that first in most browsers) leaves Present too
document.addEventListener('fullscreenchange', () => { if (!document.fullscreenElement && PR.full && PR.open) { PR.full = false; closePresent(); } });
