// ORBIT new layout (3 Dec 2026): Home · Customers · Work · Present, with one page per customer.
// The only layout since 7 Dec 2026 (the old one's tiles, banner and panels were removed 10 Dec). It reads ORBIT's data and
// opens ORBIT's existing features; some of ORBIT's own pages and panels are moved into its pages (see HTABS).
(() => {
  'use strict';
  const $ = (id) => document.getElementById(id);
  const P = () => window.ORBIT_PREVIEW;
  if (!P()) { document.documentElement.classList.remove('nl-boot'); return; }
  const techFirst = P().loadTech().catch(() => { });   // start the scores alongside ORBIT's first data, not after it (10 Dec 2026)
  // Screenshots/testing: #nl turns it on, #shot skips the What's new pop-up
  if (/[#&]shot\b/.test(location.hash)) localStorage.setItem('orbit.whatsNewSeen', '2026-12-03-newlayout');
  localStorage.removeItem('orbit.newLayout');   // the old on/off switch's saved choice

  const ic = (d) => `<svg viewBox="0 0 24 24" aria-hidden="true">${d}</svg>`;
  const I = {
    search: ic('<circle cx="11" cy="11" r="7"/><path d="m20 20-3.5-3.5"/>'),
    back: ic('<path d="m15 18-6-6 6-6"/>'),
    down: ic('<path d="m6 9 6 6 6-6"/>'),
    report: ic('<path d="M4 4h16v16H4z"/><path d="M8 9h8M8 13h8M8 17h5"/>'),
    pack: ic('<path d="M6 2h9l5 5v15H6z"/><path d="M14 2v6h6M9 13h8M9 17h6"/>'),
    mail: ic('<path d="M4 6h16v12H4z"/><path d="m4 7 8 6 8-6"/>'),
    copy: ic('<rect x="9" y="9" width="11" height="11" rx="2"/><path d="M5 15V5a2 2 0 0 1 2-2h10"/>'),
    bulb: ic('<path d="M9 18h6M10 21h4"/><path d="M12 3a6 6 0 0 0-3.6 10.8c.7.5 1.1 1.3 1.1 2.2h5c0-.9.4-1.7 1.1-2.2A6 6 0 0 0 12 3z"/>'),
    chev: ic('<path d="m9 6 6 6-6 6"/>'),
    bell: ic('<path d="M6 8a6 6 0 1 1 12 0c0 7 3 8 3 8H3s3-1 3-8"/><path d="M10 20a2 2 0 0 0 4 0"/>'),
    sun: ic('<circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"/>'),
    moon: ic('<path d="M21 12.8A9 9 0 1 1 11.2 3a7 7 0 0 0 9.8 9.8z"/>'),
  };
  // Light / dark (7 Dec 2026): the sun/moon in the top bar. app.js keeps the setting (window.ORBIT_MODE).
  const modeNow = () => window.ORBIT_MODE?.get() || 'dark';
  function paintMode() { const b = $('nlMode'); if (!b) return; const d = modeNow() === 'dark'; b.innerHTML = d ? I.sun : I.moon; b.title = d ? 'Switch to light mode' : 'Switch to dark mode'; }
  window.addEventListener('orbit-mode', paintMode);

  // ------------------------------------------------------------ helpers
  const esc = (s) => P().esc(s), num = (n) => P().num(n), key = (n) => P().custKey(n);
  const band = (s) => (s == null ? 'n' : s >= 75 ? 'g' : s >= 50 ? 'a' : 'r');
  const BAND = { g: 'Green', a: 'Amber', r: 'Red', n: 'No score' };
  const COL = { g: 'var(--nl-g)', a: 'var(--nl-a)', r: 'var(--nl-r)', n: 'var(--nl-n)' };   // band colours: darker in light mode (styles.css)
  const today = () => new Date(new Date().toDateString());
  const daysTo = (d) => (d ? Math.round((new Date(d + 'T00:00:00') - today()) / 864e5) : null);
  const dText = (d) => new Date(d + 'T00:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
  const platName = { atlas: 'Atlas', spe: 'SPE', hosted: 'Hosted' };
  const mv = (v, label) => (v == null ? '<span class="nl-mv fl">–</span>' : `<span class="nl-mv ${v > 0 ? 'up' : v < 0 ? 'dn' : 'fl'}">${v > 0 ? '▲ +' : v < 0 ? '▼ ' : '● '}${Math.abs(v)}${label ? ' ' + label : ''}</span>`);
  const scoreCell = (s) => (s == null ? '<span class="nl-score n"><b>–</b></span>' : `<span class="nl-score ${band(s)}"><b>${s}</b><span class="nl-sbar"><i style="width:${s}%"></i></span></span>`);
  const data = () => P().visibleData(P().S.data);
  const tickets = () => P().allTickets(data());
  const ticketsFor = (name) => tickets().filter((t) => key(t.customer) === key(name)).sort((a, b) => (a.priority || 5) - (b.priority || 5));
  const shortName = (s) => (s.length > 40 ? s.slice(0, 38) + '…' : s);

  // Every customer ORBIT scores (Atlas tenants, SPE and hosted customers), with their scores, renewals and cases
  function rows() {
    const p = P();
    return p.hmRows().map((r) => {
      const ts = ticketsFor(r.name);
      const ren = p.renewalsFor(r.name, r.tenant || p.tenantFor(r.name)).map((x) => ({ ...x, n: daysTo(x.ends) })).filter((x) => x.n != null && x.n >= -30).sort((a, b) => a.n - b.n);
      const path = pathFor(r);
      return { ...r, cases: ts.length, hi: ts.filter((t) => (t.priority || 5) <= 2).length, ren: ren[0] || null, renAll: ren, path, next: path.find((a) => !a.done) || null };
    });
  }
  const findRow = (name) => rows().find((r) => key(r.name) === key(name)) || null;

  // ------------------------------------------------------------ Path to green: ORBIT's existing fixes, biggest gain first
  // Technical health: each "Fix these" item, worth the points its part is missing. Engagement: its own actions, which carry points.
  // Which score part a "Fix these" item belongs to: read the problem first, then the advice
  const PART_RX = [['inventory', /not reporting|reporting|inventor|retired|devices not/i], ['connectors', /extender|connector|heartbeat/i], ['agents', /agent version|older agent|agents? (?:are |is )?(?:old|out of date|behind)|version/i], ['data', /duj|scan|import|process|data/i]];
  const partFor = (...txts) => { for (const t of txts) { const hit = PART_RX.find(([, rx]) => rx.test(t || '')); if (hit) return hit[0]; } return null; };
  const actKey = (s, text) => (s + ':' + String(text).toLowerCase().replace(/[\d][\d,.%]*/g, '#').replace(/\s+/g, ' ')).slice(0, 150);
  const doneList = (name) => [].concat(P().notesFor(name)?.done || []).filter((x) => x && x.k);
  function splitAction(text) {   // "No licences are entered…: start a licence import" -> title "Start a licence import", detail "No licences are entered…"
    const i = text.indexOf(': ');
    if (i < 10 || i > text.length - 8) return { t: text.replace(/\.$/, ''), d: '' };
    const t = text.slice(i + 2).replace(/\.$/, '');
    return { t: t.charAt(0).toUpperCase() + t.slice(1), d: text.slice(0, i) };
  }
  function pathFor(r) {
    const out = [], done = new Map(doneList(r.name).map((x) => [x.k, x.d]));
    const parts = r.tech?.parts || [];
    (r.tech?.issues || []).forEach((i) => {
      const pk = partFor(i.text, i.do), part = parts.find((x) => x.key === pk);
      const gain = part && part.got != null ? Math.round(part.max - part.got) : null;
      const k = actKey('t', i.do || i.text);
      out.push({ s: 't', k, pk, gain, t: (i.do || i.text).replace(/\.$/, ''), d: i.do ? i.text : '', level: i.level, done: done.get(k) || null });
    });
    (r.eng?.actions || []).forEach((a) => {
      const k = actKey('e', a.text), sp = splitAction(a.text);
      out.push({ s: 'e', k, gain: a.points ?? null, t: sp.t, d: sp.d, done: done.get(k) || null });
    });
    return out.sort((a, b) => (a.done ? 1 : 0) - (b.done ? 1 : 0) || (b.gain ?? -1) - (a.gain ?? -1));
  }

  // ------------------------------------------------------------ build the shell (once)
  let built = false, tab = 'home', curName = null, ctab = 'cases', detail = null;   // detail: null | 'tech' | 'eng' (3 Dec 2026)
  const whatIf = new Set(), TD = {};   // what-if ticks (never saved); Technical detail reads by key
  const L = { q: '', show: 'all', plat: 'all', view: 'table', sort: 'next', dir: 1 };
  const homes = [];   // [element, placeholder] for the ORBIT controls moved into the new top bar
  // ORBIT's logo (its gradient and cut are the .logo-defs in index.html; it used to be copied from the old top bar)
  const LOGO = '<svg viewBox="0 0 200 200" aria-hidden="true"><g transform="rotate(-24 100 100)"><path class="om-back" d="M10 100A90 24 0 0 1 190 100"/><circle class="om-sat" r="8"/></g>'
    + '<circle class="om-o" cx="100" cy="100" r="54" mask="url(#omCut)"/><g transform="rotate(-24 100 100)"><path class="om-front" d="M190 100A90 24 0 0 1 10 100"/><circle class="om-sat om-sat-f" r="8"/></g></svg>';
  function build() {
    if (built) return; built = true;
    const top = document.createElement('header');
    top.className = 'nl-top'; top.id = 'nlTop';
    top.innerHTML = `<div class="nl-brand">${LOGO}<span id="nlAppName">ORBIT</span></div>
      <nav class="nl-tabs" id="nlTabs"><button data-nl="home">Home</button><button data-nl="customers">Customers</button><button data-nl="work">Work<em id="nlWorkCt" hidden></em></button><button data-nl="intel" title="Preview: still being shaped with the SAM Intelligence team">Intelligence<em class="nl-prev">Preview</em></button></nav>
      <span class="nl-spacer"></span>
      <button class="nl-search" id="nlSearch">${I.search}<span>Search customers, cases, email…</span><kbd>Ctrl K</kbd></button>
      <span id="nlTools" class="nl-tools"></span>
      <button class="nl-mode" id="nlMode" aria-label="Switch light or dark mode"></button>
      <button class="nl-me" id="nlMe"><span class="nl-avatar" id="nlAvatar"></span><span id="nlMeName"></span>${I.down}</button>
      <div class="nl-menu" id="nlMenu" hidden>
        <button data-m="prefs">Settings</button><button data-m="conn">Connections</button>
        <div class="nl-sep"></div><div class="nl-mhead" id="nlMuteHead">Alerts</div>
        <button data-m="mute60">Mute alerts for 1 hour</button><button data-m="mutetom">Mute until tomorrow morning</button><button data-m="unmute">Unmute</button>
        <div class="nl-sep"></div><button data-m="full">Full screen</button><button data-m="refresh">Refresh now</button><button data-m="new">What's new</button>
        <div class="nl-sep"></div><button data-m="suggest" class="nl-m-sg">${I.bulb}Suggestions & changes</button>
      </div>`;
    document.querySelector('.shell').before(top);
    paintMode();
    const pages = document.createElement('div');
    pages.className = 'nl-pages'; pages.id = 'nlPages';
    pages.innerHTML = '<section class="nl-page" id="nlHome"></section><section class="nl-page" id="nlList"></section><section class="nl-page" id="nlCust"></section><section class="nl-page" id="nlIntel"></section>';
    document.querySelector('.shell').prepend(pages);
    // Work (8 Dec 2026, Rob): ServiceNow queues, Things you could raise, and Inbox/Teams as a side column
    const rp = document.createElement('section');
    rp.className = 'panel nl-raise'; rp.id = 'raisePanel'; rp.dataset.src = 'raise';
    rp.innerHTML = `<header class="panel-head"><h2><span class="dot"></span>Things you could raise<b class="nl-ct" id="raiseCt"></b></h2><div class="chips" id="raiseChips"></div></header>
      <p class="nl-raise-sub" id="raiseSub"></p><div class="list" id="listRaise"></div>`;
    document.querySelector('.shell > .grid')?.appendChild(rp);
    rp.addEventListener('click', onRaise);

    top.addEventListener('click', onTop);
    pages.addEventListener('click', onPages);
    $('nlIntel').addEventListener('click', onIntel);
    $('nlIntel').addEventListener('change', (e) => { if (e.target.id === 'nlDnAn') { DN.an = e.target.value; DN.intelAll = false; drawIntel(); } });
    $('nlIntel').addEventListener('submit', async (e) => {
      const fm = e.target.closest('[data-anform]'); if (!fm) return; e.preventDefault();
      const btn = fm.querySelector('button'); btn.disabled = true; btn.textContent = 'Saving…';
      try { const r = await P().api('/api/analysts', 'POST', { key: fm.dataset.anform, name: fm.querySelector('input').value }); if (r?.error) { alert(r.error); } else { AN.map = r.map || {}; AN.loaded = true; } }
      catch (er) { alert(er.message); }
      if (document.activeElement) document.activeElement.blur();
      drawIntel();
    });
    pages.addEventListener('change', (e) => { if (e.target.id === 'nlEPub') { ELP.pub = e.target.value; ELP.more = false; drawIntel(); } });
    pages.addEventListener('input', (e) => { if (e.target.id === 'nlEQ') { ELP.q = e.target.value.trim().toLowerCase(); ELP.more = false; drawIntel(true); return; } if (e.target.id === 'nlIQ') { IL.q = e.target.value.trim().toLowerCase(); drawIntel(true); return; } if (e.target.id === 'nlQ') { L.q = e.target.value.trim().toLowerCase(); drawList(true); } });
    document.addEventListener('click', () => { $('nlMenu').hidden = true; });
    // In the new layout, anything that opens a customer opens their page instead of the side drawer
    document.addEventListener('click', (e) => {
      const cu = e.target.closest('[data-customer]'); if (!cu || (e.target.closest('#nlPages') && !e.target.closest('.nl-in'))) return;
      e.preventDefault(); e.stopPropagation(); openCust(cu.dataset.customer);
    }, true);
    new MutationObserver(() => {   // e.g. after saving Contacts and notes ORBIT re-opens the drawer: show the page instead
      if ($('drawer').hidden || $('drawerNum').textContent !== 'Customer 360') return;
      $('drawer').hidden = true; openCust($('drawerTitle').textContent);
    }).observe($('drawer'), { attributes: true, attributeFilter: ['hidden'] });
    // Map view: a dot opens the customer
    pages.addEventListener('mouseover', (e) => { const g = e.target.closest('[data-hm]'); if (g) g.style.cursor = 'pointer'; });
  }

  function moveTools() {
    if (!homes.length) {
      // From index.html's .nl-tools-src: the names switch and the alerts bell (Live activity)
      ['btnMask', 'maskPill'].concat([...document.querySelectorAll('.act-wrap')]).forEach((x) => {
        const el = typeof x === 'string' ? $(x) : x; if (!el) return;
        const ph = document.createComment('nl'); el.before(ph); homes.push([el, ph]);
      });
      const t = $('nlTools'); homes.forEach(([el]) => t.appendChild(el));
      // the mask pill reads best before its switch
      if ($('maskPill') && $('btnMask')) t.insertBefore($('maskPill'), $('btnMask'));
    }
  }

  // ------------------------------------------------------------ drawing the layout
  function apply() {
    build();
    document.body.classList.add('nl');
    moveTools();
    paintTop(); go(tab, true);
    document.documentElement.classList.remove('nl-boot');   // boot.js hid the old page until now
  }

  function paintTop() {
    const d = P().S.data; if (!d) return;
    const nm = d.displayName || '';
    if (!$('nlMeName')) return;   // top bar not built yet
    $('nlMeName').textContent = nm || 'You';
    $('nlAvatar').textContent = (nm.split(/\s+/).map((w) => w[0]).join('').slice(0, 2) || '•').toUpperCase();
    $('nlAppName').textContent = (d.appName || 'ORBIT').toUpperCase();
    const unread = (d.emails || []).filter((m) => m.unread).length + (d.chats || []).filter((c) => c.unread).length;
    const hi = tickets().filter((t) => (t.priority || 5) <= 2).length;
    const w = $('nlWorkCt'); w.hidden = !(unread + hi); w.textContent = unread + hi;
    const a = P().S.alertState || {}, hm = (iso) => new Date(iso).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });
    $('nlMuteHead').textContent = a.muted ? `Muted until ${hm(a.mutedUntil)}` : a.inCall && a.pauseDuringCalls ? 'On a call - alerts paused' : 'Alerts are on';
  }

  function go(t, quiet) {
    if (t === 'present') { presentNow(); return; }
    tab = t;
    document.body.dataset.nl = t === 'cust' ? 'customers' : t;
    document.querySelectorAll('#nlTabs [data-nl]').forEach((b) => b.classList.toggle('on', b.dataset.nl === (t === 'cust' ? 'customers' : t)));
    ['nlHome', 'nlList', 'nlCust', 'nlIntel'].forEach((id) => { $(id).hidden = !((id === 'nlHome' && t === 'home') || (id === 'nlList' && t === 'customers') || (id === 'nlCust' && t === 'cust') || (id === 'nlIntel' && t === 'intel')); });
    if (t === 'home') drawHome();
    if (t === 'customers') drawList();
    if (t === 'cust') drawCust();
    if (t === 'intel') { drawIntel(); Promise.all([P().loadTech(), P().loadEngagement?.()]).then(() => { if (tab === 'intel') drawIntel(true); }).catch(() => { }); }
    if (t === 'work') { drawRaise(); P().loadTech().then(drawRaise).catch(() => { }); }
    if (!quiet) $('nlPages').scrollTop = 0;
    window.dispatchEvent(new Event('resize'));
  }
  // Present (8 Dec 2026, Rob): no longer a top-bar tab. The slides start from Home's Quick actions and the Health map's ▶ Present.
  function presentNow() { P().startPresent(); }

  function onTop(e) {
    const t = e.target.closest('#nlTabs [data-nl]'); if (t) { go(t.dataset.nl); if (t.dataset.nl === 'home' && hfull) closeFull(); return; }   // (body carries data-nl too)
    if (e.target.closest('#nlSearch')) { P().openSearch(); return; }
    if (e.target.closest('#nlMode')) { window.ORBIT_MODE?.set(modeNow() === 'dark' ? 'light' : 'dark'); return; }
    if (e.target.closest('#nlMe')) { e.stopPropagation(); $('nlMenu').hidden = !$('nlMenu').hidden; return; }
    const m = e.target.closest('[data-m]'); if (!m) return;
    $('nlMenu').hidden = true;
    const act = {
      prefs: () => P().openSettings('settings'), conn: () => P().openSettings('connections'),
      mute60: () => P().muteFor('60'), mutetom: () => P().muteFor('tomorrow'), unmute: () => P().muteFor('off'),
      full: () => P().toggleFull(), refresh: () => P().refreshNow(), new: () => $('btnWhatsNew')?.click(), suggest: openSuggest,
    }[m.dataset.m];
    if (act) Promise.resolve(act()).then(paintTop).catch(() => { });
  }

  // ------------------------------------------------------------ Home v2 (7 Dec 2026, Rob): your book at a glance, on one screen.
  // Blocks: health (Technical, Engagement, a 2x2 Health map), top recurring issues, moved this week, quick actions, news.
  // Each block's "See all" opens ORBIT's own full page inside Home (class nl-in), and "‹ Home" (or Esc) comes back.
  // Platform health (8 Dec 2026, Rob): the Snow Dedicated/Atlas panel moved off Work into Home's full page
  // [key, title, ORBIT's page or panel, ORBIT's function that opens and draws it]
  const HTABS = [['camp', 'Recurring issues', 'campPage', 'openCampPage'], ['map', 'Health map', 'mapPage', 'openMapPage'], ['tech', 'Technical health', 'custPage', 'openCustomersPage'], ['eng', 'Engagement', 'engPage', 'openEngPage'], ['plat', 'Platform health', 'snowPanel', null]];
  let hfull = null;
  // ---- What changed this week (10 Dec 2026, Rob): each customer against the same day last week. Technical changes on Home,
  // licence changes on Intelligence. Declared before Home draws, so the first draw can use it.
  const CH = { d: null, at: 0, busy: false, allHome: false, allIntel: false };
  const CH_TAG = { 'conn-broke': 'Connectors', 'conn-fixed': 'Connectors', 'devices-drop': 'Devices', 'devices-up': 'Devices', 'devices-count': 'Devices', 'short-new': 'Shortfall', 'short-worse': 'Shortfall', 'short-fixed': 'Covered', 'eos-new': 'End of support' };
  async function loadChanges(force) {
    if (CH.busy || (!force && CH.at && Date.now() - CH.at < 300000)) return;
    CH.busy = true;
    try { const keys = rows().map((r) => r.key).join(','); CH.d = await P().api('/api/changes?keys=' + encodeURIComponent(keys)); }
    catch { CH.d = CH.d || { items: [], failed: true }; }
    CH.at = Date.now(); CH.busy = false;
    if (tab === 'home' && !hfull) drawSummary();
    else if (tab === 'intel' && !ELP.key) { if (document.activeElement?.id === 'nlIQ') drawIntel(true); else drawIntel(); }
  }
  function chItems(area) {
    const by = Object.fromEntries(rows().map((r) => [r.key, r]));
    return (CH.d?.items || []).filter((x) => x.area === area && by[x.key]).map((x) => ({ ...x, r: by[x.key] })).sort((a, b) => b.sev - a.sev || (b.n || 0) - (a.n || 0) || a.r.name.localeCompare(b.r.name));
  }
  const chRow = (x, attr) => `<button type="button" class="nl-hli nl-chg" ${attr}><span class="nl-lv ${x.sev >= 2 ? 'r' : x.sev === 1 ? '' : 'g'}"></span><span class="nl-hli-t"><b>${esc(x.r.name)}<em class="nl-chtag k-${esc(x.kind)}">${CH_TAG[x.kind] || ''}</em></b><small>${esc(x.title)}${x.detail ? `: ${esc(x.detail)}` : ''}</small></span></button>`;
  function homeChanges() {
    if (!CH.d) { if (!CH.busy) loadChanges(); return '<section class="nl-blk w12"><h2>What changed this week</h2><div class="nl-wait">Comparing every customer with last week…</div></section>'; }
    const tech = chItems('tech'), bad = tech.filter((x) => x.sev > 0), good = tech.filter((x) => x.sev === 0), lic = chItems('lic'), licBad = lic.filter((x) => x.sev > 0);
    const N = CH.allHome ? 99 : 4, row = (x) => chRow(x, `data-cust="${esc(x.r.name)}"`);
    return `<section class="nl-blk w12 nl-chblk"><h2>What changed this week${bad.length ? ` <span class="nl-ct">${bad.length}</span>` : ''}${lic.length ? `<button type="button" class="nl-see" data-chintel>${licBad.length ? `${licBad.length} licence change${licBad.length === 1 ? '' : 's'} to look at` : 'Licence changes'} on Intelligence ›</button>` : ''}</h2>
      <div class="nl-htwo"><div><h3 class="dn">Needs a look · ${bad.length}</h3>${bad.slice(0, N).map(row).join('') || '<div class="nl-empty">Nothing got worse this week.</div>'}</div>
        <div><h3 class="up">Better this week · ${good.length}</h3>${good.slice(0, N).map(row).join('') || '<div class="nl-empty">Nothing to report yet.</div>'}</div></div>
      ${bad.length > 4 || good.length > 4 ? `<button type="button" class="nl-btn nl-chmore" data-chmore>${CH.allHome ? 'Show fewer' : `Show all ${bad.length + good.length}`}</button>` : ''}
      <p class="nl-muted nl-chnote">Each customer against the same day last week, so Monday's usual dip doesn't count: devices reporting (a drop of 5 points or more), device count (15% or more), and Snow Atlas Extenders and connectors that stopped or started working.</p></section>`;
  }

  // ---- Do this next (10 Dec 2026, Rob): health first. Home: the biggest Technical health / Engagement gains across the whole book.
  // Intelligence: report readiness blockers, then licence changes, then £ that could come off a renewal; filtered by the optional
  // consultant / analyst per customer (only Intelligence has named people per customer).
  const AN = { map: {}, loaded: false, busy: false };
  const DN = { home: 'all', homeAll: false, intelAll: false, an: null };
  async function loadAnalysts() {
    if (AN.busy) return; AN.busy = true;
    try { AN.map = (await P().api('/api/analysts')).map || {}; } catch { /* the list works without it */ }
    AN.loaded = true; AN.busy = false;
    if (tab === 'intel' && !ELP.key) drawIntel();
  }
  function techNext() {
    const chg = new Set(chItems('tech').filter((x) => x.sev > 0).map((x) => x.key)), out = [];
    rows().forEach((r) => (r.path || []).forEach((a) => {
      if (a.done || !(a.gain > 0) || (DN.home !== 'all' && a.s !== DN.home)) return;
      out.push({ r, a, rank: a.gain + (chg.has(r.key) ? 3 : 0), changed: chg.has(r.key) });
    }));
    out.sort((x, y) => y.rank - x.rank || (x.r.ren?.n ?? 9999) - (y.r.ren?.n ?? 9999) || x.r.name.localeCompare(y.r.name));
    const per = {}; return out.filter((x) => (per[x.r.key] = (per[x.r.key] || 0) + 1) <= 2);   // at most two per customer, so one customer doesn't fill the list
  }
  function homeNext() {
    const list = techNext(), shown = list.slice(0, DN.homeAll ? 60 : 6);
    const row = ({ r, a, changed }) => `<button type="button" class="nl-dn" data-cust="${esc(r.name)}"><span class="nl-gain ${a.s}">+${a.gain}</span><span class="nl-dn-t"><b>${esc(a.t)}</b><small><strong>${esc(r.name)}</strong> · ${a.s === 't' ? 'Technical health' : 'Engagement'}${changed ? ' · <em class="nl-dnchg">changed this week</em>' : ''}${r.ren && r.ren.n >= 0 && r.ren.n <= 120 ? ` · renews in ${r.ren.n} days` : ''}${a.d ? ' · ' + esc(shortLine(a.d)) : ''}</small></span><span class="nl-chev">›</span></button>`;
    return `<section class="nl-blk w12 nl-dnblk"><h2>Do this next <span class="nl-ct">${list.length}</span><span class="nl-chips nl-dnchips">${[['all', 'All'], ['t', 'Technical health'], ['e', 'Engagement']].map(([k, l]) => `<button type="button" data-dnh="${k}" class="${DN.home === k ? 'on' : ''}">${l}</button>`).join('')}</span></h2>
      <div class="nl-dnlist">${shown.map(row).join('') || '<div class="nl-empty">Nothing to fix: every score is as high as ORBIT can see.</div>'}</div>
      ${list.length > 6 ? `<button type="button" class="nl-btn nl-chmore" data-dnmore>${DN.homeAll ? 'Show fewer' : `Show ${Math.min(60, list.length)}`}</button>` : ''}
      <p class="nl-muted nl-chnote">The biggest health gains across the whole book, most points first (at most two per customer). A customer with something that got worse this week moves up. Open a customer to tick a fix off.</p></section>`;
  }
  function intelNext(all) {
    const lic = chItems('lic'), out = [];
    all.forEach((r) => {
      (r.rd.blockers || []).forEach((b) => out.push({ r, pts: b.pts, tag: 'Readiness', cls: 'r', t: b.t, d: shortLine(b.d), act: `data-iopen="${esc(r.key)}" data-dnjump="1"` }));
      lic.filter((x) => x.key === r.key && x.sev > 0).forEach((x) => out.push({ r, pts: x.sev >= 3 ? 15 : x.sev === 2 ? 10 : 5, tag: CH_TAG[x.kind], cls: 'l', t: x.title, d: x.detail, act: `data-ielp="${esc(r.key)}"` }));
      const m = moneyOf(r); if (m && m.reduce > 0 && r.ren && r.ren.n >= 0 && r.ren.n <= 120) out.push({ r, pts: 0, money: m.reduce, tag: '£ at renewal', cls: 'm', t: `${money(m.reduce, m.cur)} could come off the renewal in ${r.ren.n} days`, d: 'Spare subscriptions and maintenance, from the licence position', act: `data-ielp="${esc(r.key)}"` });
    });
    return out.sort((a, b) => b.pts - a.pts || (b.money || 0) - (a.money || 0) || (a.r.ren?.n ?? 9999) - (b.r.ren?.n ?? 9999) || a.r.name.localeCompare(b.r.name));
  }
  function intelNextHtml(all) {
    if (!AN.loaded && !AN.busy) loadAnalysts();
    const names = [...new Set(Object.values(AN.map))].sort((a, b) => a.localeCompare(b));
    if (DN.an == null) { const me = (P().S.data?.displayName || '').trim().toLowerCase(); DN.an = names.find((n) => n.toLowerCase() === me) || ''; }
    const mine = all.filter((r) => !DN.an || (DN.an === '__none' ? !AN.map[r.key] : AN.map[r.key] === DN.an));
    const list = intelNext(mine), shown = list.slice(0, DN.intelAll ? 80 : 6);
    const row = (x) => `<button type="button" class="nl-dn" ${x.act}><span class="nl-gain ${x.cls === 'm' ? 'g' : 't'}">${x.pts ? '+' + x.pts : '£'}</span><span class="nl-dn-t"><b>${esc(x.t)}<em class="nl-chtag k-${x.cls === 'r' ? 'eos-new' : x.cls === 'l' ? 'short-new' : 'short-fixed'}">${esc(x.tag)}</em></b><small><strong>${esc(x.r.name)}</strong>${AN.map[x.r.key] ? ` · ${esc(AN.map[x.r.key])}` : ''}${x.r.ren && x.r.ren.n >= 0 && x.r.ren.n <= 120 && x.cls !== 'm' ? ` · renews in ${x.r.ren.n} days` : ''}${x.d ? ' · ' + esc(x.d) : ''}</small></span><span class="nl-chev">›</span></button>`;
    return `<div class="nl-panel nl-idn"><h3>Do this next<select id="nlDnAn" class="nl-elpsel" title="Intelligence consultant / analyst"><option value="">Everyone's customers</option>${names.map((n) => `<option value="${esc(n)}"${DN.an === n ? ' selected' : ''}>${esc(n)}</option>`).join('')}<option value="__none"${DN.an === '__none' ? ' selected' : ''}>No consultant set</option></select></h3>
      <small class="nl-muted">Report readiness points first, then licence changes this week, then £ that could come off a renewal. Set a customer's consultant / analyst in its row below.</small>
      <div class="nl-dnlist">${shown.map(row).join('') || '<div class="nl-empty">Nothing to do for these customers.</div>'}</div>
      ${list.length > 6 ? `<button type="button" class="nl-btn nl-chmore" data-dnmorei>${DN.intelAll ? 'Show fewer' : `Show ${Math.min(80, list.length)}`}</button>` : ''}</div>`;
  }

  function drawHome() {
    const home = $('nlHome'); if (!home) return;
    if (!$('nlHSum')) {
      home.innerHTML = `<div id="nlHSum" class="nl-hsum"></div><div id="nlHFull" hidden><div class="nl-fullbar"><button type="button" class="nl-hback" data-hback>‹ Home</button><h2 id="nlHFullT"></h2></div><div class="nl-hbody" id="nlHBody"></div></div>`;
      HTABS.forEach(([, , pg]) => { const el = $(pg); if (el) { el.hidden = true; el.classList.add('nl-in'); $('nlHBody').appendChild(el); } });
    }
    if (hfull) { const el = $(HTABS.find((x) => x[0] === hfull)[2]); if (el.hidden) el.hidden = false; return; }
    drawSummary();
  }
  function openFull(k) {
    const t = HTABS.find((x) => x[0] === k); if (!t) return;
    if (tab !== 'home') go('home');
    hfull = k; $('nlHSum').hidden = true; $('nlHFull').hidden = false; $('nlHFullT').textContent = t[1];
    HTABS.forEach(([key, , pg]) => { const el = $(pg); if (!el) return; el.classList.toggle('nl-show', key === k); if (key !== k) el.hidden = true; });
    if (t[3]) P()[t[3]]?.();   // ORBIT's own opener draws it
    else if ($(t[2])) $(t[2]).hidden = false;   // a panel that's always drawn (Platform health = the Snow panel)
    document.body.classList.remove('hm-open');
    $('nlPages').scrollTop = 0;
  }
  function closeFull() {
    hfull = null;
    HTABS.forEach(([, , pg]) => { const el = $(pg); if (el) { el.classList.remove('nl-show'); el.hidden = true; } });
    $('nlHFull').hidden = true; $('nlHSum').hidden = false; drawSummary(); $('nlPages').scrollTop = 0;
  }
  // The pages' own Esc would close them (and swallow the key): they stay, and Esc goes back to Home instead
  window.addEventListener('keydown', (e) => {
    if (e.key !== 'Escape') return;
    const busy = document.querySelector('.modal-backdrop:not([hidden]), #drawer:not([hidden]), #report:not([hidden]), #present:not([hidden])');
    const els = HTABS.map((x) => $(x[2])).filter((el) => el && el.classList.contains('nl-in') && !el.hidden);
    els.forEach((el) => { el.hidden = true; });
    setTimeout(() => { els.forEach((el) => { if (el.classList.contains('nl-show')) el.hidden = false; }); if (!busy && hfull && tab === 'home') closeFull(); }, 0);
  }, true);

  const avg = (a) => (a.length ? a.reduce((x, y) => x + y, 0) / a.length : null);
  function bookStats() {
    const rs = rows(), stat = (k, wk) => {
      const sc = rs.filter((r) => r[k] != null), n = { r: 0, a: 0, g: 0 };
      sc.forEach((r) => { n[band(r[k])]++; });
      const a = avg(sc.map((r) => r[k])), ch = sc.length ? sc.reduce((s, r) => s + (r[wk] || 0), 0) / sc.length : 0;
      return { avg: a == null ? null : Math.round(a), ch: Math.round(ch * 10) / 10, n, total: sc.length };   // one decimal: small moves still show
    };
    const quads = P().QUADS.map((q) => ({ ...q, n: rs.filter((r) => r.t != null && r.e != null && q.test(r)).length }));
    const crossed = (r, k, wk) => { const now = r[k], was = now == null || r[wk] == null ? null : now - r[wk]; if (was == null) return ''; if (now >= 75 && was < 75) return 'into green'; if (now < 50 && was >= 50) return 'into red'; if (now < 75 && was >= 75) return 'out of green'; return ''; };
    const moved = rs.filter((r) => r.move).map((r) => {
      const parts = [[r.tw, 'Technical', crossed(r, 't', 'tw')], [r.ew, 'Engagement', crossed(r, 'e', 'ew')]].filter(([v]) => v);
      return { r, d: r.move, why: parts.map(([v, l, x]) => `${l} ${v > 0 ? '+' : '−'}${Math.abs(v)}${x ? ' · ' + x : ''}`).join(' · ') };
    });
    const live = (() => { try { return P().campaignRows().filter((x) => x.rows.length).sort((a, b) => b.rows.length - a.rows.length); } catch { return []; } })();
    return { rs, tech: stat('t', 'tw'), eng: stat('e', 'ew'), quads, up: moved.filter((m) => m.d > 0).sort((a, b) => b.d - a.d), down: moved.filter((m) => m.d < 0).sort((a, b) => a.d - b.d), issues: live };
  }
  function drawSummary() {
    const p = P(), d = p.S.data; if (!d) { $('nlHSum').innerHTML = '<div class="nl-wait">Loading…</div>'; return; }
    const B = bookStats(), h = new Date().getHours(), greet = h < 12 ? 'Good morning' : h < 18 ? 'Good afternoon' : 'Good evening';
    const wk = (c) => (c > 0 ? `<span class="nl-wk up">▲ ${c} this week</span>` : c < 0 ? `<span class="nl-wk dn">▼ ${-c} this week</span>` : '<span class="nl-wk fl">No change this week</span>');
    const score = (k, label, s) => `<button type="button" class="nl-hs" data-full="${k}"><span class="nl-hs-t">${label} ›</span>
      <span class="nl-hs-big"><b>${s.avg ?? '–'}</b><small>average</small>${wk(s.ch)}</span>
      <span class="nl-rag">${['r', 'a', 'g'].map((b) => `<i class="${b}" style="flex:${s.n[b] || 0}"></i>`).join('')}</span>
      <span class="nl-ragk"><span><b>${s.n.r}</b> red</span><span><b>${s.n.a}</b> amber</span><span><b>${s.n.g}</b> green</span></span></button>`;
    const q = (k) => B.quads.find((x) => x.k === k) || { n: 0, t: '' };
    const quad = (k, c) => `<span class="nl-q ${c}"><b>${q(k).n}</b><span>${esc(q(k).t)}</span></span>`;
    const issue = ({ g, rows: rr }) => `<button type="button" class="nl-hli" data-full="camp"><span class="nl-lv ${g.level === 'red' ? 'r' : 'a'}"></span><span class="nl-hli-t"><b>${esc(g.title)}</b><small>${esc(g.how)}</small></span><span class="nl-ct">${rr.length}</span></button>`;
    const mover = (m) => `<button type="button" class="nl-hli" data-cust="${esc(m.r.name)}"><span class="nl-hli-t"><b>${esc(m.r.name)}</b><small>${esc(m.why)}</small></span><span class="nl-mvn ${m.d > 0 ? 'up' : 'dn'}">${m.d > 0 ? '+' : '−'}${Math.abs(m.d)}</span></button>`;
    const news = (p.WHATS_NEW || []).flatMap((e) => e.items.map(([t, x]) => ({ t, x }))).slice(0, 2);
    const qa = (k, icon, t, s) => `<button type="button" class="nl-qa" data-qa="${k}">${icon}<span><b>${t}</b><small>${s}</small></span></button>`;
    $('nlHSum').innerHTML = `
      <div class="nl-hello"><h1>${greet}${d.displayName ? ', ' + esc(d.displayName.split(' ')[0]) : ''}</h1><span>${new Date().toLocaleDateString('en-GB', { weekday: 'long', day: 'numeric', month: 'long' })} · ${B.rs.length} customers in your book</span></div>
      <div class="nl-hgrid">
        <section class="nl-blk w8"><h2>Your book's health</h2>
          <div class="nl-health">${score('tech', 'Technical health', B.tech)}${score('eng', 'Engagement', B.eng)}
            <button type="button" class="nl-hmini" data-full="map"><span class="nl-quad">${quad('fix', 'a')}${quad('thrive', 'g')}${quad('risk', 'r')}${quad('quiet', 'n')}</span>
              <span class="nl-axes"><i>Engagement ↑</i><i>Technical →</i></span><span class="nl-hmini-t">Health map <b>Open ›</b></span></button></div></section>
        <section class="nl-blk w4"><h2>Quick actions</h2><div class="nl-qas">
          ${qa('present', ic('<path d="M6 4l14 8-14 8z"/>'), 'Present', 'Weekly slides')}
          ${qa('find', I.search, 'Find a customer', 'Ctrl K')}
          ${qa('weekly', I.mail, 'Weekly update', 'Copy an email')}
          ${qa('case', ic('<path d="M12 5v14M5 12h14"/>'), 'Raise a case', 'In ServiceNow')}</div></section>
        ${homeNext()}
        <section class="nl-blk w5"><h2>Top recurring issues <span class="nl-ct">${B.issues.length}</span><button type="button" class="nl-see" data-full="camp">See all ›</button></h2>
          <div class="nl-hlist">${B.issues.slice(0, 3).map(issue).join('') || '<div class="nl-empty">No recurring issues right now.</div>'}</div></section>
        <section class="nl-blk w7"><h2>Moved this week<button type="button" class="nl-see" data-hmoved>See all ›</button></h2>
          <div class="nl-htwo"><div><h3 class="up">▲ Improved · ${B.up.length}</h3>${B.up.slice(0, 3).map(mover).join('') || '<div class="nl-empty">Nobody moved up this week.</div>'}</div>
            <div><h3 class="dn">▼ Slipped · ${B.down.length}</h3>${B.down.slice(0, 3).map(mover).join('') || '<div class="nl-empty">Nobody slipped this week.</div>'}</div></div></section>
        ${homeChanges()}
        ${platBlock()}
        <section class="nl-blk w8"><h2>News<button type="button" class="nl-see" data-qa="news">What's new ›</button></h2>
          <div class="nl-news">${news.map((n) => `<div class="nl-nw"><span class="nl-tag">New</span><b>${esc(n.t)}</b><small>${esc(n.x)}</small></div>`).join('')}
            <div class="nl-nw soon"><span class="nl-tag">Coming with Azure</span><b>Team updates</b><small>Notes from the team, and who's looking at which customer.</small></div></div></section>
      </div>`;
  }

  // Weekly update: a plain email you paste into Outlook (ORBIT never sends it)
  function weeklyText() {
    const B = bookStats(), ch = (c) => (c > 0 ? ` (up ${c} this week)` : c < 0 ? ` (down ${-c} this week)` : ' (no change this week)');
    const line = (l, s) => `${l}: average ${s.avg ?? '–'}${ch(s.ch)}. ${s.n.g} green, ${s.n.a} amber, ${s.n.r} red.`;
    const who = (m) => `- ${m.r.name}: ${m.why}`;
    return [`Weekly update, week of ${new Date().toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric' })}`, '',
      `Customers: ${B.rs.length}`, line('Technical health', B.tech), line('Engagement', B.eng),
      `Health map: ${B.quads.map((q) => `${q.n} ${q.t.toLowerCase()}`).join(', ')}.`, '',
      `Improved this week (${B.up.length}):`, ...(B.up.slice(0, 5).map(who).length ? B.up.slice(0, 5).map(who) : ['- Nobody']), '',
      `Slipped this week (${B.down.length}):`, ...(B.down.slice(0, 5).map(who).length ? B.down.slice(0, 5).map(who) : ['- Nobody']), '',
      'Top recurring issues:', ...(B.issues.slice(0, 3).map(({ g, rows: rr }) => `- ${g.title}: ${rr.length} customer${rr.length === 1 ? '' : 's'}`).concat(B.issues.length ? [] : ['- None'])), '',
      'From ORBIT'].join('\n');
  }
  async function quickAction(k) {
    const p = P();
    if (k === 'present') return presentNow();
    if (k === 'find') return P().openSearch();
    if (k === 'news') return $('btnWhatsNew')?.click();
    if (k === 'weekly') { try { await navigator.clipboard.writeText(weeklyText()); p.caseNote('Weekly update copied', 'Paste it into a new Outlook email. ORBIT never sends it.'); } catch { p.caseNote('Could not copy', 'Your browser blocked the clipboard. Try again.'); } return; }
    if (k === 'case') { const u = await p.newCaseUrl(); if (u) window.open(u, '_blank', 'noopener'); else { p.caseNote('ServiceNow is not set up', 'Add your instance in Settings › Connections › ServiceNow.'); p.openSettings('connections'); } }
  }

  // ------------------------------------------------------------ Home: Platform health (8 Dec 2026, Rob)
  // One row per platform, from Technical health's problems (each has a kind). A new platform adds one PLATS entry.
  const PLATS = [['Snow Atlas', (r) => r.plat === 'atlas'], ['Dedicated', (r) => r.plat === 'spe' || r.plat === 'hosted']];
  function platBlock() {
    const rs = P().hmRows().filter((r) => !P().notesFor(r.name)?.archived);
    const rowsHtml = PLATS.map(([name, test]) => {
      const mine = rs.filter(test); if (!mine.length) return '';
      const with_ = (f) => mine.filter((r) => (r.tech?.issues || []).some(f));
      const notRep = with_((i) => (i.kind === 'inventory' && i.level === 'red') || i.kind === 'noscans').length;
      const duj = new Set(with_((i) => i.kind === 'duj').map((r) => r.site?.id)).size;
      const ext = with_((i) => i.kind === 'extender').length, con = with_((i) => i.kind === 'connector').length;
      const pills = [[notRep, `${notRep} not reporting`, 'r'], [duj, `${duj} site${duj === 1 ? '' : 's'}: DUJ not run OK`, 'r'], [ext, `${ext} Extender${ext === 1 ? '' : 's'} down`, 'a'], [con, `${con} with a connector failing`, 'a']].filter(([n]) => n);
      const read = mine.filter((r) => r.tech).length;
      return `<button type="button" class="nl-phrow" data-full="plat"><b>${name}</b><span class="nl-pills">${pills.map(([, t, c]) => `<i class="${c}">${t}</i>`).join('') || (read ? '<i class="g">All reporting</i>' : '<i class="n">Not read yet</i>')}</span><small>${mine.length} customer${mine.length === 1 ? '' : 's'}</small></button>`;
    }).join('');
    return `<section class="nl-blk w4"><h2>Platform health<button type="button" class="nl-see" data-full="plat">See all ›</button></h2>
      <div class="nl-ph">${rowsHtml || '<div class="nl-empty">No Snow platforms connected yet.</div>'}</div></section>`;
  }

  // ------------------------------------------------------------ Work: Things you could raise (8 Dec 2026, Rob)
  // Technical health problems with no open case of their kind for that customer, biggest first. Raise opens ServiceNow's form
  // filled in from the kind's template (Dashboard.ps1 $CaseTemplates): account, primary contact, details, footer. You press Submit.
  // DUJ is per Dedicated site: one internal case for the team, not one per customer.
  const RKIND = [['inventory', 'Devices not reporting', 'Not reporting'], ['noscans', 'No new scans arriving', 'Not reporting'], ['duj', 'DUJ not run OK', 'DUJ'],
    ['extender', 'Snow Extender not responding', 'Extenders & connectors'], ['connector', 'Connector failing', 'Extenders & connectors'], ['agents', 'Devices on older Snow agents', 'Agents']];
  const RF = { f: 'all', list: [] };
  const rkind = (k) => RKIND.find((x) => x[0] === k) || [k, k, k];
  // Not reporting and older agents only when red (Rob, 8 Dec 2026): amber agents are housekeeping, not a customer case.
  // They stay in Technical health, Path to green and Recurring issues.
  const raiseWorth = (i) => i.kind && RKIND.some(([k]) => k === i.kind) && !((i.kind === 'inventory' || i.kind === 'agents') && i.level !== 'red');
  function raiseRows() {
    const p = P(), kinds = p.S.data?.raisedKinds || {}, out = [], sites = new Map(); let hidden = 0;
    const openFor = (name, k) => { const m = kinds[key(name)]; return m ? m[k] || (k === 'noscans' ? m.inventory : null) : null; };
    p.hmRows().forEach((r) => {
      if (p.notesFor(r.name)?.archived) return;
      const by = new Map();
      (r.tech?.issues || []).filter(raiseWorth).forEach((i) => { if (!by.has(i.kind)) by.set(i.kind, []); by.get(i.kind).push(i); });
      by.forEach((list, k) => {
        if (k === 'duj') { const s = r.site; if (s) { if (!sites.has(s.id)) sites.set(s.id, { s, n: 0 }); sites.get(s.id).n++; } return; }
        if (p.mutedFor(r.name) || openFor(r.name, k)) { hidden++; return; }
        out.push({ key: r.key, kind: k, name: r.name, plat: r.plat, where: r.where, devices: r.devices || 0, red: list.some((i) => i.level === 'red'), fact: list.map((i) => i.text).join(' · ') });
      });
    });
    sites.forEach(({ s, n }) => {
      if (openFor(s.name, 'duj')) { hidden++; return; }
      out.push({ key: 'site:' + s.id, kind: 'duj', name: s.name, plat: 'site', where: '', devices: 1e9, red: true, fact: `Affects ${n} customer${n === 1 ? '' : 's'} on this site · one internal case for the team` });
    });
    out.sort((a, b) => (b.red - a.red) || (b.devices - a.devices) || a.name.localeCompare(b.name));
    return { out, hidden };
  }
  const snLive = () => P().S.data?.sn?.status === 'connected' || !!P().S.data?.demo;
  const platLabel = (r) => (r.plat === 'site' ? 'Dedicated site' : r.plat === 'atlas' ? 'Snow Atlas' : 'Dedicated');
  function drawRaise() {
    const el = $('listRaise'); if (!el || !P().S.data) return;
    if (el.contains(document.activeElement) && document.activeElement.disabled) return;   // a Raise is being prepared
    const { out, hidden } = raiseRows(); RF.list = out;
    const groups = [...new Set(RKIND.map((x) => x[2]))].map((g) => [g, out.filter((r) => rkind(r.kind)[2] === g).length]).filter(([, n]) => n);
    if (RF.f !== 'all' && !groups.some(([g]) => g === RF.f)) RF.f = 'all';
    $('raiseChips').innerHTML = `<button data-rf="all" class="${RF.f === 'all' ? 'on' : ''}">All</button>` + groups.map(([g, n]) => `<button data-rf="${esc(g)}" class="${RF.f === g ? 'on' : ''}">${esc(g)} <b>${n}</b></button>`).join('');
    $('raiseCt').textContent = out.length || '';
    const live = snLive();
    el.innerHTML = out.map((r, i) => [r, i]).filter(([r]) => RF.f === 'all' || rkind(r.kind)[2] === RF.f).map(([r, i]) => `<div class="nl-rrow"><span class="nl-lv ${r.red ? 'r' : 'a'}"></span>
      <span class="nl-rwho"><b>${esc(r.name)}</b><small>${platLabel(r)}${r.where ? ' · ' + esc(r.where) : ''}</small></span>
      <span class="nl-rq"><b>${esc(rkind(r.kind)[1])}</b><small title="${esc(r.fact)}">${esc(r.fact)}</small></span>
      <span class="nl-racts"><button type="button" class="chip-btn" data-rprev="${i}">Preview</button><button type="button" class="chip-btn nl-rgo" data-rgo="${i}"${live ? '' : ' disabled title="Connect ServiceNow first"'}>Raise</button></span></div>`).join('')
      || '<div class="nl-empty">Nothing to raise: every problem ORBIT can see already has an open case.</div>';
    $('raiseSub').textContent = `No open case yet · biggest first · Raise opens ServiceNow's form filled in, you press Submit${hidden ? ` · ${hidden} hidden (case open or muted)` : ''}`;
    $('raiseSub').title = "Raise fills in the account, the account's primary contact and the details from the problem's template. Nothing is created until you press Submit in ServiceNow. Hidden: a case of that kind is already open for the customer, or they're muted.";
  }
  const raiseGo = (r, btn) => { if (r) P().raiseCase(`/api/raise-case?key=${encodeURIComponent(r.key)}&kind=${encodeURIComponent(r.kind)}`, btn); };
  function onRaise(e) {
    const f = e.target.closest('[data-rf]'); if (f) { RF.f = f.dataset.rf; drawRaise(); return; }
    const pv = e.target.closest('[data-rprev]'); if (pv) { raisePreview(RF.list[+pv.dataset.rprev]); return; }
    const g = e.target.closest('[data-rgo]'); if (g) raiseGo(RF.list[+g.dataset.rgo], g);
  }
  // Preview: exactly what the case will say, from the same template (read-only, nothing is created)
  async function raisePreview(r) {
    if (!r) return;
    let dlg = $('nlRaiseDlg');
    if (!dlg) {
      dlg = document.createElement('div'); dlg.id = 'nlRaiseDlg'; dlg.className = 'nl-rdlg-back'; dlg.hidden = true; document.body.appendChild(dlg);
      dlg.addEventListener('click', (e) => {
        if (e.target === dlg || e.target.closest('[data-rclose]')) { dlg.hidden = true; return; }
        const g = e.target.closest('[data-rgo]'); if (g) raiseGo(dlg.row, g);
      });
      window.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !dlg.hidden) { e.stopImmediatePropagation(); dlg.hidden = true; } }, true);
    }
    dlg.row = r; dlg.hidden = false;
    dlg.innerHTML = '<div class="nl-rdlg"><div class="nl-wait">Preparing the preview…</div></div>';
    const x = await P().api(`/api/raise-case?preview=1&key=${encodeURIComponent(r.key)}&kind=${encodeURIComponent(r.kind)}`).catch(() => null);
    const v = x?.preview;
    if (!v) { dlg.innerHTML = `<div class="nl-rdlg"><p>${esc(x?.error || "Couldn't prepare the preview. ORBIT may need restarting.")}</p><div class="nl-rdf"><button type="button" class="chip-btn" data-rclose>Close</button></div></div>`; return; }
    const f = (l, val) => `<div class="nl-rf"><label>${l}</label><div>${val || '<i>–</i>'}</div></div>`;
    dlg.innerHTML = `<div class="nl-rdlg" role="dialog" aria-label="Case preview"><div class="nl-rdh"><b>Case preview</b><span>${esc(v.name)}${v.internal ? ' · internal, for the team' : ''}</span><button type="button" class="nl-rx" data-rclose aria-label="Close">×</button></div>
      <div class="nl-rform">${f('Account', v.internal ? '<i>None: a team case</i>' : esc(v.account))}${f('Contact', v.contact ? "The account's primary contact in ServiceNow" : '<i>None</i>')}
        ${f('Channel', esc(v.channel))}${f('Service offering', esc(v.serviceOffering))}${f('Category', esc(v.category))}${f('Subcategory', esc(v.subcategory))}${f('Impact', esc(v.impact))}${f('Assignment group', esc(v.assignmentGroup))}
        <div class="nl-rf wide"><label>Short description</label><div><b>${esc(v.title)}</b></div></div>
        <div class="nl-rf wide"><label>Description</label><div class="nl-rdesc">${esc(v.description)}</div></div></div>
      <div class="nl-rdf"><small>Raise opens ServiceNow's New Case form with this filled in. Nothing is created until you press Submit there.</small><button type="button" class="chip-btn" data-rclose>Close</button><button type="button" class="chip-btn nl-rgo" data-rgo${snLive() ? '' : ' disabled title="Connect ServiceNow first"'}>Raise</button></div></div>`;
  }

  // ------------------------------------------------------------ Intelligence (9 Dec 2026, Rob): the SAM Intelligence team's tab
  // Report readiness: can we produce a report we can trust for this customer this month, and if not, what's stopping us?
  // Built only from what ORBIT already reads (Technical health parts, Engagement signals, renewals). Out of 100 over the parts
  // that apply (Dedicated/SPE has no connectors; hosted may have no engagement), like Technical health. Ready 80+, Nearly 60-79.
  const RD_PARTS = [
    ['cover', 'Devices reporting', 30], ['fresh', 'Fresh data', 15], ['lic', 'Licences & contracts entered', 25],
    ['clean', 'Old computers cleaned up', 10], ['feeds', 'Connectors & Extenders', 10], ['agents', 'Current Snow agents', 10],
  ];
  const RD_BAND = (s) => (s == null ? 'n' : s >= 80 ? 'g' : s >= 60 ? 'a' : 'r');
  const RD_WORD = { g: 'Ready', a: 'Nearly', r: 'Not ready', n: 'No data yet' };
  function readiness(r) {
    const t = r.tech, e = r.eng, tp = (k) => (t?.parts || []).find((p) => p.key === k), ratio = (p) => (p && p.got != null && p.max ? Math.max(0, Math.min(1, p.got / p.max)) : null);
    const inv = tp('inventory'), pctM = /(\d+)%\s+of/.exec(inv?.note || ''), pct = pctM ? +pctM[1] : (ratio(inv) != null ? Math.round(ratio(inv) * 100) : null);
    const sg = e?.signals || null, lic = sg && sg.licences != null ? +sg.licences : null, agr = sg && sg.agreements != null ? +sg.agreements : null;
    const cl = e?.cleanup || null;
    const got = {
      cover: pct == null ? null : 30 * Math.max(0, Math.min(1, (pct - 50) / 40)),   // 50% or less: 0 · 90% or more: full
      fresh: ratio(tp('data')) == null ? null : 15 * ratio(tp('data')),
      lic: lic == null && agr == null ? null : (lic > 0 ? 15 : 0) + (agr > 0 ? 10 : 0),
      clean: cl ? (cl.flagged ? 0 : 10) : null,
      feeds: ratio(tp('connectors')) == null ? null : 10 * ratio(tp('connectors')),
      agents: ratio(tp('agents')) == null ? null : 10 * ratio(tp('agents')),
    };
    const parts = RD_PARTS.map(([k, name, max]) => ({ key: k, name, max, got: got[k] }));
    const known = parts.filter((p) => p.got != null);
    const score = got.cover == null ? null : Math.round(100 * known.reduce((a, p) => a + p.got, 0) / known.reduce((a, p) => a + p.max, 0));
    // What's stopping a report, biggest first (points lost)
    const bl = [];
    const lost = (k) => { const p = parts.find((x) => x.key === k); return p.got == null ? 0 : Math.round(p.max - p.got); };
    if (pct != null && pct < 90) bl.push({ k: 'cover', pts: lost('cover'), t: `Only ${pct}% of devices are reporting`, d: 'Install and usage counts will be understated until more devices report in.' });
    if (got.fresh != null && got.fresh < 15) bl.push({ k: 'fresh', pts: lost('fresh'), t: 'New scans aren\'t arriving', d: inv && tp('data')?.note ? tp('data').note : 'The data is getting older every day.' });
    if (lic === 0) bl.push({ k: 'lic', pts: 15, t: 'No licences entered in Snow', d: 'A licence position has nothing to compare the installs against.' });
    if (agr === 0) bl.push({ k: 'lic', pts: 10, t: 'No contracts or agreements entered', d: 'Renewal and audit prep needs the agreements in Snow.' });
    if (cl?.flagged) bl.push({ k: 'clean', pts: 10, t: `${num(cl.n || 0)} computers unseen for 90+ days still counted`, d: 'They inflate install counts until they\'re cleaned up.' });
    if (got.feeds != null && got.feeds < 9.5) bl.push({ k: 'feeds', pts: lost('feeds'), t: 'Connectors or Extenders not fully working', d: tp('connectors')?.note || 'Cloud and SaaS data may be missing.' });
    if (got.agents != null && got.agents < 9.5) bl.push({ k: 'agents', pts: lost('agents'), t: 'Older Snow agents on some devices', d: tp('agents')?.note || 'Usage data for savings is less reliable.' });
    bl.sort((a, b) => b.pts - a.pts);
    const freshOk = got.fresh == null || got.fresh >= 12, covOk = pct != null && pct >= 80;
    const elp = { ok: covOk && freshOk && lic > 0, why: !covOk ? 'Not enough devices reporting' : !freshOk ? 'Data not fresh' : !(lic > 0) ? (lic == null ? 'Licences not read' : 'No licences entered') : 'Data is good enough' };
    const sav = { ok: covOk && freshOk && (got.agents == null || got.agents >= 6), why: !covOk ? 'Not enough devices reporting' : !freshOk ? 'Data not fresh' : (got.agents != null && got.agents < 6) ? 'Too many old agents' : 'Data is good enough' };
    return { score, band: RD_BAND(score), parts, blockers: bl, pct, lic, agr, elp, sav, qbr: r.t != null && r.e != null };
  }
  const IL = { q: '', show: 'all', plat: 'all', sort: 'ren', dir: 1, open: null };
  // £ on spare licences across the book (10 Dec 2026): one line per customer whose licence position has been read
  const IB = { map: {}, loaded: false, busy: false };
  const moneyOf = (r) => { const b = IB.map[r.key]; if (!b || !b.money) return null; const m = b.money.GBP || Object.values(b.money)[0]; return m ? { reduce: m.reduce || 0, reuse: m.reuse || 0, cur: b.money.GBP ? 'GBP' : Object.keys(b.money)[0], other: Object.keys(b.money).length > 1 } : null; };
  async function loadBook() {
    if (IB.busy) return; IB.busy = true;
    try { const keys = rows().filter((r) => r.plat === 'atlas').map((r) => r.key).join(','); const res = await P().api('/api/elp/book?keys=' + encodeURIComponent(keys)); IB.map = Object.fromEntries((res.items || []).map((i) => [i.key, i])); } catch { /* the tab works without it */ }
    IB.loaded = true; IB.busy = false;
    if (tab === 'intel' && !ELP.key) { if (document.activeElement?.id === 'nlIQ') drawIntel(true); else drawIntel(); }
  }
  const ISHOW = [
    ['all', 'All', () => true],
    ['g', 'Ready', (r) => r.rd.band === 'g'], ['a', 'Nearly', (r) => r.rd.band === 'a'], ['r', 'Not ready', (r) => r.rd.band === 'r'],
    ['elp', 'Licence position ready', (r) => r.rd.elp.ok], ['sav', 'Savings ready', (r) => r.rd.sav.ok],
    ['ren', 'Renewing in 120 days', (r) => r.ren && r.ren.n <= 120],
    ['money', '£ to reduce', (r) => (moneyOf(r)?.reduce || 0) > 0],
    ['renmoney', 'Renewing with £ to reduce', (r) => r.ren && r.ren.n >= 0 && r.ren.n <= 120 && (moneyOf(r)?.reduce || 0) > 0],
  ];
  const ICOLS = [
    ['name', 'Customer', (r) => r.name.toLowerCase()],
    ['rd', 'Report readiness', (r) => r.rd.score ?? 101],
    ['elp', 'Licence position', (r) => -(moneyOf(r)?.reduce || 0) - (r.rd.elp.ok ? 0.5 : 0)],
    ['sav', 'Savings', (r) => (r.rd.sav.ok ? 0 : 1)],
    ['ren', 'Renewal', (r) => (r.ren ? r.ren.n : 9999)],
    ['bl', 'What\'s stopping it', (r) => -(r.rd.blockers[0]?.pts ?? -1)],
  ];
  const rdRing = (s) => { const R = 15, C = 2 * Math.PI * R, b = RD_BAND(s);
    return `<span class="nl-mring ${b}"><svg viewBox="0 0 36 36"><circle cx="18" cy="18" r="${R}" class="bg"/>${s == null ? '' : `<circle cx="18" cy="18" r="${R}" class="fg" style="stroke:${COL[b]};stroke-dasharray:${(C * s / 100).toFixed(1)} ${C.toFixed(1)}"/>`}</svg><b>${s ?? '–'}</b></span>`; };
  const okChip = (o) => `<span class="nl-ichip ${o.ok ? 'ok' : 'no'}" title="${esc(o.why)}">${o.ok ? 'Ready' : 'Not yet'}<small>${o.ok ? '' : esc(o.why)}</small></span>`;
  function intelDetail(r) {
    const rd = r.rd;
    const partHtml = rd.parts.map((p) => { const f = p.got == null ? 0 : p.got / p.max, b = p.got == null ? 'n' : f >= .9 ? 'g' : f >= .5 ? 'a' : 'r';
      return `<div class="nl-pt"><div class="nl-pttop"><b>${esc(p.name)}</b><span>${p.got == null ? 'doesn\'t apply' : `<strong>${Math.round(p.got)}</strong> / ${p.max}`}</span></div><div class="nl-pbar"><i class="${b}" style="width:${p.got == null ? 0 : Math.max(2, 100 * f)}%"></i></div></div>`; }).join('');
    const bl = rd.blockers.length ? rd.blockers.map((b) => `<div class="nl-iblk"><span class="nl-gain t">+${b.pts}</span><div><b>${esc(b.t)}</b><small>${esc(shortLine(b.d))}</small></div></div>`).join('') : '<p class="nl-muted">Nothing is stopping a report.</p>';
    const ren = (r.renAll || []).slice(0, 3).map((x) => `<li>${renCell(x)}</li>`).join('');
    return `<tr class="nl-idet"><td colspan="7"><div class="nl-idetin">
      <div><h4>The parts of the score</h4><div class="nl-cparts">${partHtml}</div></div>
      <div><h4>What's stopping a report</h4>${bl}${ren ? `<h4>Coming up</h4><ul class="nl-iren">${ren}</ul>` : ''}</div>
      <div class="nl-iacts"><h4>For this customer</h4>
        <button class="nl-btn" data-cust="${esc(r.name)}">${I.chev || ''}Customer page</button>
        ${r.plat === 'atlas' ? `<button class="nl-btn glow" data-ielp="${esc(r.key)}">${I.pack}Licence position</button>` : ''}
        ${r.t != null ? `<button class="nl-btn" data-techpack="${esc(r.key)}">${I.pack}Technical health pack</button>` : ''}
        ${r.plat === 'atlas' ? `<button class="nl-btn" data-report-name="${esc(r.name)}">${I.report || I.pack}Customer report</button>` : ''}
        <form class="nl-ian" data-anform="${esc(r.key)}"><label>Intelligence consultant / analyst <small>optional</small></label><div><input name="an" list="nlAnList" maxlength="60" autocomplete="off" placeholder="Nobody yet" value="${esc(AN.map[r.key] || '')}"><button class="nl-btn" type="submit">Save</button></div><datalist id="nlAnList">${[...new Set(Object.values(AN.map))].map((n) => `<option value="${esc(n)}">`).join('')}</datalist></form>
        <small class="nl-muted">Blockers to fix are on the customer page's Path to green, for SAM Technical.</small></div>
    </div></td></tr>`;
  }
  // ---- Licence position (9 Dec 2026): Snow's own compliance figures for every application with a licence entered
  const ELP = { key: null, st: null, q: '', show: 'all', pub: '', sort: 'pos', dir: 1, timer: null, more: false };
  const money = (v, cur) => { if (v == null || isNaN(v)) return '–'; try { return new Intl.NumberFormat('en-GB', { style: 'currency', currency: cur || 'GBP', maximumFractionDigits: 0 }).format(v); } catch { return num(Math.round(v)) + (cur ? ' ' + cur : ''); } };
  const signed = (n) => (n == null ? '–' : n > 0 ? '+' + num(n) : num(n));
  function elpSummary(apps) {
    const scored = apps.filter((a) => a.position != null && !a.noLicenceNeeded);
    const curs = {}; apps.forEach((a) => { if (a.currency) curs[a.currency] = (curs[a.currency] || 0) + 1; });
    const cur = Object.keys(curs).sort((a, b) => curs[b] - curs[a])[0] || 'GBP';
    const short = scored.filter((a) => a.position < 0), over = scored.filter((a) => a.position > 0);
    const pubs = {}; apps.forEach((a) => { const p = a.publisher || 'Unknown publisher'; const x = pubs[p] || (pubs[p] = { name: p, apps: 0, short: 0, unitsShort: 0, unitsOver: 0, cost: 0 }); x.apps++; if (a.position < 0) { x.short++; x.unitsShort -= a.position; } if (a.position > 0) x.unitsOver += a.position; if (!a.currency || a.currency === cur) x.cost += a.cost || 0; });
    const inCur = (a) => !a.currency || a.currency === cur;
    const reduce = apps.filter(inCur).reduce((n, a) => n + (a.reduceValue || 0), 0), reuse = apps.filter(inCur).reduce((n, a) => n + (a.reuseValue || 0), 0), check = apps.filter(inCur).reduce((n, a) => n + (a.checkValue || 0), 0);
    return { cur, reduce, reuse, check, checkApps: apps.filter((a) => a.checkValue > 0), reduceApps: apps.filter((a) => a.reduceValue > 0), reuseApps: apps.filter((a) => a.reuseValue > 0), scored, short, over, okApps: scored.filter((a) => a.position >= 0).length, unitsShort: short.reduce((n, a) => n - a.position, 0), unitsOver: over.reduce((n, a) => n + a.position, 0),
      cost: apps.filter((a) => !a.currency || a.currency === cur).reduce((n, a) => n + (a.cost || 0), 0), otherCur: Object.keys(curs).filter((c) => c !== cur),
      eos: apps.filter((a) => (a.endOfSupport || a.endOfLife) && (a.needed || 0) > 0), incomplete: apps.filter((a) => a.incomplete > 0), expired: apps.filter((a) => a.subsExpired > 0),
      ending: apps.filter((a) => a.subsEnding && daysTo(a.subsEnding) <= 90), pubs: Object.values(pubs).sort((a, b) => b.unitsShort - a.unitsShort || b.cost - a.cost) };
  }
  async function elpLoad(start) {
    const key = ELP.key; if (!key) return;
    clearTimeout(ELP.timer);
    try { ELP.st = await P().api('/api/elp?key=' + encodeURIComponent(key), start ? 'POST' : 'GET'); }
    catch (e) { ELP.st = { ok: false, error: e.message }; }
    if (ELP.key !== key || tab !== 'intel') return;
    drawIntel();
    if (ELP.st?.running) ELP.timer = setTimeout(() => elpLoad(false), 2500);
  }
  function elpView() {
    const r = rows().find((x) => x.key === ELP.key), name = r?.name || 'Customer', st = ELP.st, d = st?.data, apps = d?.apps || [];
    const back = '<button class="nl-btn" data-ielpback>‹ Intelligence</button>';
    const run = st?.running, pr = st?.progress;
    const prog = run ? `<div class="nl-panel nl-elprun"><b>Reading the licence position from Snow Atlas…</b><div class="nl-pbar"><i class="g" style="width:${pr?.total ? Math.max(3, Math.round(100 * pr.done / pr.total)) : 3}%"></i></div>
      <small>${pr?.phase === 'licences' ? `Reading licences: page ${pr.done} of ${pr.total}` : pr?.phase === 'applications' ? `Checking applications: ${num(pr.done)} of ${num(pr.total)}` : 'Signing in…'} · ${Math.floor((pr?.seconds || 0) / 60)}m ${(pr?.seconds || 0) % 60}s. Large customers can take 10 minutes or more; you can leave this page and come back.</small></div>` : '';
    const err = st?.error ? `<div class="nl-panel nl-elperr">${esc(st.error)}</div>` : st?.busyOther ? '<div class="nl-panel nl-elperr">Another customer\'s licence position is being read. This one can start when it has finished.</div>' : '';
    const acts = `<div class="nl-elpacts">${d ? `<button class="nl-btn glow" data-elppdf${run ? ' disabled' : ''}>${I.pack}Licence position PDF</button>` : ''}<button class="nl-btn" data-elpgo${run ? ' disabled' : ''}>${d ? 'Read it again' : 'Read the licence position'}</button></div>`;
    const head = `<div class="nl-head"><div>${back}<h1>Licence position<span class="nl-prevtag">Preview</span></h1><p>${esc(name)}${d ? ` · read ${esc(new Date(d.builtAt).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }))}${d.demo ? ' · sample data' : ''}` : ''}</p></div>${acts}</div>`;
    if (!d) return `${head}${err}${prog}${run ? '' : `<div class="nl-panel nl-elpempty"><h3>No licence position read yet</h3><p>ORBIT reads every licence entered in this customer's Snow Atlas, then Snow's own compliance figures for each application. It's read-only and runs in the background.</p></div>`}`;
    const S = elpSummary(apps);
    const f = { all: () => true, short: (a) => a.position < 0, over: (a) => a.position > 0, reduce: (a) => a.reduceValue > 0, reuse: (a) => a.reuseValue > 0, check: (a) => a.checkValue > 0, eos: (a) => (a.endOfSupport || a.endOfLife) && (a.needed || 0) > 0, flags: (a) => a.incomplete > 0 || a.subsExpired > 0 || (a.subsEnding && daysTo(a.subsEnding) <= 90) }[ELP.show] || (() => true);
    let list = apps.filter((a) => f(a) && (!ELP.pub || (a.publisher || 'Unknown publisher') === ELP.pub) && (!ELP.q || `${a.name} ${a.publisher}`.toLowerCase().includes(ELP.q)));
    const SK = { pub: (a) => (a.publisher || '~').toLowerCase(), app: (a) => (a.name || '~').toLowerCase(), need: (a) => a.needed ?? -1, cov: (a) => a.covered ?? -1, pos: (a) => a.position ?? 1e9, cost: (a) => a.cost || 0, save: (a) => -((a.reduceValue || 0) + (a.reuseValue || 0) + (a.checkValue || 0) / 1e6) };
    const sk = SK[ELP.sort] || SK.pos; list.sort((a, b) => { const x = sk(a), y = sk(b); return (typeof x === 'string' ? x.localeCompare(y) : x - y) * ELP.dir || (a.name || '').localeCompare(b.name || ''); });
    const shown = ELP.more ? list : list.slice(0, 200);
    const th = (k, t, c) => `<th data-elpsort="${k}" class="${ELP.sort === k ? 'on' : ''}${c ? ' ' + c : ''}">${t}${ELP.sort === k ? `<span class="nl-arr">${ELP.dir > 0 ? '↑' : '↓'}</span>` : ''}</th>`;
    const flags = (a) => [a.position < 0 ? '' : '', (a.endOfSupport || a.endOfLife) ? '<span class="nl-tag a">End of support</span>' : '', a.incomplete ? `<span class="nl-tag a" title="Licences missing details Snow needs">${a.incomplete} incomplete</span>` : '', a.subsExpired ? `<span class="nl-tag r">${a.subsExpired} expired subscription${a.subsExpired === 1 ? '' : 's'}</span>` : '', a.subsEnding && daysTo(a.subsEnding) <= 90 ? `<span class="nl-tag a">Subscription ends ${esc(dText(a.subsEnding))}</span>` : '', a.error ? `<span class="nl-tag n" title="Snow didn't return figures for this application">${esc(a.error)}</span>` : ''].join('');
    const pct = S.scored.length ? Math.round(100 * S.okApps / S.scored.length) : null;
    return `${head}${err}${prog}
      <div class="nl-itiles"><div class="nl-itile ${pct == null ? 'n' : pct >= 90 ? 'g' : pct >= 70 ? 'a' : 'r'}"><b>${pct ?? '–'}${pct != null ? '%' : ''}</b><span>Fully licensed</span><small>${num(S.okApps)} of ${num(S.scored.length)} applications</small></div>
        <div class="nl-itile r" data-elpshow="short"><b>${num(S.short.length)}</b><span>Short</span><small>${num(S.unitsShort)} licences short in total</small></div>
        <div class="nl-itile g" data-elpshow="reduce" title="Spare subscriptions, plus the maintenance on spare perpetual licences: money that can come off at renewal"><b>${money(S.reduce, S.cur)}</b><span>Reduce at renewal</span><small>${num(S.reduceApps.length)} application${S.reduceApps.length === 1 ? '' : 's'} with spare subscriptions or maintenance</small></div>
        <div class="nl-itile x" data-elpshow="reuse" title="Spare perpetual licences, already paid for: reuse them instead of buying new"><b>${money(S.reuse, S.cur)}</b><span>Available to reuse</span><small>${num(S.reuseApps.length)} application${S.reuseApps.length === 1 ? '' : 's'}${S.check > 0 ? ` · <span role="button" tabindex="0" data-elpshow="check" class="nl-elpchk">+ ${money(S.check, S.cur)} to check first</span>` : ''}</small></div></div>
      <div class="nl-panel nl-bar"><input id="nlEQ" placeholder="Search applications or publishers" value="${esc(ELP.q)}" autocomplete="off">
        <div class="nl-chips">${[['all', 'All', apps.length], ['short', 'Short', S.short.length], ['over', 'Surplus', S.over.length], ['reduce', '£ to reduce', S.reduceApps.length], ['reuse', '£ to reuse', S.reuseApps.length], ['check', 'Nothing installed', S.checkApps.length], ['eos', 'End of support', S.eos.length], ['flags', 'Licence issues', apps.filter((a) => a.incomplete > 0 || a.subsExpired > 0 || (a.subsEnding && daysTo(a.subsEnding) <= 90)).length]].map(([k, t, n]) => `<button data-elpshow="${k}" class="${ELP.show === k ? 'on' : ''}">${t}<b>${num(n)}</b></button>`).join('')}</div>
        <select id="nlEPub" class="nl-elpsel"><option value="">All publishers (${S.pubs.length})</option>${S.pubs.map((p) => `<option value="${esc(p.name)}"${ELP.pub === p.name ? ' selected' : ''}>${esc(p.name)} · ${p.apps}</option>`).join('')}</select></div>
      <div class="nl-panel nl-tablewrap"><table class="nl-table nl-clean nl-elpt"><thead><tr>${th('pub', 'Publisher')}${th('app', 'Application')}<th>Metric</th>${th('need', 'Needed', 'n')}${th('cov', 'Covered', 'n')}${th('pos', 'Position', 'n')}${th('save', '£ spare', 'n')}${th('cost', 'Licence spend', 'n')}<th></th></tr></thead><tbody>
        ${shown.map((a) => `<tr><td>${esc(a.publisher || '–')}</td><td><b>${esc(a.name || 'Unknown application')}</b>${a.platform ? `<small>${esc(a.platform)}</small>` : ''}</td><td class="nl-muted">${esc(a.metric || '–')}</td>
          <td class="n">${a.needed == null ? '–' : num(a.needed)}</td><td class="n">${a.covered == null ? '–' : num(a.covered)}</td>
          <td class="n"><span class="nl-pos ${a.position == null ? '' : a.position < 0 ? 'r' : a.position > 0 ? 'g' : 'z'}">${signed(a.position)}</span></td>
          <td class="n nl-elpsave">${a.reduceValue > 0 ? `<b>${money(a.reduceValue, a.currency || S.cur)}</b><small>${a.reduceUnits > 0 ? 'reduce · ' + num(a.reduceUnits) : 'maintenance to cut'}</small>` : ''}${a.reuseValue > 0 ? `<b class="u">${money(a.reuseValue, a.currency || S.cur)}</b><small>reuse · ${num(a.reuseUnits)}</small>` : ''}${a.checkValue > 0 ? `<b class="c">${money(a.checkValue, a.currency || S.cur)}</b><small>nothing installed · check first</small>` : ''}${!(a.reduceValue > 0) && !(a.reuseValue > 0) && !(a.checkValue > 0) ? '–' : ''}</td>
          <td class="n">${a.cost ? money(a.cost, a.currency || S.cur) : '–'}</td><td class="nl-elpflags">${flags(a)}</td></tr>`).join('') || '<tr><td colspan="9" class="nl-empty">No applications match.</td></tr>'}
      </tbody></table>${list.length > shown.length ? `<button class="nl-btn nl-elpmore" data-elpmore>Show all ${num(list.length)}</button>` : ''}</div>
      <p class="nl-muted nl-inote"><b>What's included:</b> every application with a licence entered in this customer's Snow Atlas, with Snow's own compliance calculation (needed, covered, and the position: minus is short, plus is spare). Software installed with no licence entered isn't included yet: Snow's API doesn't list it. <b>£ spare</b> uses the cost per licence entered in Snow: <b>reduce at renewal</b> is spare subscriptions plus the maintenance on spare perpetual licences; <b>available to reuse</b> is spare perpetual licences, already paid for. Spare is counted against subscriptions first. <b>Check first</b>: licences where Snow counts nothing installed, usually an old version or a licence linked to the wrong application, so they're kept out of the totals until someone checks. Licence spend entered: ${money(S.cost, S.cur)} across ${num(d.licences)} licence records${S.otherCur.length ? `; totals are in ${esc(S.cur)} only` : ''}.</p>`;
  }
  function intelChanges() {
    const sw = CH.d?.sweep, lic = chItems('lic'), N = CH.allIntel ? 99 : 5;
    const swLine = sw && sw.ready ? `<div class="nl-chsweep"><span><b>Weekly read:</b> ${sw.fresh} of ${sw.ready} Snow Atlas customers read in the last 7 days · ${sw.running ? 'reading one now' : sw.now ? 'reading all now' : sw.on ? `runs each night from ${String(sw.from).padStart(2, '0')}:00 to ${String(sw.to).padStart(2, '0')}:00 while ORBIT is open` : 'switched off'}</span>${sw.now || sw.fresh >= sw.ready ? '' : '<button type="button" class="nl-btn" data-elpsweep>Read all now</button>'}</div>` : '';
    const body = !CH.d ? '<div class="nl-wait">Comparing licence positions with last week…</div>'
      : lic.length ? lic.slice(0, N).map((x) => chRow(x, `data-ielp="${esc(x.key)}"`)).join('') + (lic.length > 5 ? `<button type="button" class="nl-btn nl-chmore" data-chmorei>${CH.allIntel ? 'Show fewer' : `Show all ${lic.length}`}</button>` : '')
      : '<div class="nl-empty">No licence changes this week. Changes show once a customer has two weekly reads.</div>';
    return `<div class="nl-panel nl-ichg"><h3>What changed this week<small>new shortfalls, bigger shortfalls, software newly past end of support, shortfalls now covered</small></h3>${body}${swLine}</div>`;
  }
  function intelMoney(all, soon) {
    const atlas = all.filter((r) => r.plat === 'atlas'), read = atlas.filter((r) => moneyOf(r));
    if (!read.length) return `<div class="nl-panel nl-imoney nl-imoney0"><b>£ on spare licences</b><span>${IB.loaded ? 'No licence positions read yet. Open a Snow Atlas customer below and press Licence position: what can come off at renewal and what can be reused adds up here.' : 'Loading…'}</span></div>`;
    const gb = read.filter((r) => moneyOf(r).cur === 'GBP'), sum = (xs, k) => xs.reduce((n, r) => n + moneyOf(r)[k], 0);
    const red = sum(gb, 'reduce'), reu = sum(gb, 'reuse'), chk = gb.reduce((n, r) => n + (IB.map[r.key].money.GBP?.check || 0), 0), sn = gb.filter((r) => soon.includes(r) && moneyOf(r).reduce > 0), snv = sum(sn, 'reduce');
    const otherCur = read.length - gb.length + gb.filter((r) => moneyOf(r).other).length;
    return `<div class="nl-panel nl-imoney"><div class="nl-imt"><small>Reduce at renewal</small><b>${money(red, 'GBP')}</b><span>spare subscriptions and maintenance</span></div>
      <div class="nl-imt"><small>Available to reuse</small><b>${money(reu, 'GBP')}</b><span>spare perpetual licences, already paid for</span></div>
      <button class="nl-imt nl-imtb" data-ishow="renmoney"><small>Renewing in 120 days</small><b>${money(snv, 'GBP')}</b><span>${sn.length ? `could come off ${sn.length} renewal${sn.length === 1 ? '' : 's'}` : 'nothing to reduce on upcoming renewals'}</span></button>
      <p>From the licence positions read so far: ${read.length} of ${atlas.length} Snow Atlas customers.${chk > 0 ? ` Not counted: ${money(chk, 'GBP')} on licences with nothing installed (check first).` : ''}${otherCur ? ' Totals are in GBP only; some licences are in other currencies.' : ''} Each customer's figure is on its row; open Licence position to read or refresh one.</p></div>`;
  }
  function drawIntel(keepFocus) {
    if (ELP.key) {
      if (keepFocus && document.activeElement?.id === 'nlEQ') { const pos = document.activeElement.selectionStart; $('nlIntel').innerHTML = elpView(); const q = $('nlEQ'); if (q) { q.focus(); q.setSelectionRange(pos, pos); } return; }
      $('nlIntel').innerHTML = elpView(); return;
    }
    if (!IB.loaded && !IB.busy) loadBook();
    if (!CH.d && !CH.busy) loadChanges();
    const all = rows().map((r) => ({ ...r, rd: readiness(r) }));
    const f = ISHOW.find((s) => s[0] === IL.show)[2];
    const list = all.filter((r) => f(r) && (IL.plat === 'all' || r.plat === IL.plat) && (!IL.q || r.name.toLowerCase().includes(IL.q)));
    const c = ICOLS.find((x) => x[0] === IL.sort) || ICOLS[4];
    list.sort((a, b) => { const x = c[2](a), y = c[2](b); return (typeof x === 'string' ? x.localeCompare(y) : x - y) * IL.dir || a.name.localeCompare(b.name); });
    const n = (b) => all.filter((r) => r.rd.band === b).length, scored = all.filter((r) => r.rd.score != null);
    const avg = scored.length ? Math.round(scored.reduce((a, r) => a + r.rd.score, 0) / scored.length) : null;
    const soon = all.filter((r) => r.ren && r.ren.n >= 0 && r.ren.n <= 120), soonNot = soon.filter((r) => r.rd.band !== 'g').length;
    const tile = (b, label, sub, show) => `<button class="nl-itile ${b}${IL.show === show ? ' on' : ''}" data-ishow="${show}"><b>${b === 'x' ? soon.length : n(b)}</b><span>${label}</span><small>${sub}</small></button>`;
    const body = `<div class="nl-panel nl-tablewrap"><table class="nl-table nl-clean nl-itable"><thead><tr>${ICOLS.map(([k, t]) => `<th data-isort="${k}" class="${IL.sort === k ? 'on' : ''}">${t}${IL.sort === k ? `<span class="nl-arr">${IL.dir > 0 ? '↑' : '↓'}</span>` : ''}</th>`).join('')}<th></th></tr></thead><tbody>
      ${list.map((r) => `<tr data-iopen="${esc(r.key)}" class="${IL.open === r.key ? 'open' : ''}"><td class="nl-cname"><b>${esc(r.name)}</b><small>${platName[r.plat] || r.plat}${r.devices != null ? ' · ' + num(r.devices) + ' devices' : ''}${AN.map[r.key] ? ' · ' + esc(AN.map[r.key]) : ''}</small></td>
        <td><span class="nl-tscore">${rdRing(r.rd.score)}<small><i class="${r.rd.band}">${RD_WORD[r.rd.band]}</i>${r.rd.pct != null ? ` · ${r.rd.pct}% reporting` : ''}</small></span></td>
        <td>${r.rd.score == null ? '<span class="nl-muted">–</span>' : okChip(r.rd.elp)}${moneyOf(r) ? `<small class="nl-imon" title="From the licence position read ${esc(new Date(IB.map[r.key].builtAt).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' }))}">${moneyOf(r).reduce > 0 ? `<b>${money(moneyOf(r).reduce, moneyOf(r).cur)}</b> to reduce` : 'Nothing to reduce'}${moneyOf(r).reuse > 0 ? ` · ${money(moneyOf(r).reuse, moneyOf(r).cur)} to reuse` : ''}</small>` : ''}</td><td>${r.rd.score == null ? '<span class="nl-muted">–</span>' : okChip(r.rd.sav)}</td>
        <td>${renCell(r.ren)}</td>
        <td>${r.rd.blockers[0] ? `<span class="nl-next"><em class="t">+${r.rd.blockers[0].pts} pts</em><span>${esc(r.rd.blockers[0].t)}${r.rd.blockers.length > 1 ? ` <small class="nl-muted">+${r.rd.blockers.length - 1} more</small>` : ''}</span></span>` : (r.rd.score == null ? '<span class="nl-muted">No data yet</span>' : '<span class="nl-muted">Nothing</span>')}</td>
        <td class="nl-chev">${IL.open === r.key ? '⌄' : '›'}</td></tr>${IL.open === r.key ? intelDetail(r) : ''}`).join('') || '<tr><td colspan="7" class="nl-empty">No customers match.</td></tr>'}
      </tbody></table></div>`;
    if (keepFocus && $('nlIntelBody')) { $('nlIntelBody').innerHTML = body; return; }
    $('nlIntel').innerHTML = `<div class="nl-head"><div><h1>Intelligence<span class="nl-prevtag">Preview</span></h1><p>Report readiness: can we produce a licence position, savings report or renewal pack we can trust this month? ${scored.length} customers scored${avg != null ? ` · average ${avg}` : ''}.</p></div></div>
      <div class="nl-itiles">${tile('g', 'Ready', '80 or more: good to report on', 'g')}${tile('a', 'Nearly', '60 to 79: check the blockers first', 'a')}${tile('r', 'Not ready', 'Under 60: the data needs fixing', 'r')}${tile('x', 'Renewing in 120 days', soon.length ? `${soonNot} of them not ready yet` : 'none coming up', 'ren')}</div>
      ${intelMoney(all, soon)}
      ${intelChanges()}
      ${intelNextHtml(all)}
      <div class="nl-panel nl-bar"><input id="nlIQ" placeholder="Search customers" value="${esc(IL.q)}" autocomplete="off">
        <div class="nl-chips">${ISHOW.filter(([k]) => k !== 'renmoney' || IL.show === k).map(([k, t, fn]) => `<button data-ishow="${k}" class="${IL.show === k ? 'on' : ''}">${t}<b>${all.filter(fn).length}</b></button>`).join('')}</div>
        <div class="nl-chips">${['all', 'atlas', 'spe', 'hosted'].map((k) => `<button data-iplat="${k}" class="${IL.plat === k ? 'on' : ''}">${k === 'all' ? 'All' : platName[k]}</button>`).join('')}</div></div>
      <div id="nlIntelBody">${body}</div>
      <p class="nl-muted nl-inote"><b>Preview:</b> this tab is still being shaped with the SAM Intelligence team, so the score and its weights may change. How it's worked out: devices reporting (30: full at 90%+), fresh data (15), licences and contracts entered in Snow (25), computers unseen for 90+ days cleaned up (10), connectors and Extenders working (10, Atlas only), current Snow agents (10). Parts that don't apply are left out.</p>`;
  }
  function onIntel(e) {
    const el = e.target.closest('[data-ielp]'); if (el) { e.stopPropagation(); ELP.key = el.dataset.ielp; ELP.st = null; ELP.q = ''; ELP.show = 'all'; ELP.pub = ''; ELP.more = false; $('nlIntel').innerHTML = '<div class="nl-wait">Opening the licence position…</div>'; window.scrollTo(0, 0); $('nlPages').scrollTop = 0; elpLoad(false); return; }
    if (ELP.key) {
      if (e.target.closest('[data-ielpback]')) { CH.at = 0; }
      if (e.target.closest('[data-ielpback]')) { ELP.key = null; clearTimeout(ELP.timer); IB.loaded = false; drawIntel(); return; }
      if (e.target.closest('[data-elpgo]')) { ELP.st = { ...(ELP.st || {}), running: true, error: null, progress: { phase: 'starting', done: 0, total: 0, seconds: 0 } }; drawIntel(); elpLoad(true); return; }
      const pdf = e.target.closest('[data-elppdf]'); if (pdf) { P().S.elpPack?.(ELP.key, pdf); return; }
      const sh = e.target.closest('[data-elpshow]'); if (sh) { ELP.show = ELP.show === sh.dataset.elpshow && sh.classList.contains('nl-itile') ? 'all' : sh.dataset.elpshow; drawIntel(); return; }
      const so = e.target.closest('[data-elpsort]'); if (so) { ELP.dir = ELP.sort === so.dataset.elpsort ? -ELP.dir : 1; ELP.sort = so.dataset.elpsort; drawIntel(); return; }
      if (e.target.closest('[data-elpmore]')) { ELP.more = true; drawIntel(); }
      return;
    }
    if (e.target.closest('[data-dnmorei]')) { DN.intelAll = !DN.intelAll; drawIntel(); return; }
    if (e.target.closest('[data-anform] button, [data-anform] input')) return;
    if (e.target.closest('[data-chmorei]')) { CH.allIntel = !CH.allIntel; drawIntel(); return; }
    if (e.target.closest('[data-elpsweep]')) { if (confirm('Read every Snow Atlas customer\'s licence position now? It goes one customer at a time with a pause between each, so it stays gentle on Snow\'s limits, but it can take a few hours. ORBIT needs to stay open.')) { P().api('/api/elp/sweep', 'POST').then((r) => { if (r?.error) alert(r.error); CH.at = 0; loadChanges(true); }).catch((er) => alert(er.message)); } return; }
    if (e.target.closest('.nl-idet')) return;   // the open row's own buttons are handled by ORBIT's usual clicks
    const s = e.target.closest('[data-ishow]'); if (s) { IL.show = IL.show === s.dataset.ishow && s.classList.contains('nl-itile') ? 'all' : s.dataset.ishow; drawIntel(); return; }
    const pl = e.target.closest('[data-iplat]'); if (pl) { IL.plat = pl.dataset.iplat; drawIntel(); return; }
    const th = e.target.closest('[data-isort]'); if (th) { IL.dir = IL.sort === th.dataset.isort ? -IL.dir : 1; IL.sort = th.dataset.isort; drawIntel(true); return; }
    const o = e.target.closest('[data-iopen]'); if (o) { const jump = o.dataset.dnjump; IL.open = jump ? o.dataset.iopen : IL.open === o.dataset.iopen ? null : o.dataset.iopen; if (jump) { IL.show = 'all'; IL.q = ''; IL.plat = 'all'; drawIntel(); setTimeout(() => document.querySelector(`#nlIntel tr[data-iopen="${CSS.escape(IL.open)}"]`)?.scrollIntoView({ behavior: 'smooth', block: 'start' }), 30); } else drawIntel(true); }
  }

  // ------------------------------------------------------------ Customers: one table, three views
  const SHOW = [
    ['all', 'All', () => true],
    ['attn', 'Needs attention', (r) => (r.t != null && r.t < 75) || (r.e != null && r.e < 75)],
    ['techred', 'Technical red', (r) => r.t != null && r.t < 50],
    ['engred', 'Engagement red', (r) => r.e != null && r.e < 50],
    ['renew', 'Renewing in 90 days', (r) => r.ren && r.ren.n <= 90],
    ['green', 'Both green', (r) => r.t >= 75 && r.e >= 75],
  ];
  const COLS = [
    ['name', 'Customer', (r) => r.name.toLowerCase()],
    ['plat', 'Platform', (r) => r.plat],
    ['t', 'Technical', (r) => r.t ?? 101],
    ['e', 'Engagement', (r) => r.e ?? 101],
    ['ren', 'Renewal', (r) => (r.ren ? r.ren.n : 9999)],
    ['cases', 'ServiceNow cases', (r) => -r.cases],
    ['next', 'Next best action', (r) => -(r.next?.gain ?? -1)],
  ];
  // Clean table (7 Dec 2026, Rob): each score shows its own weekly change; renewals say "Renews in…" / "Expired…";
  // cases are blank when there are none; next action is "+N pts" over one line of text.
  const miniRing = (s) => { const r = 15, C = 2 * Math.PI * r, b = band(s);
    return `<span class="nl-mring ${b}"><svg viewBox="0 0 36 36"><circle cx="18" cy="18" r="${r}" class="bg"/>${s == null ? '' : `<circle cx="18" cy="18" r="${r}" class="fg" style="stroke:${COL[b]};stroke-dasharray:${(C * s / 100).toFixed(1)} ${C.toFixed(1)}"/>`}</svg><b>${s ?? '–'}</b></span>`; };
  function tScore(s, w) {
    let side = '';
    if (s != null && w) {
      side = `<span class="${w > 0 ? 'up' : 'dn'}">${w > 0 ? '▲' : '▼'} ${Math.abs(w)}</span> this week`;
      const b = band(s); if (band(s - w) !== b) side += `<i class="${b}">${w > 0 ? 'Into' : 'Down to'} ${BAND[b].toLowerCase()}</i>`;
    }
    return `<span class="nl-tscore">${miniRing(s)}${side ? `<small>${side}</small>` : ''}</span>`;
  }
  const inWords = (n) => (n === 0 ? 'today' : n < 31 ? `in ${n} day${n === 1 ? '' : 's'}` : n < 365 ? `in ${Math.round(n / 30.4)} month${Math.round(n / 30.4) === 1 ? '' : 's'}` : 'in over a year');
  // Which licence it is (7 Dec 2026, Rob): first name, "Snow Atlas" dropped to keep it short, "+N more" when several end the same day
  const renWhat = (x) => {
    const ns = String(x.name || '').split(', ').filter(Boolean); if (!ns.length) return '';
    const cut = ns[0].replace(/^Snow( Atlas)?\s+/i, ''), first = /\s/.test(cut) ? cut : ns[0];   // keep "Snow licence" whole
    return `<span class="nl-rwhat" title="${esc(ns.join('\n'))}"><span>${esc(first)}</span>${ns.length > 1 ? `<b>+${ns.length - 1} more</b>` : ''}</span>`;
  };
  function renCell(x) {
    if (!x) return '<span class="nl-muted">–</span>';
    if (x.n < 0) return `<span class="nl-renew gone"><em>Expired ${-x.n} day${x.n === -1 ? '' : 's'} ago</em>${renWhat(x)}<small>Was due ${dText(x.ends)}</small></span>`;
    const c = x.n <= 30 ? 'now' : x.n <= 90 ? 'soon' : '';
    return `<span class="nl-renew ${c}"><em>Renews ${inWords(x.n)}</em>${renWhat(x)}<small>${dText(x.ends)}</small></span>`;
  }
  function drawList(keepFocus) {
    const all = rows();
    const f = SHOW.find((s) => s[0] === L.show)[2];
    const list = all.filter((r) => f(r) && (L.plat === 'all' || r.plat === L.plat) && (!L.q || r.name.toLowerCase().includes(L.q) || (r.where || '').toLowerCase().includes(L.q)));
    const c = COLS.find((x) => x[0] === L.sort) || ['wk', '', (r) => -Math.abs(r.move || 0)];   // 'wk': Home's "Moved this week › See all"
    list.sort((a, b) => { const x = c[2](a), y = c[2](b); return (typeof x === 'string' ? x.localeCompare(y) : x - y) * L.dir || a.name.localeCompare(b.name); });
    const green = all.filter((r) => r.t >= 75 && r.e >= 75).length;
    const plat = (r) => `<span class="nl-plat ${r.plat}">${platName[r.plat] || r.plat}</span>`;
    const ren = (r) => (r.ren ? `<span class="nl-ren ${r.ren.n <= 45 ? 'r' : r.ren.n <= 90 ? 'a' : ''}"><b>${r.ren.n < 0 ? 'Lapsed' : r.ren.n + ' days'}</b><small>${dText(r.ren.ends)}</small></span>` : '<span class="nl-muted">–</span>');
    const next = (r) => (r.next ? `<span class="nl-next" title="${esc(r.next.t)}"><em class="${r.next.s}">${r.next.gain != null ? '+' + r.next.gain + ' pts' : 'Next'} <small>${r.next.s === 't' ? 'tech' : 'eng'}</small></em><span>${esc(r.next.t)}</span></span>` : (r.t == null && r.e == null ? '<span class="nl-muted">No scores yet</span>' : '<span class="nl-muted">On track</span>'));
    let body = '';
    if (L.view === 'table') {
      body = `<div class="nl-panel nl-tablewrap"><table class="nl-table nl-clean"><thead><tr>${COLS.map(([k, t]) => `<th data-sort="${k}" class="${L.sort === k ? 'on' : ''}${k === 'cases' ? ' c' : ''}"${k === 'cases' ? ' title="Open ServiceNow cases for this customer"' : ''}>${t}${L.sort === k ? `<span class="nl-arr">${L.dir > 0 ? '↑' : '↓'}</span>` : ''}</th>`).join('')}<th></th></tr></thead><tbody>
        ${list.map((r) => `<tr data-cust="${esc(r.name)}"><td class="nl-cname"><b>${esc(r.name)}</b><small>${r.devices != null ? num(r.devices) + ' devices · ' : ''}${esc(r.where || '')}</small></td>
          <td>${plat(r)}</td><td>${tScore(r.t, r.tw)}</td><td>${tScore(r.e, r.ew)}</td><td>${renCell(r.ren)}</td>
          <td class="nl-cases">${r.cases ? `<b title="${r.cases} open ServiceNow case${r.cases === 1 ? '' : 's'}">${r.cases}</b>${r.hi ? `<span class="nl-tag r">${r.hi} P1/P2</span>` : ''}` : ''}</td><td>${next(r)}</td><td class="nl-chev">›</td></tr>`).join('') || '<tr><td colspan="8" class="nl-empty">No customers match.</td></tr>'}
        </tbody></table></div>`;
    } else if (L.view === 'cards') {
      body = `<div class="nl-cards">${list.map((r) => `<button class="nl-card" data-cust="${esc(r.name)}"><span class="nl-ctop"><span class="nl-cname"><b>${esc(r.name)}</b><small>${r.devices != null ? num(r.devices) + ' devices · ' : ''}${esc(r.where || '')}</small></span>${plat(r)}</span>
        <span class="nl-ctwo"><span><small>Technical</small>${scoreCell(r.t)}</span><span><small>Engagement</small>${scoreCell(r.e)}</span></span>${next(r)}</button>`).join('') || '<div class="nl-empty">No customers match.</div>'}</div>`;
    } else {
      body = `<div class="nl-panel nl-map" id="nlMap">${P().hmChart(list, { labels: list.filter((r) => r.q && (r.q.k === 'risk' || r.q.k === 'fix')).map((r) => r.key) })}</div>`;
    }
    const filters = `<div class="nl-panel nl-bar">
        <input id="nlQ" placeholder="Search customers" value="${esc(L.q)}" autocomplete="off">
        <div class="nl-chips" data-set="show">${SHOW.map(([k, t, fn]) => `<button data-v="${k}" class="${L.show === k ? 'on' : ''}">${t}<b>${all.filter(fn).length}</b></button>`).join('')}</div>
        <div class="nl-chips" data-set="plat">${['all', 'atlas', 'spe', 'hosted'].map((k) => `<button data-v="${k}" class="${L.plat === k ? 'on' : ''}">${k === 'all' ? 'All' : platName[k]}</button>`).join('')}</div>
        <div class="nl-chips nl-views" data-set="view">${[['table', 'Table'], ['map', 'Map'], ['cards', 'Cards']].map(([k, t]) => `<button data-v="${k}" class="${L.view === k ? 'on' : ''}">${t}</button>`).join('')}</div></div>`;
    // While typing in the search box only the list redraws, so the box keeps its focus
    if (keepFocus && $('nlListBody')) $('nlListBody').innerHTML = body;
    else {
      $('nlList').innerHTML = `<div class="nl-head"><div><h1>Customers</h1><p>${all.length} customers · ${green} green on both scores · ${all.length - green} with work to do</p></div></div>
        ${filters}<div id="nlListBody">${body}</div>`;
    }
    $('nlMap')?.querySelectorAll('.hm-dot').forEach((g) => { g.style.transform = 'translate(var(--fx), var(--fy))'; g.classList.add('in'); });
  }

  // ------------------------------------------------------------ Customer: scores, Path to green, four tabs
  function openCust(name) { if (key(name) !== key(curName || '')) { ctab = 'cases'; detail = null; whatIf.clear(); ptgAll = false; } curName = name; go('cust'); }
  const ring = (s) => { const r = 40, C = 2 * Math.PI * r, b = band(s);
    return `<div class="nl-ring ${b}"><svg viewBox="0 0 92 92"><circle cx="46" cy="46" r="${r}" class="bg"/>${s == null ? '' : `<circle cx="46" cy="46" r="${r}" class="fg" style="stroke:${COL[b]};stroke-dasharray:${(C * s / 100).toFixed(1)} ${C.toFixed(1)}"/>`}</svg><b>${s ?? '–'}</b></div>`; };
  const partRow = (p) => { const got = p.got == null ? null : Math.round(p.got), f = got == null ? 0 : got / p.max, c = got == null ? COL.n : f >= .75 ? COL.g : f >= .5 ? COL.a : COL.r;
    return `<div class="nl-part" title="${esc(p.note || '')}"><span>${esc(p.name)}</span><em>${got == null ? '<small>not read yet</small>' : `${got}<small> / ${p.max}</small>`}</em><div class="nl-pb"><i style="width:${100 * f}%;background:${c}"></i></div><small class="nl-pnote">${esc(p.note || '')}</small></div>`; };
  // Customer page cards (7 Dec 2026): one short line per part, bars coloured by how full they are
  const shortLine = (s) => P().shortLine(s);   // shared with the report (app.js)
  const cardPart = (p) => { const got = p.got == null ? null : Math.round(p.got), f = got == null ? 0 : got / p.max, b = got == null ? 'n' : f >= .75 ? 'g' : f >= .5 ? 'a' : 'r';
    return `<div class="nl-pt" title="${esc(p.full || p.note || '')}"><div class="nl-pttop"><b>${esc(p.name)}</b><span>${got == null ? 'not read yet' : `<strong>${got}</strong> / ${p.max}`}</span></div><div class="nl-pbar"><i class="${b}" style="width:${got == null ? 0 : Math.max(2, 100 * f)}%"></i></div><small>${esc(p.line != null ? p.line : shortLine(p.note))}</small></div>`; };
  // Engagement's parts shown as 4 themes (display only): the list lives in app.js (ENG_THEMES), shared with the customer report
  const engThemes = (parts) => P().engThemes(parts);
  function scoreCard(r, kind) {
    const tech = kind === 'tech', sc = tech ? r.tech : r.eng, s = tech ? r.t : r.e, w = tech ? r.tw : r.ew, need = s != null && s < 75 ? 75 - s : 0;
    if (!sc) return `<div class="nl-panel nl-sc"><p class="nl-empty">No ${tech ? 'technical health' : 'engagement'} score yet.</p></div>`;
    const parts = tech ? (sc.parts || []) : engThemes(sc.parts || []), n = (sc.parts || []).length;
    return `<div class="nl-panel nl-sc nl-click" data-detail="${kind}" title="Open the ${tech ? 'technical' : 'engagement'} detail">
      <div class="nl-ch">${ring(s)}<div><h3>${tech ? 'Technical health' : 'Engagement'}${w ? ' ' + mv(w, 'this week') : ''}</h3><span class="nl-band ${band(s)}">${BAND[band(s)]}</span><p>${need ? `${need} points to green` : 'Green: keep it there'}</p></div></div>
      <div class="nl-cparts">${parts.map(cardPart).join('')}</div>
      <span class="nl-more">Details: ${tech ? 'Extenders, connectors, agents and devices' : `all ${n} parts, who's logging in, licence coverage`} ${I.chev || '→'}</span>
      ${tech && s != null ? `<button class="nl-btn glow nl-tpack" data-techpack="${esc(r.key)}" title="A 5-page PDF for the customer: score, devices and agents, ${r.plat === 'atlas' ? 'Extenders and connectors' : 'data processing'} and 3 months of cases">${I.pack}Technical health pack</button>` : ''}</div>`;
  }
  const actCard = (a, i) => `<div class="nl-act4${a.done ? ' done' : ''}"><div class="nl-a4top"><span class="nl-gain ${a.s}">${a.gain != null ? '+' + a.gain : '•'}</span><span class="nl-kind ${a.s}">${a.s === 't' ? 'Technical' : 'Engagement'}</span><button class="nl-tick" data-tick="${i}" title="${a.done ? 'Not done after all' : 'Mark as done'}"></button></div>
    <b>${esc(a.t)}</b><small>${a.done ? `Ticked ${dText(a.done)} · waiting for the score to update` : esc(shortLine(a.d))}</small></div>`;
  const actRow = (a, i) => `<div class="nl-arow${a.done ? ' done' : ''}"><span class="nl-gain ${a.s}">${a.gain != null ? '+' + a.gain : '•'}</span><b>${esc(a.t)}</b><small>${a.done ? `Ticked ${dText(a.done)}` : esc(shortLine(a.d))}</small><button class="nl-tick" data-tick="${i}" title="${a.done ? 'Not done after all' : 'Mark as done'}"></button></div>`;
  let ptgAll = false;   // Path to green: top 4, or all of it

  function drawCust() {
    const p = P(), d = p.S.data; if (!d || !curName) return;
    const r = findRow(curName);
    const name = r?.name || curName;
    if (detail && r && (detail === 'tech' ? r.tech : r.eng)) { $('nlCust').innerHTML = detail === 'tech' ? techDetail(r) : engDetail(r); return; }
    detail = null;
    const ts = ticketsFor(name), hi = ts.filter((t) => (t.priority || 5) <= 2).length;
    const path = r ? r.path : [], open = path.filter((a) => !a.done);
    const tNeed = r?.t != null && r.t < 75 ? 75 - r.t : 0, eNeed = r?.e != null && r.e < 75 ? 75 - r.e : 0;
    const re = p.mentionRegex(key(name)), hit = (...x) => !!re && re.test(x.join(' '));
    const mails = (d.emails || []).filter((m) => hit(m.title, m.preview, m.from)), chats = (d.chats || []).filter((c) => hit(c.name, c.preview));
    const canReport = r && (d.version?.level || 0) >= 8;
    const tabs = [['cases', 'Cases & issues', ts.length], ['lic', 'Licences & renewals', r?.renAll.length || null], ['contacts', 'Contacts & notes', null], ['msgs', 'Emails & chats', mails.length + chats.length]];
    const scores = r && (r.tech || r.eng) ? `
      <div class="nl-scores">${scoreCard(r, 'tech')}${scoreCard(r, 'eng')}</div>
      <div class="nl-panel nl-ptg"><div class="nl-ptgh"><h3>Path to green</h3><span>${open.length} action${open.length === 1 ? '' : 's'} · ${tNeed || eNeed ? `needs ${[tNeed ? `<b class="t">${tNeed} technical</b>` : '', eNeed ? `<b class="e">${eNeed} engagement</b>` : ''].filter(Boolean).join(' and ')} points to reach green on both` : '<b class="g">green on both scores</b>: anything here keeps it that way'}</span>
          ${path.length > 4 ? `<button class="nl-see" data-ptgall>${ptgAll ? 'Show top 4 ‹' : `See all ${path.length} ›`}</button>` : ''}</div>
        ${path.length ? `<div class="nl-acts4">${path.slice(0, 4).map(actCard).join('')}</div>${ptgAll ? `<div class="nl-arows">${path.slice(4).map((a, j) => actRow(a, j + 4)).join('')}</div>` : ''}` : '<p class="nl-empty">Nothing to fix: everything ORBIT can see is working.</p>'}</div>` :`<div class="nl-panel nl-noscore">ORBIT has no Snow data for <b>${esc(name)}</b> yet, so there are no scores. Cases, emails and notes are below.</div>`;

    $('nlCust').innerHTML = `
      <button class="nl-back" data-go="customers">${I.back}Customers</button>
      <div class="nl-chead"><div><h1>${esc(name)}</h1>
        <div class="nl-meta">${r ? `<span class="nl-plat ${r.plat}">${platName[r.plat]}</span><span>${esc(r.where || '')}</span>${r.devices != null ? `<span>${num(r.devices)} devices</span>` : ''}` : ''}${r?.ren ? `<span>Renews ${dText(r.ren.ends)} (${r.ren.n} days)</span>` : ''}<span>${ts.length} open case${ts.length === 1 ? '' : 's'}${hi ? ` · <b class="nl-red">${hi} P1/P2</b>` : ''}</span></div></div>
        <div class="nl-cacts">${canReport ? `<button class="nl-btn" data-report-name="${esc(name)}">${I.report}Customer report</button>` : ''}${r && p.S.tech?.scores?.[r.key] ? `<button class="nl-btn" data-pack="${esc(r.key)}">${I.pack}Health summary</button>` : ''}${r && path.length ? `<button class="nl-btn glow" data-plan>${I.mail}Email the plan</button>` : ''}</div></div>
      ${scores}
      <div class="nl-ctabs">${tabs.map(([k, t, n]) => `<button class="${ctab === k ? 'on' : ''}" data-ct="${k}">${t}${n ? `<em>${n}</em>` : ''}</button>`).join('')}</div>
      <div class="nl-tabbody">${tabBody(r, name, ts, mails, chats)}</div>`;
  }

  // ------------------------------------------------------------ Detail views (3 Dec 2026): click either score panel
  const when = (s) => { const t = s ? new Date(s) : null; if (!t || isNaN(t)) return 'never'; const h = (Date.now() - t) / 36e5; return h < 1 ? 'under an hour ago' : h < 1.5 ? 'an hour ago' : h < 48 ? `${Math.round(h)} hours ago` : `${Math.round(h / 24)} days ago`; };
  const dot =(c) => `<i class="nl-dot ${c >= 1 ? 'g' : c > 0 ? 'a' : 'r'}"></i>`;
  const ymd = (s) => dText(String(s).slice(0, 10));
  function secHead(pt, title, na) {
    if (!pt) return `<div class="nl-dhead"><h4>${title}</h4><em><small>${na || 'not measured'}</small></em></div>`;
    const got = pt.got == null ? null : Math.round(pt.got), f = got == null ? 0 : got / pt.max, c = got == null ? COL.n : f >= .75 ? COL.g : f >= .5 ? COL.a : COL.r;
    return `<div class="nl-dhead"><h4>${title}</h4><em>${got == null ? '<small>not read yet</small>' : `${got}<small> / ${pt.max}</small>`}</em><div class="nl-pb"><i style="width:${100 * f}%;background:${c}"></i></div><small>${esc(pt.note || '')}</small></div>`;
  }
  const fixList = (list, ok) => (list.length ? `<div class="nl-fix"><h5>To fix</h5>${list.map((a) => `<div class="${a.done ? 'done' : ''}"><b class="${a.level === 'red' ? 'r' : 'a'}">${a.gain != null ? '+' + a.gain : '•'}</b><span>${esc(a.t)}${a.d ? `<small>${esc(a.d)}</small>` : ''}${a.done ? `<small>Ticked as done ${dText(a.done)}</small>` : ''}</span></div>`).join('')}</div>` : ok ? `<p class="nl-okline">${ok}</p>` : '');
  function dHeader(r, kind) {
    const s = kind === 'tech' ? r.t : r.e, w = kind === 'tech' ? r.tw : r.ew, need = s != null && s < 75 ? 75 - s : 0, v = kind === 'eng' ? r.eng?.value : null;
    return `<button class="nl-back" data-detail="">${I.back}${esc(r.name)}</button>
      <div class="nl-dtop">${ring(s)}<div><h1>${kind === 'tech' ? 'Technical health' : 'Engagement'}<span class="nl-dsub">${esc(r.name)}</span></h1>
        <div class="nl-meta"><span class="nl-band ${band(s)}">${BAND[band(s)]}</span>${mv(w, 'this week')}<span>${need ? `${need} points to green` : 'Green: keep it there'}</span>${v && v.total ? `<span>£${num(Math.round(v.total))} value logged in their plan</span>` : ''}</div></div>
        <button class="nl-btn" data-detail="${kind === 'tech' ? 'eng' : 'tech'}">See ${kind === 'tech' ? 'Engagement' : 'Technical health'}${I.chev}</button></div>`;
  }
  // The band ladder: where they sit, and where ticked actions would take them (a preview: nothing is saved)
  function ladder(score, acts, kind) {
    const seen = new Set(); let add = 0;
    acts.forEach((a) => { if (!whatIf.has(a.k) || a.gain == null) return; const g = kind === 'tech' ? (a.pk || a.k) : a.k; if (seen.has(g)) return; seen.add(g); add += a.gain; });   // technical fixes in one part count once
    const s = score ?? 0, to = Math.min(100, s + add), nb = band(to);
    const zones = [[0, 50, 'r', 'Red', 'under 50'], [50, 75, 'a', 'Amber', '50 to 74'], [75, 100, 'g', 'Green', '75 and up']];
    const next = score == null ? '' : score >= 75 ? (score >= 100 ? 'Green, with every point earned.' : `Green. ${100 - score} more point${100 - score === 1 ? ' is' : 's are'} still available.`) : score < 50 ? `${50 - score} points to amber, ${75 - score} to green.` : `${75 - score} points to green.`;
    return `<div class="nl-panel nl-ladder"><h3>Band ladder <span>${add ? `With what's ticked: <b>+${to - s}</b>, from ${s} to <b class="nl-b${nb}">${to} ${BAND[nb]}</b>` : 'Tick what you plan to do to see where it takes them. Nothing is saved.'}</span></h3>
      <div class="nl-lbar">${zones.map(([a, b, c, n, l]) => `<div class="nl-lz ${c}${band(s) === c ? ' cur' : ''}" style="flex:${b - a}"><b>${n}</b><small>${l}</small></div>`).join('')}
        ${add ? `<span class="nl-lgain" style="left:${s}%;width:${to - s}%"></span><i class="nl-lm to" style="left:${to}%"><em>${to}</em></i>` : ''}<i class="nl-lm now" style="left:${s}%"><em>Now ${score ?? '–'}</em></i></div>
      <p class="nl-lnext">${next}</p>
      <div class="nl-wis">${acts.length ? acts.map((a) => `<button class="nl-wi${whatIf.has(a.k) ? ' on' : ''}" data-wi="${esc(a.k)}"><i></i><b>${a.gain != null ? '+' + a.gain : '•'}</b><span>${esc(a.t)}${a.d ? `<small>${esc(a.d)}</small>` : ''}</span></button>`).join('') : '<p class="nl-okline">Nothing left to lift: every point ORBIT can see is earned.</p>'}</div></div>`;
  }

  function techDetail(r) {
    const p = P(), sc = r.tech, d = TD[r.key], atlas = String(r.key).startsWith('atlas:');
    if (d === undefined) {
      TD[r.key] = null;
      const back = (x) => { TD[r.key] = x || false; if (tab === 'cust' && detail === 'tech' && key(curName || '') === key(r.name)) drawCust(); };
      p.api('/api/tech/detail?key=' + encodeURIComponent(r.key)).then(back, () => back(false));
    }
    const pt = (k) => (sc.parts || []).find((x) => x.key === k), fx = (k) => r.path.filter((a) => a.s === 't' && a.pk === k);
    const body = (fn) => (d ? fn(d) : d === false ? '<p class="nl-muted">Couldn\'t read the detail. Restart ORBIT and try again.</p>' : '<p class="nl-muted">Loading…</p>');
    const src = (at, x, extra) => `<p class="nl-src">Read ${esc(when(at))}${extra || ''}${x.sample ? ' · <b>sample data</b>' : ''}</p>`;
    const cert = (c) => { const n = Math.floor((new Date(c.expires) - Date.now()) / 864e5); return `<h5>Site SSL certificate</h5><p>${dot(n > 30 ? 1 : n > 7 ? .5 : 0)}${n < 0 ? `<b class="nl-red">Expired ${-n} days ago</b>` : `<b>${n} days left</b>`}, runs out ${ymd(c.expires)}. ORBIT alerts at 30, 14, 7 and 1 days.</p>`; };

    // 1. Snow Extenders and connectors (Atlas)
    const ext = body((x) => {
      if (!atlas) return `<p class="nl-muted">Dedicated sites don't use Snow Extenders or Atlas connectors, so this isn't part of their score.</p>${x.cert ? cert(x.cert) : ''}`;
      const e = x.extenders || {}, c = x.connectors || {}, items = c.items || [], bad = items.filter((i) => i.credit === 0).length;
      const rel = (v) => (v == null ? 'release unknown' : v >= 1 ? 'current release' : v > 0 ? 'behind' : 'old release');
      const exts = e.status !== 'ok' ? `<p class="nl-muted">${esc(e.error || (x.extAt ? 'Not readable: needs their tenant ID and the application management permission.' : 'Read once a day: not read yet.'))}</p>`
        : !(e.items || []).length ? '<p class="nl-muted">No Snow Extenders.</p>'
        : foldTable(r.key + ':ext', '<th>Extender</th><th>Status</th><th>Version</th><th>Last heartbeat</th>', e.items.map((i, n) => {
            const c = i.disabled ? 1 : Math.min(i.credit ?? 1, i.releaseCredit ?? 1);
            return { ok: c >= 1, cls: c >= 1 ? '' : c > 0 ? 'a' : 'r', html: `<td>${dot(c)}${esc(i.name || 'Extender ' + (n + 1))}</td><td>${esc(i.status || '?')}${i.disabled ? ' (disabled)' : ''}</td><td>${esc(i.version || '?')} <small>${esc(i.release ? i.release + ', ' : '')}${rel(i.releaseCredit)}</small></td><td>${esc(when(i.lastHeartbeat))}</td>` }; }), 'extender', 'working');
      const cons = c.status !== 'ok' ? `<p class="nl-muted">${esc(c.error || (x.extAt ? 'Not readable for this customer.' : 'Read once a day: not read yet.'))}</p>`
        : !items.length ? '<p class="nl-muted">No SaaS or cloud connectors.</p>'
        : foldTable(r.key + ':con', '<th>Connector</th><th>Settings</th><th>Last run</th>', items.map((i) => ({ ok: i.credit >= 1, cls: i.credit >= 1 ? '' : i.credit > 0 ? 'a' : 'r',
            html: `<td>${dot(i.credit)}${esc(i.name || '(no name)')} <small>${esc(i.type || '')}</small>${i.message ? `<small class="nl-warnt">Atlas says: ${esc(i.message)}</small>` : ''}</td><td>${esc(i.settings || '?')}</td><td>${esc(i.sync || '?')} <small>${esc(when(i.lastSync))}</small></td>` })), 'connector', 'all working');
      return `<h5>Snow Extenders${e.latest ? ` <small>Flexera's latest: ${esc(e.latest)}</small>` : ''}</h5>${exts}
        <h5>SaaS and cloud connectors${items.length ? ` <small>${items.length} · ${bad ? `<b class="nl-red">${bad} failing</b>` : 'all working'}</small>` : ''}</h5>${cons}${src(x.extAt, x)}`;
    });
    // 2. Agent versions
    const ag = body((x) => {
      const a = x.agents || [], tot = a.reduce((n, v) => n + v.count, 0), max = Math.max(1, ...a.map((v) => v.count)), old = a.filter((v) => v.credit < 1).reduce((n, v) => n + v.count, 0);
      if (!a.length) return `<p class="nl-muted">${x.agentsAt ? 'No agent versions found for this customer.' : 'Read once a week: not read yet.'}</p>`;
      // One stacked bar: current / half credit / out of date, with the versions in each underneath (7 Dec 2026)
      const grp = [['g', 'current', (v) => v.credit >= 1], ['a', 'half credit', (v) => v.credit > 0 && v.credit < 1], ['r', 'out of date', (v) => !(v.credit > 0)]]
        .map(([c, label, fn]) => { const vs = a.filter(fn); return { c, label, n: vs.reduce((s, v) => s + v.count, 0), vers: vs.map((v) => v.version) }; }).filter((g) => g.n);
      return `<div class="nl-stats"><span><b>${num(tot)}</b> devices checked</span><span><b>${Math.round(100 * (tot - old) / Math.max(1, tot))}%</b> on current agents</span><span><b class="${old ? 'nl-red' : ''}">${num(old)}</b> to upgrade</span></div>
        <div class="nl-stack">${grp.map((g) => `<i class="${g.c}" style="flex:${g.n}" title="${num(g.n)} ${g.label}"></i>`).join('')}</div>
        <div class="nl-legend">${grp.map((g) => `<span><i class="nl-dot ${g.c}"></i><b>${num(g.n)}</b> ${g.label} <small>(${esc(g.vers.join(', '))})</small></span>`).join('')}</div>
        ${src(x.agentsAt, x, `${(x.newestAgents || []).length ? ` · current means ${esc(x.newestAgents.join(' or '))}, the newest in wide use across customers` : ''}${x.agentsHow === 'sample' ? ' · the 200 most recently scanned devices' : ''}`)}`;
    });
    // 3. Inventory and devices
    const t = r.tenant || p.tenantFor(r.name), dv = d && d.devices, o = d && d.orgs;
    const stats = atlas ? (t && typeof t.total === 'number' ? [`<span><b>${num(t.total)}</b> computers</span>`, `<span><b>${num(t.recent || 0)}</b> scanned recently</span>`, `<span><b class="${t.stale ? 'nl-red' : ''}">${num(t.stale || 0)}</b> not scanned</span>`] : [])
      : dv ? [`<span><b>${num(dv.active)}</b> active</span>`, `<span><b class="${dv.activeStale ? 'nl-red' : ''}">${num(dv.activeStale)}</b> not reporting</span>`, ...(dv.quarantined != null ? [`<span><b>${num(dv.quarantined)}</b> quarantined</span>`] : []), ...(dv.inactive != null ? [`<span><b>${num(dv.inactive)}</b> inactive</span>`] : [])] : [];
    const line = p.reportLine(p.S.data?.snow), orgs = (o?.items || []).filter((x) => x.total > 0).map((x) => ({ ...x, pct: Math.floor(100 * (x.total - x.stale) / x.total) })).sort((a, b) => a.pct - b.pct || b.total - a.total);
    const tot = atlas ? (t && t.total) : dv && dv.active, bad = atlas ? (t && t.stale) || 0 : (dv && dv.activeStale) || 0;
    const pctOk = tot ? Math.floor(100 * (tot - bad) / tot) : null;
    const oneBar = pctOk == null ? '' : `<div class="nl-one"><i class="${pctOk >= 90 ? 'g' : pctOk >= line ? 'a' : 'r'}" style="width:${pctOk}%"></i><span class="nl-oline" style="left:${line}%"><em>${line}%: below this can't be green</em></span></div><p class="nl-onecap"><b>${pctOk}%</b> of devices reporting</p>`;
    const inv = `${oneBar}${stats.length ? `<div class="nl-stats">${stats.join('')}</div>` : r.devices != null ? `<div class="nl-stats"><span><b>${num(r.devices)}</b> devices</span></div>` : '<p class="nl-muted">No device figures yet.</p>'}
      ${orgs.length > 1 ? `<h5>Reporting by organisation <small>worst first</small></h5><div class="nl-vbars">${orgs.slice(0, 8).map((x) => `<div><span title="${esc(x.name)}">${esc(p.orgLabel(x.name))}</span><span class="nl-vb"><i class="${x.pct >= 90 ? 'g' : x.pct >= line ? 'a' : 'r'}" style="width:${Math.max(2, x.pct)}%"></i></span><b>${x.pct}%</b><small>${num(x.stale)} of ${num(x.total)} not</small></div>`).join('')}</div>` : ''}
      <p class="nl-src">Under ${line}% reporting can't be green.</p>`;
    // 4. Data processing
    const dat = body((x) => {
      const dp = pt('data');
      if (atlas || !x.duj) return `<p class="nl-muted">${atlas ? 'Snow Atlas processes data as it arrives: ORBIT checks that new scans keep coming in.' : 'This site doesn\'t give its DUJ status, so it\'s judged by new inventory arriving.'}</p>`;
      const j = x.duj;
      return `<p>${dot(x.dujOk ? 1 : 0)}DUJ <b>${esc(j.state || 'status unknown')}</b>${j.start ? `, last started ${esc(when(j.start))}` : ''}${j.took ? `, ran for ${esc(j.took)}` : ''}${j.running ? ', <b>running now</b>' : ''}.</p>
        <p class="nl-muted">${x.dujOk ? `OK: it ran within the last ${x.dujHours} hours.` : `<b class="nl-red">Not run within ${x.dujHours} hours.</b> New inventory won't show until it does.`}</p>`;
    });
    // Layout (7 Dec 2026, Rob): slim header · summary strip · one card per area, worst first · healthy items folded
    const AREAS = [
      { k: 'connectors', title: 'Extenders &amp; connectors', html: ext, ok: 'All Extenders and connectors working.', na: atlas ? 'Not read yet' : 'Not part of the score for Dedicated' },
      { k: 'agents', title: 'Agent versions', html: ag, ok: 'No agent upgrades needed.' },
      { k: 'inventory', title: 'Inventory &amp; devices', html: inv, ok: 'Devices are reporting.' },
      { k: 'data', title: 'Data processing', html: dat, ok: 'Data is being processed.' },
    ].map((a) => { const x = pt(a.k), got = x && x.got != null ? Math.round(x.got) : null, max = x ? x.max : null;
      const f = got == null ? null : got / max, st = f == null ? 'n' : f >= 0.9 ? 'g' : f >= 0.6 ? 'a' : 'r';
      return { ...a, got, max, lost: got == null ? -1 : max - got, st, note: x?.note || a.na || '', fixes: fx(a.k) }; })
      .sort((a, b) => b.lost - a.lost);
    const ST = { g: ['✓', 'All good'], a: ['!', 'Check'], r: ['✕', 'Needs action'], n: ['–', 'Not read yet'] };
    const strip = `<div class="nl-tstrip">${AREAS.map((a) => `<button class="nl-ttile ${a.st}" data-tgo="${a.k}">
        <span class="nl-tt"><span>${a.title}</span><i class="nl-sti ${a.st}">${ST[a.st][0]}</i></span>
        <span class="nl-tp">${a.got == null ? '<small>not read yet</small>' : `${a.got} <small>/ ${a.max}</small>`}</span>
        <span class="nl-mini"><i class="${a.st}" style="width:${a.got == null ? 0 : 100 * a.got / a.max}%"></i></span>
        <span class="nl-tv">${esc(a.note)}</span></button>`).join('')}</div>`;
    const card = (a) => {
      const id = r.key + ':' + a.k, open = TOPEN.has(id) || (!TSHUT.has(id) && a.st !== 'g' && a.st !== 'n');
      const fixes = a.fixes.filter((x) => !x.done), done = a.fixes.filter((x) => x.done);
      const fixHtml = fixes.length ? `<div class="nl-fxhead"><span>Fixes, biggest gain first</span><span>tick to preview · nothing is saved</span></div>
        <div class="nl-fxs">${fixes.map((x) => `<label class="nl-fx2"><input type="checkbox" data-wi="${esc(x.k)}"${whatIf.has(x.k) ? ' checked' : ''}><span><b>${esc(x.t)}</b>${x.d ? `<small>${esc(x.d)}</small>` : ''}</span><em>${x.gain != null ? '+' + x.gain + ' pts' : ''}</em></label>`).join('')}</div>`
        : a.got != null && a.lost === 0 ? `<p class="nl-okline">${a.ok}</p>` : '';
      const doneHtml = done.length ? `<p class="nl-src">${done.map((x) => `Ticked as done ${dText(x.done)}: ${esc(x.t)}`).join(' · ')}</p>` : '';
      return `<article class="nl-tcard${open ? ' open' : ''}" id="tc-${a.k}">
        <div class="nl-tch" data-tog="${esc(id)}"><i class="nl-sti ${a.st}">${ST[a.st][0]}</i>
          <div><h3>${a.title} <span class="nl-stp ${a.st}">${ST[a.st][1]}</span></h3><p>${esc(a.note)}${a.lost > 0 ? ` · <b>${a.lost} point${a.lost === 1 ? '' : 's'}</b> to win back` : ''}</p></div>
          <div class="nl-tcs">${a.got == null ? '<small>–</small>' : `<b>${a.got}</b> <small>/ ${a.max}</small>`}<span class="nl-mini"><i class="${a.st}" style="width:${a.got == null ? 0 : 100 * a.got / a.max}%"></i></span></div>
          <span class="nl-tchev">${I.chev}</span></div>
        <div class="nl-tcb">${a.html}${fixHtml}${doneHtml}</div></article>`;
    };
    return `${techHead(r)}${strip}<div class="nl-tcards">${AREAS.map(card).join('')}</div>`;
  }
  // Which cards are open / which folded rows are showing, per customer and area (kept while ORBIT is open)
  const TOPEN = new Set(), TSHUT = new Set(), TFOLD = new Set();
  function foldTable(id, head, rowsIn, noun, okWord) {
    const bad = rowsIn.filter((x) => !x.ok), good = rowsIn.filter((x) => x.ok), show = TFOLD.has(id) || !bad.length;
    const tr = (x) => `<tr class="${x.cls}">${x.html}</tr>`;
    return `<table class="nl-dt nl-dt2"><thead><tr>${head}</tr></thead><tbody>${bad.map(tr).join('')}${show ? good.map(tr).join('') : ''}</tbody></table>
      ${bad.length && good.length ? `<button class="nl-foldb" data-fold="${esc(id)}">${show ? 'Hide' : 'Show'} ${good.length} more ${noun}${good.length === 1 ? '' : 's'}, ${okWord}</button>` : ''}`;
  }
  // Slim header: ring, band, weekly change, a red/amber/green track with a marker, points to the next band, and what ticked fixes would do
  function techHead(r) {
    const s = r.t, b = band(s), w = r.tw, acts = r.path.filter((a) => a.s === 't' && !a.done);
    const seen = new Set(); let add = 0;
    acts.forEach((a) => { if (!whatIf.has(a.k) || a.gain == null) return; const g = a.pk || a.k; if (seen.has(g)) return; seen.add(g); add += a.gain; });
    const to = Math.min(100, (s ?? 0) + add), next = s == null ? null : s < 50 ? 50 : s < 75 ? 75 : 100;
    const togo = s == null ? 'Not scored yet.' : next === 100 ? (s >= 100 ? '<b>Green</b>, with every point earned.' : `<b>Green.</b> ${100 - s} more point${100 - s === 1 ? '' : 's'} available.`)
      : `<b>${next - s} point${next - s === 1 ? '' : 's'}</b> to ${next === 50 ? 'amber' : 'green'} · ${100 - s} to 100`;
    const wi = add ? ` · <span class="nl-wiline">With ${whatIf.size} ticked fix${whatIf.size === 1 ? '' : 'es'}: ${to} (${BAND[band(to)].toLowerCase()})</span>` : (acts.length ? ' · <span class="nl-muted">Tick fixes below to preview where they take the score.</span>' : '');
    return `<button class="nl-back" data-detail="">${I.back}${esc(r.name)}</button>
      <div class="nl-thead">${ring(s)}
        <div class="nl-thm"><h1>Technical health<span class="nl-dsub">${esc(r.name)}${r.devices != null ? ` · ${num(r.devices)} devices` : ''}</span></h1>
          <div class="nl-meta"><span class="nl-band ${b}">${BAND[b]}</span>${w ? `<span class="nl-wk ${w > 0 ? 'up' : 'dn'}">${w > 0 ? '▲' : '▼'} ${Math.abs(w)} this week</span>` : ''}</div>
          <div class="nl-track"><i class="r"></i><i class="a"></i><i class="g"></i>${s != null ? `<span class="nl-tmk" style="left:${s}%"></span>` : ''}${add ? `<span class="nl-tmk wi" style="left:${to}%"></span>` : ''}</div>
          <div class="nl-tlab"><span>Red · under 50</span><span>Amber · 50 to 74</span><span>Green · 75 and up</span></div>
          <p class="nl-togo">${togo}${wi}</p></div>
        <button class="nl-btn" data-detail="eng">See Engagement${I.chev}</button></div>`;
  }

  // Last time their own people signed in, in Rob's buckets (week, month, 3 months, 3 to 6 months, 6+ months)
  const BUCKETS = [['Last week', 'g'], ['Last month', 'g'], ['Last 3 months', 'a'], ['3 to 6 months', 'r'], ['6+ months', 'r']];
  const lastIn = (sg) => {
    const d = sg.lastCustomerSignIn || sg.lastSeenSignIn;
    if (d) { const n = Math.max(0, Math.floor((Date.now() - new Date(d)) / 864e5)); return { d, n, b: n <= 7 ? 0 : n <= 31 ? 1 : n <= 92 ? 2 : n <= 183 ? 3 : 4 }; }
    return { d: null, n: null, b: sg.lookedBack ? 4 : null };
  };
  function engDetail(r) {
    const p = P(), e = r.eng, sg = e.signals || {}, atlas = e.kind !== 'spe', pt = (k) => (e.parts || []).find((x) => x.key === k);
    const li = lastIn(sg), f = (k) => { const x = pt(k); return x && x.got != null ? x.got / x.max : null; };
    const yes = (ok, label, why) => `<span class="nl-chk ${ok == null ? 'n' : ok ? 'y' : 'x'}" title="${esc(why || '')}"><i></i>${label}</span>`;
    const parts = (keys) => keys.map(pt).filter(Boolean).map(partRow).join('');
    // 1. Using the platform
    const using = atlas ? `
      <div class="nl-big"><span>${esc(r.name)} logging in</span><b>${sg.people ?? '–'}</b><small>of their own people in the last 30 days${sg.outsidePeople ? `. Not counted: ${sg.outsidePeople} from Softcat or partners` : ''}</small></div>
      <h5>Last logged in</h5>
      <div class="nl-bk">${BUCKETS.map(([b, c], i) => `<span class="${li.b === i ? 'on ' + c : ''}">${b}</span>`).join('')}</div>
      <p class="nl-src">${li.d ? `Last sign-in by their own people: <b>${ymd(li.d)}</b> (${li.n === 0 ? 'today' : li.n === 1 ? 'yesterday' : li.n + ' days ago'}).` : li.b === 4 ? 'Nobody at the customer has signed in within the last 6 months (as far back as Snow Atlas keeps).' : 'Not known yet: ORBIT reads the last 30 days and remembers from then on.'}</p>
      <div class="nl-stats"><span><b>${num(sg.customerSignIns ?? 0)}</b> of ${num(sg.signIns ?? 0)} sign-ins are theirs</span><span><b>${num(sg.reportExports ?? 0)}</b> report exports</span>${sg.saasUsers ? `<span><b>${num(sg.saasActive)}</b> of ${num(sg.saasUsers)} SaaS users active</span>` : ''}${sg.usersRemoved ? `<span><b class="nl-red">${num(sg.usersRemoved)}</b> users removed</span>` : ''}</div>
      <div class="nl-parts">${parts(['people', 'self', 'reports', 'owns'])}</div>`
      : `<p class="nl-muted">Dedicated (SPE) sites don't share their sign-ins with ORBIT, so who's logging in can't be tracked for ${esc(r.name)}.</p>`;
    // 2. Full licence coverage (for now: is licensing set up; a true "% of installed software licensed" comes later)
    const saasOk = sg.saasApps ? (1 - (sg.saasNotApproved || 0) / sg.saasApps) >= .8 : null, inv = f('inventory');
    const cover = `
      <div class="nl-big"><span>Licences recorded</span><b>${sg.licences == null ? '–' : num(sg.licences)}</b><small>${sg.agreements == null ? '' : `${num(sg.agreements)} agreement${sg.agreements === 1 ? '' : 's'}`}${sg.saasApps ? ` · ${num(sg.saasNotApproved)} of ${num(sg.saasApps)} SaaS apps not reviewed` : ''}</small></div>
      <div class="nl-chks">${yes(sg.licences == null ? null : sg.licences > 0, 'Licences entered')}${yes(sg.agreements == null ? null : sg.agreements > 0, 'Agreements entered')}${atlas ? yes(saasOk, 'SaaS apps reviewed', '80% or more reviewed') : ''}${yes(inv == null ? null : inv >= .75, 'Devices reporting', 'So licences are compared against real installs')}</div>
      <div class="nl-soon"><b>Last licence added</b><span>Coming soon: needs a check of where ${atlas ? 'Snow Atlas' : 'Snow License Manager'} keeps that date.</span></div>
      <div class="nl-parts">${parts(['licensing', 'inventory'])}</div>
      ${p.isDedicated(r.name) ? `<div class="nl-orbit nl-ded">${p.dedLicenceHtml(r.name) || ''}</div>` : ''}`;
    // 3. Set-up depth
    const setup = `<div class="nl-stats">${sg.orgUnits != null ? `<span><b>${num(sg.orgUnits)}</b> organisation unit${sg.orgUnits === 1 ? '' : 's'}</span>` : ''}${sg.customFields != null ? `<span><b>${num(sg.customFields)}</b> custom field${sg.customFields === 1 ? '' : 's'}</span>` : ''}${sg.customMetrics != null ? `<span><b>${num(sg.customMetrics)}</b> custom metric${sg.customMetrics === 1 ? '' : 's'}</span>` : ''}${sg.cloudResources ? `<span><b>${num(sg.cloudResources)}</b> cloud resources</span>` : ''}</div><div class="nl-parts">${parts(['setup'])}</div>`;
    const sum = (keys) => keys.map(pt).filter(Boolean).reduce((a, x) => [a[0] + (x.got || 0), a[1] + x.max], [0, 0]);
    const head = (n, title, keys) => { const [g, m] = sum(keys); return `<div class="nl-dhead"><h4><span class="nl-num">${n}</span>${title}</h4><em>${m ? `${Math.round(g)}<small> / ${m}</small>` : '<small>not tracked</small>'}</em></div>`; };
    return `${dHeader(r, 'eng')}
      ${ladder(r.e, r.path.filter((a) => a.s === 'e' && !a.done), 'eng')}
      <div class="nl-dgrid">
        <div class="nl-panel nl-dsec">${head(1, 'Using the platform', ['people', 'self', 'reports', 'owns'])}${using}</div>
        <div class="nl-panel nl-dsec">${head(2, 'Full licence coverage', ['licensing', 'inventory'])}${cover}</div>
        <div class="nl-panel nl-dsec nl-wide">${head(3, 'Set-up depth', ['setup'])}${setup}</div>
      </div>`;
  }

  function tabBody(r, name, ts, mails, chats) {
    const p = P(), d = p.S.data;
    if (ctab === 'cases') {
      const raised = p.caseFor(name);
      const issues = r?.tech?.issues || [];
      return `<div class="nl-panel nl-box"><h4>Open cases</h4>${ts.map((t) => `<button class="nl-row" data-preview="t:${esc(t.id)}"><span class="nl-pri p${Math.min(4, t.priority || 4)}">P${t.priority || '–'}</span><span class="nl-rt"><b>${esc(t.number)} · ${esc(t.title)}</b><small>${esc(t.state || '')}${t.assignee ? ' · ' + esc(t.assignee) : ''}${t.customerReplied ? ' · <i class="nl-replied">Customer replied</i>' : ''}</small></span><span class="nl-when">${esc(p.whenLine ? p.whenLine(t) : p.ageText(t.updated || t.time))}</span></button>`).join('') || '<div class="nl-empty">No open cases in your queues.</div>'}</div>
        <div class="nl-panel nl-box"><h4>Technical issues</h4>
          ${raised ? `<div class="nl-row static"><span class="nl-tag a">Case raised</span><span class="nl-rt"><b>${esc(raised.number)} · ${esc(raised.title || '')}</b><small>${esc(raised.state || '')}${raised.opened ? ' · opened ' + dText(raised.opened) : ''}</small></span></div>` : ''}
          ${issues.map((i) => `<div class="nl-row static"><span class="nl-tag ${i.level === 'red' ? 'r' : 'a'}">${i.level === 'red' ? 'Red' : 'Amber'}</span><span class="nl-rt"><b>${esc(i.text)}</b><small>${esc(i.do || '')}</small></span></div>`).join('') || (raised ? '' : '<div class="nl-empty">No technical problems found.</div>')}</div>`;
    }
    if (ctab === 'lic') {
      const t = r?.tenant || p.tenantFor(name);
      return `<div class="nl-panel nl-box"><h4>Renewals</h4>${(r?.renAll || []).map((x) => `<div class="nl-row static"><span class="nl-days ${x.n <= 30 ? 'r' : x.n <= 90 ? 'a' : ''}">${x.n < 0 ? 'Lapsed' : x.n + 'd'}</span><span class="nl-rt"><b>${esc(x.name)}</b><small>${esc(x.kind)} · ends ${dText(x.ends)}${x.detail ? ' · ' + esc(x.detail) : ''}</small></span></div>`).join('') || '<div class="nl-empty">No renewal dates known. Add them in Contacts &amp; notes.</div>'}</div>
        <div class="nl-panel nl-box nl-orbit"><h4>Licences and inventory</h4>${t ? `${typeof t.total === 'number' ? `<div class="nl-stats"><span><b>${num(t.total)}</b> computers</span><span><b>${num(t.recent || 0)}</b> scanned recently</span><span><b>${num(t.stale || 0)}</b> not scanned</span></div>` : ''}${p.licenceBlock(t.licence) || ''}` : p.isDedicated(name) ? p.dedLicenceHtml(name) : '<div class="nl-empty">No licence data.</div>'}</div>`;
    }
    if (ctab === 'contacts') {
      return `<div class="nl-panel nl-box nl-full nl-orbit">${(d.version?.level || 0) >= 12 ? p.customerNotesCard(name, !!r) : '<div class="nl-empty">Contacts and notes need a newer ORBIT.</div>'}</div>`;
    }
    const item = (who, src, title, body, when, link) => `<button class="nl-msg" ${link ? `data-href="${esc(link)}"` : ''}><span class="nl-ini">${esc((who || '?').split(/\s+/).map((w) => w[0]).join('').slice(0, 2).toUpperCase())}</span><span class="nl-rt"><small class="nl-src">${src} · ${esc(who || '')}</small><b>${esc(title)}</b><small>${esc(body || '')}</small></span><span class="nl-when">${esc(p.ago(when))}</span></button>`;
    return `<div class="nl-panel nl-box"><h4>Emails <em>${mails.length}</em></h4>${mails.slice(0, 8).map((m) => item(m.from, 'Email', m.title, m.preview, m.time, m.link)).join('') || '<div class="nl-empty">No recent emails mention them.</div>'}</div>
      <div class="nl-panel nl-box"><h4>Teams <em>${chats.length}</em></h4>${chats.slice(0, 8).map((c) => item(c.from || c.name, 'Teams', c.name, c.preview, c.time, c.link)).join('') || '<div class="nl-empty">No recent chats mention them.</div>'}</div>`;
  }

  // ------------------------------------------------------------ ticks and the plan email
  async function tick(i) {
    const r = findRow(curName); if (!r) return;
    const a = r.path[i]; if (!a) return;
    const live = new Set(r.path.map((x) => x.k));
    let list = doneList(r.name).filter((x) => live.has(x.k) && x.k !== a.k);   // tidy: drop ticks whose action has gone
    if (!a.done) list.push({ k: a.k, d: new Date().toISOString().slice(0, 10) });
    try {
      const res = await P().saveNotesPatch(r.name, { done: list });
      if (res?.error) { P().caseNote("Couldn't save", res.error); return; }
      P().S.data.customerNotes = res.customerNotes;
      drawCust();
    } catch (e) { P().caseNote("Couldn't save", String(e.message || e)); }
  }
  function planEmail() {
    const r = findRow(curName); if (!r) return;
    const d = P().S.data, nt = P().notesFor(r.name), who = (nt?.contact || '').split(/[,;(<]/)[0].trim().split(/\s+/)[0];
    const open = r.path.filter((a) => !a.done).slice(0, 5);
    const lines = [
      `Subject: ${r.name}: getting to green`,
      '',
      `Hi ${who || 'all'},`,
      '',
      `Here's where ${r.name} stands in Snow${r.plat === 'atlas' ? ' Atlas' : ''} this week:`,
      r.t != null ? `  • Technical health: ${r.t}/100 (${BAND[band(r.t)]})` : null,
      r.e != null ? `  • Engagement: ${r.e}/100 (${BAND[band(r.e)]})` : null,
      '',
      'Green is 75 or more. These are the steps that would make the biggest difference:',
      ...open.map((a, i) => `  ${i + 1}. ${a.t}${a.d ? ` (${a.d})` : ''}`),
      '',
      "Happy to go through any of these on a call. Let me know what suits.",
      '',
      'Thanks,',
      (d.displayName || '').split(' ')[0] || '',
    ].filter((x) => x !== null).join('\n');
    let m = $('nlPlan');
    if (!m) {
      m = document.createElement('div'); m.className = 'modal-backdrop'; m.id = 'nlPlan';
      m.innerHTML = `<div class="modal nl-planbox" role="dialog" aria-labelledby="nlPlanT"><header class="modal-head"><h2 id="nlPlanT">Email the plan</h2><button class="icon-btn" data-close title="Close"><svg viewBox="0 0 24 24"><path d="M6 6l12 12M18 6 6 18"/></svg></button></header>
        <div class="modal-body"><p class="muted small">A draft to copy into Outlook. ORBIT never sends anything itself. Edit it as you like first.</p><textarea id="nlPlanText" spellcheck="true"></textarea>
        <div class="nl-planacts"><button class="nl-btn glow" data-copy>${I.copy}Copy to clipboard</button><span class="muted small" id="nlPlanOk"></span></div></div></div>`;
      document.body.appendChild(m);
      m.addEventListener('click', async (e) => {
        if (e.target === m || e.target.closest('[data-close]')) { m.hidden = true; return; }
        if (e.target.closest('[data-copy]')) { try { await navigator.clipboard.writeText($('nlPlanText').value); $('nlPlanOk').textContent = 'Copied. Paste it into a new email.'; } catch { $('nlPlanText').select(); document.execCommand('copy'); $('nlPlanOk').textContent = 'Copied.'; } }
      });
    }
    $('nlPlanText').value = lines; $('nlPlanOk').textContent = ''; m.hidden = false;
  }

  // ------------------------------------------------------------ Suggestions & changes (9 Dec 2026, Rob)
  // From the name menu: type, area, how important, subject and description. Saved in ORBIT and emailed to the ORBIT team
  // (OrbitSAM@softcat.com) once sending is on: that needs Mail.Send, which the Azure version has. The screen you were on is added.
  const SG_AREAS = [
    ['reports', 'Reports & PDFs', 'Customer report, Health summary, Technical health pack, Present, Weekly update'],
    ['screens', 'Screens & layout', 'How something looks or where it sits: Home, Customers, Work, Health map, Settings'],
    ['data', 'Data & connections', 'More information needed from an API: Snow, ServiceNow, Outlook and Teams, or a new platform'],
    ['scores', 'Scores', 'How Technical health and Engagement are worked out'],
    ['alerts', 'Alerts & notifications', 'Pop-ups, the bell, muting'],
    ['bug', 'Something\'s wrong', 'A bug: something broken, wrong or missing'],
    ['other', 'Other', 'Anything else'],
  ];
  const SG_KINDS = [['suggestion', 'Suggestion'], ['change', 'Change'], ['bug', 'Bug']];
  const SG_IMP = [['nice', 'Nice to have'], ['helps', 'Would help a lot'], ['blocking', 'Blocking my work']];
  const SG = { kind: 'suggestion', area: '', imp: 'nice', screen: '' };
  function sgScreen() {
    const name = { home: 'Home', customers: 'Customers', cust: 'A customer page', work: 'Work' }[tab] || 'ORBIT';
    const full = { map: 'Health map', camp: 'Engagement', plat: 'Platforms' }[hfull] || hfull;
    return full ? `${name} › ${full}` : name;
  }
  function sgSeg(set, list, val) { return `<div class="nl-sg-seg" role="radiogroup" data-sgset="${set}">${list.map(([k, t]) => `<button type="button" role="radio" aria-checked="${k === val}" class="${k === val ? 'on' : ''}" data-sgv="${k}">${t}</button>`).join('')}</div>`; }
  function sgDraw() {
    $('nlSgKind').innerHTML = sgSeg('kind', SG_KINDS, SG.kind);
    $('nlSgImp').innerHTML = sgSeg('imp', SG_IMP, SG.imp);
    $('nlSgAreas').innerHTML = SG_AREAS.map(([k, t, d]) => `<button type="button" role="radio" aria-checked="${k === SG.area}" class="nl-sg-area${k === SG.area ? ' on' : ''}" data-sgarea="${k}"><b>${t}</b><span>${d}</span></button>`).join('');
  }
  async function sgHistory() {
    try {
      const r = await P().api('/api/suggestions');
      $('nlSgTo').textContent = r.to || 'OrbitSAM@softcat.com';
      $('nlSgMode').textContent = r.sending ? 'Send emails it straight to the ORBIT team.' : 'For now Send saves it in ORBIT. Emailing turns on with the Azure version.';
      const it = r.items || [];
      $('nlSgHist').innerHTML = it.length ? `<h3>Your recent ones</h3>${it.slice(0, 5).map((x) => `<div class="nl-sg-h"><span class="nl-sg-st ${x.status === 'sent' ? 'sent' : ''}">${x.status === 'sent' ? 'Emailed' : 'Saved'}</span><b>${esc(x.subject)}</b><em>${esc((SG_KINDS.find((k) => k[0] === x.kind) || [, ''])[1])} · ${new Date(x.at).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })}</em></div>`).join('')}` : '';
    } catch { $('nlSgHist').innerHTML = ''; }
  }
  function openSuggest() {
    let m = $('nlSg');
    if (!m) {
      m = document.createElement('div'); m.className = 'modal-backdrop'; m.id = 'nlSg';
      m.innerHTML = `<div class="modal nl-sgbox" role="dialog" aria-labelledby="nlSgT"><header class="modal-head"><h2 id="nlSgT">${I.bulb}Suggestions & changes</h2><button class="icon-btn" data-close title="Close"><svg viewBox="0 0 24 24"><path d="M6 6l12 12M18 6 6 18"/></svg></button></header>
        <div class="modal-body"><p class="muted small">Tell Rob and Owen what would make ORBIT better, or what's not right. It goes to <b id="nlSgTo">OrbitSAM@softcat.com</b>. <span id="nlSgMode"></span></p>
        <form id="nlSgForm" novalidate>
          <div class="nl-sg-row"><label class="nl-sg-l">What is it?</label><div id="nlSgKind"></div></div>
          <label class="nl-sg-l" for="nlSgSubj">Subject</label><input id="nlSgSubj" class="nl-sg-in" maxlength="150" placeholder="A short title, e.g. Add device types to the Technical health pack" autocomplete="off">
          <div class="nl-sg-l">Where does it belong?</div><div class="nl-sg-areas" id="nlSgAreas" role="radiogroup" aria-label="Area"></div>
          <label class="nl-sg-l" for="nlSgDesc">Description</label><textarea id="nlSgDesc" class="nl-sg-in" maxlength="5000" placeholder="What you'd like, or what happened. Why it would help. Please don't paste customer data you wouldn't put in an email."></textarea>
          <div class="nl-sg-row"><label class="nl-sg-l">How important?</label><div id="nlSgImp"></div></div>
          <div class="nl-sg-foot"><span class="muted small" id="nlSgCtx"></span><span class="nl-sg-msg" id="nlSgMsg" role="status"></span><button type="submit" class="nl-btn glow" id="nlSgSend">${I.mail}Send</button></div>
        </form><div class="nl-sg-hist" id="nlSgHist"></div></div></div>`;
      document.body.appendChild(m);
      m.addEventListener('click', (e) => {
        if (e.target === m || e.target.closest('[data-close]')) { m.hidden = true; return; }
        const a = e.target.closest('[data-sgarea]'); if (a) { SG.area = a.dataset.sgarea; $('nlSgMsg').textContent = ''; sgDraw(); return; }
        const v = e.target.closest('[data-sgv]'); if (v) { SG[v.parentElement.dataset.sgset] = v.dataset.sgv; sgDraw(); }
      });
      m.addEventListener('keydown', (e) => { if (e.key === 'Escape') m.hidden = true; });
      $('nlSgForm').addEventListener('submit', async (e) => {
        e.preventDefault();
        const subject = $('nlSgSubj').value.trim(), description = $('nlSgDesc').value.trim(), msg = $('nlSgMsg');
        msg.className = 'nl-sg-msg bad';
        if (!subject) { msg.textContent = 'Add a subject.'; $('nlSgSubj').focus(); return; }
        if (!SG.area) { msg.textContent = 'Pick where it belongs.'; return; }
        if (!description) { msg.textContent = 'Add a description.'; $('nlSgDesc').focus(); return; }
        const b = $('nlSgSend'); b.disabled = true; msg.className = 'nl-sg-msg'; msg.textContent = 'Sending…';
        try {
          const r = await P().api('/api/suggestions', 'POST', { kind: SG.kind, area: SG.area, importance: SG.imp, subject, description, screen: SG.screen });
          if (!r || !r.ok) { msg.className = 'nl-sg-msg bad'; msg.textContent = (r && r.error) || 'That didn\'t work. Try again.'; return; }
          msg.className = 'nl-sg-msg good'; msg.textContent = r.status === 'sent' ? 'Sent. Thank you!' : 'Saved. Thank you!';
          P().toast?.(r.status === 'sent' ? 'Thanks: your suggestion was emailed to the ORBIT team' : 'Thanks: your suggestion is saved', r.note || '');
          $('nlSgSubj').value = ''; $('nlSgDesc').value = ''; SG.area = ''; SG.kind = 'suggestion'; SG.imp = 'nice'; sgDraw(); sgHistory();
        } catch (err) { msg.className = 'nl-sg-msg bad'; msg.textContent = 'ORBIT couldn\'t save it: ' + (err.message || err); }
        finally { b.disabled = false; }
      });
    }
    SG.screen = sgScreen();
    $('nlSgCtx').textContent = `Adds: your name, this screen (${SG.screen}) and ORBIT's version`;
    $('nlSgMsg').textContent = ''; sgDraw(); sgHistory();
    m.hidden = false; setTimeout(() => $('nlSgSubj').focus(), 30);
  }

  // ------------------------------------------------------------ clicks inside the pages
  function onPages(e) {
    if (e.target.closest('.nl-in')) return;   // Home's full pages are ORBIT's own: they handle their own clicks
    const fu = e.target.closest('[data-full]'); if (fu) { openFull(fu.dataset.full); return; }
    if (e.target.closest('[data-hback]')) { closeFull(); return; }
    const qa = e.target.closest('[data-qa]'); if (qa) { quickAction(qa.dataset.qa); return; }
    const dnh = e.target.closest('[data-dnh]'); if (dnh) { DN.home = dnh.dataset.dnh; drawSummary(); return; }
    if (e.target.closest('[data-dnmore]')) { DN.homeAll = !DN.homeAll; drawSummary(); return; }
    if (e.target.closest('[data-chmore]')) { CH.allHome = !CH.allHome; drawSummary(); return; }
    if (e.target.closest('[data-chintel]')) { go('intel'); return; }
    if (e.target.closest('[data-hmoved]')) { L.sort = 'wk'; L.dir = 1; L.show = 'all'; L.q = ''; go('customers'); return; }   // Home's tabs are ORBIT's own pages: they handle their own clicks
    if (e.target.closest('[data-ptgall]')) { ptgAll = !ptgAll; drawCust(); return; }
    const g =e.target.closest('[data-go]'); if (g) { go(g.dataset.go); return; }
    const th = e.target.closest('[data-sort]'); if (th) { L.dir = L.sort === th.dataset.sort ? -L.dir : 1; L.sort = th.dataset.sort; drawList(); return; }
    const ch = e.target.closest('.nl-chips [data-v]'); if (ch) { L[ch.parentElement.dataset.set] = ch.dataset.v; drawList(); return; }
    const ct = e.target.closest('[data-ct]'); if (ct) { ctab = ct.dataset.ct; drawCust(); return; }
    const dt = e.target.closest('[data-detail]'); if (dt) { detail = dt.dataset.detail || null; whatIf.clear(); drawCust(); window.scrollTo(0, 0); return; }
    // Technical cards (7 Dec 2026): a label click also clicks its checkbox, so only the checkbox's own click counts
    if (e.target.closest('.nl-fx2') && e.target.tagName !== 'INPUT') return;
    const wi = e.target.closest('[data-wi]'); if (wi) { const k = wi.dataset.wi; whatIf.has(k) ? whatIf.delete(k) : whatIf.add(k); drawCust(); return; }
    const tg = e.target.closest('[data-tgo]');
    if (tg) { const c = $('tc-' + tg.dataset.tgo); if (c) { const id = c.querySelector('[data-tog]').dataset.tog; TOPEN.add(id); TSHUT.delete(id); c.classList.add('open', 'flash'); c.scrollIntoView({ behavior: 'smooth', block: 'start' }); setTimeout(() => c.classList.remove('flash'), 900); } return; }
    const tc = e.target.closest('[data-tog]');
    if (tc) { const id = tc.dataset.tog, c = tc.closest('.nl-tcard'), open = !c.classList.contains('open'); c.classList.toggle('open', open); if (open) { TOPEN.add(id); TSHUT.delete(id); } else { TSHUT.add(id); TOPEN.delete(id); } return; }
    const fb = e.target.closest('[data-fold]'); if (fb) { const id = fb.dataset.fold; TFOLD.has(id) ? TFOLD.delete(id) : TFOLD.add(id); drawCust(); return; }
    const tk = e.target.closest('[data-tick]'); if (tk) { tick(Number(tk.dataset.tick)); return; }
    if (e.target.closest('[data-plan]')) { planEmail(); return; }
    const hm = e.target.closest('[data-hm]'); if (hm) { const r = rows().find((x) => x.key === hm.dataset.hm); if (r) openCust(r.name); return; }
    const h = e.target.closest('[data-href]'); if (h && h.dataset.href) { window.open(h.dataset.href, '_blank', 'noopener'); return; }
    const c = e.target.closest('[data-cust]'); if (c) { openCust(c.dataset.cust); }
  }

  // ------------------------------------------------------------ keep it fresh as ORBIT polls
  let last = 0;
  setInterval(() => {
    if (!P().S.data || !$('nlHome')) return;   // pages not built yet
    paintTop();
    const seq = P().S.data.seq || 0;
    if (seq === last) return; last = seq;
    if (document.activeElement && /INPUT|TEXTAREA|SELECT/.test(document.activeElement.tagName) && document.activeElement.closest('#nlPages')) return;   // don't redraw under someone typing
    if (tab === 'home') drawHome(); else if (tab === 'customers') drawList(); else if (tab === 'cust' && ctab !== 'contacts') drawCust(); else if (tab === 'work') drawRaise(); else if (tab === 'intel' && !ELP.key) drawIntel(true);
  }, 4000);
  window.addEventListener('keydown', (e) => { if (e.key === 'Escape' && tab === 'cust' && !document.querySelector('.modal-backdrop:not([hidden]), .drawer:not([hidden])')) { if (detail) { detail = null; whatIf.clear(); drawCust(); } else go('customers'); } });

  // Wait for ORBIT's first data, scores and engagement, then draw
  const start = setInterval(async () => {
    const p = P(); if (!p.S.data) return;
    clearInterval(start);
    await Promise.all([techFirst, p.ENG.data ? null : p.loadEngagement()]).catch(() => { });
    const want = (location.hash.match(/nl=([a-z]+)/) || [])[1], cust = decodeURIComponent((location.hash.match(/c=([^&]+)/) || [])[1] || '');
    if (want) tab = want;
    apply();
    if (cust) {
      const r = rows().find((x) => key(x.name).startsWith(key(cust))), dd = (location.hash.match(/d=(tech|eng)/) || [])[1];
      if (r) { openCust(r.name); if (dd) { detail = dd; drawCust(); } }
    }
  }, 300);
  window.ORBIT_NL = { go, openCust, apply };
})();
