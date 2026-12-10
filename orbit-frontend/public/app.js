(() => {
  'use strict';

  const $ = (id) => document.getElementById(id);

  // One theme (7 Dec 2026, Rob): Softcat, in dark or light. orbit.mode = 'dark' | 'light'; not set = match Windows.
  // The sun/moon in the top bar and Settings > Appearance both set it. Kept on this PC only, applied before anything draws.
  const THEMES = ['softcat'];
  const sysLight = window.matchMedia ? matchMedia('(prefers-color-scheme: light)') : null;
  const modeNow = () => { const m = localStorage.getItem('orbit.mode'); return m === 'light' || m === 'dark' ? m : (sysLight && sysLight.matches ? 'light' : 'dark'); };
  function applyTheme() {
    const root = document.documentElement;
    root.dataset.theme = 'softcat';
    root.dataset.mode = modeNow();
    root.classList.toggle('calm', localStorage.getItem('orbit.calm') === 'on');
    const meta = document.querySelector('meta[name="theme-color"]');
    if (meta) meta.content = getComputedStyle(root).getPropertyValue('--bg').trim() || '#03050b';   // the app window's title bar
  }
  applyTheme();
  sysLight?.addEventListener?.('change', () => { if (!localStorage.getItem('orbit.mode')) { applyTheme(); window.dispatchEvent(new Event('orbit-mode')); } });
  // For the top-bar sun/moon (newlayout.js) and Settings: 'dark' | 'light' | 'auto' (match Windows)
  window.ORBIT_MODE = {
    get: modeNow,
    set(m) { if (m === 'auto') localStorage.removeItem('orbit.mode'); else localStorage.setItem('orbit.mode', m); applyTheme(); window.dispatchEvent(new Event('orbit-mode')); },
  };

  // Space theme (8 Dec 2026, Rob): drifting glows (CSS) + twinkling stars (this canvas) behind every page.
  // orbit.space = full | subtle | off; orbit.motion = on | still (an old "Calm background" choice counts as still).
  // The star loop stops completely when ORBIT is hidden or minimised, Windows asks for less motion,
  // the background is off, or Present is open (it has its own space).
  const spaceBg = (() => {
    const root = document.documentElement, cv = $('spStars'), cx = cv && cv.getContext('2d');
    const rm = window.matchMedia ? matchMedia('(prefers-reduced-motion: reduce)') : { matches: false };
    let st = [], raf = 0;
    const level = () => { const v = localStorage.getItem('orbit.space'); return v === 'subtle' || v === 'off' ? v : 'full'; };
    const still = () => { const m = localStorage.getItem('orbit.motion'); return m ? m === 'still' : localStorage.getItem('orbit.calm') === 'on'; };
    function seed() {
      if (!cx) return;
      const dpr = window.devicePixelRatio || 1; cv.width = innerWidth * dpr; cv.height = innerHeight * dpr;
      const n = Math.round(Math.min(220, innerWidth * innerHeight / 7000));
      st = Array.from({ length: n }, () => ({ x: Math.random() * cv.width, y: Math.random() * cv.height, r: (.35 + Math.random() * 1.05) * dpr, p: Math.random() * 6.28, v: (.04 + Math.random() * .12) * dpr }));
      colours(); draw(performance.now(), false);
    }
    let rgb = '255, 255, 255', op = .8;
    const colours = () => { const c = getComputedStyle(root); rgb = c.getPropertyValue('--sp-star').trim() || rgb; op = parseFloat(c.getPropertyValue('--sp-star-op')) || .8; };
    function draw(t, move) {
      cx.clearRect(0, 0, cv.width, cv.height); cx.fillStyle = `rgb(${rgb})`;
      for (const s of st) {
        if (move) { s.x -= s.v; if (s.x < 0) s.x = cv.width; }
        cx.globalAlpha = op * (.3 + .7 * (.5 + .5 * Math.sin(t / 1100 + s.p)));
        cx.beginPath(); cx.arc(s.x, s.y, s.r, 0, 6.28); cx.fill();
      }
    }
    const loop = (t) => { draw(t, true); raf = requestAnimationFrame(loop); };
    function update() {
      root.dataset.space = level();
      const presenting = !!$('present') && !$('present').hidden;
      const stop = still() || rm.matches || document.hidden || level() === 'off' || presenting;
      root.classList.toggle('sp-still', stop);
      cancelAnimationFrame(raf); raf = 0;
      if (!cx || level() === 'off') return;
      if (stop) draw(performance.now(), false); else raf = requestAnimationFrame(loop);
    }
    document.addEventListener('visibilitychange', update);
    rm.addEventListener?.('change', update);
    window.addEventListener('orbit-mode', () => { if (cx) { colours(); draw(performance.now(), false); } });
    let rt; window.addEventListener('resize', () => { clearTimeout(rt); rt = setTimeout(() => { seed(); update(); }, 150); });
    seed(); update();
    return { update, level, motion: () => (still() ? 'still' : 'on'),
      set(k, v) { localStorage.setItem(k === 'level' ? 'orbit.space' : 'orbit.motion', v); update(); } };
  })();

  const ICONS = {
    email: '<svg viewBox="0 0 24 24"><rect x="3" y="5" width="18" height="14" rx="3"/><path d="m4 7 8 6 8-6"/></svg>',
    chat: '<svg viewBox="0 0 24 24"><path d="M5 5h14a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2h-7l-5 4v-4H5a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2z"/></svg>',
    ticket: '<svg viewBox="0 0 24 24"><path d="M4 7a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v3a2 2 0 0 0 0 4v3a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2v-3a2 2 0 0 0 0-4z"/></svg>',
    call: '<svg viewBox="0 0 24 24"><path d="M22 16.9v3a2 2 0 0 1-2.2 2 19.8 19.8 0 0 1-8.6-3.1 19.5 19.5 0 0 1-6-6A19.8 19.8 0 0 1 2.1 4.2 2 2 0 0 1 4.1 2h3a2 2 0 0 1 2 1.7c.1.9.4 1.8.7 2.7a2 2 0 0 1-.5 2.1L8 9.8a16 16 0 0 0 6 6l1.3-1.3a2 2 0 0 1 2.1-.4c.9.3 1.8.6 2.7.7a2 2 0 0 1 1.7 2z"/></svg>',
    calendar: '<svg viewBox="0 0 24 24"><rect x="3" y="4" width="18" height="18" rx="3"/><path d="M16 2v4M8 2v4M3 10h18"/></svg>',
    flexera: '<svg viewBox="0 0 24 24"><rect x="3" y="7" width="18" height="13" rx="2"/><path d="M9 7V5a2 2 0 0 1 2-2h2a2 2 0 0 1 2 2v2M3 13h18"/></svg>',
    summary: '<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"/></svg>',
    snow: '<svg viewBox="0 0 24 24"><path d="M12 2v20M4.2 7l15.6 10M4.2 17 19.8 7"/><path d="m9.5 3.5 2.5 2 2.5-2M9.5 20.5l2.5-2 2.5 2"/></svg>',
    atlas: '<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3c2.5 2.6 3.8 5.6 3.8 9s-1.3 6.4-3.8 9c-2.5-2.6-3.8-5.6-3.8-9S9.5 5.6 12 3z"/></svg>',
    fullOn: '<svg viewBox="0 0 24 24"><path d="M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5"/></svg>',
    fullOff: '<svg viewBox="0 0 24 24"><path d="M9 4v5H4M15 4v5h5M9 20v-5H4M15 20v-5h5"/></svg>',
    bellOn: '<svg viewBox="0 0 24 24"><path d="M6 8a6 6 0 1 1 12 0c0 7 3 9 3 9H3s3-2 3-9"/><path d="M10.3 21a1.94 1.94 0 0 0 3.4 0"/></svg>',
    moon: '<svg viewBox="0 0 24 24"><path d="M21 12.8A9 9 0 1 1 11.2 3a7 7 0 0 0 9.8 9.8z"/></svg>',
    moonOff: '<svg viewBox="0 0 24 24"><path d="M21 12.8A9 9 0 1 1 11.2 3a7 7 0 0 0 9.8 9.8z"/><path d="M3 3l18 18"/></svg>',
    phone: '<svg viewBox="0 0 24 24"><path d="M22 16.9v3a2 2 0 0 1-2.2 2 19.8 19.8 0 0 1-8.6-3.1 19.5 19.5 0 0 1-6-6A19.8 19.8 0 0 1 2.1 4.2 2 2 0 0 1 4.1 2h3a2 2 0 0 1 2 1.7c.1.9.4 1.8.7 2.7a2 2 0 0 1-.5 2.1L8 9.8a16 16 0 0 0 6 6l1.3-1.3a2 2 0 0 1 2.1-.4c.9.3 1.8.6 2.7.7a2 2 0 0 1 1.7 2z"/></svg>',
    bellOff: '<svg viewBox="0 0 24 24"><path d="M6 8a6 6 0 0 1 9.3-5M18 8c0 7 3 9 3 9H9M3 17s3-2 3-9"/><path d="M10.3 21a1.94 1.94 0 0 0 3.4 0M2 2l20 20"/></svg>',
    soundOn: '<svg viewBox="0 0 24 24"><path d="M11 5 6 9H2v6h4l5 4V5z"/><path d="M15.5 8.5a5 5 0 0 1 0 7M19 5a10 10 0 0 1 0 14"/></svg>',
    soundOff: '<svg viewBox="0 0 24 24"><path d="M11 5 6 9H2v6h4l5 4V5z"/><path d="m23 9-6 6M17 9l6 6"/></svg>',
  };
  const LABEL = { email: 'Outlook', chat: 'Teams', ticket: 'ServiceNow', call: 'Teams call', calendar: 'Calendar', flexera: 'Flexera', summary: 'Morning summary', snow: 'Snow', atlas: 'Snow Atlas' };

  const S = {
    since: 0,
    first: true,
    data: null,
    events: [],
    known: new Set(),          // item keys already rendered once
    fresh: new Map(),          // key -> expiry timestamp for the highlight animation
    filters: { email: 'all', chat: 'all', ticket: 'all' },
    sound: localStorage.getItem('orbit.sound') !== 'off',
    alerts: localStorage.getItem('orbit.alerts') === 'on' && 'Notification' in window && Notification.permission === 'granted',
    prev: {},
    read: new Set(JSON.parse(localStorage.getItem('orbit.read') || '[]')),   // items picked up from notifications that you've opened
    cleared: new Set(JSON.parse(localStorage.getItem('orbit.cleared') || '[]')),   // items you've clicked to clear from the dashboard
    snoozed: JSON.parse(localStorage.getItem('orbit.snoozed') || '{}'),            // key -> { until: ms, label } - hidden until then
    staleDays: Number(localStorage.getItem('orbit.staleDays')) || 5,               // a case is "quiet" after this many days without an update
    groupTickets: localStorage.getItem('orbit.groupTickets') === '1',              // Tickets panel: group by customer
    snowTab: (localStorage.getItem('orbit.snowTab') || '').replace(/^atlas.*/, 'atlas'),   // Snow panel tab (snow = Dedicated, atlas)
    tab: localStorage.getItem('orbit.tab') || '',                            // Tickets panel tab (a ServiceNow queue, or Flexera)
    fxNew: false,
  };
  const localOn = (d) => d?.local?.status === 'listening';
  const readKey = (x) => (x.local ? x.key || x.id : null);
  const isUnread = (x) => x.unread && !(x.local && S.read.has(readKey(x)));
  function markRead(key) {
    S.read.add(key);
    localStorage.setItem('orbit.read', JSON.stringify([...S.read].slice(-500)));
  }

  // ------------------------------------------------------------ helpers
  const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const safeUrl = (u) => (/^https:\/\//i.test(u || '') ? u : '#');
  const initials = (n) => String(n || '?').split(/[\s,]+/).filter(Boolean).slice(0, 2).map((w) => w[0]).join('').toUpperCase();

  function ago(iso) {
    if (!iso) return '';
    const s = Math.max(0, (Date.now() - new Date(iso).getTime()) / 1000);
    if (s < 45) return 'now';
    if (s < 3600) return Math.round(s / 60) + 'm';
    if (s < 86400) return Math.round(s / 3600) + 'h';
    const d = new Date(iso);
    return s < 7 * 86400 ? d.toLocaleDateString(undefined, { weekday: 'short' }) : d.toLocaleDateString(undefined, { day: 'numeric', month: 'short' });
  }

  // ORBIT's per-user access key (threat model T1). ORBIT opens this window with it in the address fragment
  // (#k=...), which never leaves the browser; we keep it for this window's session and tidy the address bar.
  const KEY = (() => {
    const m = location.hash.match(/(?:^#|&)k=([A-Za-z0-9_-]{32,})/);
    if (m) { sessionStorage.setItem('orbit.key', m[1]); history.replaceState(null, '', location.pathname + location.search); }
    return sessionStorage.getItem('orbit.key') || '';
  })();
  const withKey = (path) => path + (path.includes('?') ? '&' : '?') + 'k=' + encodeURIComponent(KEY);
  let locked = false;

  async function api(path, method = 'GET', body) {
    const opts = { method, headers: { 'X-Orbit-Key': KEY } };
    if (method === 'POST') opts.headers['X-Dashboard'] = '1';
    if (body !== undefined) { opts.headers['Content-Type'] = 'application/json'; opts.body = JSON.stringify(body); }
    let r;
    try { r = await fetch(path, opts); }
    catch (e) {
      // The browser only says "Failed to fetch": ORBIT itself isn't running (quit from the tray, or the PC restarted)
      const down = new TypeError('ORBIT has stopped, so this couldn\'t load. Start ORBIT again from its icon, then try again.');
      down.orbitDown = true; throw down;
    }
    const data = await r.json().catch(() => ({}));
    if (r.status === 401) { showLocked(); throw new Error('ORBIT needs to be opened from its icon.'); }
    if (!r.ok) throw new Error(data.error || r.statusText);
    return data;
  }

  // Opened without the key (e.g. typed into a normal browser tab): explain, instead of showing an empty dashboard
  function showLocked() {
    if (locked) return; locked = true;
    // SAMSync platform build: signed out (or the session ended), so go to the shared sign-in page
    if (location.pathname !== '/login.html') { location.href = '/login.html?next=' + encodeURIComponent(location.pathname + location.search); return; }
    const el = document.createElement('div');
    el.className = 'locked';
    el.innerHTML = '<div class="locked-card"><h2>Open ORBIT from its icon</h2><p>For your security, ORBIT only shows your mail, chats and tickets in the window it opens itself. Use the ORBIT icon on your Desktop, in the Start menu or in the tray by the clock.</p></div>';
    document.body.appendChild(el);
  }

  // ------------------------------------------------------------ sound + alerts
  let audio;
  function chime(src) {
    if (!S.sound) return;
    try {
      audio = audio || new (window.AudioContext || window.webkitAudioContext)();
      const notes = { email: [880, 1320], chat: [660, 990], ticket: [523, 784, 1046], call: [784, 988, 784, 988, 784, 988], calendar: [1046, 784], flexera: [698, 932, 1175], snow: [988, 740, 988], atlas: [988, 740, 988], summary: [523, 659, 784, 1046] }[src] || [880];
      notes.forEach((f, i) => {
        const o = audio.createOscillator(), g = audio.createGain(), t = audio.currentTime + i * 0.11;
        o.type = 'sine'; o.frequency.value = f;
        g.gain.setValueAtTime(0, t); g.gain.linearRampToValueAtTime(0.12, t + 0.015); g.gain.exponentialRampToValueAtTime(0.0001, t + 0.45);
        o.connect(g).connect(audio.destination); o.start(t); o.stop(t + 0.5);
      });
    } catch { /* audio blocked until first click - fine */ }
  }

  function toast(ev) {
    const el = document.createElement('a');
    el.className = 'toast'; el.dataset.src = ev.source; el.href = safeUrl(ev.link); el.target = '_blank'; el.rel = 'noopener';
    el.innerHTML = `<div class="ico">${ICONS[ev.source] || ''}</div><div><div class="t">${esc(ev.title)}</div><div class="d">${esc(ev.detail)}</div></div>`;
    $('toasts').appendChild(el);
    const kill = () => { el.classList.add('out'); setTimeout(() => el.remove(), 300); };
    setTimeout(kill, 8000);
    while ($('toasts').children.length > 4) $('toasts').firstElementChild.remove();
  }

  function notify(ev) {
    if (ev.source === 'flexera' && S.tab !== 'fx') S.fxNew = true;
    // On a call or muted: no pop-up, chime or desktop alert - the item still appears in the dashboard
    if (S.alertState && S.alertState.quiet) { S.suppressed = (S.suppressed || 0) + 1; return; }
    toast(ev);
    chime(ev.source);
    if (S.alerts && (document.hidden || !document.hasFocus())) {
      try {
        const n = new Notification(`${ev.title}`, { body: `${LABEL[ev.source]} · ${ev.detail || ''}`, tag: `pulse-${ev.id}`, silent: true });
        n.onclick = () => { window.focus(); if (ev.link) window.open(safeUrl(ev.link), '_blank', 'noopener'); n.close(); };
      } catch { /* ignore */ }
    }
  }

  // Desktop alerts, sound, refresh, mute and full screen: called from Settings › Alerts, the welcome steps and the new top bar's
  // name menu (the old top bar's buttons and Alerts menu went 10 Dec 2026)
  async function toggleAlerts() {
    if (!('Notification' in window)) return alert('This browser does not support desktop notifications.');
    if (S.alerts) { S.alerts = false; }
    else {
      const p = Notification.permission === 'granted' ? 'granted' : await Notification.requestPermission();
      S.alerts = p === 'granted';
      if (!S.alerts) alert('Notifications are blocked for this page. Allow them in your browser site settings.');
      else new Notification(`${S.data?.appName || 'ORBIT'} alerts are on`, { body: 'You will get a desktop alert for new emails, chats and tickets.', silent: true });
    }
    localStorage.setItem('orbit.alerts', S.alerts ? 'on' : 'off');
  }
  function toggleSound() {
    S.sound = !S.sound;
    localStorage.setItem('orbit.sound', S.sound ? 'on' : 'off');
    if (S.sound) chime('chat');
  }
  async function refreshNow() {
    await api('/api/refresh', 'POST').catch(() => {});
    tick();
  }

  // ------------------------------------------------------------ quiet alerts: on a call, or muted
  const hhmm = (iso) => new Date(iso).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });
  function renderQuiet(a) {
    a = a || {};
    const was = S.alertState && S.alertState.quiet;
    S.alertState = a;
    if (document.activeElement !== $('fPrefCalls')) $('fPrefCalls').checked = a.pauseDuringCalls !== false;
    // Back from a call or mute: one catch-up note instead of everything at once
    if (was && !a.quiet && S.suppressed) {
      const n = S.suppressed; S.suppressed = 0;
      toast({ source: 'summary', title: `${n} new ${n === 1 ? 'alert' : 'alerts'} while you were busy`, detail: "They're in your dashboard and in Live activity." });
      chime('summary');
    }
  }

  async function setAlerts(patch) {
    const r = await api('/api/settings', 'POST', { alerts: patch }).catch(() => null);
    await tick();
    return r;
  }
  // Mute alerts: v is minutes ('60'), 'tomorrow' (8am) or 'off'
  async function muteFor(v) {
    v = String(v); let until = null;
    if (v === 'tomorrow') { const t = new Date(); t.setDate(t.getDate() + 1); t.setHours(8, 0, 0, 0); until = t.toISOString(); }
    else if (v !== 'off') until = new Date(Date.now() + Number(v) * 60000).toISOString();
    if (v === 'off') S.suppressed = S.suppressed || 0;   // the catch-up note shows as alerts come back on
    await setAlerts({ mutedUntil: until });
  }

  // ------------------------------------------------------------ full screen
  // Hides the title bar and the Windows taskbar. ORBIT remembers the choice and opens full screen next time.
  // Either the page asked for full screen, or Edge itself is full screen (F11 / opened with --start-fullscreen)
  const isFull = () => !!document.fullscreenElement || window.matchMedia('(display-mode: fullscreen)').matches;
  function paintFull() {
    document.body.classList.toggle('is-full', isFull());
  }
  let fullTimer;
  function rememberFull() {   // wait for the switch to settle, then save it so ORBIT reopens the same way
    clearTimeout(fullTimer);
    fullTimer = setTimeout(() => { paintFull(); api('/api/settings', 'POST', { fullscreen: isFull() }).catch(() => {}); }, 400);
  }
  async function toggleFull() {
    try {
      if (document.fullscreenElement) await document.exitFullscreen();
      else if (isFull()) {   // opened full screen by Windows/Edge (F11 or start-up): the page can't undo that itself
        toast({ source: 'summary', title: 'Press F11 to leave full screen', detail: 'ORBIT will open in a normal window next time.' });
        api('/api/settings', 'POST', { fullscreen: false }).catch(() => {});
        return;
      } else {
        await document.documentElement.requestFullscreen({ navigationUI: 'hide' });
        toast({ source: 'summary', title: 'Full screen', detail: 'Press Esc or F11, or choose Full screen again in your name menu, to exit.' });
      }
    } catch { /* ignore */ }
    rememberFull();
  }
  document.addEventListener('fullscreenchange', rememberFull);
  window.addEventListener('resize', rememberFull);   // also catches F11, which doesn't fire fullscreenchange

  document.querySelectorAll('.chips').forEach((group) => {
    group.addEventListener('click', (e) => {
      const btn = e.target.closest('button'); if (!btn) return;
      group.querySelectorAll('button').forEach((b) => b.classList.toggle('on', b === btn));
      S.filters[group.dataset.filter] = btn.dataset.v;
      render();
    });
  });

  // Your first name, for sign-offs and report footers (the old header's clock and greeting went 10 Dec 2026)
  const greetName = () => S.data?.displayName || (S.data && !S.data.demo && S.data.ms?.user ? String(S.data.ms.user).split(/[\s.,]/)[0] : '');

  // ------------------------------------------------------------ rendering
  function freshClass(key) {
    if (!S.first && !S.known.has(key)) S.fresh.set(key, Date.now() + 2500);
    S.known.add(key);
    const exp = S.fresh.get(key);
    return exp && exp > Date.now() ? ' fresh' : '';
  }

  function msSignInBox(ms) {
    if (ms.status === 'pending') {
      return `<div class="ms-box">
        <p>1. Open <a href="${safeUrl(ms.uri)}" target="_blank" rel="noopener">${esc(ms.uri)}</a><br>2. Enter this code and sign in with your work account:</p>
        <div class="code" data-copy="${esc(ms.code)}" title="Click to copy">${esc(ms.code)}</div>
        <p class="small muted">Waiting for you to finish signing in…</p></div>`;
    }
    return '';
  }

  function connectMs(d) {
    const ms = d.ms;
    if (ms.status === 'pending') return `<div class="empty"><h3>Sign in to Microsoft 365</h3>${msSignInBox(ms)}</div>`;
    return `<div class="empty">
      <h3>Connect Outlook &amp; Teams</h3>
      <p>Sign in once with your work account to stream your inbox and chats here.</p>
      ${ms.error ? `<p class="err">${esc(ms.error)}</p>` : ''}
      <button class="btn" data-action="login">Sign in with Microsoft</button></div>`;
  }

  function snMessage(d) {
    const sn = d.sn;
    if (sn.status === 'empty') return '<div class="empty clear"><h3>No tickets</h3><p>Nothing in your queue right now. Nice.</p></div>';
    const title = sn.status === 'error' ? 'ServiceNow error' : 'Connect ServiceNow';
    return `<div class="empty"><h3>${title}</h3>
      <p>${sn.status === 'error' ? '' : 'Add your instance and sign-in details to watch your ticket queue.'}</p>
      ${sn.error ? `<p class="err">${esc(sn.error)}</p>` : ''}
      <button class="btn" data-action="settings">${sn.status === 'error' ? 'Check settings' : 'Connect ServiceNow'}</button></div>`;
  }

  // Shown when a panel is fed only by this PC's notifications and nothing has arrived yet
  function listeningEmpty(what, extra) {
    return `<div class="empty"><div class="listening"><span></span><span></span><span></span></div>
      <h3>Listening for ${what}</h3><p>They'll appear here the moment a notification pops up on this PC.</p>${extra || ''}</div>`;
  }
  // ------------------------------------------------------------ click to clear
  // Clicking an item clears it from the dashboard (it's been dealt with); the small ↗ button opens it instead.
  // Keys include what changes when there's news, so a ticket whose status changes or a Flexera case with a new
  // update comes back.
  const CK = {
    email: (m) => 'e:' + m.id,
    chat: (c) => 'c:' + c.key,
    ticket: (t) => 't:' + t.id + '|' + (t.state || ''),
    fx: (c) => 'f:' + c.number + '|' + c.time,
    event: (e) => 'v:' + e.time + '|' + e.title,
  };
  // Hidden if cleared, or snoozed and the snooze hasn't run out yet
  const notCleared = (kind) => (x) => { const k = CK[kind](x); const z = S.snoozed[k]; return !S.cleared.has(k) && !(z && z.until > Date.now()); };
  // The data with cleared and snoozed items taken out - used for every list and count
  function visibleData(d) {
    return Object.assign({}, d, {
      emails: d.emails.filter(notCleared('email')),
      chats: d.chats.filter(notCleared('chat')),
      tickets: (d.tickets || []).filter(notCleared('ticket')),
      flexera: (d.flexera || []).filter(notCleared('fx')),
      snQueues: (d.snQueues || []).map((q) => Object.assign({}, q, { items: q.items.filter(notCleared('ticket')) })),
    });
  }
  function saveCleared() { localStorage.setItem('orbit.cleared', JSON.stringify([...S.cleared].slice(-2000))); }
  // Item wrapper: click = clear, ↗ = open (in a new window, or the Flexera portal window)
  function itemOpen(cls, key, url, extra, portal) {
    return `<div class="${cls}" data-clear="${esc(key)}" tabindex="0" title="Click to clear · ↗ to open"${extra || ''}>`;
  }
  function openBtn(url, portal) {
    const u = safeUrl(url);
    if (u === '#') return '';
    return `<button class="open-btn" title="Open" ${portal ? `data-portal="${esc(u)}"` : `data-href="${esc(u)}"`}>↗</button>`;
  }
  // Time, then the hover buttons: 👁 preview (tickets, Flexera), ⏰ snooze, ↗ open
  const meta = (time, url, portal, o) => {
    o = o || {};
    const pv = o.preview ? `<button class="mini-btn preview-btn" data-preview="${esc(o.preview)}" title="Preview">👁</button>` : '';
    const sz = o.key ? `<button class="mini-btn snooze-btn" data-snooze="${esc(o.key)}" data-label="${esc(o.label || '')}" title="Snooze">⏰</button>` : '';
    return `<span class="meta"><span class="when" data-t="${esc(time)}"${o.whenTitle ? ` title="${esc(o.whenTitle)}"` : ''}>${o.whenText || ago(time)}</span>${pv}${sz}${openBtn(url, portal)}</span>`;
  };

  function clearItem(el) {
    const key = el.dataset.clear; if (!key) return;
    // Name it by its subject/title first, then sender, case or ticket number
    const pick = ['.subject', '.t', '.who', '.num'].map((s) => el.querySelector(s)).find((x) => x && x.textContent.trim());
    const label = pick ? pick.textContent : 'Item';
    el.classList.add('clearing');
    setTimeout(() => {
      S.cleared.add(key); saveCleared(); render();
      undoToast(label.trim(), key);
    }, 220);
  }
  // key can be one key or a list (Clear on a whole panel); Undo puts them all back
  function undoToast(label, key) {
    const keys = Array.isArray(key) ? key : [key];
    const t = document.createElement('div');
    t.className = 'toast undo'; t.dataset.src = 'summary';
    t.innerHTML = `<div class="d">Cleared <strong>${esc(label.length > 48 ? label.slice(0, 48) + '…' : label)}</strong></div><button class="undo-btn">Undo</button>`;
    t.querySelector('.undo-btn').onclick = () => { keys.forEach((k) => S.cleared.delete(k)); saveCleared(); render(); t.remove(); };
    $('toasts').appendChild(t);
    setTimeout(() => { t.classList.add('out'); setTimeout(() => t.remove(), 300); }, 5000);
    while ($('toasts').children.length > 4) $('toasts').firstElementChild.remove();
  }

  // "Clear" on a panel: clears everything that panel is showing right now (respecting its All/Unread filter).
  // Dashboard only - nothing is deleted or marked read in Outlook or Teams.
  function clearAll(kind) {
    if (!S.data) return;
    const d = visibleData(S.data);
    let list = kind === 'email' ? d.emails : kind === 'chat' ? d.chats : S.events.filter(notCleared('event'));
    if (kind !== 'event' && S.filters[kind] === 'unread') list = list.filter(isUnread);
    const keys = list.map(CK[kind]);
    if (!keys.length) return;
    keys.forEach((k) => S.cleared.add(k)); saveCleared(); render();
    const what = { email: 'email', chat: 'chat', event: 'activity item' }[kind];
    undoToast(`${keys.length} ${what}${keys.length === 1 ? '' : 's'}`, keys);
  }
  document.querySelectorAll('[data-clear-all]').forEach((b) => b.addEventListener('click', () => clearAll(b.dataset.clearAll)));

  function renderEmails(d) {
    const graph = d.ms.status === 'signed_in';
    if (!graph && !localOn(d)) return connectMs(d);
    let list = d.emails;
    if (S.filters.email === 'unread') list = list.filter(isUnread);
    if (!list.length) {
      if (!graph) return listeningEmpty('new emails', d.ms.status === 'pending' ? msSignInBox(d.ms) : '');
      return `<div class="empty clear"><h3>Inbox zero</h3><p>${S.filters.email === 'unread' ? 'No unread email.' : 'Nothing here.'}</p></div>`;
    }
    return list.map((m) => `
      ${itemOpen('item' + (isUnread(m) ? ' unread' : '') + freshClass('e' + m.id), CK.email(m))}
        <div class="avatar">${esc(initials(m.from))}</div>
        <div class="body">
          <div class="row"><span class="who">${esc(m.from)}</span>${meta(m.time, m.link, false, { key: CK.email(m), label: m.title })}</div>
          <div class="subject">${m.important ? '<span class="flag" title="High importance">!</span>' : ''}${esc(m.title)}</div>
          <div class="preview">${esc(m.preview)}</div>
        </div>
      </div>`).join('');
  }

  function renderChats(d) {
    const graph = d.ms.status === 'signed_in';
    if (!graph && !localOn(d)) return connectMs(d);
    let list = d.chats;
    if (S.filters.chat === 'unread') list = list.filter(isUnread);
    if (!list.length) {
      if (!graph) return listeningEmpty('Teams messages');
      return `<div class="empty clear"><h3>All caught up</h3><p>No ${S.filters.chat === 'unread' ? 'unread ' : ''}chats.</p></div>`;
    }
    return list.map((c) => `
      ${itemOpen('item' + (isUnread(c) ? ' unread' : '') + freshClass('c' + c.key), CK.chat(c))}
        <div class="avatar">${esc(initials(c.name))}</div>
        <div class="body">
          <div class="row"><span class="who">${esc(c.name)}</span>${meta(c.time, c.link, false, { key: CK.chat(c), label: c.name })}</div>
          <div class="preview">${c.mine ? '<span class="muted">You: </span>' : c.group ? `<span class="muted">${esc(String(c.from).split(' ')[0])}: </span>` : ''}${esc(c.preview)}</div>
        </div>
      </div>`).join('');
  }

  // Flexera cases, followed from Flexera's case emails
  function renderFlexera(d) {
    const list = d.flexera || [];
    if (!list.length) {
      return `<div class="empty"><div class="listening"><span></span><span></span><span></span></div>
        <h3>Listening for Flexera cases</h3>
        <p>When Flexera emails you about a case (new, updated, waiting on you, closed), it appears here with an alert.</p>
        <button class="btn" data-action="fx-portal">Open Flexera portal</button></div>`;
    }
    const stCls = { New: 'st-new', 'Needs your reply': 'st-needs', Closed: 'st-closed' };
    return list.map((c) => `
      ${itemOpen('item fx' + freshClass('f' + c.number + c.time), CK.fx(c))}
        <div class="body">
          <div class="row"><span class="num">#${esc(c.number)}</span>${meta(c.time, c.link, true, { key: CK.fx(c), label: '#' + c.number + ' ' + c.title, preview: 'fx:' + c.number })}</div>
          <div class="subject" style="color:var(--text)">${esc(c.title)}</div>
          ${c.preview ? `<div class="preview">${esc(c.preview)}</div>` : ''}
          <div class="tags">
            <span class="tag ${stCls[c.status] || ''}">${esc(c.status)}</span>
            ${c.updates > 1 ? `<span class="tag">${c.updates} updates</span>` : ''}
            ${((S.fxLinks && S.fxLinks.byFx[c.number]) || []).map((t) => `<span class="tag st-sn" title="${esc(t.title)}">${esc(t.number)}</span>`).join('')}
          </div>
        </div>
      </div>`).join('');
  }

  // ------------------------------------------------------------ Snow License Manager: has the DUJ run on each site?
  const SNOW_STATUS = {
    ok: ['DUJ ran', 'st-ok'], late: ["DUJ hasn't run", 'st-late'], error: ["Couldn't check", 'st-late'],
    unknown: ['No inventory data', 'st-quiet'], waiting: ['Checking…', ''], setup: ['Not set up', ''],
    vpn: ['Needs VPN', 'st-quiet'],
  };
  const num = (n) => (typeof n === 'number' ? n.toLocaleString() : '–');
  // "13 hours ago", "2 days ago" (ago() gives weekday names after a day, which reads oddly here)
  const longAgo = (iso) => {
    const h = (Date.now() - new Date(iso).getTime()) / 3600e3;
    return h < 1 ? 'under an hour ago' : h < 48 ? `${Math.round(h)} hours ago` : `${Math.round(h / 24)} days ago`;
  };
  const checkedText = (iso) => (iso ? 'checked ' + (ago(iso) === 'now' ? 'just now' : ago(iso) + ' ago') : '');
  // A collapsed one-customer/one-site line for the Snow panel: full name on the first line (hover shows it too),
  // status and the "not scanned" count underneath. Click to open the details.
  // Atlas secret expiry: only shows within 30 days of the date you entered
  function secretNotice(iso) {
    if (!iso) return null;
    const days = Math.round((new Date(iso + 'T12:00:00') - new Date(new Date().toDateString() + ' 12:00:00')) / 86400e3);
    if (days > 30) return null;
    const when = days < 0 ? `expired ${-days} day${days === -1 ? '' : 's'} ago` : days === 0 ? 'expires today' : `expires in ${days} day${days === 1 ? '' : 's'}`;
    return { text: 'Secret ' + when, cls: days <= 7 ? 'urgent' : '' };
  }
  // Snow Atlas licence renewal (only for customers who granted "View license entitlements"): shows on the row within 90 days
  const daysTo = (ymd) => Math.round((new Date(ymd + 'T12:00:00') - new Date(new Date().toDateString() + ' 12:00:00')) / 86400e3);
  const ymdText = (ymd) => new Date(ymd + 'T12:00:00').toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
  // Renewals: an expired licence is dropped when the same product (SKU) has a later one; one that wasn't renewed stays
  const liveLicences = (l) => {
    const all = l?.items || [];
    return all.filter((x) => daysTo(x.expires) >= 0 || !all.some((y) => y.sku === x.sku && y.expires > x.expires));
  };
  const nextLicence = (l) => liveLicences(l).reduce((m, x) => (!m || x.expires < m ? x.expires : m), null);
  function licenceNotice(l) {
    const next = nextLicence(l); if (!next) return null;
    const days = daysTo(next); if (days > 90) return null;
    const when = days < 0 ? `expired ${-days} day${days === -1 ? '' : 's'} ago` : days === 0 ? 'expires today' : `expires in ${days} day${days === 1 ? '' : 's'}`;
    return { text: 'Atlas licence ' + when, cls: days <= 30 ? 'urgent' : '', days };
  }
  function licenceBlock(l) {
    if (!l) return '';
    if (l.error) return `<div class="preview muted small">Snow Atlas licences: ${esc(l.error)}</div>`;
    const items = liveLicences(l);
    if (!items.length) return '<div class="preview muted small">No Snow Atlas licences listed.</div>';
    return `<div class="audit lic"><div class="audit-h">Snow Atlas licences</div>
      <ul>${items.map((x) => { const d = daysTo(x.expires); return `<li class="${d <= 90 ? 'imp' : ''}"><span class="audit-t">${esc(x.name)}</span><span class="audit-w">Expires <b>${esc(ymdText(x.expires))}</b>${typeof x.quantity === 'number' ? ` · ${num(x.quantity)}` : ''}${d <= 90 ? ` · ${d < 0 ? 'expired' : d + ' days left'}` : ''}</span></li>`; }).join('')}</ul></div>`;
  }
  // "Raise case" for a customer with no inventory (no new scans, or no computers at all), once ServiceNow is connected
  const snLiveNow = () => S.data?.sn?.status === 'connected' || S.data?.demo;
  // "Case raised": an open ServiceNow case about this customer's inventory (found by ORBIT every few minutes, read-only).
  // It replaces the warning, and the customer stops counting as needing attention until the case is closed.
  const caseFor = (name) => (name && S.data?.raisedCases ? S.data.raisedCases[custKey(name)] : null) || null;
  const caseChip = (c) => (c.link
    ? `<a class="chip-btn case-chip" href="${esc(safeUrl(c.link))}" target="_blank" rel="noopener" title="${esc(c.title)} · opened ${esc(dayText(c.opened))}">✓ Case raised · ${esc(c.number)}</a>`
    : `<span class="chip-btn case-chip" title="${esc(c.title)}">✓ Case raised · ${esc(c.number)}</span>`);
  // Contacts and notes, and muting, are kept per customer name (same name rule as the customer view)
  const notesFor = (name) => (name && S.data?.customerNotes ? S.data.customerNotes[custKey(name)] : null) || null;
  const mutedFor = (name) => { const m = name && S.data?.muted ? S.data.muted[custKey(name)] : null; return m && new Date(m.until) > new Date() ? m : null; };
  const mutedText = (m) => (m?.reason === 'contacted'
    ? `Contacted ${new Date(m.contactedOn + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })}${m.caseNumber ? ' · ' + m.caseNumber : ''} · no response`
    : `Muted until ${new Date(m.until).toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short' })}`);
  // The full "Contacted, no response" record, as evidence (customer view, report, OrbPack, Summary)
  const contactedText = (m) => `Contacted on ${new Date(m.contactedOn + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric' })}${m.by ? ' by ' + m.by : ''}${m.caseNumber ? ', case ' + m.caseNumber : ''}: no response.${m.note ? ' ' + m.note + (/[.!?]$/.test(m.note) ? '' : '.') : ''}`;
  // An Atlas customer with no new scans or too many not scanned, that already has a case: handled, not a warning. Muted: quiet too.
  const atlasHandled = (t) => (t.status === 'late' || t.status === 'unknown' || isBadAtlas(t)) && !!caseFor(t.name) && !mutedFor(t.name);
  const atlasAttention = (t) => !mutedFor(t.name) && (t.status === 'error' || ((t.status === 'late' || isBadAtlas(t)) && !caseFor(t.name)));
  const raiseCaseBtn = (t) => { const c = caseFor(t.name); if ((t.status === 'late' || t.status === 'unknown' || isBadAtlas(t)) && c) return caseChip(c);
    return (t.status === 'late' || t.status === 'unknown' || isBadAtlas(t)) && snLiveNow()
      ? `<button class="chip-btn raise-case" data-raise-case="${esc(t.id)}" title="Open ServiceNow's New Case form, filled in for ${esc(t.name)}">Raise case</button>` : ''; };
  // The same for a Dedicated customer with too many devices not inventoried
  const snowCaseBtn = (siteId, c) => (isBadCust(c) && caseFor(c.name) ? caseChip(caseFor(c.name)) : isBadCust(c) && snLiveNow() && (S.data?.version?.level || 0) >= 8
    ? `<button class="chip-btn raise-case" data-raise-snow="${esc(siteId)}" data-name="${esc(c.name)}" title="Open ServiceNow's New Case form, filled in for ${esc(c.name)}">Raise case</button>` : '');
  // An Atlas customer (10+ computers) with at least the set % not scanned for the stale-days period: same rule as Dedicated
  const isBadAtlas = (t) => !t.error && isBadCust(t);
  // Licence vs devices (Atlas), agreed 26 Nov 2026: Snow Atlas's OWN usage figure (its Licenses and usage page: the highest number of
  // end-user + datacenter devices in the last 30 days, which is every computer in inventory, stale ones included) against the
  // EUC + Datacenter (or SAM) licences. Each product counts once at its largest in-date quantity (a renewal is listed twice).
  // Until the usage figure is readable ("View usage metrics"), the inventory total stands in: it's the same number.
  // Over 100% is flagged, with the computers not scanned for 7+ days as the likely cause (retiring them brings it down).
  // SaaS qualified users are shown for information only, never flagged: Atlas counts every SaaS account unless non-person ones are excluded.
  // Snow Atlas's usage metrics, what to call them, and which licences (SKUs) each is measured against
  const USAGE_METRICS = [['sam-eucdc-devices', 'Devices (end user + datacenter)', ['SO-EUC-H', 'SO-DC-H', 'SAM-SO-H', 'AT-EUC-H', 'AT-DC-H']], ['saas-qualified-users', 'SaaS qualified users', ['SAAS-H', 'SO-SAAS-H', 'AT-SAAS-H', 'SSMVE']],
    ['clm-licensable-resources', 'Cloud licence resources', ['SO-CLD-CL-H']], ['sam-containers-total-identified-containers', 'Containers (10 = 1 device)', ['AT-C-H-OTSL']]];
  const usageOf = (t, metric) => { const u = t?.usage; if (!u || u.status !== 'ok') return null; const i = (u.items || []).find((x) => x.metric === metric); return i && typeof i.value === 'number' ? i.value : null; };
  function licenceUse(t) {
    const owns = liveLicences(t?.licence);
    const lic = licensedQty(owns, USAGE_METRICS[0][2]), qty = lic.reduce((n, [, q]) => n + q, 0);
    if (!qty) return null;
    const atlas = usageOf(t, 'sam-eucdc-devices'), devices = atlas ?? (typeof t.total === 'number' ? t.total : null);
    if (devices == null) return null;
    const pct = Math.round(devices * 100 / qty), stale = typeof t.stale === 'number' ? t.stale : null;
    const sq = licensedQty(owns, USAGE_METRICS[1][2]).reduce((n, [, q]) => n + q, 0), su = usageOf(t, 'saas-qualified-users');
    // "after": roughly what it would be once the stale devices are retired (1 Dec 2026)
    const after = stale ? Math.round(Math.max(0, devices - stale) * 100 / qty) : null;
    return { qty, devices, pct, stale, after, fromAtlas: atlas != null, over: Math.max(0, devices - qty), state: pct > 100 ? 'over' : pct < 60 ? 'under' : 'ok',
      saas: su != null && sq ? { users: su, qty: sq, pct: Math.round(su * 100 / sq) } : null };
  }
  // Dedicated customers (30 Nov 2026): licensed devices typed in Contacts and notes, against their active devices in Snow License Manager
  function dedLicenceUse(c) {
    const qty = Number(notesFor(c?.name)?.licensedQty) || 0, t = c?.tech;
    const row = (S.data?.snow?.sites || []).flatMap((s) => s.customers || []).find((x) => custKey(x.name) === custKey(c?.name));
    const devices = t?.allDevices != null ? t.allDevices - (t.quarantined || 0) - (t.inactive || 0) : typeof row?.total === 'number' ? row.total : null;
    if (!qty || devices == null) return null;
    const pct = Math.round(devices * 100 / qty);
    return { qty, devices, pct, stale: null, fromAtlas: false, over: Math.max(0, devices - qty), state: pct > 100 ? 'over' : pct < 60 ? 'under' : 'ok', saas: null };
  }
  const useFor = (c) => (c?.tenant ? licenceUse(c.tenant) : dedLicenceUse(c));
  // Why it's over, and what brings it down
  const licenceNote = (u) => (u.state === 'over' && u.stale ? `${num(u.stale)} not scanned for ${S.data?.atlas?.staleDays || 7}+ days: retire them in Snow Atlas to bring this down${afterText(u)}` : '');
  const afterText = (u) => (u?.state === 'over' && u.after != null ? ` to about ${u.after}%` : '');
  // e.g. "42,146 devices in Snow Atlas · 30,000 licensed · 140% used: 12,146 over (18,399 not scanned for 7+ days: retire them…)"
  const licenceUseText = (u) => (u ? `${num(u.devices)} devices in Snow Atlas · ${num(u.qty)} licensed · ${u.pct}% used${u.state === 'over' ? `: ${num(u.over)} more than licensed` : u.state === 'under' ? ': lots of licences unused' : ''}${licenceNote(u) ? ` (${licenceNote(u)})` : ''}` : '');
  const saasUseText = (u) => (u?.saas ? `SaaS: ${num(u.saas.users)} users counted by Snow Atlas vs ${num(u.saas.qty)} licensed (${u.saas.pct}%)${u.saas.pct > 100 ? '. Check that non-person accounts are excluded in Snow Atlas' : ''}` : '');
  // Technical health score, 0–100, worked out by ORBIT itself (agreed 25 Nov 2026): inventory health 40, data processing 25, agent
  // versions 20, Extenders and connectors 15 (Atlas only). Scored out of what ORBIT can read ("coverage"). 75+ green, 50–74 amber.
  const techFor = (x) => (x ? S.tech?.scores?.[x.key] || null : null);
  function healthScore(x) { const t = techFor(x); return t && t.score !== null && t.score !== undefined ? t.score : null; }
  const scoreCls = (s) => (s === null || s === undefined ? 'na' : s >= 75 ? 'good' : s >= 50 ? 'warn' : 'bad');
  S.techAt = 0;
  async function loadTech(force) {
    if (!force && S.tech && Date.now() - S.techAt < 60e3) return S.tech;
    try { const t = await api('/api/tech'); if (t?.scores) { S.tech = t; S.techAt = Date.now(); } } catch { /* an older ORBIT without the new score: scores show as – */ }
    return S.tech;
  }
  // Technical health at the top of a customer's report: score ring, one tile per part, then "Fix these". Engagement colours.
  const TILE_NAMES = { inventory: 'Inventory', data: 'Data processing', agents: 'Agent versions', connectors: 'Extenders & connectors' };
  const partBand = (p) => (p.got === null || p.got === undefined ? 'none' : p.got / p.max >= 0.75 ? 'green' : p.got / p.max >= 0.5 ? 'amber' : 'red');
  function techHeaderHtml(x) {
    const t = techFor(x);
    if (!t) return '<div class="th-wrap"><p class="small muted">Technical health isn\'t available yet: restart ORBIT, or wait for the first check.</p></div>';
    const band = t.band || 'none', parts = (t.parts || []).slice();
    if (!parts.some((p) => p.key === 'connectors')) parts.push({ key: 'connectors', max: 15, got: null, note: 'Not measured for Dedicated sites', na: true });
    const issues = (t.issues || []).slice().sort((a, b) => (a.level === 'red' ? 0 : 1) - (b.level === 'red' ? 0 : 1));
    return `<div class="th-wrap"><div class="th-head">
        <div class="th-score">${scoreRing(t.score, t.band, 88)}<div><span class="band-chip ${band}">${esc(t.band || 'no score')}</span><b class="th-label">Technical health ${weekArrow(t.week)}</b>
          <span class="muted small">${t.coverage < 100 ? `Out of the ${t.coverage}% ORBIT can read` : 'Everything readable'}</span></div></div>
        ${parts.map((p) => { const b = partBand(p); return `<div class="th-tile ${b}"><span class="th-name">${esc(TILE_NAMES[p.key] || p.name)}</span>
          <b class="th-pts" style="color:${BAND_COL[b]}">${p.got === null || p.got === undefined ? '–' : Math.round(p.got)}<small> / ${p.max}</small></b>
          <span class="th-bar"><i style="width:${p.got === null || p.got === undefined ? 0 : Math.round(100 * p.got / p.max)}%;background:${BAND_COL[b]}"></i></span>
          <span class="th-note">${esc(p.note || '')}</span></div>`; }).join('')}
      </div>
      ${t.held ? `<p class="th-held">${esc(t.held)}.</p>` : ''}
      <div class="th-fix"><h5>${issues.length ? `Fix these <span class="muted small">${issues.length}</span>` : 'Fix these'}</h5>
        ${issues.length ? issues.map((i) => `<div class="th-issue ${i.level}"><i style="background:${BAND_COL[i.level] || BAND_COL.amber}"></i><b>${esc(i.text)}</b><span>${esc(i.do || '')}</span></div>`).join('')
          : '<div class="th-issue green"><i style="background:' + BAND_COL.green + '"></i><b>Nothing to fix</b><span>Everything ORBIT can see is working.</span></div>'}
        ${t.quarantined ? `<div class="th-issue amber"><i style="background:${BAND_COL.amber}"></i><b>${num(t.quarantined)} quarantined devices (${Math.floor(100 * t.quarantined / Math.max(1, t.allDevices))}% of ${num(t.allDevices)})</b><span>Not counted in the score. Review them with the customer: retire them or get them reporting.</span></div>` : ''}
      </div></div>`;
  }
  // Renewals that matter (Rob, 25 Nov 2026): Softcat's Asset Intelligence service, and the customer's Flexera / Snow licences.
  // Customer software agreements are not shown. Returns [{ ends, name, kind: 'Softcat' | 'Flexera', detail }]
  function renewalsFor(name, tenant) {
    const out = [], nt = notesFor(name);
    if (nt?.softcatRenewal) out.push({ ends: nt.softcatRenewal, name: 'Asset Intelligence (Softcat)', kind: 'Softcat', detail: nt.renewalOwner ? 'Renewal owner: ' + nt.renewalOwner : '' });
    // Dedicated customers: their Snow licence renewal, typed in Contacts and notes (Snow License Manager doesn't hold it)
    if (nt?.snowRenewal && !tenant) out.push({ ends: nt.snowRenewal, name: 'Snow licence', kind: 'Flexera', detail: nt.licensedQty ? num(nt.licensedQty) + ' devices licensed' : 'Typed in Contacts and notes' });
    const live = tenant?.licence && !tenant.licence.error ? liveLicences(tenant.licence) : [];
    const byDate = {}; live.forEach((l) => { (byDate[l.expires] = byDate[l.expires] || []).push(l); });
    Object.entries(byDate).forEach(([d, ls]) => out.push({ ends: d, name: ls.map((l) => l.name).join(', '), kind: 'Flexera', detail: `${ls.length} Snow / Flexera licence${ls.length === 1 ? '' : 's'}${ls.some((l) => typeof l.quantity === 'number') ? ' · ' + ls.filter((l) => typeof l.quantity === 'number').map((l) => num(l.quantity)).join(' / ') : ''}` }));
    return out.sort((a, b) => a.ends.localeCompare(b.ends));
  }
  function renewalRow(x, customer) {
    const n = daysLeft(x.ends), dt = new Date(x.ends + 'T00:00:00');
    return `<div class="rn-row" ${customer ? `data-ren-cust="${esc(customer)}"` : ''} title="${esc(x.name)}">
      <span class="rn-date ${renDateCls(n)}">${dt.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: '2-digit' })}<small>${n < 0 ? -n + 'd ago' : n === 0 ? 'today' : 'in ' + n + 'd'}</small></span>
      <span class="rn-what"><b>${esc(x.name)}<span class="rn-kind ${x.kind === 'Softcat' ? 'sc' : 'fx'}" style="display:inline">${esc(x.kind)}</span></b><span>${customer ? esc(customer) + (x.detail ? ' · ' : '') : ''}${esc(x.detail || '')}</span></span></div>`;
  }
  function renewalsHtml(name, tenant, atlas) {
    const rs = renewalsFor(name, tenant).filter((r) => daysLeft(r.ends) >= -30);
    const nt = notesFor(name), tips = [];
    if (!nt?.softcatRenewal) tips.push('Add the Asset Intelligence renewal date in Contacts and notes.');
    if (atlas && (!tenant?.licence || tenant.licence.error)) tips.push(tenant?.licence?.error ? 'Flexera licences: ' + tenant.licence.error : 'Flexera licences: not read yet.');
    if (!atlas) tips.push('Flexera licence dates are only readable for Snow Atlas customers.');
    return `<div class="rp-ren">${rs.map((r) => renewalRow(r)).join('') || '<p class="small muted">No renewals recorded.</p>'}</div>${tips.length ? `<p class="small muted">${tips.map(esc).join(' ')}</p>` : ''}`;
  }
  // A section of a row that folds away (keeps long Atlas rows short)
  S.miniOpen = new Set();   // which folded sections are open (kept through the 30-second refresh)
  const fold = (key, title, html) => (html ? `<details class="mini" data-mini="${esc(key)}"${S.miniOpen.has(key) ? ' open' : ''}><summary>${title}</summary>${html}</details>` : '');
  document.addEventListener('toggle', (e) => { const d = e.target; if (!d.matches?.('details.mini')) return; if (d.open) S.miniOpen.add(d.dataset.mini); else S.miniOpen.delete(d.dataset.mini); }, true);
  // The most urgent of the row's notices (too many not scanned, secret, licence, today's audit changes)
  // Every Snow Atlas licence has run out: still a customer? Archive stops checking them and hides them everywhere but Settings
  // (restore there); Keep stops asking until a different licence end date shows up.
  const lapsedDate = (t) => (t.lapsed && /^\d{4}-\d{2}-\d{2}$/.test(t.lapsed) ? new Date(t.lapsed + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }) : '');
  const lapsedAsk = (t) => `<div class="lapsed-ask"><span><b>Licences ended${lapsedDate(t) ? ' ' + esc(lapsedDate(t)) : ''}.</b> Still a customer?</span>
    <button class="chip-btn" data-lapsed="archive" data-id="${esc(t.id)}" data-name="${esc(t.name)}">No, archive</button><button class="chip-btn" data-lapsed="keep" data-id="${esc(t.id)}">Yes, keep</button></div>`;
  document.addEventListener('click', async (e) => {
    const b = e.target.closest('[data-lapsed]'); if (!b) return;
    e.preventDefault(); e.stopPropagation();
    const act = b.dataset.lapsed;
    if (act === 'archive' && !confirm(`Archive ${b.dataset.name || 'this customer'}?\n\nORBIT stops checking them and hides them from every list and score. Their history is kept, and you can restore them in Settings › Snow Atlas.`)) return;
    b.disabled = true;
    const r = await api('/api/atlas/lapsed', 'POST', { id: b.dataset.id, action: act }).catch((x) => ({ error: /not found/i.test(x.message) ? 'Restart ORBIT to use this.' : x.message }));
    if (r?.error) { b.disabled = false; caseNote("Couldn't do that", r.error); return; }
    caseNote(act === 'archive' ? 'Customer archived' : act === 'restore' ? 'Customer restored' : 'Kept', act === 'archive' ? 'Restore them any time in Settings › Snow Atlas.' : act === 'restore' ? 'ORBIT checks them again shortly.' : "ORBIT won't ask again for this licence end date.");
    if (!modal.hidden && settings) { const s = await api('/api/settings').catch(() => null); if (s) { settings = s; renderAtlasTenants(settings.atlas); } }
    tick();
  }, true);
  function atlasNotice(t) {
    if (t.lapsed) return { text: `Licences ended${lapsedDate(t) ? ' ' + lapsedDate(t) : ''}: still a customer?`, cls: 'urgent' };
    const mu = mutedFor(t.name); if (mu) return { text: mutedText(mu), cls: 'muted' };
    const rc = atlasHandled(t) ? caseFor(t.name) : null;
    if (rc) return { text: `Case raised · ${rc.number}${rc.state ? ' · ' + rc.state : ''}`, cls: 'case' };
    if (isBadAtlas(t)) return { text: `${pctOf(t)}% not scanned for ${S.data?.atlas?.staleDays || 7}+ days`, cls: 'urgent' };
    const s = secretNotice(t.secretExpires), l = licenceNotice(t.licence), u = licenceUse(t);
    if (s && l) return (s.cls === 'urgent' || !l.cls) ? s : l;
    return s || l || (u && u.state === 'over' ? { text: `${u.pct}% of licences used: ${num(u.over)} more devices than licensed${u.stale ? `, ${num(u.stale)} not scanned for ${S.data?.atlas?.staleDays || 7}+ days to retire${u.after != null ? ` (about ${u.after}% after)` : ''}` : ''}`, cls: '' } : null) || auditNotice(t.audit);
  }
  // Atlas audit log (only for customers who granted "View audit logs for system"): what changed in their Snow Atlas this week.
  // The row only says something when an important change (registrations, IP policy, roles, deletions…) happened in the last 24 hours.
  function auditNotice(a) {
    const n = (a?.recent || []).filter((x) => x.important && Date.now() - new Date(x.when) < 864e5).length;
    return n ? { text: `${n} setting${n === 1 ? '' : 's'} changed today`, cls: '' } : null;
  }
  function auditBlock(a) {
    if (!a) return '';
    if (a.error) return `<div class="preview muted small">Audit log: ${esc(a.error)}</div>`;
    if (!a.count) return '<div class="preview muted small">No setting changes in their Snow Atlas in the last 7 days.</div>';
    const when = (iso) => new Date(iso).toLocaleString(undefined, { weekday: 'short', hour: '2-digit', minute: '2-digit' });
    return `<div class="audit"><div class="audit-h">Changes in the last 7 days <b>${num(a.count)}</b>${a.important ? ` · <span class="warn">${num(a.important)} worth checking</span>` : ''}</div>
      <ul>${(a.recent || []).map((x) => `<li class="${x.important ? 'imp' : ''}"><span class="audit-w">${esc(when(x.when))}</span><span class="audit-t">${esc(x.type)}${x.what ? ` · <em>${esc(x.what)}</em>` : ''}</span></li>`).join('')}</ul>
      ${a.count > (a.recent || []).length ? `<p class="muted small">Latest ${(a.recent || []).length} shown. Sign-ins aren't included.</p>` : ''}</div>`;
  }
  function custCard(key, status, name, label, cls, side, details, trendKey, trendTitle, notice) {
    const ok = status === 'ok';   // healthy rows stay quiet: a green dot on one line; only problems get a label
    const drop = ok ? trendDrop(trendKey) : null;   // the one thing trends add to the main screen: a real drop
    return `<details class="cust snow-site${drop ? ' dropping' : ''}" data-status="${esc(status)}" data-cust="${esc(key)}"${S.custOpen.has(key) ? ' open' : ''}>
        <summary class="cust-sum" title="${esc(name)}"><span class="row-chev" aria-hidden="true"></span>
          <span class="cust-main"><span class="cust-top">${ok ? (drop ? '<i class="cust-warn" aria-hidden="true">⚠</i>' : `<i class="cust-dot" title="${label}"></i>`) : ''}<span class="cust-name">${esc(name)}</span>${side}</span>
            ${drop ? `<span class="trend-warn">${esc(drop.text)}</span>` : ''}
            ${notice ? `<span class="secret-warn ${notice.cls}">${esc(notice.text)}</span>` : ''}
            ${ok ? '' : `<span class="cust-line"><span class="tag ${cls}">${label}</span></span>`}</span></summary>
        <div class="cust-body">${ok ? `<div class="tags cust-state"><span class="tag ${cls}">${label}</span></div>` : ''}${details}${trendKey ? sparkline(trendKey, trendTitle) : ''}</div>
      </details>`;
  }

  // ------------------------------------------------------------ scan trends: one reading a day, saved by ORBIT
  S.trends = {};
  async function loadTrends() {
    try { S.trends = await api('/api/trends'); if (S.data) render(); } catch { /* an older ORBIT: no trends yet */ }
  }
  const median = (a) => { const s = a.slice().sort((x, y) => x - y), m = s.length >> 1; return s.length % 2 ? s[m] : (s[m - 1] + s[m]) / 2; };
  // A real drop: today is at least 30% below the usual day (the median of up to 7 days before the drop), with enough history to judge
  // Saturday, Sunday and Monday inventory far less (devices off over the weekend; Rob, 1 Dec 2026), so each day is only compared
  // with days of the same kind: a quiet Monday against earlier weekend/Mondays, a Wednesday against other Tuesday–Friday days.
  const quietDay = (d) => [0, 1, 6].includes(new Date(d + 'T12:00:00').getDay());
  function trendDrop(key) {
    const r = key && S.trends[key]; if (!Array.isArray(r) || r.length < 5) return null;
    const baseFor = (q) => { const l = r.slice(0, -1).slice(-21).filter((x) => quietDay(x.d) === q).map((x) => x.v); return l.length >= 3 ? median(l.slice(0, Math.max(3, l.length - 3)).slice(-7)) : null; };
    const bases = { true: baseFor(true), false: baseFor(false) };
    let start = r.length - 1;
    const base = bases[quietDay(r[start].d)];
    const v = r[r.length - 1].v;
    if (base == null || base < 20 || v > base * 0.7) return null;
    while (start > 0) { const b = bases[quietDay(r[start - 1].d)]; if (b == null || r[start - 1].v > b * 0.7) break; start--; }
    if (r.length - start > 7) return null;   // it's been low for over a week: that's the new normal
    const day = new Date(r[start].d + 'T12:00:00');
    const since = r.length - start === 1 ? 'today' : 'since ' + day.toLocaleDateString(undefined, { weekday: 'long' });
    return { pct: Math.round((1 - v / base) * 100), text: `Scans down ${Math.round((1 - v / base) * 100)}% ${since}` };
  }
  function sparkline(key, title) {
    const r = S.trends[key];
    if (!Array.isArray(r) || r.length < 2) return '';   // nothing to draw yet: say nothing
    const days = r.slice(-30), max = Math.max(1, ...days.map((x) => x.v)), w = 260, h = 34;
    const pts = days.map((x, i) => `${(i / (days.length - 1) * w).toFixed(1)},${(h - 2 - (x.v / max) * (h - 5)).toFixed(1)}`).join(' ');
    const fmt = (d) => new Date(d + 'T12:00:00').toLocaleDateString(undefined, { day: 'numeric', month: 'short' });
    return `<div class="spark${trendDrop(key) ? ' down' : ''}"><span class="spark-t">${esc(title)}, last ${days.length} days</span>
      <svg viewBox="0 0 ${w} ${h}" preserveAspectRatio="none" role="img" aria-label="${esc(title)}: latest ${num(days[days.length - 1].v)}"><title>${fmt(days[0].d)} to ${fmt(days[days.length - 1].d)}. Latest: ${num(days[days.length - 1].v)}</title><polyline points="${pts}" vector-effect="non-scaling-stroke"/></svg></div>`;
  }
  // The line at the top of each Snow tab: the answer at a glance, and what the right-hand number means
  function healthStrip(list, word, attention, handled, muted) {
    const ready = list.filter((x) => x.ready);
    if (!ready.length) return '';
    const bad = ready.filter(attention || ((x) => x.status === 'late' || x.status === 'error')).length;
    const done = handled ? ready.filter(handled).length : 0, quiet = muted ? ready.filter(muted).length : 0;
    const ok = ready.filter((x) => x.status === 'ok' && !(handled && handled(x)) && !(muted && muted(x))).length;
    const text = (bad ? `${bad} need${bad === 1 ? 's' : ''} attention · ${ok} healthy` : `${ok} of ${ready.length} healthy`) + (done ? ` · ${done} case${done === 1 ? '' : 's'} raised` : '') + (quiet ? ` · ${quiet} muted` : '');
    return `<div class="health ${bad ? 'bad' : ok + done + quiet ? 'good' : ''}"><span class="health-text"><i></i>${text}</span><span class="health-key" title="The number on the right of each row">${word} →</span></div>`;
  }
  const bySeverity = (x, y) => ((x.status === 'late' || x.status === 'error' ? 0 : 1) - (y.status === 'late' || y.status === 'error' ? 0 : 1)) || String(x.name).localeCompare(String(y.name), undefined, { numeric: true });
  // A Dedicated customer (10+ devices) with at least the set % not inventoried: shown in red, listed first, and flagged on the site row
  // The inventory line: at least this % of devices reporting (70 by default). Stored the other way round, as % not inventoried.
  function reportLine(c) { const b = Number(c?.badPercent); return 100 - (b > 0 && b < 100 ? b : 30); }
  const snowBadPct = () => 100 - reportLine(S.data?.snow);
  const isBadCust = (c) => typeof c.total === 'number' && typeof c.stale === 'number' && c.total >= 10 && c.stale * 100 > snowBadPct() * c.total;
  // % NOT inventoried, rounded UP, so "100 - pctOf" (% reporting) is rounded down: 69.6% reporting shows as 69%, never 70%
  const pctOf = (c) => Math.ceil(c.stale * 100 / c.total);
  // The site's SSL certificate (1 Dec 2026): a quiet tag, amber within 30 days, red within 7 or expired
  // Snow organisation paths start with the customer's own name ("Balfour Beatty/Computer Environment/CSUK"): show the rest
  const orgLabel = (n) => { const p = String(n || '').split('/').map((x) => x.trim()).filter(Boolean); return !p.length ? 'No organisation set' : p.length > 1 ? p.slice(1).join(' / ') : p[0]; };
  function certTag(c) {
    if (!c?.expires) return '';
    const d = Math.floor((new Date(c.expires) - Date.now()) / 864e5), when = new Date(c.expires).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
    return `<span class="tag cert-tag ${d <= 7 ? 'bad' : d <= 30 ? 'warn' : ''}" title="SSL certificate ${esc(c.subject || '')} from ${esc(c.issuer || '?')}: runs out ${esc(when)}">🔒 ${d < 0 ? 'Certificate expired' : d <= 30 ? `Certificate: ${d} days` : `Cert to ${esc(new Date(c.expires).toLocaleDateString('en-GB', { month: 'short', year: 'numeric' }))}`}</span>`;
  }
  function renderSnow(snow) {
    if (!snow) return '';
    // Fixed order (Rob, 30 Nov 2026), whatever their status: hosted customers A-Z first, then the SPE sites (SPE2, SPE3...) at the bottom
    const sites = (snow.sites || []).slice().sort((a, b) => (b.hosted ? 1 : 0) - (a.hosted ? 1 : 0) || String(a.name).localeCompare(String(b.name), 'en', { numeric: true, sensitivity: 'base' }));
    return healthStrip(sites, 'Number: not inventoried') + sites.map((s) => {
      const [label, cls] = SNOW_STATUS[s.status] || ['', ''];
      // Over the line: those without a case first (they need you), then those with a case raised
      const live = (s.customers || []).filter((c) => !notesFor(c.name)?.archived);   // "No longer a customer" (archived) are hidden
      const over = live.filter(isBadCust).sort((a, b) => pctOf(b) - pctOf(a));
      const bad = over.filter((c) => !caseFor(c.name) && !mutedFor(c.name)), handled = over.filter((c) => caseFor(c.name) && !mutedFor(c.name)), quiet = over.filter((c) => mutedFor(c.name));
      // Every customer on the site (Rob, 30 Nov 2026), problems first, each opening its customer view; a hosted site's one
      // customer is the site itself, so it gets Customer view and Raise case on the card, like an Atlas customer
      const one = s.hosted && live.length === 1 ? live[0] : null;
      const custs = one ? [] : bad.concat(handled, quiet, live.filter((c) => !isBadCust(c)).sort((a, b) => (b.stale || 0) - (a.stale || 0) || String(a.name).localeCompare(String(b.name))));
      const techCase = (c) => (s.status === 'late' || s.status === 'unknown') && snLiveNow() && !caseFor(c.name) ? `<button class="chip-btn raise-case" data-raise-tech="${esc('spe:' + s.id + ':' + c.name)}" title="Open ServiceNow's New Case form, filled in for ${esc(c.name)}">Raise case</button>` : '';
      const oneBtns = one ? `<button class="chip-btn" data-customer="${esc(one.name)}">Customer view</button>${isBadCust(one) ? snowCaseBtn(s.id, one) : caseFor(one.name) ? caseChip(caseFor(one.name)) : techCase(one)}` : '';
      const notice = bad.length ? { text: bad.length === 1 ? `${bad[0].name}: only ${100 - pctOf(bad[0])}% inventorying` : `${bad.length} customers under ${reportLine(S.data?.snow)}% inventorying`, cls: 'urgent' }
        : handled.length ? { text: `${handled.length} case${handled.length === 1 ? '' : 's'} raised`, cls: 'case' } : null;
      const side = s.error || typeof s.stale !== 'number' ? '' : `<span class="cust-side" title="${num(s.stale)} devices not inventoried"><b>${num(s.stale)}</b></span>`;
      const body = !s.ready
        ? `<div class="preview">Add this site's API account in Connections to check it.</div><button class="chip-btn" data-action="settings-snow">Set up</button>`
        : `${s.newest ? `<div class="preview">Newest inventory data <strong>${esc(longAgo(s.newest))}</strong> · ${esc(new Date(s.newest).toLocaleString(undefined, { weekday: 'short', hour: '2-digit', minute: '2-digit' }))}</div>` : ''}
          ${s.error ? `<div class="preview err">${esc(s.error)}</div>` : ''}
          ${s.failedAt && !s.error ? `<div class="preview small muted" title="${esc(s.failText || '')}">Last checked OK ${esc(new Date(s.lastOkAt || s.checkedAt).toLocaleString('en-GB', { weekday: 'short', hour: '2-digit', minute: '2-digit' }))} · can't reach it now (${esc(ago(s.failedAt))}). Shown as it was; goes red if it can't be reached for 24 hours.</div>` : ''}
          ${typeof s.total === 'number' ? `<div class="snow-stats"><span><b>${num(s.total)}</b> devices</span><span class="${s.stale ? 'warn' : ''}"><b>${num(s.stale)}</b> not inventoried</span><span><b>${num(s.customerCount)}</b> customer${s.customerCount === 1 ? '' : 's'}</span></div>` : ''}
          ${custs.length ? `<div class="snow-custs">${custs.map((c) => isBadCust(c) && mutedFor(c.name)
            ? `<div class="muted-row" title="${pctOf(c)}% not inventoried · alerts muted">${custLink(c.name)}<em><b>${pctOf(c)}%</b> · ${num(c.stale)} of ${num(c.total)}</em><span class="muted-chip">${esc(mutedText(mutedFor(c.name)))}</span></div>`
            : isBadCust(c) && caseFor(c.name)
            ? `<div class="raised" title="${pctOf(c)}% not inventoried · a case is open for this">${custLink(c.name)}<em><b>${pctOf(c)}%</b> · ${num(c.stale)} of ${num(c.total)}</em>${caseChip(caseFor(c.name))}</div>`
            : isBadCust(c)
            ? `<div class="bad" title="${pctOf(c)}% of this customer's devices haven't inventoried in ${num(S.data?.snow?.staleDays || 7)}+ days">${custLink(c.name)}<em><b>${pctOf(c)}%</b> · ${num(c.stale)} of ${num(c.total)}</em>${snowCaseBtn(s.id, c)}</div>`
            : `<div>${custLink(c.name)}<em>${num(c.stale)} of ${num(c.total)}</em>${caseFor(c.name) ? caseChip(caseFor(c.name)) : techCase(c)}</div>`).join('')}</div>` : ''}`;
      return custCard('spe:' + s.id, s.status, s.name, label, cls, side,
        `<div class="tags"><span class="tag">${esc(s.host)}</span>${s.checkedAt ? `<span class="tag">${esc(checkedText(s.checkedAt))}</span>` : ''}${certTag(s.cert)}${oneBtns}<span class="meta">${openBtn(s.url)}</span></div>${body}`, s.ready ? 'spe:' + s.id : null, 'Devices inventoried', notice);
    }).join('');
  }

  // ------------------------------------------------------------ Snow Atlas: are computers still being scanned?
  const ATLAS_STATUS = {
    ok: ['Scans arriving', 'st-ok'], late: ['No new scans', 'st-late'], error: ["Couldn't check", 'st-late'],
    unknown: ['No computers', 'st-quiet'], waiting: ['Checking…', ''], setup: ['Not set up', ''],
  };
  // Snow Atlas regions: each gets its own tab in the Snow panel. West Europe and UK South always show; others only if used.
  const ATLAS_REGIONS = [['westeurope', 'West Europe'], ['uksouth', 'UK South'], ['eastus2', 'East US 2'], ['australiasoutheast', 'Australia SE']];
  const atlasRegion = (host) => String(host || '').split('.')[0].toLowerCase();
  const regionName = (r) => (ATLAS_REGIONS.find(([id]) => id === r) || [r, r])[1];
  // One Atlas tab: a health line for everyone, then a dropdown per region with its own customers
  S.regionClosed = new Set(JSON.parse(localStorage.getItem('orbit.regionClosed') || '[]'));
  function renderAtlas(a) {
    if (!a) return '';
    const all = a.tenants || [];
    const groups = ATLAS_REGIONS.map(([id, label]) => ({ id, label, list: all.filter((t) => atlasRegion(t.host) === id) }))
      .filter((g) => g.list.length || g.id === 'westeurope' || g.id === 'uksouth');
    const atlasQuiet = (t) => !!mutedFor(t.name) && t.status !== 'ok';
    return healthStrip(all, 'Number: not scanned', atlasAttention, atlasHandled, atlasQuiet) + groups.map((g) => {
      const ready = g.list.filter((t) => t.ready), bad = ready.filter(atlasAttention).length, ok = ready.filter((t) => t.status === 'ok' && !atlasHandled(t)).length;
      const done = ready.filter(atlasHandled).length, quiet = ready.filter(atlasQuiet).length;
      const state = !g.list.length ? 'No customers' : !ready.length ? 'Not set up' : bad ? `${bad} need${bad === 1 ? 's' : ''} attention`
        : `${ok} of ${ready.length} healthy${done ? ` · ${done} case${done === 1 ? '' : 's'} raised` : ''}${quiet ? ` · ${quiet} muted` : ''}`;
      const body = g.list.length ? atlasCustomerCards(a, g.list)
        : `<div class="region-none"><span class="muted small">No ${esc(g.label)} customers yet.</span><button class="chip-btn" data-action="atlas-add" data-region="${esc(g.id)}">Add a customer</button></div>`;
      return `<details class="region-drop" data-region="${esc(g.id)}"${S.regionClosed.has(g.id) ? '' : ' open'}>
        <summary class="region-sum"><span class="row-chev" aria-hidden="true"></span><strong>${esc(g.label)}</strong><em>${g.list.length}</em>
          <span class="region-state ${bad ? 'bad' : ok + done + quiet ? 'good' : ''}"><i></i>${state}</span></summary>
        <div class="region-body">${body}</div>
      </details>`;
    }).join('');
  }
  document.addEventListener('toggle', (e) => {
    const d = e.target; if (!d.matches?.('details.region-drop')) return;
    if (d.open) S.regionClosed.delete(d.dataset.region); else S.regionClosed.add(d.dataset.region);
    localStorage.setItem('orbit.regionClosed', JSON.stringify([...S.regionClosed]));
  }, true);
  // One collapsed line per customer (problems first); click the name for the details
  function atlasCustomerCards(a, list) {
    // Needing attention first, then those with a case raised, then the rest
    const rank = (t) => (atlasAttention(t) ? 0 : atlasHandled(t) ? 1 : mutedFor(t.name) ? 2 : 3);
    const sorted = list.slice().sort((x, y) => rank(x) - rank(y) || String(x.name).localeCompare(String(y.name), undefined, { numeric: true }));
    return sorted.map((t) => {
      const muted = mutedFor(t.name) && t.status !== 'ok';
      const [label, cls] = muted ? ['Muted', 'st-muted'] : atlasHandled(t) ? ['Case raised', 'st-case'] : ATLAS_STATUS[t.status] || ['', ''];
      const side = t.error ? '' : typeof t.stale === 'number' ? `<span class="cust-side" title="${num(t.stale)} computers not scanned for ${a.staleDays || 7}+ days"><b>${num(t.stale)}</b></span>` : '';
      const body = !t.ready
        ? `<div class="preview">Add the client ID and secret in Connections to check it.</div><button class="chip-btn" data-action="settings-atlas">Set up</button>`
        : `
          ${t.lapsed ? lapsedAsk(t) : ''}
          ${t.error ? `<div class="preview err">${esc(t.error)}</div>` : ''}
          ${typeof t.total === 'number' ? `<div class="snow-stats"><span><b>${num(t.total)}</b> computers</span><span><b>${num(t.recent)}</b> scanned in ${a.freshHours}h</span><span class="${t.stale ? 'warn' : ''}"><b>${num(t.stale)}</b> not scanned</span></div>` : ''}
          ${t.retired ? `<div class="preview small muted">${num(t.retired)} of those not seen for 90+ days: probably retired, worth asking the customer to remove.</div>` : ''}
          ${licenceUse(t) ? `<div class="preview small lic-use ${licenceUse(t).state}">${esc(licenceUseText(licenceUse(t)))}</div>` : ''}
          ${t.licence && !t.licence.error && liveLicences(t.licence).length ? fold(t.id + ':lic', `Snow Atlas licences · ${liveLicences(t.licence).length}${nextLicence(t.licence) ? ' · next renewal ' + esc(ymdText(nextLicence(t.licence))) : ''}`, licenceBlock(t.licence)) : licenceBlock(t.licence)}
          ${t.audit && !t.audit.error && t.audit.count ? fold(t.id + ':audit', `Changes in the last 7 days · ${num(t.audit.count)}${t.audit.important ? ` · <span class="warn">${num(t.audit.important)} worth checking</span>` : ''}`, auditBlock(t.audit)) : auditBlock(t.audit)}`;
      return custCard(t.id, muted ? 'muted' : atlasHandled(t) ? 'case' : t.status, t.name, label, cls, side,
        `<div class="tags">${t.checkedAt ? `<span class="tag">${esc(checkedText(t.checkedAt))}</span>` : ''}<button class="chip-btn" data-customer="${esc(t.name)}">Customer view</button>${raiseCaseBtn(t)}</div>${t.secretExpires ? `<div class="preview">Client secret expires <strong>${esc(new Date(t.secretExpires + 'T12:00:00').toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' }))}</strong></div>` : ''}${body}`, t.ready ? 'atlas:' + t.id : null, 'Scanned per day', atlasNotice(t));
    }).join('');
  }
  // Which Snow panel rows are expanded (kept while ORBIT is open, so the 30-second refresh doesn't close them)
  S.custOpen = new Set(JSON.parse(sessionStorage.getItem('orbit.custOpen') || '[]'));
  document.addEventListener('toggle', (e) => {
    const d = e.target; if (!d.matches?.('details.cust')) return;
    if (d.open) S.custOpen.add(d.dataset.cust); else S.custOpen.delete(d.dataset.cust);
    sessionStorage.setItem('orbit.custOpen', JSON.stringify([...S.custOpen]));
  }, true);

  // Opens the Flexera portal in its own window (you sign in there once; Edge remembers it)
  function openPortal(url) {
    url = safeUrl(url || S.data?.flexeraPortal);
    if (url === '#') return;
    const w = 1280, h = 860;
    const win = window.open(url, 'orbit-flexera', `width=${w},height=${h},left=${window.screenX + 40},top=${window.screenY + 30}`);
    if (!win) window.open(url, '_blank', 'noopener');
  }

  // ------------------------------------------------------------ Tickets panel: one tab per ServiceNow queue, plus Flexera
  // Tab ids: "q:<queue id>" for a ServiceNow queue, "emails" for tickets picked up from emails, "fx" for Flexera.
  function ticketTabs(d) {
    const snLive = d.sn.status === 'connected' || d.demo;
    const queues = d.snQueues || [];
    const legacy = queues.length === 1 && queues[0].id === 'tickets';   // no queues set up: one "Tickets" tab as before
    const tabs = queues.map((q) => ({
      id: 'q:' + q.id, name: q.name, kind: 'queue', q,
      count: snLive ? q.items.length : legacy ? (d.tickets || []).length : null,
    }));
    if (!snLive && !legacy && (d.tickets || []).length) tabs.push({ id: 'emails', name: 'From emails', kind: 'emails', count: d.tickets.length });
    if (d.flexeraOn) {
      const fx = d.flexera || [], needs = fx.filter((c) => c.status === 'Needs your reply').length;
      tabs.push({ id: 'fx', name: 'Flexera', kind: 'fx', count: fx.length ? (needs ? `${needs}!` : fx.length) : null });
    }
    return tabs;
  }

  // Snow panel (4th column): SPE (Snow License Manager DUJ) and Snow Atlas
  function snowTabs(d) {
    const tabs = [];
    if (d.snow?.on) {
      const ready = d.snow.sites.filter((s) => s.ready), late = ready.filter((s) => s.status === 'late' || s.status === 'error').length;
      tabs.push({ id: 'snow', name: 'Dedicated', title: 'Dedicated (Snow License Manager)', kind: 'snow', count: late ? `${late}!` : null });
    }
    if (d.atlas?.on) {   // Snow Atlas: one tab, with a dropdown per region inside
      const bad = d.atlas.tenants.filter((t) => t.ready && atlasAttention(t)).length;
      tabs.push({ id: 'atlas', name: 'Atlas', title: 'Snow Atlas', kind: 'atlas', count: bad ? `${bad}!` : null });
    }
    return tabs;
  }

  function setTab(tab) {
    if (tab === 'snow' || /^atlas/.test(tab)) { setSnowTab(tab); return; }
    S.tab = tab; localStorage.setItem('orbit.tab', tab);
    if (tab === 'fx') S.fxNew = false;
    render();
  }
  function setSnowTab(tab) { if (/^atlas/.test(tab)) tab = 'atlas'; S.snowTab = tab; localStorage.setItem('orbit.snowTab', tab); render(); }
  $('ticketTabs').addEventListener('click', (e) => {
    const b = e.target.closest('.tab'); if (!b) return;
    if (b.dataset.tab === S.tab && /^q:/.test(b.dataset.tab)) { openQueueStats(b.dataset.tab.slice(2)); return; }   // a queue that's already selected: open its numbers
    setTab(b.dataset.tab);
  });
  $('snowTabs').addEventListener('click', (e) => { const b = e.target.closest('.tab'); if (b) setSnowTab(b.dataset.tab); });

  // ------------------------------------------------------------ Live activity: a button in the top bar with a badge for new items
  S.actSeenAt = Number(localStorage.getItem('orbit.actSeenAt')) || 0;
  const actNew = () => S.events.filter(notCleared('event')).filter((e) => new Date(e.time).getTime() > S.actSeenAt).length;
  function markActivitySeen() {
    S.actSeenAt = Date.now(); localStorage.setItem('orbit.actSeenAt', String(S.actSeenAt));
    $('actBadge').hidden = true;
  }
  function toggleActivity(open) {
    const p = $('actPop'); open = open ?? p.hidden;
    p.hidden = !open; $('btnActivity').setAttribute('aria-expanded', String(open));
    $('btnActivity').classList.toggle('on', open);
    if (open) markActivitySeen();
  }
  $('btnActivity').addEventListener('click', (e) => { e.stopPropagation(); toggleActivity(); });
  document.addEventListener('click', (e) => { if (!$('actPop').hidden && !e.target.closest('.act-wrap') && !e.target.closest('.toast')) toggleActivity(false); });
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !$('actPop').hidden) toggleActivity(false); });

  // "My Tickets" = the queue whose name or id says "my"/"mine"
  function myTicketsTab(d) {
    return ticketTabs(d).find((t) => t.kind === 'queue' && (/^mine?$/i.test(t.q.id) || /\bmy\b/i.test(t.q.name)));
  }

  // ------------------------------------------------------------ case helpers: ageing, "quiet", Flexera links
  const DAY = 86400e3;
  const daysSince = (iso) => (iso ? Math.max(0, (Date.now() - new Date(iso).getTime()) / DAY) : 0);
  const isClosedState = (s) => /resolved|closed|cancel/i.test(s || '');
  // When a case was last really worked on: its latest work note or comment, by anyone. Falls back to ServiceNow's
  // "updated" time (which also moves for status or automatic changes) when ORBIT couldn't read the notes.
  const lastNote = (t) => (t.journalRead && (t.journal || [])[0]) || null;
  const touchedAt = (t) => (t.journalRead ? ((t.journal || [])[0]?.time || t.time) : (t.updated || t.time));
  const noteLabel = (j) => (j.kind === 'Work note'
    ? (j.mine ? 'Your work note' : `Work note by ${String(j.by || '').split(/\s+/)[0] || 'a colleague'}`)
    : (j.mine ? 'Your reply' : 'Customer comment'));
  const whenLine = (t) => { const n = lastNote(t); return n ? `${noteLabel(n)} · ${ageText(n.time)}` : 'upd ' + ageText(t.updated || t.time); };
  const firstLine = (s) => { s = String(s || '').trim(); return s.length > 140 ? s.slice(0, 140) + '…' : s; };
  const isQuiet = (t) => !isClosedState(t.state) && daysSince(touchedAt(t)) >= S.staleDays;
  const ageText = (iso) => { const d = Math.floor(daysSince(iso)); return d >= 1 ? `${d}d` : ago(iso); };
  // Waiting on customer: you wrote the latest customer-visible comment (or the case is in an "awaiting" state) and they
  // haven't replied since. Counted from your comment, or from the last update when there's no comment to go on.
  S.waitDays = Number(localStorage.getItem('orbit.waitDays')) || 3;
  const AWAIT_STATE = /await|pending|on hold|waiting/i;
  function waitingSince(t) {
    if (isClosedState(t.state) || t.customerReplied) return null;
    const c = (t.journal || []).find((j) => j.kind === 'Comment');
    if (c && c.mine) return c.time;
    if (AWAIT_STATE.test(t.state || '')) return t.updated || t.time;
    return null;
  }
  const waitDaysOf = (t) => { const w = waitingSince(t); return w ? daysSince(w) : -1; };
  const isWaiting = (t) => waitDaysOf(t) >= S.waitDays;

  // Flexera case numbers mentioned in a ServiceNow case (title, description or comments) that ORBIT is also following
  function buildFxLinks(d) {
    const known = new Map((d.flexera || []).map((c) => [String(c.number), c]));
    const byTicket = {}, byFx = {};
    if (known.size) {
      for (const t of d.tickets || []) {
        const text = [t.title, t.description].concat((t.journal || []).map((j) => j.text)).join(' ');
        const nums = [...new Set((text.match(/\b\d{6,9}\b/g) || []).filter((n) => known.has(n)))];
        if (!nums.length) continue;
        byTicket[t.id] = nums.map((n) => known.get(n));
        nums.forEach((n) => { (byFx[n] = byFx[n] || []).push(t); });
      }
    }
    S.fxLinks = { byTicket, byFx };
  }

  function ticketCard(t) {
    const quiet = isQuiet(t);
    const fx = (S.fxLinks && S.fxLinks.byTicket[t.id]) || [];
    const upd = t.updated || t.time, touched = touchedAt(t), note = lastNote(t);
    const pri = Math.min(5, Math.max(1, t.priority || 5));
    // Priority is the coloured edge; "Customer replied" is the one pill; everything else is a quiet line of text
    const facts = [
      `<span class="pri pri-${pri}">${esc(t.priorityText || 'P' + t.priority)}</span>`,
      quiet ? `<span class="fact-quiet" title="No work note or comment for ${Math.floor(daysSince(touched))} days">Quiet ${Math.floor(daysSince(touched))}d</span>` : '',
      isWaiting(t) ? `<span class="fact-wait" title="Waiting on the customer since ${esc(new Date(waitingSince(t)).toLocaleString())}">Waiting on customer ${Math.floor(waitDaysOf(t))}d</span>` : '',
      ...fx.map((c) => `<span class="fact-fx" title="Flexera case: ${esc(c.status)}">Flexera #${esc(c.number)} · ${esc(c.status)}</span>`),
      t.state ? `<span>${esc(t.state)}</span>` : '',
      t.customer && !S.groupTickets ? custLink(t.customer) : '',
      !t.customer && (t.assignee || t.caller) ? `<span>${esc(t.assignee || t.caller)}</span>` : '',
    ].filter(Boolean).join('<span class="fact-sep" aria-hidden="true">·</span>');
    return `
      ${itemOpen('item ticket pri' + pri + (t.customerReplied ? ' replied' : '') + freshClass('t' + t.id), CK.ticket(t))}
        <div class="body">
          <div class="row"><span class="num">${esc(t.number)}</span>${meta(upd, t.link, false, {
            key: CK.ticket(t), label: t.number + ' ' + t.title, preview: 't:' + t.id,
            whenText: whenLine(t), whenTitle: (note ? `${note.mine ? noteLabel(note) : noteLabel(note) + ' (' + (note.by || 'Someone') + ')'}, ${new Date(note.time).toLocaleString()}: ${firstLine(note.text)}\n` : '') + 'Case last changed ' + new Date(upd).toLocaleString() + ' · opened ' + new Date(t.time).toLocaleDateString() })}</div>
          <div class="subject" style="color:var(--text)">${esc(t.title)}</div>
          ${t.customerReplied ? `<div class="tags"><span class="tag st-replied" title="${esc((t.lastByName || 'Someone else') + ' wrote last')}">↩ Customer replied</span></div>` : ''}
          <div class="facts-line">${facts}</div>
        </div>
      </div>`;
  }

  function renderTicketList(list) {
    const f = S.filters.ticket;
    if (f === 'high') list = list.filter((t) => t.priority <= 2);
    if (f === 'quiet') list = list.filter(isQuiet).sort((a, b) => new Date(touchedAt(a)) - new Date(touchedAt(b)));   // most neglected first
    if (f === 'replied') list = list.filter((t) => t.customerReplied);
    if (f === 'waiting') list = list.filter(isWaiting).sort((a, b) => waitDaysOf(b) - waitDaysOf(a));   // longest wait first
    if (!list.length) {
      const msg = { high: ['No P1 or P2 tickets', 'Nothing urgent in this queue right now.'],
        waiting: ['Nobody to chase', `No case has been waiting on the customer for ${S.waitDays}+ days.`],
        quiet: ['No quiet cases', `Every open case has been updated in the last ${S.staleDays} days.`],
        replied: ['Nobody waiting on you', 'No cases where the customer wrote last.'] }[f] || ['Queue clear', 'Nothing here right now. Nice.'];
      return `<div class="empty clear"><h3>${msg[0]}</h3><p>${msg[1]}</p></div>`;
    }
    if (!S.groupTickets) return list.map(ticketCard).join('');
    // Grouped by customer, busiest customer first
    const groups = new Map();
    list.forEach((t) => { const k = t.customer || 'No customer'; if (!groups.has(k)) groups.set(k, []); groups.get(k).push(t); });
    return [...groups.entries()].sort((a, b) => b[1].length - a[1].length || a[0].localeCompare(b[0]))
      .map(([name, items]) => `<div class="group-head">${name === 'No customer' ? `<span>${esc(name)}</span>` : custLink(name)}<em>${items.length}</em>${
        items.some((t) => t.customerReplied) ? '<i class="dot-replied" title="Customer replied on a case"></i>' : ''}</div>${items.map(ticketCard).join('')}`).join('');
  }

  function renderTickets(d, tab) {
    // Items on hidden tabs count as "seen", so switching tabs doesn't make everything flash as new
    (d.tickets || []).forEach((t) => { if (tab.kind === 'fx') S.known.add('t' + t.id); });
    (d.snQueues || []).forEach((q) => q.items.forEach((t) => { if (tab.id !== 'q:' + q.id) S.known.add('t' + t.id); }));
    if (tab.kind !== 'fx') (d.flexera || []).forEach((c) => S.known.add('f' + c.number + c.time));

    if (tab.kind === 'fx') return renderFlexera(d);
    if (tab.kind === 'snow') return renderSnow(d.snow);
    if (tab.kind === 'atlas') return renderAtlas(d.atlas);
    if (tab.kind === 'emails') return renderTicketList(d.tickets || []);

    const snLive = d.sn.status === 'connected' || d.demo;
    if (snLive) return renderTicketList(tab.q.items);
    // Not connected to ServiceNow yet
    if (tab.q.id === 'tickets') {   // no queues set up: show tickets picked up from emails, as before
      if (!localOn(d)) return snMessage(d);
      if (!(d.tickets || []).length) return listeningEmpty('ServiceNow tickets',
        '<p class="small">Picked up from ServiceNow emails and browser alerts that mention a ticket number (INC, RITM, REQ…).</p>');
      return renderTicketList(d.tickets);
    }
    const fromEmails = (d.tickets || []).length;
    return `<div class="empty"><h3>Connect ServiceNow to load “${esc(tab.q.name)}”</h3>
      <p>This queue comes straight from ServiceNow, so it needs the ServiceNow connection.${
        fromEmails ? ` Meanwhile, ${fromEmails} ticket${fromEmails === 1 ? '' : 's'} picked up from ServiceNow emails ${fromEmails === 1 ? 'is' : 'are'} under <strong>From emails</strong>.` : ''}</p>
      ${d.sn.error ? `<p class="err">${esc(d.sn.error)}</p>` : ''}
      <button class="btn" data-action="settings-sn">Connect ServiceNow</button></div>`;
  }

  function renderActivity() {
    const events = S.events.filter(notCleared('event'));
    if (!events.length) return '<div class="empty"><h3>Quiet for now</h3><p>New emails, messages and tickets will appear here the moment they arrive.</p></div>';
    return events.slice().reverse().map((e) => `
      ${itemOpen('event' + freshClass('v' + e.id), CK.event(e), null, ` data-src="${esc(e.source)}"`)}
        <div class="ico">${ICONS[e.source] || ''}</div>
        <div class="body">
          <div class="row"><span class="t">${esc(e.title)}</span>${meta(e.time, e.link, e.source === 'flexera', { key: CK.event(e), label: e.title })}</div>
          <div class="d">${esc(e.detail)}</div>
        </div>
      </div>`).join('');
  }

  // Only touch the page when the content really changed, so clicks and hovers aren't interrupted
  function setHtml(el, html) { if (el.dataset.html !== html) { el.innerHTML = html; el.dataset.html = html; } }

  // Same as setHtml, but rows that stay in the list glide to their new place instead of jumping
  const calmMotion = matchMedia('(prefers-reduced-motion: reduce)');
  // A mistake drawing one panel must never blank the rest of the dashboard: that panel says so, everything else still draws,
  // and the error is sent to ORBIT's error log (message and code position only, no data) so it can be fixed.
  S.pageErrors = new Set();
  function reportPageError(where, e) {
    const msg = String((e && e.message) || e).slice(0, 300), at = String((e && e.stack) || '').split('\n').slice(1, 3).map((s) => s.trim().replace(/https?:\/\/[^/]+\//, '')).join(' < ').slice(0, 300);
    console.error('ORBIT dashboard error in ' + where + ':', e);
    const key = where + '|' + msg; if (S.pageErrors.has(key)) return; S.pageErrors.add(key);
    api('/api/client-error', 'POST', { where, message: msg, at }).catch(() => {});
  }
  function drawSafely(name, el, build) {
    try { glideHtml(el, build()); }
    catch (e) {
      reportPageError(name, e);
      setHtml(el, '<div class="empty"><h3>This panel couldn\'t be shown</h3><p>ORBIT is still running and has noted the problem. It tries again on the next refresh.</p></div>');
    }
  }
  function glideHtml(el, html) {
    if (el.dataset.html === html) return;
    const rows = (root) => root.querySelectorAll('[data-clear],[data-cust]');
    const keyOf = (r) => r.dataset.clear || r.dataset.cust;
    const before = new Map();
    if (!calmMotion.matches) rows(el).forEach((r) => before.set(keyOf(r), r.getBoundingClientRect().top));
    setHtml(el, html);
    if (!before.size) return;
    const box = el.getBoundingClientRect();
    rows(el).forEach((r) => {
      const was = before.get(keyOf(r)); if (was === undefined) return;
      const top = r.getBoundingClientRect().top, dy = was - top;
      if (Math.abs(dy) < 2 || top > box.bottom || top < box.top - 200 || Math.abs(dy) > 500) return;
      r.animate([{ transform: `translateY(${dy}px)` }, { transform: 'none' }], { duration: 280, easing: 'cubic-bezier(.2,.8,.2,1)' });
    });
  }

  function render() {
    if (!S.data) return;
    const d = visibleData(S.data);   // everything below works on the data minus anything you've cleared
    buildFxLinks(S.data);
    $('groupBtn').classList.toggle('on', S.groupTickets);
    $('demoBanner').hidden = !d.demo;

    const local = localOn(d) && !d.demo;
    const graphOk = d.ms.status === 'signed_in';
    const msOk = graphOk || local;
    // (The old number tiles and connection pills went 10 Dec 2026: the new top bar and Settings › Connections show these)
    const unreadMail = d.emails.filter(isUnread).length;
    const unreadChat = d.chats.filter(isUnread).length;

    glideHtml($('listEmail'), renderEmails(d));
    glideHtml($('listChat'), renderChats(d));
    // Unread counts on the Inbox / Teams tabs (the hidden one still shows what's waiting)
    document.querySelectorAll('.ct[data-ct]').forEach((b) => { const n = msOk ? (b.dataset.ct === 'email' ? unreadMail : unreadChat) : 0; b.textContent = n ? n : ''; b.classList.toggle('hot', n > 0 && b.dataset.ct !== $('comms').dataset.show); });
    // Tickets panel tabs
    const tabs = ticketTabs(d);
    let tab = tabs.find((t) => t.id === S.tab);
    if (!tab) { tab = tabs[0]; S.tab = tab.id; }
    const onFx = tab.kind === 'fx';
    $('ticketPanel').dataset.tab = onFx ? 'fx' : 'sn';
    $('filterWrap').hidden = onFx;
    const filterName = { all: 'All', high: 'P1–P2', quiet: 'Quiet', replied: 'Replied', waiting: 'Waiting on customer' }[S.filters.ticket] || 'All';
    $('filterBtn').textContent = filterName;
    $('filterBtn').classList.toggle('on', S.filters.ticket !== 'all' || S.groupTickets);
    $('filterBtn').title = 'Filter and group these cases' + (S.groupTickets ? ' (grouped by customer)' : '');
    const tabHtml = (list, cur) => list.map((t) => `<button class="tab${t.id === cur.id ? ' on' : ''}" role="tab" aria-selected="${t.id === cur.id}" data-tab="${esc(t.id)}" data-kind="${t.kind}"${t.title ? ` title="${esc(t.title)}"` : ''}>` +
      `<span class="dot"></span>${esc(t.name)}${t.count !== null && t.count !== 0 && t.count !== '' ? `<em>${esc(t.count)}</em>` : ''}` +
      `${t.kind === 'fx' && S.fxNew ? '<i class="tab-new"></i>' : ''}</button>`).join('');
    setHtml($('ticketTabs'), tabHtml(tabs, tab));
    // Snow panel: SPE and ATLAS tabs
    const sTabs = snowTabs(d);
    let sTab = sTabs.find((t) => t.id === S.snowTab) || sTabs[0];
    $('snowPanel').dataset.tab = sTab?.kind || 'snow';
    setHtml($('snowTabs'), sTab ? tabHtml(sTabs, sTab) : '<h2><span class="dot"></span>Snow</h2>');
    $('snowCheckBtn').hidden = sTab?.kind !== 'snow';
    $('snowCheckBtn').disabled = !!d.snow?.checking;
    $('snowCheckBtn').classList.toggle('checking', !!d.snow?.checking);
    $('snowCheckBtn').title = d.snow?.checking ? 'Checking…' : 'Check now';
    $('atlasCheckBtn').hidden = sTab?.kind !== 'atlas';
    $('atlasCheckBtn').disabled = !!d.atlas?.checking;
    $('atlasCheckBtn').classList.toggle('checking', !!d.atlas?.checking);
    $('atlasCheckBtn').title = d.atlas?.checking ? 'Checking…' : 'Check now';
    $('reportBtn').hidden = !sTab || (d.version?.level || 0) < 8;
    moveLocalActions();   // agreed actions still kept in this browser go to ORBIT once it can keep them
    stepQbrEmails();      // two weeks before a QBR: the email with the pack, ready to send
    // Icon-only buttons: screen readers read the same words as the hover text
    document.querySelectorAll('button.icon-btn').forEach((b) => { if (b.title && b.getAttribute('aria-label') !== b.title) b.setAttribute('aria-label', b.title); });
    drawSafely('snow panel', $('listSnow'), () => (!sTab
      ? '<div class="empty"><h3>No Snow sites yet</h3><p>Add your Dedicated sites or Snow Atlas customers in Connections.</p><button class="btn" data-action="settings-snow">Open Connections</button></div>'
      : sTab.kind === 'atlas' ? renderAtlas(d.atlas) : renderSnow(d.snow)));
    $('fxPortalBtn').hidden = !onFx;
    drawSafely('tickets panel', $('listTicket'), () => renderTickets(d, tab));
    setHtml($('listActivity'), renderActivity());
    if ($('actPop').hidden) { const n = actNew(); $('actBadge').hidden = !n; $('actBadge').textContent = n > 99 ? '99+' : String(n); }
    else markActivitySeen();
    // Panel "Clear" buttons: only when there's something to clear
    const shown = { email: d.emails.length, chat: d.chats.length, event: S.events.filter(notCleared('event')).length };
    document.querySelectorAll('[data-clear-all]').forEach((b) => { b.disabled = !shown[b.dataset.clearAll]; });
    $('lastPoll').textContent = d.lastPoll ? 'synced ' + ago(d.lastPoll) : local ? 'listening' : '';

    const total = (msOk ? unreadMail + unreadChat : 0);
    const appName = d.appName || 'ORBIT';
    document.title = total ? `(${total}) ${appName}` : appName;
  }

  // ------------------------------------------------------------ connections panel
  const modal = $('settings');
  const SECRET_LABEL = { basic: 'Password', apikey: 'API key', bearer: 'OAuth access token' };
  let settings = null;

  // Settings window (agreed 26 Nov 2026): a side menu, one section at a time. Connections show a status dot from their own status
  // badge. setView('settings') opens General › You; setView('connections') opens the last connection you looked at.
  // Settings clean-up (7 Dec 2026, Rob): 6 items. You = You + Appearance; Alerts & summary = Alerts + Morning summary;
  // Connections = one list of every connection (click a line for its page, "‹ All connections" to go back).
  const SET_ICON = {
    you: '<circle cx="12" cy="8" r="4"/><path d="M4 21c1-4 4-6 8-6s7 2 8 6"/>',
    alerts: '<path d="M6 8a6 6 0 1 1 12 0c0 7 3 8 3 8H3s3-1 3-8"/><path d="M10 20a2 2 0 0 0 4 0"/>',
    connections: '<path d="M9 7H6a5 5 0 0 0 0 10h3M15 7h3a5 5 0 0 1 0 10h-3M8 12h8"/>',
    team: '<circle cx="9" cy="8" r="3.5"/><circle cx="17" cy="9" r="2.5"/><path d="M3 20c.8-3.5 3-5 6-5s5.2 1.5 6 5M15 15c3 0 5 1.5 6 4"/>',
    backup: '<path d="M12 3v12M7 10l5 5 5-5M4 19h16"/>',
    help: '<circle cx="12" cy="12" r="9"/><path d="M9.5 9a2.5 2.5 0 1 1 3.5 2.3c-.7.3-1 .9-1 1.7M12 17h.01"/>' };
  const SET_GROUPS = [
    ['General', [['you', 'You'], ['alerts', 'Alerts & summary']]],
    ['Connections', [['connections', 'Connections']]],
    ['Tools', [['team', 'Share with your team'], ['backup', 'Backup & restore'], ['help', 'Help & diagnostics']]]];
  const SET_WITH = { you: ['appearance'], alerts: ['summary'] };   // pages shown together
  // Every connection: [section, name, what it is, group]. The order is also the "next to set up" order.
  const CONNS = [
    ['ticket', 'ServiceNow', 'Your case queues, and "Raise case" for customers.', 'work'],
    ['local', "This PC's notifications", 'Reads Teams and Outlook pop-ups on this PC. Nothing leaves this PC.', 'work'],
    ['email', 'Outlook & Teams', 'Your whole inbox and chat list, with your Microsoft 365 sign-in.', 'work'],
    ['flexera', 'Flexera', 'Support cases from the Flexera community portal.', 'work'],
    ['atlas', 'Snow Atlas', "Customers' Snow Atlas: scores, licences, Extenders and connectors.", 'plat'],
    ['snow', 'Dedicated (SLM)', 'Snow License Manager sites we run or host for customers.', 'plat'],
    ['aternity', 'Aternity', 'Riverbed device experience data (preview).', 'plat']];
  const CONN_SECS = CONNS.map(([k]) => k);
  const secEl = (k) => modal.querySelector(`.modal-body > section[data-sec="${k}"]`);
  const navKey = (k) => (CONN_SECS.includes(k) ? 'connections' : k);
  function buildSetNav() {
    $('setNav').innerHTML = SET_GROUPS.map(([g, items]) => `<div class="sn-group">${esc(g)}</div>${items.filter(([k]) => secEl(k)).map(([k, l]) =>
      `<button type="button" class="sn-item" data-sec="${k}"><svg class="sn-ico" viewBox="0 0 24 24">${SET_ICON[k] || ''}</svg><span>${esc(l)}</span>${k === 'connections' ? '<em class="sn-todo" hidden></em>' : ''}</button>`).join('')}`).join('');
    // a way back to the list from each connection's own page
    CONN_SECS.forEach((k) => { const s = secEl(k); if (s && !s.querySelector('.hub-back')) s.insertAdjacentHTML('afterbegin', '<button type="button" class="hub-back" data-sec-go="connections">‹ All connections</button>'); });
  }
  const connState = (k) => {
    const st = secEl(k)?.querySelector('.conn-head .status');
    const cls = st?.classList.contains('ok') ? 'ok' : st?.classList.contains('err') ? 'err' : st?.classList.contains('warn') ? 'warn' : '';
    return { cls, text: (st?.textContent || '').trim() };
  };
  // The list and the sidebar badge copy each connection's own status badge: green = working, amber = needs a look, red = error, grey = not set up
  function refreshSetNav() {
    const states = {};
    for (const k of CONN_SECS) {
      const sec = secEl(k); if (!sec) continue;
      const s = states[k] = connState(k);
      // Setup help (the "how to" boxes) only while it isn't working yet; a "Setup help" link brings it back
      if (sec.classList.contains('is-connected') !== (s.cls === 'ok')) sec.classList.toggle('is-connected', s.cls === 'ok');
    }
    const keys = Object.keys(states), ok = keys.filter((k) => states[k].cls === 'ok').length, todo = keys.length - ok;
    const em = $('setNav').querySelector('.sn-todo');
    if (em) { const t = todo ? `${todo} to do` : ''; if (em.textContent !== t) { em.textContent = t; em.hidden = !todo; } }
    const hub = $('hubList'); if (!hub) return;
    const next = CONNS.find(([k]) => states[k] && states[k].cls !== 'ok');
    const pct = keys.length ? Math.round(100 * ok / keys.length) : 0;
    const word = (s) => s.text || (s.cls === 'ok' ? 'Working' : 'Not set up');
    const row = ([k, name, what]) => { const s = states[k]; if (!s) return '';
      return `<button type="button" class="hub-row" data-sec-go="${k}"><span class="hub-dot ${s.cls || 'off'}"></span><span class="hub-t"><b>${esc(name)}</b><small>${esc(what)}</small></span><span class="hub-st ${s.cls || 'off'}">${esc(word(s))}</span>${s.cls === 'ok' ? '<span class="hub-chev">›</span>' : '<span class="hub-set">Set up</span>'}</button>`; };
    const html = `<div class="hub-start${todo ? '' : ' done'}"><span class="hub-meter" style="--v:${pct}">${ok}/${keys.length}</span><span class="hub-st-t"><b>${todo ? `You're ${ok} of ${keys.length} connected` : 'Everything is connected'}</b><small>${next ? `Next: ${esc(next[1])}. ${esc(next[2])}` : 'Click any line to change it.'}</small></span>${next ? `<button type="button" class="btn hub-go" data-sec-go="${next[0]}">Set up ${esc(next[1])}</button>` : ''}</div>
      <div class="hub-grp">Your work</div><div class="hub-card">${CONNS.filter((c) => c[3] === 'work').map(row).join('')}</div>
      <div class="hub-grp">Customer platforms</div><div class="hub-card">${CONNS.filter((c) => c[3] === 'plat').map(row).join('')}</div>`;
    if (hub.dataset.html !== html) { hub.dataset.html = html; hub.innerHTML = html; }   // only when something changed (the observer below watches this too)
  }
  function showSec(k) {
    if (!secEl(k)) k = 'you';
    const on = [k].concat(SET_WITH[k] || []);
    modal.querySelectorAll('.modal-body > section[data-sec]').forEach((s) => s.classList.toggle('sec-on', on.includes(s.dataset.sec)));
    $('setNav').querySelectorAll('.sn-item').forEach((b) => { const a = b.dataset.sec === navKey(k); b.classList.toggle('active', a); b.setAttribute('aria-current', a ? 'page' : 'false'); });
    if (CONN_SECS.includes(k)) localStorage.setItem('orbit.setConn', k);
    modal.dataset.sec = k;
    refreshSetNav(); syncPrefs();
    const body = modal.querySelector('.modal-body'); if (body) body.scrollTop = 0;
  }
  function setView(v) {
    if (v === 'settings') return showSec('you');
    showSec('connections');
  }
  buildSetNav();
  $('setNav').addEventListener('click', (e) => { const b = e.target.closest('.sn-item'); if (b) showSec(b.dataset.sec); });
  modal.addEventListener('click', (e) => { const g = e.target.closest('[data-sec-go]'); if (g) showSec(g.dataset.secGo); });
  // Keep the dots in step whenever a status badge changes
  new MutationObserver(() => refreshSetNav()).observe(modal.querySelector('.modal-body'), { subtree: true, attributes: true, attributeFilter: ['class'], childList: true, characterData: true });
  // "Setup help" link on connected sections: shows the how-to boxes again
  modal.querySelectorAll('.modal-body > section.v-conn').forEach((sec) => {
    if (!sec.querySelector('.setup-note')) return;
    sec.querySelector('.conn-head')?.insertAdjacentHTML('beforeend', '<button type="button" class="link-inline set-help-btn">Setup help</button>');
  });
  modal.addEventListener('click', (e) => { const b = e.target.closest('.set-help-btn'); if (b) { const s = b.closest('section'); s.classList.toggle('show-help'); b.textContent = s.classList.contains('show-help') ? 'Hide setup help' : 'Setup help'; } });
  function syncPrefs() {
    const cur = localStorage.getItem('orbit.mode') || 'auto';
    document.querySelectorAll('#themeGrid .swatch').forEach((s) => {
      const on = s.dataset.mode === cur; s.classList.toggle('active', on); s.setAttribute('aria-checked', String(on));
    });
    $('fCalm').checked = localStorage.getItem('orbit.calm') === 'on';
    const seg = (id, v) => $(id)?.querySelectorAll('button').forEach((b) => { const on = b.dataset.v === v; b.classList.toggle('on', on); b.setAttribute('aria-checked', String(on)); });
    seg('spLevel', spaceBg.level()); seg('spMotion', spaceBg.motion());
    $('fPrefAlerts').checked = !!S.alerts;
    $('fPrefSound').checked = !!S.sound;
    $('fPrefCalls').checked = S.alertState?.pauseDuringCalls !== false;
    $('fPrefStale').value = String(S.staleDays);
  }
  $('themeGrid').addEventListener('click', (e) => {
    const s = e.target.closest('.swatch'); if (!s) return;
    window.ORBIT_MODE.set(s.dataset.mode); syncPrefs();
  });
  window.addEventListener('orbit-mode', () => { if (!$('prefsModal')?.hidden) syncPrefs(); });
  $('fCalm').addEventListener('change', () => { localStorage.setItem('orbit.calm', $('fCalm').checked ? 'on' : 'off'); applyTheme(); });
  [['spLevel', 'level'], ['spMotion', 'motion']].forEach(([id, k]) => $(id)?.addEventListener('click', (e) => {
    const b = e.target.closest('button[data-v]'); if (!b) return; spaceBg.set(k, b.dataset.v); syncPrefs();
  }));
  $('fPrefAlerts').addEventListener('change', async () => { if ($('fPrefAlerts').checked !== S.alerts) await toggleAlerts(); syncPrefs(); });
  $('fPrefSound').addEventListener('change', () => { if ($('fPrefSound').checked !== S.sound) toggleSound(); syncPrefs(); });
  $('fPrefCalls').addEventListener('change', () => { setAlerts({ pauseDuringCalls: $('fPrefCalls').checked }); });
  $('fPrefStale').addEventListener('change', () => {
    S.staleDays = Number($('fPrefStale').value) || 5; localStorage.setItem('orbit.staleDays', String(S.staleDays)); if (S.data) render();
  });

  async function openSettings(view) {
    setView(view);
    modal.hidden = false;
    settings = await api('/api/settings').catch(() => null);
    if (!settings) return;
    $('fName').value = settings.displayName || '';
    $('fAppName').value = settings.appName || '';
    $('fTenant').value = settings.microsoft.tenantId === 'organizations' ? '' : (settings.microsoft.tenantId || '');
    $('fClient').value = settings.microsoft.clientId || '';
    const sn = settings.serviceNow;
    $('fInstance').value = sn.instance || '';
    // Nothing set up yet -> suggest the sign-in window
    const fresh = !sn.username && !sn.hasSecret && !sn.oauthSignedIn;
    $('fAuth').value = fresh ? 'oauth' : (sn.authType || 'oauth');
    $('fUser').value = sn.username || '';
    $('fSecret').value = '';
    $('fOauthId').value = sn.oauthClientId || '';
    $('fOauthSecret').value = '';
    $('redirectUrl').textContent = $('redirectUrl').dataset.copy = sn.redirectUri || location.origin;
    $('shareDone').hidden = true; $('shareError').hidden = true;
    renderQueueEditor(sn.queues || []);
    renderSnowSites(settings.snow);
    renderAtlasTenants(settings.atlas);
    renderAternity(settings.aternity);
    fillCaseDefaults(settings.caseDefaults);
    $('fDemo').checked = !!settings.demo;
    $('fLocal').checked = !!settings.localNotifications;
    $('fFx').checked = !!settings.flexera?.enabled;
    $('fStartup').checked = !!settings.startWithWindows;
    const ms_ = settings.morningSummary || {};
    $('fSum').checked = ms_.enabled !== false;
    $('fSumTime').value = /^\d{1,2}:\d{2}$/.test(ms_.time || '') ? ms_.time.padStart(5, '0') : '09:00';
    $('fSumWeekdays').checked = ms_.weekdaysOnly !== false;
    $('fFxUrl').value = settings.flexera?.portalUrl || '';
    $('snError').hidden = true;
    syncAuthFields();
    renderSettingsStatus();
  }
  function closeSettings() { modal.hidden = true; }

  function syncAuthFields() {
    const t = $('fAuth').value, sn = settings?.serviceNow || {};
    const oauth = t === 'oauth';
    $('oauthBox').hidden = !oauth;
    $('credBox').hidden = oauth;
    // Once the admin's Client ID is saved, hide the setup explanation - it's just "Sign in" from then on
    $('oauthSetup').hidden = !!(sn.oauthClientId && sn.hasOauthClientSecret);
    $('fOauthSecret').placeholder = sn.hasOauthClientSecret ? '•••••••• saved - leave blank to keep' : '';
    $('userField').hidden = t !== 'basic';
    if (!oauth) $('secretLabel').textContent = SECRET_LABEL[t];
    $('fSecret').placeholder = sn.hasSecret ? '•••••••• saved - leave blank to keep' : '';
    $('fInstance').required = true;
    $('snConnect').textContent = oauth ? 'Sign in to ServiceNow' : 'Connect ServiceNow';
  }
  $('fAuth').addEventListener('change', syncAuthFields);

  // ------------------------------------------------------------ ServiceNow queue editor
  // Each queue = a tab. You paste a ServiceNow list link (or a filter); ORBIT pulls out the table and filter.
  const ME = 'assigned_to=javascript:gs.getUserID()';
  let queueRows = [];

  // "https://x.service-now.com/now/nav/ui/classic/params/target/task_list.do%3Fsysparm_query%3D..." -> { table, query, host }
  function parseSnInput(text) {
    const s = (text || '').trim();
    if (!s) return null;
    if (!/^https?:\/\//i.test(s)) return { query: s };
    let host = ''; try { host = new URL(s).host; } catch { /* ignore */ }
    let u = s;
    if (!/_list\.do\?/i.test(u)) { try { u = decodeURIComponent(u); } catch { /* ignore */ } }
    const m = u.match(/\/([a-z0-9_]+)_list\.do\?([^#]*)/i);
    if (!m) return { error: "That link isn't a ServiceNow list. Open the list in ServiceNow and copy the address bar.", host };
    const query = (new URLSearchParams(m[2]).get('sysparm_query') || '').trim();
    if (!query) return { error: "That list link has no filter in it. Apply your filter in ServiceNow first, then copy the link.", host };
    return { table: m[1].toLowerCase(), query, host };
  }
  // Conditions that pin the list to one named person (e.g. assigned_to.name=Rob Higgins)
  const PERSON_RE = /^(assigned_to(\.name|\.user_name|\.email)?=(?!javascript:gs\.getUserID\(\)).+|assigned_toDYNAMIC.+)$/i;
  const personIn = (q) => (q || '').split('^').find((p) => PERSON_RE.test(p));
  const makePersonal = (q) => q.split('^').map((p) => (PERSON_RE.test(p) ? ME : p)).join('^');

  function queueInfo(row) {
    const p = parseSnInput(row.input);
    if (!p) return { html: 'Paste a ServiceNow list link or filter.', bad: false };
    if (p.error) return { html: esc(p.error), bad: true };
    const table = p.table || row.table || 'task';
    const person = personIn(p.query);
    const who = person ? (person.match(/=(.+)$/) || [])[1] : '';
    const mine = /javascript:gs\.getUserID\(\)/.test(p.query);
    let html = `Reads <b>${esc(table)}</b> · ${p.query.split('^').filter((x) => !/^ORDERBY/i.test(x)).length} conditions`;
    if (mine) html += ' · shows <b>whoever is signed in</b>';
    return { html, bad: false, person: !!person, who: who && !/^[0-9a-f]{32}$/i.test(who) ? decodeURIComponent(who) : '' };
  }

  function renderQueueEditor(queues) {
    queueRows = queues.map((q) => ({ id: q.id, name: q.name, input: q.query, table: q.table, perPerson: true }));
    if (!queueRows.length) queueRows.push({ id: '', name: '', input: '', table: '', perPerson: true });
    drawQueues();
  }
  function drawQueues() {
    $('queueList').innerHTML = queueRows.map((r, i) => {
      const info = queueInfo(r);
      return `<div class="queue" data-i="${i}">
        <div class="q-top"><input class="q-name" value="${esc(r.name)}" placeholder="Tab name, e.g. Unassigned or My Tickets" maxlength="30">
          <button type="button" class="q-del" title="Remove this queue">×</button></div>
        <textarea class="q-input" rows="2" placeholder="Paste a ServiceNow list link or filter">${esc(r.input)}</textarea>
        <div class="q-info${info.bad ? ' bad' : ''}">${info.html}</div>
        <label class="check small" ${info.person ? '' : 'hidden'}><input type="checkbox" class="q-me" ${r.perPerson ? 'checked' : ''}>
          Show each person their own tickets${info.who ? `, not just ${esc(info.who)}'s` : ''}. Recommended if you'll share ORBIT with your team.</label>
      </div>`;
    }).join('');
  }
  $('queueList').addEventListener('input', (e) => {
    const row = e.target.closest('.queue'); if (!row) return;
    const r = queueRows[Number(row.dataset.i)];
    if (e.target.classList.contains('q-name')) r.name = e.target.value;
    if (e.target.classList.contains('q-input')) {
      r.input = e.target.value;
      const info = queueInfo(r);
      row.querySelector('.q-info').innerHTML = info.html;
      row.querySelector('.q-info').classList.toggle('bad', info.bad);
      const chk = row.querySelector('.check');
      chk.hidden = !info.person;
      chk.lastChild.textContent = ` Show each person their own tickets${info.who ? `, not just ${info.who}'s` : ''}. Recommended if you'll share ORBIT with your team.`;
    }
  });
  $('queueList').addEventListener('change', (e) => {
    if (!e.target.classList.contains('q-me')) return;
    queueRows[Number(e.target.closest('.queue').dataset.i)].perPerson = e.target.checked;
  });
  $('queueList').addEventListener('click', (e) => {
    if (!e.target.classList.contains('q-del')) return;
    queueRows.splice(Number(e.target.closest('.queue').dataset.i), 1);
    drawQueues();
  });
  $('addQueue').addEventListener('click', () => { queueRows.push({ id: '', name: '', input: '', table: '', perPerson: true }); drawQueues(); });

  // Turns the editor into { queues, instance? } for saving. Throws with a readable message if something's wrong.
  function queuePatch() {
    const out = []; let host = '';
    queueRows.forEach((r, i) => {
      const p = parseSnInput(r.input);
      if (!p) return;
      if (p.error) throw new Error(`Queue ${i + 1}: ${p.error}`);
      if (p.host) host = host || p.host;
      const query = r.perPerson && personIn(p.query) ? makePersonal(p.query) : p.query;
      out.push({ id: r.id && r.id !== 'tickets' ? r.id : '', name: (r.name || '').trim() || `Queue ${i + 1}`, table: p.table || r.table || 'task', query });
    });
    const patch = { queues: out };
    if (host && /service-now\.com$/i.test(host) && !$('fInstance').value.trim()) { patch.instance = host; $('fInstance').value = host; }
    return patch;
  }
  $('saveQueues').addEventListener('click', async () => {
    $('snError').hidden = true; $('queuesSaved').hidden = true;
    try {
      const r = await api('/api/settings', 'POST', { serviceNow: queuePatch() });
      settings = r.settings; renderQueueEditor(settings.serviceNow.queues || []);
      $('fInstance').value = settings.serviceNow.instance || '';
      $('queuesSaved').textContent = r.sn.status === 'connected' ? 'Saved. Your queues are loading.' : 'Saved. The tabs will fill once ServiceNow is connected.';
      $('queuesSaved').hidden = false;
      await tick(); renderSettingsStatus();
    } catch (err) { $('snError').textContent = err.message; $('snError').hidden = false; }
  });

  // ------------------------------------------------------------ sign-in pop-up
  // Opens a small window straight away (so the browser doesn't block it), saves any settings, then points it
  // at ORBIT's /auth/... route, which forwards to Microsoft's or ServiceNow's normal sign-in page.
  let authWin = null, authWatch = null;
  function openSignIn(path, prepare) {
    const w = 520, h = 700;
    const left = window.screenX + Math.max(0, (window.outerWidth - w) / 2), top = window.screenY + Math.max(0, (window.outerHeight - h) / 2);
    authWin = window.open('about:blank', 'orbit-signin', `width=${w},height=${h},left=${left},top=${top}`);
    if (!authWin) {   // pop-ups blocked: sign in in this tab instead; ORBIT brings you back afterwards
      (async () => { try { if (prepare) await prepare(); location.href = withKey(path); } catch (err) { alert(err.message); } })();
      return;
    }
    try { authWin.document.write('<body style="background:#03050b;color:#aeb8d6;font-family:Segoe UI;display:grid;place-items:center;height:100vh;margin:0">Opening sign-in…</body>'); } catch { /* ignore */ }
    (async () => {
      try { if (prepare) await prepare(); } catch (err) { authWin.close(); alert(err.message); return; }
      authWin.location.href = withKey(path);
    })();
    clearInterval(authWatch);
    authWatch = setInterval(async () => {   // when the window closes (signed in or not), refresh straight away
      if (!authWin || authWin.closed) { clearInterval(authWatch); await tick(); if (!modal.hidden) { settings = await api('/api/settings').catch(() => settings); syncAuthFields(); renderSettingsStatus(); } }
    }, 700);
  }
  window.addEventListener('message', async (e) => {
    if (e.origin !== location.origin || e.data !== 'orbit-auth') return;
    await tick();
    if (!modal.hidden) { settings = await api('/api/settings').catch(() => settings); $('fDemo').checked = settings.demo; syncAuthFields(); renderSettingsStatus(); }
  });

  function renderSettingsStatus() {
    if (modal.hidden || !S.data) return;
    const d = S.data, ms = d.ms, sn = d.sn;
    const live = !d.demo;

    // This PC's notifications
    const ls = d.local?.status || 'off';
    const lMap = {
      listening: live ? ['ok', 'Listening'] : ['', 'Paused (demo)'],
      no_access: ['err', 'Blocked by Windows'], unavailable: ['err', 'Unavailable'], off: ['', 'Off'],
    }[ls] || ['', ls];
    $('localStatus').className = 'status ' + lMap[0]; $('localStatus').textContent = lMap[1];
    let help = '';
    if (ls === 'no_access') {
      help = `<p class="err">${esc(d.local.error)}</p><div class="actions">
        <button class="btn" data-action="local-settings">Open Windows notification settings</button>
        <button class="btn ghost" data-action="local-retry">Try again</button></div>`;
    } else if (ls === 'unavailable') {
      help = `<p class="err">${esc(d.local.error)}</p><div class="actions"><button class="btn ghost" data-action="local-retry">Try again</button></div>`;
    } else if (ls === 'listening' && live) {
      const seen = d.local.seen || [];
      help = `<div class="seen"><div class="seen-head">Recently seen on this PC</div>${
        seen.length
          ? seen.map((s) => `<div class="seen-row${/^Ignored/.test(s.kind) ? ' dim' : ''}"><span>${esc(s.app)}</span><span>${esc(s.kind)}</span><span class="when">${s.startup ? 'already waiting' : ago(s.time)}</span></div>`).join('')
          : '<div class="seen-row dim"><span>Nothing yet. Each notification is picked up the moment it pops up.</span></div>'
      }</div>
      <p class="muted small tip">Not seeing Teams or Outlook here? Check that their notifications are switched on and Do Not Disturb is off. Teams: <em>Settings → Notifications and activity</em>. New Outlook: <em>Settings → General → Notifications</em>.</p>`;
    }
    if ($('localHelp').dataset.html !== help) { $('localHelp').innerHTML = help; $('localHelp').dataset.html = help; }

    // Morning summary
    const sc = settings?.morningSummary;
    $('sumStatus').className = 'status ' + (sc && sc.enabled === false ? '' : 'ok');
    $('sumStatus').textContent = sc && sc.enabled === false ? 'Off' : `Daily at ${(sc?.time || '09:00')}${sc?.weekdaysOnly === false ? '' : ', weekdays'}`;

    // Flexera
    const fxOn = !!d.flexeraOn, fxCount = (d.flexera || []).length;
    $('fxStatus').className = 'status ' + (fxOn ? 'ok' : '');
    $('fxStatus').textContent = fxOn ? (fxCount ? `Following ${fxCount} case${fxCount === 1 ? '' : 's'}` : 'Listening') : 'Off';

    // Microsoft
    let msCls = '', msTxt = 'Not connected', action;
    if (live && ms.status === 'signed_in') {
      msCls = ms.error ? 'warn' : 'ok'; msTxt = 'Connected';
      action = `<div class="ms-box"><p>Signed in as <strong>${esc(ms.user)}</strong>.</p>
        ${ms.error ? `<p class="err">${esc(ms.error)}</p>` : ''}
        <button class="btn ghost" data-action="signout">Disconnect</button></div>`;
    } else if (live && ms.status === 'pending') {
      msCls = 'warn'; msTxt = 'Waiting for sign-in'; action = msSignInBox(ms);
    } else {
      action = `<div class="ms-box"><p>A Microsoft sign-in window opens. Sign in with your work account and it closes by itself.</p>
        ${ms.error && live ? `<p class="err">${esc(ms.error)}</p>` : ''}
        <button class="btn" data-action="login">Sign in with Microsoft</button>
        <button class="alt-link" data-action="login-code">Sign-in window not working? Use a code instead</button></div>`;
    }
    $('msStatus').className = 'status ' + msCls; $('msStatus').textContent = msTxt;
    const msAction = $('msAction');
    if (msAction.dataset.html !== action) { msAction.innerHTML = action; msAction.dataset.html = action; }

    // ServiceNow
    let snCls = '', snTxt = 'Not connected';
    if (live && sn.status === 'connected') { snCls = 'ok'; snTxt = 'Connected'; }
    else if (live && sn.status === 'error') { snCls = 'err'; snTxt = 'Error'; }
    $('snStatus').className = 'status ' + snCls; $('snStatus').textContent = snTxt;
    $('snDisconnect').hidden = !(live && (settings?.serviceNow?.hasSecret || settings?.serviceNow?.oauthSignedIn));
    const snOauth = $('fAuth').value === 'oauth';
    $('snConnect').textContent = live && sn.status === 'connected' ? (snOauth ? 'Sign in again' : 'Save changes') : (snOauth ? 'Sign in to ServiceNow' : 'Connect ServiceNow');
  }

  let nameTimer;
  $('fName').addEventListener('input', () => {
    clearTimeout(nameTimer);
    nameTimer = setTimeout(async () => {
      await api('/api/settings', 'POST', { displayName: $('fName').value });
      $('nameSaved').classList.add('show'); setTimeout(() => $('nameSaved').classList.remove('show'), 1400);
      tick();
    }, 500);
  });

  // Morning summary + start with Windows
  async function saveSettings(patch) {
    const r = await api('/api/settings', 'POST', patch).catch(() => null);
    if (r) settings = r.settings;
    renderSettingsStatus();
  }
  const saveSummary = () => saveSettings({ morningSummary: { enabled: $('fSum').checked, time: $('fSumTime').value || '09:00', weekdaysOnly: $('fSumWeekdays').checked } });
  $('fSum').addEventListener('change', saveSummary);
  $('fSumTime').addEventListener('change', saveSummary);
  $('fSumWeekdays').addEventListener('change', saveSummary);
  $('fStartup').addEventListener('change', () => saveSettings({ startWithWindows: $('fStartup').checked }));
  $('btnSumNow').addEventListener('click', async () => {
    const b = $('btnSumNow'); b.disabled = true;
    localStorage.removeItem('orbit.sumHidden');
    await api('/api/summary/now', 'POST').catch(() => {});
    await tick();
    b.disabled = false;
    closeSettings();
  });

  // Opens one connection's section in the side menu (e.g. from a "Set up" button elsewhere in ORBIT)
  function openConn(src) { showSec(src); }

  // ------------------------------------------------------------ Snow sites (Connections)
  // Each SPE site / Atlas customer is a collapsible row: a one-line summary that opens to its fields.
  // Rows stay open across saves; new or unfinished rows start open.
  const openRows = { snow: new Set(), atlas: new Set() };
  const rowKey = (r, i) => r.id || 'new-' + i;
  const rowOpen = (kind, r, i) => openRows[kind].has(rowKey(r, i)) || !r.id;
  // Healthy rows get a quiet green dot (hover for the words); anything else keeps its label so it stands out
  function rowSummary(name, host, saved, st) {
    const [label, cls] = saved ? (st || ['Saved', '']) : ['Not set up', 'st-quiet'];
    const state = cls === 'st-ok' ? `<i class="row-ok" title="${esc(label)}" aria-label="${esc(label)}"></i>` : `<span class="tag ${cls}">${esc(label)}</span>`;
    return `<summary class="row-sum"><span class="row-chev" aria-hidden="true"></span><strong>${esc(name)}</strong>
      <span class="muted small row-host">${esc(host || '')}</span>${state}</summary>`;
  }
  for (const [box, kind] of [['snowSites', 'snow'], ['atlasTenants', 'atlas']]) {
    $(box).addEventListener('toggle', (e) => {
      const d = e.target; if (!d.matches?.('details.snow-row')) return;
      const rows = kind === 'snow' ? snowRows : atlasRows, i = Number(d.dataset.i), r = rows[i]; if (!r) return;
      if (d.open) openRows[kind].add(rowKey(r, i)); else openRows[kind].delete(rowKey(r, i));
    }, true);
  }
  // What the statuses in the Snow panel mean (follows the two numbers above it)
  const snowExplain = (c) => { $('snowExplain').innerHTML = `The DUJ counts as run when new inventory data has arrived in the last <b>${num(c.dujHours)}</b> hours. “Not inventoried” = no scan for <b>${num(c.staleDays)}</b>+ days. A customer (10+ devices) with under <b>${reportLine(c)}%</b> of devices reporting is shown in red and alerts you once (and once when they're back). In the Snow panel, click a site for details.`; };
  const atlasExplain = (c) => { $('atlasTimings').textContent = `· every ${num(c.checkHours || 3)} h, late after ${num(c.freshHours)} h, not scanned after ${num(c.staleDays)} days`; $('atlasExplain').innerHTML = `Every customer is checked every <b>${num(c.checkHours || 3)}</b> hours, one after another, and a customer you save or test is checked on its own straight away. “Scans arriving” = computers scanned in the last <b>${num(c.freshHours)}</b> hours. “Not scanned” = no scan for <b>${num(c.staleDays)}</b>+ days. In the Snow panel, click a customer for details.`; };
  let snowRows = [];
  // The page was updated but ORBIT itself is still the older version that doesn't know about Snow
  function snowNeedsRestart() {
    $('snowError').textContent = 'ORBIT needs restarting to use Snow: right-click the ORBIT icon by the clock, choose Quit, then open ORBIT again. Nothing was saved.';
    $('snowError').hidden = false;
    document.querySelectorAll('#snowSites .sw-msg').forEach((m) => { if (/Saving/.test(m.textContent)) m.textContent = ''; });
    document.querySelectorAll('#snowSites [data-snow="save"]').forEach((b) => { b.disabled = false; });
  }
  function renderSnowSites(cfg) {
    if (!cfg) { snowRows = []; drawSnowRows(); snowNeedsRestart(); return; }
    $('snowError').hidden = true;
    snowRows = (cfg.sites || []).map((s) => Object.assign({}, s, { password: '' }));
    $('fSnowDuj').value = cfg.dujHours; $('fSnowStale').value = cfg.staleDays; $('fSnowBad').value = reportLine(cfg);
    snowExplain(cfg);
    drawSnowRows();
  }
  function drawSnowRows() {
    const live = new Map((S.data?.snow?.sites || []).map((s) => [s.id, s]));
    const ready = snowRows.filter((r) => r.username && r.hasPassword).length;
    $('snowStatus').textContent = ready ? `${ready} of ${snowRows.length} set up` : 'Not set up';
    $('snowStatus').className = 'status' + (ready ? ' ok' : '');
    // One line per site (7 Dec 2026): click it to edit in the pop-up, ⋯ for Test, Discover API, Needs VPN, Hosted by us and Remove
    const list = snowRows.map((r, i) => [r, i]).sort(([a], [b]) => (a.name || '').localeCompare(b.name || ''));
    $('snowSites').innerHTML = list.length ? `<table class="cx-table"><thead><tr><th>Site</th><th>Address</th><th>Status</th><th>Customers</th><th></th></tr></thead><tbody>${list.map(([r, i]) => {
      const st = live.get(r.id), saved = !!(r.id && r.hasPassword && r.username);
      const tags = [r.vpn && 'Needs VPN', r.hosted && 'Hosted by us'].filter(Boolean).join(' · ');
      return `<tr data-cx="snow" data-i="${i}"><td><b>${esc(r.name || r.host || 'New site')}</b>${tags ? `<small>${tags}</small>` : ''}</td><td>${esc(r.host || '')}</td>
        <td>${cxStatus(saved, st, SNOW_STATUS)}</td><td>${st && typeof st.customerCount === 'number' ? num(st.customerCount) : '–'}</td>${cxActs()}</tr>`;
    }).join('')}</tbody></table>` : '<p class="muted small cx-empty">No sites yet. Press <b>+ Add site</b>.</p>';
  }
  async function saveSnow(patch) {
    const r = await api('/api/settings', 'POST', { snow: patch }).catch(() => null);
    if (!r?.settings) { $('snowError').textContent = "Couldn't save."; $('snowError').hidden = false; return null; }
    if (!r.settings.snow) { snowNeedsRestart(); return null; }
    $('snowError').hidden = true; settings = r.settings; return r;
  }
  const snowList = (withPassFor) => snowRows.map((r, i) => ({ id: r.id, name: r.name, host: r.host, username: r.username, vpn: typeof r.vpn === 'boolean' ? r.vpn : undefined, hosted: typeof r.hosted === 'boolean' ? r.hosted : undefined, password: i === withPassFor && r.password ? r.password : undefined }));
  // Discover API (read-only): what this Dedicated site's Snow API offers. Names only: resources, paths and field names, no values.
  async function discoverSnow(id, btn, msg, box) {
    btn.disabled = true; msg.className = 'small muted sw-msg'; msg.textContent = 'Looking through the API (up to a minute)…';
    let p;
    try { p = await api('/api/snow/discover', 'POST', { id }); }
    catch (e) { p = { ok: false, error: /not found/i.test(e.message) ? 'ORBIT needs restarting to use this: Quit from the tray and reopen it.' : e.message }; }
    btn.disabled = false;
    if (!p?.ok) { msg.className = 'small sw-msg err'; msg.textContent = p?.error || "Couldn't look."; box.hidden = true; return; }
    const st = { ok: 'answers', denied: 'not allowed', missing: 'not found', error: 'error' };
    const res = (x) => `  ${x.rel} (${x.path}): ${st[x.status] || x.status}${x.code ? ' HTTP ' + x.code : ''}${x.count != null ? ', ' + num(x.count) + ' rows' : ''}${(x.fields || []).length ? '\n      fields: ' + x.fields.join(', ') : ''}${(x.links || []).length ? '\n      links: ' + x.links.join(', ') : ''}`;
    const lines = [`Discover API: ${p.site}, ${new Date(p.checkedAt).toLocaleString('en-GB')}`, '',
      `Possible extender / connector / inventory items: ${(p.matches || []).length ? '' : 'none found'}`, ...(p.matches || []).map((m) => '  ' + m), '',
      `API root links: ${(p.root || []).length ? (p.root || []).map((x) => `${x.rel} (${x.path})`).join(', ') : (p.rootError || 'none')}`,
      ...(p.duj ? [`DUJ status (/api/duj/): ${st[p.duj.status] || p.duj.status}${p.duj.code ? ' HTTP ' + p.duj.code : ''}${p.duj.status === 'ok' ? `\n  values: ${Object.entries(p.duj.values || {}).map(([k, v]) => `${k} = ${v === '' ? '(empty)' : v}`).join(', ') || '(none)'}` : ''}`] : []),
      ...(p.contracts ? (p.contracts.status === 'ok' ? [`The API's own resource list: ${p.contracts.count} contracts`, `  Possible extender / inventory server / connector / agent / job items: ${(p.contracts.matches || []).join(', ') || 'none'}`, `  All resources: ${(p.contracts.resources || []).join(', ')}`] : [`The API's own resource list: error${p.contracts.code ? ' HTTP ' + p.contracts.code : ''}`]) : []),
      `Customers: ${p.customers ?? '?'}`, `Customer fields: ${(p.customerFields || []).join(', ') || '(none)'}`,
      'Customer resources:', ...(p.customerResources || []).map(res),
      `Computer fields: ${(p.computerFields || []).join(', ') || '(not read)'}`,
      `One computer's full record, fields: ${(p.computerFullFields || []).join(', ') || p.computerFullError || '(not read)'}`,
      ...((p.computerNested || []).length ? ['  nested: ' + p.computerNested.join(' | ')] : []),
      `Computer Status values: ${p.computerStatus ? (p.computerStatus.error || `${(p.computerStatus.values || []).map((v) => `${v.status} ${num(v.count)}`).join(', ')} (of ${num(p.computerStatus.checked)} checked)`) : '(not read)'}`,
      ...[['DujStatus', p.helpDuj], ['DujState', p.helpDujState], ['Computer', p.helpComputer], ['ComputerStatus', p.helpComputerStatus]].map(([n, h]) => !h ? '' : h.status !== 'ok' ? `API help for ${n}: not found${h.code ? ' (HTTP ' + h.code + ')' : ''}` : `API help for ${n}:${(h.values || []).length ? ' values ' + h.values.join(' | ') + ';' : ''} members ${(h.members || []).join(', ') || '(none)'}`).filter(Boolean),
      'Computer resources:', ...(p.computerResources || []).map(res),
      '', 'Engagement check (one customer):',
      `  Computers with an organisation: ${p.computerOrgs ? (p.computerOrgs.error || `${num(p.computerOrgs.checked - p.computerOrgs.empty)} of ${num(p.computerOrgs.checked)}, ${num(p.computerOrgs.distinct)} different organisations`) : '(not read)'}`,
      `  API addresses found: ${(p.engagementUris || []).join(', ') || p.uriListError || '(none)'}`,
      ...(p.engagementProbe || []).map((e) => e.status === 'ok' ? `  ${e.name}: answers, ${num(e.count)} rows; fields: ${(e.fields || []).join(', ') || '(none)'}` : `  ${e.name}: ${e.status}${e.code ? ' (HTTP ' + e.code + ')' : ''}`),
      ...(p.error ? ['', 'Stopped early: ' + p.error] : [])];
    msg.className = 'small sw-msg ok-msg'; msg.textContent = `Done · ${(p.matches || []).length} possible item${(p.matches || []).length === 1 ? '' : 's'} found. Copy the text below to share it.`;
    box.hidden = false;
    box.innerHTML = `<textarea class="probe-text" readonly rows="14" spellcheck="false">${esc(lines.join('\n'))}</textarea>
      <button type="button" class="btn ghost" data-probe-copy>Copy</button>`;
    box.querySelector('[data-probe-copy]').onclick = () => { navigator.clipboard?.writeText(lines.join('\n')); msg.textContent = 'Copied.'; };
  }
  async function testSnow(id, msg) {
    if (msg) { msg.className = 'small muted sw-msg'; msg.textContent = 'Testing…'; }
    const t = await api('/api/snow/test', 'POST', { id }).catch(() => null);
    if (!msg) return;
    msg.className = 'small sw-msg ' + (t?.ok ? 'ok-msg' : 'err');
    msg.textContent = t?.ok ? `Connected ✓ · ${t.customers} customer${t.customers === 1 ? '' : 's'}. Checking now…` : (t?.error || "Couldn't test.");
  }
  $('addSnowSite').addEventListener('click', () => cxEdit('snow', null));
  for (const [id, key] of [['fSnowDuj', 'dujHours'], ['fSnowStale', 'staleDays'], ['fSnowBad', 'badPercent']]) {
    $(id).addEventListener('change', async () => {
      const v = Number($(id).value); if (!v) return;
      if (await saveSnow({ [key]: key === 'badPercent' ? 100 - v : v })) {   // badPercent is shown as % reporting, kept as % not inventoried
        $('fSnowDuj').value = settings.snow.dujHours; $('fSnowStale').value = settings.snow.staleDays; $('fSnowBad').value = reportLine(settings.snow); snowExplain(settings.snow); tick(); }
    });
  }

  // ------------------------------------------------------------ Snow Atlas customers (Connections)
  let atlasRows = [];
  function renderAtlasTenants(cfg) {
    if (!cfg) {
      atlasRows = []; drawAtlasRows();
      $('atlasError').textContent = 'ORBIT needs restarting to use Snow Atlas: right-click the ORBIT icon by the clock, choose Quit, then open ORBIT again.';
      $('atlasError').hidden = false; return;
    }
    $('atlasError').hidden = true;
    atlasRows = (cfg.tenants || []).map((t) => Object.assign({}, t, { secret: '' }));
    $('fAtlasFresh').value = cfg.freshHours; $('fAtlasStale').value = cfg.staleDays; $('fAtlasEvery').value = cfg.checkHours || 3; $('fAtlasPartners').value = cfg.partnerDomains || 'softcat.com';
    atlasExplain(cfg);
    drawAtlasRows();
  }
  function drawAtlasRows() {
    const live = new Map((S.data?.atlas?.tenants || []).map((t) => [t.id, t]));
    const activeRows = atlasRows.filter((r) => !r.archived), ready = activeRows.filter((r) => r.clientId && r.hasSecret).length;
    $('atlasStatus').textContent = ready ? `${ready} of ${activeRows.length} set up` : 'Not set up';
    $('atlasStatus').className = 'status' + (ready ? ' ok' : '');
    // One line per customer (7 Dec 2026): name, region, status and their licence end date from the Org ID. Click to edit in the
    // pop-up; ⋯ has Test, Check permissions, Export users, the secret reminder, the ServiceNow name, Archive and Remove.
    // Archived customers (licences ended) sit at the bottom, not checked, with Restore.
    const list = atlasRows.map((r, i) => [r, i]).sort(([a], [b]) => (!!a.archived - !!b.archived) || (a.name || '').localeCompare(b.name || ''));
    $('atlasTenants').innerHTML = list.length ? `<table class="cx-table"><thead><tr><th>Customer</th><th>Region</th><th>Status</th><th>Licence</th><th></th></tr></thead><tbody>${list.map(([r, i]) => {
      const st = live.get(r.id), saved = !!(r.id && r.hasSecret && r.clientId), reg = atlasRegion(r.host), known = ATLAS_REGIONS.some(([id]) => id === reg);
      const regHtml = `<span class="cx-reg">${esc(known ? regionName(reg) : (r.host || '?'))}</span>`;
      if (r.archived) return `<tr class="cx-arch" data-cx="atlas" data-i="${i}"><td><b>${esc(r.name || r.id)}</b><small>Archived: not checked</small></td><td>${regHtml}</td><td><span class="cx-st"><i></i>Archived</span></td><td></td>
        <td class="cx-acts"><button type="button" class="chip-btn" data-cx-do="restore">Restore</button></td></tr>`;
      const sub = [r.snAccount && 'ServiceNow: ' + r.snAccount, cxSecretSoon(r.secretExpires)].filter(Boolean).join(' · ');
      return `<tr data-cx="atlas" data-i="${i}"><td><b>${esc(r.name || 'New customer')}</b>${sub ? `<small>${esc(sub)}</small>` : ''}</td><td>${regHtml}</td>
        <td>${st?.lapsed ? '<span class="cx-st bad"><i></i>Licences ended</span>' : cxStatus(saved, st, ATLAS_STATUS)}</td><td>${cxLicence(r, st)}</td>${cxActs()}</tr>`;
    }).join('')}</tbody></table>` : '<p class="muted small cx-empty">No Snow Atlas customers yet. Press <b>+ Add customer</b>.</p>';
  }
  // ------------------------------------------------------------ Raise case defaults (Connections > ServiceNow)
  const CASE_FIELDS = [['cdTable', 'table'], ['cdChannel', 'channel'], ['cdImpact', 'impact'], ['cdUrgency', 'urgency'], ['cdCategory', 'category'], ['cdSubcategory', 'subcategory'], ['cdOffering', 'serviceOffering'], ['cdGroup', 'assignmentGroup']];
  function fillCaseDefaults(cd) {
    $('caseBox').hidden = !cd;   // an older ORBIT without "Raise case"
    if (cd) CASE_FIELDS.forEach(([id, k]) => { $(id).value = cd[k] || ''; });
  }
  async function saveCaseDefaults() {
    const body = {}; CASE_FIELDS.forEach(([id, k]) => { body[k] = $(id).value.trim(); });
    const r = await api('/api/settings', 'POST', { caseDefaults: body }).catch(() => null);
    if (r?.settings) { settings = r.settings; fillCaseDefaults(settings.caseDefaults); $('cdSaved').hidden = false; setTimeout(() => { $('cdSaved').hidden = true; }, 2500); }
  }
  $('cdSave').addEventListener('click', saveCaseDefaults);
  $('caseBox').addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('input')) { e.preventDefault(); saveCaseDefaults(); } });
  // A pop-up note that isn't a link (toast() makes links)
  const caseNote = (title, detail) => { toast({ source: 'atlas', title, detail }); const el = $('toasts').lastElementChild; if (el) { el.removeAttribute('href'); el.removeAttribute('target'); } };
  // Opens ServiceNow's New Case form for an Atlas customer, filled in by ORBIT (you check it and press Submit)
  async function raiseCase(path, btn) {
    const was = btn.textContent; btn.disabled = true; btn.textContent = 'Preparing…';
    try {
      const r = await api(path);
      if (r?.error || !r?.url) { caseNote("Couldn't prepare the case", r?.error || 'ORBIT needs restarting to use Raise case.'); return; }
      const url = safeUrl(r.url); if (url === '#') return;
      window.open(url, '_blank', 'noopener');
      if ((r.notes || []).length) caseNote('Case form opened: please check', r.notes.join(' '));
    } catch { caseNote("Couldn't prepare the case", 'ORBIT needs restarting to use Raise case.'); }
    finally { btn.disabled = false; btn.textContent = was; }
  }
  document.addEventListener('click', (e) => {
    const b = e.target.closest('[data-raise-case]'), s = e.target.closest('[data-raise-snow]'), tc = e.target.closest('[data-raise-tech]');
    if (tc) { e.preventDefault(); e.stopPropagation(); raiseCase('/api/tech-case?key=' + encodeURIComponent(tc.dataset.raiseTech), tc); return; }
    if (b) { e.preventDefault(); e.stopPropagation(); raiseCase('/api/atlas-case?id=' + encodeURIComponent(b.dataset.raiseCase), b); }
    else if (s) { e.preventDefault(); e.stopPropagation(); raiseCase(`/api/snow-case?site=${encodeURIComponent(s.dataset.raiseSnow)}&name=${encodeURIComponent(s.dataset.name)}`, s); }
  }, true);

  S.connRegionOpen = new Set();
  async function saveAtlas(patch) {
    const r = await api('/api/settings', 'POST', { atlas: patch }).catch(() => null);
    if (!r?.settings) { $('atlasError').textContent = "Couldn't save."; $('atlasError').hidden = false; return null; }
    if (!r.settings.atlas) { renderAtlasTenants(null); return null; }
    $('atlasError').hidden = true; settings = r.settings; return r;
  }
  const atlasList = (withSecretFor) => atlasRows.map((r, i) => ({ id: r.id, name: r.name, host: r.host, clientId: r.clientId, secretExpires: r.secretExpires || '', tenantId: (r.tenantId || '').trim(), snAccount: (r.snAccount || '').trim(), archived: !!r.archived, secret: i === withSecretFor && r.secret ? r.secret : undefined }));
  // Snow Extenders in the Check permissions text: version, status and last heartbeat of each, and their modules (no hostnames or IPs)
  function extenderLines(x) {
    if (!x) return [];
    const when = (s) => { const d = s ? new Date(s) : null; return d && !isNaN(d) ? d.toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) : 'never'; };
    if (x.status !== 'ok') return ['', `Snow Extenders: ${({ denied: 'Not allowed', missing: 'Not found', error: 'Error' })[x.status] || x.status}${x.code ? ' HTTP ' + x.code : ''}${x.error ? ' - ' + x.error : ''}`];
    const rel = { latest: 'the latest release', older: 'older than the latest', unknown: 'release unknown' };
    return ['', `Snow Extenders: ${x.count} found${x.otherApps ? ` (${x.otherApps} other app registrations left out)` : ''}. Flexera's latest release: ${x.latest || 'unknown'}${x.namesError ? ` (${x.namesError})` : ''}`,
      ...(x.extenders || []).map((e, i) => `  ${e.name || 'Extender ' + (i + 1)}: ${e.status || 'no status'}, version ${e.version || '?'} (${rel[e.current] || rel.unknown}), last heartbeat ${when(e.lastHeartbeat)}${e.disabled ? ' (disabled)' : ''}${(e.modules || []).length ? '\n      modules (for information): ' + e.modules.map((m) => `${m.module || '?'} ${m.status || '?'}`).join(', ') : ''}`),
      `  Fields: ${(x.fields || []).join(', ')}`, `  Heartbeat fields: ${(x.heartbeatFields || []).join(', ')}`, `  Module fields: ${(x.moduleFields || []).join(', ') || '(none seen)'}`];
  }
  // Snow Atlas's own licence usage (its Licenses and usage page: the highest in the last 30 days) against what they're licensed for.
  // A licence renewed early is listed twice while both are in date: each product (SKU) counts once, at its largest quantity.
  function licensedQty(owns, skus) {
    const today = new Date().toISOString().slice(0, 10), best = {};
    (owns || []).filter((o) => skus.includes(o.sku) && typeof o.quantity === 'number' && o.quantity > 0 && (o.expires || '') >= today).forEach((o) => { best[o.sku] = Math.max(best[o.sku] || 0, o.quantity); });
    return Object.entries(best);
  }
  function usageLines(u, owns) {
    if (!u) return [];
    if (u.status !== 'ok') return ['', `Licence usage: ${({ denied: 'Not allowed', missing: 'Not found', error: 'Error' })[u.status] || u.status}${u.code ? ' HTTP ' + u.code : ''}${u.error ? ' - ' + u.error : ''}`];
    const known = u.items.filter((it) => USAGE_METRICS.some(([k]) => k === it.metric));
    const out = ['', `Licence usage (Snow Atlas, highest in the last 30 days)${known.length < u.items.length ? `, ${u.items.length - known.length} other figures not shown` : ''}:`];
    for (const it of known) {
      const m = USAGE_METRICS.find(([k]) => k === it.metric), lic = m ? licensedQty(owns, m[2]) : [];
      const qty = lic.reduce((n, [, q]) => n + q, 0);
      out.push(`  ${m ? m[1] : it.metric}: ${it.value == null ? '?' : num(it.value)}${qty ? ` of ${num(qty)} licensed (${lic.map(([s, q]) => `${s} ${num(q)}`).join(' + ')}) = ${Math.round(100 * it.value / qty)}%` : ' (no matching licence)'}`);
    }
    if (u.fields?.length) out.push(`  Fields: ${u.fields.join(', ')}`);
    return out;
  }
  // SaaS, cloud and container connectors in the Check permissions text: name, type and status only
  function connectorLines(c) {
    if (!c) return [];
    const head = (t, x) => x.status === 'ok' ? `${t}: ${x.count} found` : `${t}: ${({ denied: 'Not allowed', missing: 'Not found', error: 'Error' })[x.status] || x.status}${x.code ? ' HTTP ' + x.code : ''}${x.error ? ' - ' + x.error : ''}`;
    const out = [''];
    const day = (s) => { const d = s ? new Date(s) : null; return d && !isNaN(d) ? d.toLocaleString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }) : (s || 'never'); };
    const failing = (c.saas?.items || []).filter((i) => i.failing).length;
    if (c.saas) out.push(head('SaaS and cloud connectors', c.saas) + (failing ? `, ${failing} failing` : ''), ...(c.saas.items || []).map((i) => `  ${i.failing ? '⚠ ' : ''}${i.name || '(no name)'}${i.type ? ' [' + i.type + ']' : ''}: settings ${i.settings || '?'}, last run ${i.sync || '?'} (${day(i.lastSync)})${i.archived ? ' (archived)' : ''}${i.message ? '\n      Atlas says: "' + i.message + '"' : ''}`),
      ...(c.saas.fields ? [`  Fields: ${c.saas.fields.join(', ')}`] : []), ...((c.saas.statusFields || []).length ? [`  Status fields: ${c.saas.statusFields.join(', ')}`] : []), ...((c.saas.lastSyncFields || []).length ? [`  Last sync fields: ${c.saas.lastSyncFields.join(', ')}`] : []));
    if (c.containers) out.push(head('Container connectors', c.containers), ...(c.containers.items || []).map((i) => `  ${i.name || '(no name)'}: ${i.status || 'no status'}`), ...(c.containers.status === 'ok' && c.containers.error ? ['  ' + c.containers.error] : []));
    return out;
  }
  // Check permissions: which read-only Snow Atlas APIs answer for this customer (counts only, no names), as a table plus copyable text
  async function probeAtlas(id, btn, msg, box) {
    btn.disabled = true; msg.className = 'small muted sw-msg'; msg.textContent = 'Checking every permission (about 30 seconds)…';
    const p = await api('/api/atlas/permissions', 'POST', { id }).catch(() => null);
    btn.disabled = false;
    if (!p?.ok) { msg.className = 'small sw-msg err'; msg.textContent = p?.error || "Couldn't check."; return; }
    const label = { ok: 'Answers', denied: 'Not allowed', missing: 'Not found', error: 'Error' };
    const VERDICT = { notLicensed: 'Not licensed (nothing to tick)', unused: 'Not used by ORBIT' };
    const say = (c) => (c.status === 'denied' && VERDICT[c.verdict]) || label[c.status] || c.status;
    const nums = (o) => Object.entries(o || {}).map(([k, v]) => `${k} ${num(v)}`).join(', ');
    const a = p.audit || {};
    const lines = [`Check permissions: ${p.name}, ${new Date(p.checkedAt).toLocaleString('en-GB')}`, `Token permissions: ${p.scopes || '(none listed)'}`,
      ...(p.licensed ? [`Licences: ${p.licensed.expired ? 'ALL EXPIRED' + (p.licensed.lastExpiry ? ' (last ' + p.licensed.lastExpiry + ')' : '') : Array.isArray(p.licensed.skus) ? p.licensed.skus.join(', ') : "couldn't read, so Not allowed can't be matched to them"}`] : []), '',
      ...p.checks.map((c) => `${c.name} (${c.path}): ${say(c)}${c.code ? ' HTTP ' + c.code : ''}${c.status === 'ok' && c.count != null ? ', ' + num(c.count) + ' items' : ''}${c.numbers && Object.keys(c.numbers).length ? ' [' + nums(c.numbers) + ']' : ''}${c.error ? ' - ' + c.error : ''}`), '',
      a.status === 'ok' ? `Audit log, last ${a.days} days: ${num(a.entries)} entries${a.paged ? ' (paged)' : ''}, ${a.people} people (${a.customerPeople} theirs, ${a.outsidePeople} outside)${a.apps ? `, ${a.apps} app or integration` : ''}, ${a.signIns} sign-ins (${a.customerSignIns} theirs), ${a.reportExports ?? 0} report exports by them${a.outsideReportExports ? ` (+${a.outsideReportExports} by outside people)` : ''}, last sign-in ${a.lastSignIn ? new Date(a.lastSignIn).toLocaleDateString('en-GB') : 'none'}` : `Audit log: ${label[a.status] || a.status}${a.code ? ' HTTP ' + a.code : ''}${a.error ? ' - ' + a.error : ''}`,
      ...(a.fields?.length ? [`Audit fields: ${a.fields.join(', ')}`] : []),
      ...(a.types || []).map((t) => `  ${t.type}: ${t.count}`), '',
      ...(a.domains ? ['Who signs in, by email domain (people · from outside · sign-ins):', ...(a.domains.rows || []).map((r) => `  ${r.domain}: ${r.people} · ${r.outside} · ${r.signIns}`),
        `  Email found in: name ${a.domains.foundIn?.identityName || 0}, resource ${a.domains.foundIn?.resourceName || 0}, message ${a.domains.foundIn?.message || 0}`, ''] : []),
      p.owns?.length ? 'Owns: ' + p.owns.map((o) => `${o.name} (${o.sku}${o.quantity ? ' × ' + num(o.quantity) : ''}, to ${o.expires})`).join('; ') : `Owns: ${p.licenceError || 'none listed'}`,
      ...usageLines(p.usage, p.owns), ...extenderLines(p.extenders), ...connectorLines(p.connectors)];
    const good = p.checks.filter((c) => c.status === 'ok').length + (a.status === 'ok' ? 1 : 0);
    const skip = p.checks.filter((c) => c.status === 'denied' && VERDICT[c.verdict]).length;
    msg.className = 'small sw-msg ok-msg'; msg.textContent = `${good} of ${p.checks.length + 1 - skip} answered${skip ? ` (${skip} not licensed or not used)` : ''}. Copy the text below to share it.`;
    box.hidden = false;
    box.innerHTML = `<table class="probe-table"><tbody>${p.checks.map((c) => `<tr><td>${esc(c.name)}</td><td class="${c.status === 'ok' ? 'ok-msg' : VERDICT[c.verdict] ? 'muted' : 'err'}">${esc(say(c))}</td><td>${c.status === 'ok' && c.count != null ? esc(num(c.count)) : ''}</td></tr>`).join('')}
      <tr><td>Audit log (30 days)</td><td class="${a.status === 'ok' ? 'ok-msg' : 'err'}">${esc(label[a.status] || a.status || '')}</td><td>${a.status === 'ok' ? esc(`${a.customerPeople} of their people, ${a.signIns} sign-ins`) : ''}</td></tr>
      ${[['SaaS and cloud connectors', p.connectors?.saas], ['Container connectors', p.connectors?.containers]].filter(([, x]) => x).map(([t, x]) => `<tr><td>${t}</td><td class="${x.status === 'ok' ? 'ok-msg' : 'err'}">${esc(label[x.status] || x.status || '')}</td><td>${x.status === 'ok' ? esc(`${x.count} found${(x.items || []).some((i) => i.failing || /error|expired|stopped|inactive|warning|fail/i.test([i.status, i.settings, i.sync].join(' '))) ? ', some need attention' : ''}`) : ''}</td></tr>`).join('')}
      ${p.usage ? `<tr><td>Licence usage</td><td class="${p.usage.status === 'ok' ? 'ok-msg' : 'err'}">${esc(label[p.usage.status] || p.usage.status || '')}</td><td>${p.usage.status === 'ok' ? esc((p.usage.items || []).map((i) => `${(USAGE_METRICS.find(([k]) => k === i.metric) || [, i.metric])[1]} ${i.value == null ? '?' : num(i.value)}`).join(', ') || 'no figures') : ''}</td></tr>` : ''}
      ${p.extenders ? `<tr><td>Snow Extenders</td><td class="${p.extenders.status === 'ok' ? 'ok-msg' : 'err'}">${esc(label[p.extenders.status] || p.extenders.status || '')}</td><td>${p.extenders.status === 'ok' ? esc(`${p.extenders.count} extender${p.extenders.count === 1 ? '' : 's'}${p.extenders.latest ? ', latest release ' + p.extenders.latest : ''}`) : ''}</td></tr>` : ''}</tbody></table>
      <textarea class="probe-text" readonly rows="10" spellcheck="false">${esc(lines.join('\n'))}</textarea>
      <button type="button" class="btn ghost" data-probe-copy>Copy</button>`;
    box.querySelector('[data-probe-copy]').onclick = () => { navigator.clipboard?.writeText(lines.join('\n')); msg.textContent = 'Copied.'; };
  }
  async function testAtlas(id, msg) {
    if (msg) { msg.className = 'small muted sw-msg'; msg.textContent = 'Testing…'; }
    const t = await api('/api/atlas/test', 'POST', { id }).catch(() => null);
    if (!msg) return;
    msg.className = 'small sw-msg ' + (t?.ok ? 'ok-msg' : 'err');
    msg.textContent = t?.ok ? `Connected ✓ · ${num(t.computers)} computers. Checking now…${t.licence ? ' ' + t.licence : ''}${t.scopes ? ` Permissions: ${t.scopes}.` : ''}` : (t?.error || "Couldn't test.");
    tick();
  }
  // New customer: the pop-up, with the region's address filled in
  function addAtlasRow(region) { cxEdit('atlas', null, region); }

  // ------------------------------------------------------------ Connections lists, pop-up and ⋯ menu (7 Dec 2026, Rob)
  // Snow Atlas and Snow License Manager share one look: a list, a pop-up with only the essential fields (like Softcat's
  // "Snow Atlas Configuration"), and a ⋯ menu per row for everything else. Saving still goes through saveAtlas / saveSnow.
  var CXI = {   // var: the lists can be drawn before this line runs
    edit: '<svg viewBox="0 0 24 24"><path d="M4 20h4L19 9l-4-4L4 16z"/><path d="m13.5 6.5 4 4"/></svg>',
    dots: '<svg viewBox="0 0 24 24"><circle cx="5" cy="12" r="1.2"/><circle cx="12" cy="12" r="1.2"/><circle cx="19" cy="12" r="1.2"/></svg>',
    eye: '<svg viewBox="0 0 24 24"><path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12z"/><circle cx="12" cy="12" r="3"/></svg>',
    x: '<svg viewBox="0 0 24 24"><path d="M6 6l12 12M18 6 6 18"/></svg>',
  };
  function cxActs() { return `<td class="cx-acts"><button type="button" class="cx-ib" data-cx-edit title="Edit">${CXI.edit}</button><button type="button" class="cx-ib" data-cx-menu title="More">${CXI.dots}</button></td>`; }
  function cxStatus(saved, st, map) {
    if (!saved) return '<span class="cx-st"><i></i>Not set up</span>';
    if (!st) return '<span class="cx-st"><i></i>Saved</span>';
    const [label, cls] = map[st.status] || [st.status || 'Checking…', ''];
    const dot = st.status === 'error' ? 'bad' : cls === 'st-ok' ? 'ok' : cls === 'st-late' ? 'late' : '';
    return `<span class="cx-st ${dot}" title="${esc(st.error || st.failText || '')}"><i></i>${esc(label)}${st.checkedAt ? `<small>${esc(checkedText(st.checkedAt))}</small>` : ''}</span>`;
  }
  // "Secret expires in 9 days" only inside 30 days (ORBIT also reminds you at 30, 14, 7 and 1 days)
  function cxSecretSoon(iso) {
    if (!/^\d{4}-\d{2}-\d{2}$/.test(iso || '')) return '';
    const n = daysTo(iso); return n > 30 ? '' : n < 0 ? 'Secret expired' : n === 0 ? 'Secret expires today' : `Secret expires in ${n} day${n === 1 ? '' : 's'}`;
  }
  // Licence column: the soonest licence still in force (or one that ran out with nothing newer for that product), from the Org ID
  function cxLicence(r, st) {
    if (!(r.tenantId || '').trim()) return '<span class="cx-lic muted">Add the Org ID</span>';
    const l = st?.licence; if (!l) return '<span class="cx-lic muted">Not read yet</span>';
    if (l.error) return `<span class="cx-lic muted" title="${esc(l.error)}">Can't read</span>`;
    const next = nextLicence(l); if (!next) return '<span class="cx-lic muted">None listed</span>';
    const n = daysTo(next), nm = ((liveLicences(l).find((x) => x.expires === next) || {}).name || '').replace(/^Snow Atlas\s+/i, '');
    return `<span class="cx-lic ${n < 0 ? 'gone' : n <= 90 ? 'soon' : ''}">${n < 0 ? `Expired ${-n} day${n === -1 ? '' : 's'} ago` : 'To ' + esc(ymdText(next))}</span>${nm ? `<small>${esc(nm)}</small>` : ''}`;
  }

  // The pop-up (one, reused): edit / add, one extra setting, or the result of Test, Check permissions, Export users, Discover API
  const cxBox = document.createElement('div');
  cxBox.className = 'cx-scrim'; cxBox.hidden = true;
  cxBox.innerHTML = `<div class="cx-dlg" role="dialog" aria-modal="true" aria-labelledby="cxT"><div class="cx-dh"><h3 id="cxT"></h3><button type="button" class="cx-ib" data-cx-close title="Close">${CXI.x}</button></div>
    <div class="cx-db" id="cxB"></div><div class="cx-df"><span id="cxR"></span><button type="button" class="btn ghost" data-cx-close id="cxCancel">Cancel</button><button type="button" class="btn" id="cxSave">Save &amp; test</button></div></div>`;
  document.body.appendChild(cxBox);
  const cxMenu = document.createElement('div'); cxMenu.className = 'cx-menu'; cxMenu.hidden = true; document.body.appendChild(cxMenu);
  let cxCur = null;   // { kind: 'atlas' | 'snow', i (null when adding), mode: 'edit' | 'one' | 'result', key }
  const cxRows = (k) => (k === 'atlas' ? atlasRows : snowRows);
  const cxField = (id, label, val, hint, opt = {}) => `<label class="cx-f${opt.pw ? ' pw' : ''}" id="w-${id}"><span>${label}</span><input id="${id}" value="${esc(val || '')}" type="${opt.pw ? 'password' : opt.type || 'text'}" autocomplete="${opt.pw ? 'new-password' : 'off'}" spellcheck="false"${opt.ph ? ` placeholder="${esc(opt.ph)}"` : ''}${opt.max ? ` maxlength="${opt.max}"` : ''}>${opt.pw ? `<button type="button" class="cx-ib" data-cx-eye="${id}" title="Show or hide">${CXI.eye}</button>` : ''}</label>${hint ? `<p class="cx-hint">${hint}</p>` : ''}`;
  const cxSay = (cls, text) => { $('cxR').className = 'small ' + cls; $('cxR').textContent = text; };
  function cxShow(title, body, mode, save) {
    $('cxT').textContent = title; $('cxB').innerHTML = body; cxSay('', '');
    $('cxSave').hidden = !save; $('cxSave').textContent = save || ''; $('cxSave').disabled = false;
    $('cxCancel').textContent = save ? 'Cancel' : 'Close';
    cxCur.mode = mode; cxBox.hidden = false; cxMenu.hidden = true;
    setTimeout(() => ($('cxB').querySelector('input') || $('cxCancel')).focus(), 30);
  }
  function cxClose() { cxBox.hidden = true; cxCur = null; }
  function cxEdit(kind, i, region) {
    cxCur = { kind, i }; const r = i == null ? null : cxRows(kind)[i];
    if (kind === 'atlas') {
      cxShow(r ? r.name || 'Snow Atlas customer' : 'Add a Snow Atlas customer',
        cxField('cxName', 'Customer name', r?.name, '', { max: 40 }) +
        cxField('cxUrl', 'API URL', 'https://' + (r?.host || (region || 'westeurope') + '.snowsoftware.io'), 'Example: https://uksouth.snowsoftware.io') +
        cxField('cxOrg', 'Org ID (Snow tenant ID)', r?.tenantId, 'Settings › Licenses and usage › General information. Gives ORBIT their <b>licences and when they end</b>.', { max: 64 }) +
        cxField('cxCid', 'Client ID', r?.clientId, '') +
        cxField('cxSec', 'Client secret', '', '', { pw: true, ph: r?.hasSecret ? 'Stored · type to replace' : '' }), 'edit', 'Save & test');
    } else {
      cxShow(r ? r.name || r.host || 'Snow License Manager site' : 'Add a Snow License Manager site',
        cxField('cxName', 'Site name', r?.name, '', { max: 30 }) +
        cxField('cxUrl', 'Site address', r?.host, 'Example: slm.example.com') +
        cxField('cxUser', 'API username', r?.username, "An account in Snow's API Users role") +
        cxField('cxSec', 'Password', '', '', { pw: true, ph: r?.hasPassword ? 'Stored · type to replace' : '' }), 'edit', 'Save & test');
    }
  }
  async function cxSaveEdit() {
    const k = cxCur.kind, v = (id) => ($(id)?.value || '').trim(), rows = cxRows(k), isNew = cxCur.i == null;
    $('w-cxUrl').classList.remove('bad');
    let host = v('cxUrl').replace(/^https?:\/\//i, '').replace(/\/+$/, '');
    if (k === 'atlas') {
      host = host.replace(/\/.*$/, '');
      if (/^(westeurope|uksouth|eastus2|australiasoutheast)$/i.test(host)) host += '.snowsoftware.io';
      if (!/^[a-z0-9-]+\.snowsoftware\.io$/i.test(host)) { $('w-cxUrl').classList.add('bad'); return cxSay('err', "That isn't a Snow Atlas address, e.g. https://westeurope.snowsoftware.io"); }
    } else if (!/\./.test(host)) { $('w-cxUrl').classList.add('bad'); return cxSay('err', 'Enter the site address, e.g. slm.example.com'); }
    if (!v('cxName')) return cxSay('err', k === 'atlas' ? 'Enter the customer name.' : 'Enter a name for the site.');
    const i = isNew ? rows.length : cxCur.i, before = isNew ? null : { ...rows[i] }, sec = $('cxSec').value;
    if (isNew) rows.push(k === 'atlas' ? { id: '', hasSecret: false } : { id: '', hasPassword: false });
    if (k === 'atlas') Object.assign(rows[i], { name: v('cxName'), host: host.toLowerCase(), tenantId: v('cxOrg'), clientId: v('cxCid'), secret: sec });
    else Object.assign(rows[i], { name: v('cxName'), host, username: v('cxUser'), password: sec });
    $('cxSave').disabled = true; cxSay('muted', 'Saving…');
    const res = k === 'atlas' ? await saveAtlas({ tenants: atlasList(i) }) : await saveSnow({ sites: snowList(i) });
    if (!cxCur) return;   // closed while saving
    $('cxSave').disabled = false;
    if (!res) { if (isNew) rows.pop(); else rows[i] = before; return cxSay('err', (k === 'atlas' ? $('atlasError') : $('snowError')).textContent || "Couldn't save."); }
    if (k === 'atlas') { renderAtlasTenants(settings.atlas); tick(); } else renderSnowSites(settings.snow);
    const saved = (k === 'atlas' ? settings.atlas.tenants : settings.snow.sites)[i];
    if (!saved) return cxSay('err', "That address isn't a Snow Atlas region, so it wasn't saved.");
    cxCur.i = i; $('cxT').textContent = saved.name || saved.host;   // from here on it's an edit of the saved one
    $('cxSec').value = ''; $('cxSec').placeholder = (k === 'atlas' ? saved.hasSecret : saved.hasPassword) ? 'Stored · type to replace' : '';
    const ready = k === 'atlas' ? saved.hasSecret && saved.clientId : saved.hasPassword && saved.username;
    if (!ready) return cxSay('ok-msg', `Saved. Add the ${k === 'atlas' ? 'client ID and secret' : 'username and password'} to connect.`);
    if (k === 'atlas') testAtlas(saved.id, $('cxR')); else testSnow(saved.id, $('cxR'));
  }
  // One extra setting from the ⋯ menu (secret expiry date, ServiceNow account name)
  function cxOne(i, key) {
    const r = atlasRows[i]; cxCur = { kind: 'atlas', i, key };
    cxShow(r.name || 'Snow Atlas customer', key === 'secretExpires'
      ? cxField('cxOne', 'Client secret expires', r.secretExpires, 'ORBIT reminds you at 30, 14, 7 and 1 days before. Leave it empty for no reminders.', { type: 'date' })
      : cxField('cxOne', 'ServiceNow account name', r.snAccount, 'Only if it differs from the customer name: used by Raise case to find the account.', { max: 100, ph: r.name }), 'one', 'Save');
  }
  async function cxSaveOne() {
    const { i, key } = cxCur, before = atlasRows[i][key];
    atlasRows[i][key] = $('cxOne').value.trim(); $('cxSave').disabled = true;
    const res = await saveAtlas({ tenants: atlasList(-1) });
    if (!cxCur) return;
    $('cxSave').disabled = false;
    if (!res) { atlasRows[i][key] = before; return cxSay('err', "Couldn't save."); }
    renderAtlasTenants(settings.atlas); tick(); cxClose();
  }
  // Test, Check permissions, Export users, Discover API: shown in the pop-up, using the same code as before
  function cxResult(kind, i, title, run) {
    const r = cxRows(kind)[i]; cxCur = { kind, i };
    cxShow(`${title} · ${r.name || r.host}`, '<p class="cx-msg small muted sw-msg" id="cxMsg"></p><div class="at-probe" id="cxProbe" hidden></div>', 'result', '');
    run(r, $('cxMsg'), $('cxProbe'));
  }
  async function cxLapsed(id, name, act) {
    if (act === 'archive' && !confirm(`Archive ${name || 'this customer'}?\n\nORBIT stops checking them and hides them from every list and score. Their history is kept, and you can restore them here.`)) return;
    const r = await api('/api/atlas/lapsed', 'POST', { id, action: act }).catch((x) => ({ error: /not found/i.test(x.message) ? 'Restart ORBIT to use this.' : x.message }));
    if (r?.error) { caseNote("Couldn't do that", r.error); return; }
    caseNote(act === 'archive' ? 'Customer archived' : 'Customer restored', act === 'archive' ? 'Restore them any time in Settings › Snow Atlas.' : 'ORBIT checks them again shortly.');
    const s = await api('/api/settings').catch(() => null); if (s) { settings = s; renderAtlasTenants(settings.atlas); }
    tick();
  }
  function cxOpenMenu(btn, kind, i) {
    const r = cxRows(kind)[i], ok = kind === 'atlas' ? !!(r.id && r.hasSecret && r.clientId) : !!(r.id && r.hasPassword && r.username);
    const dis = ok ? '' : ' disabled title="Save the account first"';
    cxMenu.innerHTML = kind === 'atlas'
      ? `<button data-cx-do="test"${dis}>Test connection</button><button data-cx-do="perms"${dis}>Check permissions</button>
         <button data-cx-do="users"${ok && r.tenantId ? '' : ' disabled title="Needs the client ID, secret and Org ID saved first"'}>Export users (CSV)</button><hr>
         <button data-cx-do="exp">Secret expiry reminder <small>${esc(r.secretExpires ? ymdText(r.secretExpires) : 'not set')}</small></button>
         <button data-cx-do="sn">ServiceNow account name <small>${esc(r.snAccount || 'same as name')}</small></button><hr>
         <button data-cx-do="archive"${r.id ? '' : ' disabled'}>Archive (licences ended)</button><button data-cx-do="del" class="danger">Remove</button>`
      : `<button data-cx-do="test"${dis}>Test connection</button><button data-cx-do="disc"${dis}>Discover API</button><hr>
         <button data-cx-do="vpn"><span class="tick">${r.vpn ? '✓' : ''}</span>Needs VPN <small>no alerts while off the VPN</small></button>
         <button data-cx-do="hosted"><span class="tick">${r.hosted ? '✓' : ''}</span>Hosted by us <small>tagged Hosted, not SPE</small></button><hr>
         <button data-cx-do="del" class="danger">Remove</button>`;
    cxMenu.dataset.kind = kind; cxMenu.dataset.i = i; cxMenu.hidden = false;
    const b = btn.getBoundingClientRect(), w = cxMenu.offsetWidth, h = cxMenu.offsetHeight;
    cxMenu.style.left = Math.max(8, b.right - w) + 'px';
    cxMenu.style.top = (b.bottom + 6 + h > innerHeight - 8 ? Math.max(8, b.top - h - 6) : b.bottom + 6) + 'px';
  }
  async function cxDo(act, kind, i, btn) {
    cxMenu.hidden = true;
    const r = cxRows(kind)[i]; if (!r) return;
    if (act === 'restore' || act === 'archive') return cxLapsed(r.id, r.name, act);
    if (act === 'exp') return cxOne(i, 'secretExpires');
    if (act === 'sn') return cxOne(i, 'snAccount');
    if (act === 'del') {
      if ((r.hasSecret || r.hasPassword) && !confirm(`Remove ${r.name || r.host} and its stored ${kind === 'atlas' ? 'secret' : 'password'}?`)) return;
      cxRows(kind).splice(i, 1);
      if (kind === 'atlas') { if (await saveAtlas({ tenants: atlasList(-1) })) { renderAtlasTenants(settings.atlas); tick(); } }
      else if (await saveSnow({ sites: snowList(-1) })) renderSnowSites(settings.snow);
      return;
    }
    if (act === 'vpn' || act === 'hosted') {
      r[act] = !r[act];
      if (await saveSnow({ sites: snowList(-1) })) { renderSnowSites(settings.snow); if (act === 'hosted') loadEngagement(); caseNote('Saved', `${r.name || r.host}: ${act === 'vpn' ? (r.vpn ? 'needs the VPN' : "doesn't need the VPN") : (r.hosted ? 'hosted by us' : 'shared SPE')}.`); }
      else r[act] = !r[act];
      return;
    }
    if (act === 'test') return cxResult(kind, i, 'Test', (x, m) => (kind === 'atlas' ? testAtlas(x.id, m) : testSnow(x.id, m)));
    if (act === 'perms') return cxResult(kind, i, 'Check permissions', (x, m, box) => probeAtlas(x.id, $('cxSave'), m, box));
    if (act === 'disc') return cxResult(kind, i, 'Discover API', (x, m, box) => discoverSnow(x.id, $('cxSave'), m, box));
    if (act === 'users') {
      if (!confirm(`Export everyone who can sign in to ${r.name}'s Snow Atlas?\n\nThe zip contains names and email addresses: keep it somewhere safe and share it only with the people who need it.`)) return;
      return cxResult(kind, i, 'Export users', (x, m) => runUserExport({ id: x.id }, $('cxSave'), m, 'small sw-msg'));
    }
  }
  // Clicks: a row or its pencil edits, ⋯ opens the menu, + Add opens an empty pop-up
  modal.addEventListener('click', (e) => {
    const add = e.target.closest('[data-atlas-add]'); if (add) { addAtlasRow(add.dataset.atlasAdd); return; }
    const tr = e.target.closest('tr[data-cx]'); if (!tr) return;
    const kind = tr.dataset.cx, i = Number(tr.dataset.i);
    const m = e.target.closest('[data-cx-menu]'); if (m) { e.stopPropagation(); if (!cxMenu.hidden && cxMenu.dataset.i === String(i) && cxMenu.dataset.kind === kind) cxMenu.hidden = true; else cxOpenMenu(m, kind, i); return; }
    const d = e.target.closest('[data-cx-do]'); if (d) { cxDo(d.dataset.cxDo, kind, i, d); return; }
    if (tr.classList.contains('cx-arch')) return;
    cxEdit(kind, i);
  });
  cxMenu.addEventListener('click', (e) => { const b = e.target.closest('[data-cx-do]'); if (b && !b.disabled) cxDo(b.dataset.cxDo, cxMenu.dataset.kind, Number(cxMenu.dataset.i), b); });
  document.addEventListener('click', (e) => { if (!cxMenu.hidden && !e.target.closest('.cx-menu') && !e.target.closest('[data-cx-menu]')) cxMenu.hidden = true; });
  modal.querySelector('.modal-body')?.addEventListener('scroll', () => { cxMenu.hidden = true; }, { passive: true });
  cxBox.addEventListener('click', (e) => {
    if (e.target === cxBox || e.target.closest('[data-cx-close]')) { cxClose(); return; }
    const eye = e.target.closest('[data-cx-eye]'); if (eye) { const x = $(eye.dataset.cxEye); x.type = x.type === 'password' ? 'text' : 'password'; }
  });
  $('cxSave').addEventListener('click', () => { if (cxCur?.mode === 'edit') cxSaveEdit(); else if (cxCur?.mode === 'one') cxSaveOne(); });
  // Esc closes the menu or the pop-up first, not the whole Settings window
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && (!cxMenu.hidden || !cxBox.hidden)) { e.stopImmediatePropagation(); e.preventDefault(); if (!cxMenu.hidden) cxMenu.hidden = true; else cxClose(); return; }
    if (e.key === 'Enter' && !cxBox.hidden && e.target.matches?.('.cx-f input') && !$('cxSave').hidden) { e.preventDefault(); $('cxSave').click(); }
  }, true);
  $('fAtlasPartners').addEventListener('change', async () => {
    if (await saveAtlas({ partnerDomains: $('fAtlasPartners').value })) { $('fAtlasPartners').value = settings.atlas.partnerDomains || 'softcat.com'; caseNote('Partner domains saved', 'Engagement is read again for everyone with the next Snow Atlas check.'); }
  });
  for (const [id, key] of [['fAtlasFresh', 'freshHours'], ['fAtlasStale', 'staleDays'], ['fAtlasEvery', 'checkHours']]) {
    $(id).addEventListener('change', async () => {
      const v = Number($(id).value); if (!v) return;
      if (await saveAtlas({ [key]: v })) { $('fAtlasFresh').value = settings.atlas.freshHours; $('fAtlasStale').value = settings.atlas.staleDays; $('fAtlasEvery').value = settings.atlas.checkHours || 3; atlasExplain(settings.atlas); tick(); }
    });
  }

  // ------------------------------------------------------------ Riverbed Aternity logins (Connections): Check access only, for now
  let atRows = []; const atOpen = new Set();
  function renderAternity(cfg) {
    $('aternityBox').hidden = !cfg;   // an older ORBIT without Aternity
    if (!cfg) return;
    $('aternityError').hidden = true;
    atRows = (cfg.logins || []).map((l) => Object.assign({}, l, { password: '' }));
    drawAternity();
  }
  function drawAternity() {
    const ready = atRows.filter((r) => r.id && r.username && r.hasPassword).length;
    $('aternityStatus').textContent = atRows.length ? `${ready} of ${atRows.length} set up` : 'Not set up';
    $('aternityStatus').className = 'status' + (ready ? ' ok' : '');
    $('aternityLogins').innerHTML = atRows.map((r, i) => {
      const saved = !!(r.id && r.username && r.hasPassword), open = !r.id || atOpen.has(r.id);
      return `<details class="snow-row" data-i="${i}"${open ? ' open' : ''}>
        ${rowSummary(r.name || 'New Aternity login', (r.baseUrl || '').replace(/^https:\/\//, ''), saved, null)}
        <div class="sw-grid">
          <label class="field sw-short"><span>Name</span><input class="ar-name" value="${esc(r.name || '')}" maxlength="40" placeholder="Customer, or Softcat login"></label>
          <label class="field"><span>API address (OData URL)</span><input class="ar-url" value="${esc(r.baseUrl || '')}" placeholder="From User icon → REST API Access" autocomplete="off" spellcheck="false"></label>
        </div>
        <div class="sw-grid two">
          <label class="field"><span>Username</span><input class="ar-user" value="${esc(r.username || '')}" autocomplete="off" spellcheck="false"></label>
          <label class="field"><span>Password (SSO users: the REST API password)</span><input class="ar-pw" type="password" autocomplete="new-password" placeholder="${r.hasPassword ? 'Stored · type to replace' : ''}"></label>
        </div>
        <div class="actions">
          <button type="button" class="btn" data-aternity="save">Save</button>
          <button type="button" class="btn ghost" data-aternity="check"${saved ? '' : ' disabled'} title="Signs in, asks each read-only Aternity API once and shows which ones answer (counts only)">Check access</button>
          <button type="button" class="btn ghost" data-aternity="del">Remove</button>
          <span class="small muted sw-msg"></span>
        </div>
        <div class="at-probe" hidden></div>
      </details>`;
    }).join('') || '<p class="muted small region-empty">No Aternity logins yet.</p>';
  }
  $('aternityLogins').addEventListener('input', (e) => {
    const row = e.target.closest('.snow-row'); if (!row) return;
    const r = atRows[Number(row.dataset.i)];
    for (const [cls, key] of [['ar-name', 'name'], ['ar-url', 'baseUrl'], ['ar-user', 'username'], ['ar-pw', 'password']]) if (e.target.classList.contains(cls)) r[key] = e.target.value;
  });
  $('aternityLogins').addEventListener('toggle', (e) => {
    const d = e.target; if (!d.matches?.('details.snow-row')) return;
    const r = atRows[Number(d.dataset.i)]; if (!r?.id) return;
    if (d.open) atOpen.add(r.id); else atOpen.delete(r.id);
  }, true);
  async function saveAternity(withPasswordFor) {
    const logins = atRows.map((r, i) => ({ id: r.id, name: r.name, baseUrl: r.baseUrl, username: (r.username || '').trim(), password: i === withPasswordFor && r.password ? r.password : undefined }));
    const res = await api('/api/settings', 'POST', { aternity: { logins } }).catch(() => null);
    if (!res?.settings) { $('aternityError').textContent = "Couldn't save."; $('aternityError').hidden = false; return null; }
    if (!res.settings.aternity) { $('aternityError').textContent = 'ORBIT needs restarting to use Aternity: right-click the ORBIT icon by the clock, choose Quit, then open ORBIT again.'; $('aternityError').hidden = false; return null; }
    $('aternityError').hidden = true; settings = res.settings; return res;
  }
  $('aternityLogins').addEventListener('click', async (e) => {
    const b = e.target.closest('[data-aternity]'); if (!b) return;
    const row = b.closest('.snow-row'), i = Number(row.dataset.i), r = atRows[i], msg = row.querySelector('.sw-msg');
    if (b.dataset.aternity === 'del') {
      if (r.hasPassword && !confirm(`Remove ${r.name || 'this login'} and its stored password?`)) return;
      atRows.splice(i, 1);
      if (await saveAternity(-1)) renderAternity(settings.aternity);
      return;
    }
    if (b.dataset.aternity === 'save') {
      const url = (r.baseUrl || '').trim(), host = url.replace(/^https:\/\//i, '').replace(/[/?#:].*$/, '').toLowerCase();
      if (/^http:/i.test(url) || !/(^|\.)aternity\.com$/.test(host)) { msg.className = 'small sw-msg err'; msg.textContent = 'Enter the OData URL from Aternity (User icon → REST API Access): an https aternity.com address.'; return; }
      if (!(r.username || '').trim()) { msg.className = 'small sw-msg err'; msg.textContent = 'Enter the username.'; return; }
      b.disabled = true; msg.className = 'small muted sw-msg'; msg.textContent = 'Saving…';
      const res = await saveAternity(i);
      b.disabled = false;
      if (!res) return;
      const saved = settings.aternity.logins[i];
      if (saved) atOpen.add(saved.id);
      renderAternity(settings.aternity);
      const m = $('aternityLogins').querySelector(`.snow-row[data-i="${i}"] .sw-msg`);
      if (!saved) { $('aternityError').textContent = "That isn't an Aternity address, so it wasn't saved."; $('aternityError').hidden = false; }
      else if (m) { m.className = 'small sw-msg ok-msg'; m.textContent = saved.hasPassword ? 'Saved. Press Check access to see what this login can read.' : 'Saved. Add the password, then Check access.'; }
      return;
    }
    if (b.dataset.aternity === 'check') checkAternity(r.id, b, msg, row.querySelector('.at-probe'));
  });
  // Check access: signs in, then asks each read-only Aternity API once. Counts and email domains only, no names.
  async function checkAternity(id, btn, msg, box) {
    btn.disabled = true; msg.className = 'small muted sw-msg'; msg.textContent = 'Signing in and checking each API (up to a minute)…';
    let p;
    try { p = await api('/api/aternity/access', 'POST', { id }); }
    catch (e) { p = { ok: false, error: /not found/i.test(e.message) ? 'ORBIT needs restarting to use this: Quit from the tray and reopen it.' : e.message }; }
    btn.disabled = false;
    if (!p?.ok) { msg.className = 'small sw-msg err'; msg.textContent = p?.error || "Couldn't check."; box.hidden = true; return; }
    const label = { ok: 'Answers', denied: 'Not allowed', missing: 'Not found', error: 'Error' };
    const n = (v) => (v == null || v === '' ? '?' : num(Number(v)));
    const day = (s) => { const d = s ? new Date(s) : null; return d && !isNaN(d) ? d.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }) : (s || '?'); };
    const people = (x, what, unit) => !x ? `${what}: not readable` : x.status !== 'ok' ? `${what}: ${x.error || 'error'}`
      : `${what}, last 30 days: ${num(x.events)} ${unit} by ${num(x.people)} people (theirs: ${num(x.customerPeople)} people, ${num(x.customerEvents)} ${unit}; outside: ${num(x.outsidePeople)} people, ${num(x.outsideEvents)} ${unit})${x.last ? ', latest ' + day(x.last) : ''}`;
    const doms = (x, unit) => (x?.domains || []).map((d) => `  ${d.domain}${d.outside ? ' (outside)' : ''}: ${num(d.people)} people, ${num(d.events)} ${unit}`);
    const lines = [`Aternity check access: ${p.name}, ${new Date(p.checkedAt).toLocaleString('en-GB')}`, '',
      ...p.checks.map((c) => `${c.group} · ${c.name} (${c.api}): ${label[c.status] || c.status}${c.code ? ' HTTP ' + c.code : ''}${c.status === 'ok' && c.count != null ? ', ' + num(c.count) + ' rows' : ''}${c.error ? ' - ' + c.error : ''}`), '',
      `Accounts this login sees: ${(p.accounts || []).length || p.accountsError || 'none listed'}`,
      ...(p.accounts || []).map((a) => `  ${a.account}: ${n(a.inUse)} of ${n(a.limit)} licences in use (physical ${n(a.physicalInUse)} of ${n(a.physicalLimit)}, virtual ${n(a.virtualInUse)} of ${n(a.virtualLimit)})`),
      `Licences: ${(p.licences || []).length ? '' : p.licencesError || 'none listed'}`,
      ...(p.licences || []).map((l) => `  ${l.account}: ${l.type || 'licence'}${l.quota != null ? ', quota ' + n(l.quota) : ''}, ${l.neverExpires === true || l.neverExpires === 'true' ? 'never expires' : 'expires ' + day(l.expires)}${l.expired === true || l.expired === 'true' ? ' (EXPIRED)' : ''}`), '',
      people(p.signIns, 'Console sign-ins', 'sign-ins'), ...doms(p.signIns, 'sign-ins'),
      people(p.views, 'Dashboard views', 'views'), ...doms(p.views, 'views'), '',
      `Device inventory columns: ${(p.deviceFields || []).length ? p.deviceFields.join(', ') : '(not read)'}`];
    const good = p.checks.filter((c) => c.status === 'ok').length;
    msg.className = 'small sw-msg ok-msg'; msg.textContent = `Signed in ✓ · ${good} of ${p.checks.length} answered. Copy the text below to share it.`;
    box.hidden = false;
    box.innerHTML = `<table class="probe-table"><tbody>${p.checks.map((c) => `<tr><td class="muted">${esc(c.group)}</td><td>${esc(c.name)}</td><td class="${c.status === 'ok' ? 'ok-msg' : 'err'}">${esc(label[c.status] || c.status)}</td><td>${c.status === 'ok' && c.count != null ? esc(num(c.count)) : ''}</td></tr>`).join('')}</tbody></table>
      <textarea class="probe-text" readonly rows="12" spellcheck="false">${esc(lines.join('\n'))}</textarea>
      <button type="button" class="btn ghost" data-probe-copy>Copy</button>`;
    box.querySelector('[data-probe-copy]').onclick = () => { navigator.clipboard?.writeText(lines.join('\n')); msg.textContent = 'Copied.'; };
  }
  $('aternityAdd').addEventListener('click', () => {
    atRows.push({ id: '', name: '', baseUrl: '', username: '', hasPassword: false, password: '' }); drawAternity();
    const el = $('aternityLogins').querySelector(`.snow-row[data-i="${atRows.length - 1}"]`);
    el?.scrollIntoView({ behavior: 'smooth', block: 'nearest' }); el?.querySelector('.ar-name')?.focus();
  });

  // Export platform users (Snow Atlas): every customer's sign-in users, one CSV per customer in a zip in Downloads. Runs in the
  // background on ORBIT's side; this just starts it and shows progress. ORBIT keeps no copy of the names.
  // body {} = every customer; { id } = just one (the "Export users" button on a customer's row)
  async function runUserExport(body, b, m, cls) {
    b.disabled = true; m.className = cls + ' muted'; m.textContent = 'Starting…';
    let r; try { r = await api('/api/export/atlas-users', 'POST', body); } catch (e) { r = { ok: false, error: /not found/i.test(e.message) ? 'Restart ORBIT to use this.' : e.message }; }
    if (!r?.ok) { b.disabled = false; m.className = cls + ' err'; m.textContent = r?.error || "Couldn't start."; return; }
    const poll = async () => {
      let s; try { s = await api('/api/export/atlas-users'); } catch { s = null; }
      if (s?.running) { m.textContent = body.id ? 'Reading their users…' : `Reading ${s.done || 0} of ${s.total || '?'}${s.current ? ': ' + s.current : ''}…`; setTimeout(poll, 2500); return; }
      b.disabled = false;
      if (!s || s.error) { m.className = cls + ' err'; m.textContent = s?.error || "Couldn't finish."; return; }
      const x = s.summary || {};
      if (body.id) {
        const ok = x.exported > 0;
        m.className = cls + (ok ? ' ok-msg' : ' err');
        m.textContent = ok ? `Saved ${s.file} in Downloads: ${num(x.users || 0)} users.` : x.denied ? 'Not allowed: tick "Read idp users" (System tab) on their ORBIT app registration, Save, then try again.' : x.skipped ? 'Add their tenant ID and press Save first.' : `Couldn't read their users. See _Summary.csv in ${s.file}.`;
        if (ok) caseNote('Platform users exported', `${s.file} is in your Downloads folder.`);
        return;
      }
      m.className = cls + ' ok-msg';
      m.textContent = `Saved ${s.file} in Downloads: ${num(x.users || 0)} users from ${x.exported || 0} of ${x.customers || 0} customers.${x.skipped ? ` ${x.skipped} have no tenant ID.` : ''}${x.denied ? ` ${x.denied} need "View users".` : ''}${x.failed ? ` ${x.failed} failed.` : ''} See _Summary.csv in the zip.`;
      caseNote('Platform users exported', `${s.file} is in your Downloads folder.`);
    };
    setTimeout(poll, 1500);
  }
  $('atlasUsersExport').addEventListener('click', () => {
    if (!confirm('Export everyone who can sign in to each Snow Atlas customer?\n\nThe zip contains names and email addresses: keep it somewhere safe and share it only with the people who need it.')) return;
    runUserExport({}, $('atlasUsersExport'), $('atlasUsersMsg'), 'small');
  });

  async function saveFlexera(patch) {
    const r = await api('/api/settings', 'POST', { flexera: patch }).catch(() => null);
    if (r) settings = r.settings;
    await tick(); renderSettingsStatus();
  }
  $('fFx').addEventListener('change', () => saveFlexera({ enabled: $('fFx').checked }));
  $('fFxUrl').addEventListener('change', () => { if (/^https:\/\//i.test($('fFxUrl').value.trim())) saveFlexera({ portalUrl: $('fFxUrl').value.trim() }); });

  $('fLocal').addEventListener('change', async () => {
    const r = await api('/api/settings', 'POST', { localNotifications: $('fLocal').checked }).catch(() => null);
    if (r) $('fDemo').checked = r.settings.demo;
    await tick();
    renderSettingsStatus();
  });

  let appNameTimer;
  $('fAppName').addEventListener('input', () => {
    clearTimeout(appNameTimer);
    appNameTimer = setTimeout(async () => {
      await api('/api/settings', 'POST', { appName: $('fAppName').value });
      $('appNameSaved').classList.add('show'); setTimeout(() => $('appNameSaved').classList.remove('show'), 1400);
      tick();
    }, 500);
  });

  $('fDemo').addEventListener('change', async () => {
    await api('/api/settings', 'POST', { demo: $('fDemo').checked });
    await tick();
    renderSettingsStatus();
  });

  $('snForm').addEventListener('submit', async (e) => {
    e.preventDefault();
    $('snError').hidden = true;
    if ($('fAuth').value === 'oauth') {
      const id = $('fOauthId').value.trim();
      if (!id) { $('snError').textContent = 'Enter the Client ID from your ServiceNow admin first.'; $('snError').hidden = false; return; }
      if (!settings?.serviceNow?.hasOauthClientSecret && !$('fOauthSecret').value) {
        $('snError').textContent = 'Enter the Client secret from your ServiceNow admin first.'; $('snError').hidden = false; return;
      }
      openSignIn('/auth/servicenow', async () => {
        const r = await api('/api/settings', 'POST', { serviceNow: {
          instance: $('fInstance').value, authType: 'oauth', oauthClientId: id, oauthClientSecret: $('fOauthSecret').value,
          ...queuePatch(),
        } });
        settings = r.settings; $('fOauthSecret').value = ''; $('fInstance').value = settings.serviceNow.instance; syncAuthFields();
      });
      return;
    }
    const btn = $('snConnect'); btn.disabled = true; btn.textContent = 'Connecting…';
    try {
      const r = await api('/api/settings', 'POST', {
        serviceNow: {
          instance: $('fInstance').value, authType: $('fAuth').value, username: $('fUser').value,
          secret: $('fSecret').value, ...queuePatch(),
        },
      });
      settings = r.settings;
      $('fSecret').value = '';
      $('fInstance').value = settings.serviceNow.instance;
      $('fDemo').checked = settings.demo;
      syncAuthFields();
      if (r.sn.status !== 'connected') {
        $('snError').textContent = r.sn.error || (r.sn.status === 'no_secret' ? `Enter your ${SECRET_LABEL[$('fAuth').value].toLowerCase()}.` : 'Could not connect.');
        $('snError').hidden = false;
      }
    } catch (err) {
      $('snError').textContent = err.message; $('snError').hidden = false;
    }
    btn.disabled = false;
    await tick();
    renderSettingsStatus();
  });

  $('snDisconnect').addEventListener('click', async () => {
    await api('/api/servicenow/disconnect', 'POST');
    settings.serviceNow.hasSecret = false; syncAuthFields();
    await tick(); renderSettingsStatus();
  });

  modal.addEventListener('mousedown', (e) => { if (e.target === modal) closeSettings(); });
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && !modal.hidden) closeSettings();
    // Keyboard: Enter or Delete on a focused item clears it
    const ci = document.activeElement && document.activeElement.closest && document.activeElement.closest('[data-clear]');
    if (ci && (e.key === 'Enter' || e.key === 'Delete') && document.activeElement === ci) { e.preventDefault(); clearItem(ci); }
  });

  document.addEventListener('click', async (e) => {
    const action = e.target.closest('[data-action]')?.dataset.action;
    if (action === 'settings') openSettings('connections');
    if (action === 'prefs') openSettings('settings');
    if (action === 'close') closeSettings();
    if (action === 'login') {
      const tenant = $('fTenant').value.trim(), client = $('fClient').value.trim();
      openSignIn('/auth/microsoft', modal.hidden ? null : () =>
        api('/api/settings', 'POST', { microsoft: { tenantId: tenant || 'organizations', clientId: client } }));
    }
    if (action === 'login-code') {
      const b = e.target.closest('button'); b.disabled = true; b.textContent = 'Starting…';
      const tenant = $('fTenant').value.trim(), client = $('fClient').value.trim();
      if (!modal.hidden) await api('/api/settings', 'POST', { microsoft: { tenantId: tenant || 'organizations', clientId: client } }).catch(() => {});
      try { await api('/api/login', 'POST'); } catch { /* error shows in panel */ }
      await tick();
      if (!modal.hidden) { $('fDemo').checked = false; renderSettingsStatus(); }
    }
    if (action === 'sn-login') openSignIn('/auth/servicenow');
    if (action === 'my-tickets') {
      const t = myTicketsTab(S.data);
      if (t) {
        setTab(t.id);
        const p = $('ticketPanel');
        p.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
        p.classList.add('spotlight'); setTimeout(() => p.classList.remove('spotlight'), 1200);
      } else openSettings();
    }
    if (action === 'fx-portal') openPortal(settings?.flexera?.portalUrl);
    if (action === 'snow-check') { await api('/api/snow/check', 'POST').catch(() => {}); tick(); }
    if (action === 'atlas-check') { await api('/api/atlas/check', 'POST').catch(() => {}); tick(); }
    if (action === 'settings-atlas') {
      await openSettings('connections');
      openConn('atlas');
    }
    if (action === 'atlas-add') {
      const region = e.target.closest('[data-region]')?.dataset.region;
      await openSettings('connections');
      openConn('atlas');
      addAtlasRow(region);
    }
    if (action === 'settings-snow') {
      await openSettings('connections');
      openConn('snow');
    }
    const portalLink = e.target.closest('[data-portal]');
    if (portalLink) { e.preventDefault(); openPortal(portalLink.dataset.portal); }
    if (action === 'settings-sn') {
      await openSettings();
      openConn('ticket');
      $('fInstance').focus();
    }
    if (action === 'rerun-setup') {
      await api('/api/settings', 'POST', { setupComplete: false }).catch(() => {});
      closeSettings(); showWelcome();
    }
    if (action === 'local-settings') api('/api/local/windows-settings', 'POST').catch(() => {});
    if (action === 'local-retry') { await api('/api/local/retry', 'POST').catch(() => {}); await tick(); renderSettingsStatus(); }
    // ↗ on an item opens it (Flexera opens the portal window via data-portal above); a click anywhere else on the item clears it
    const ob = e.target.closest('.open-btn');
    if (ob) { if (ob.dataset.href) window.open(ob.dataset.href, '_blank', 'noopener'); return; }
    const ci = e.target.closest('[data-clear]');
    if (ci && !e.target.closest('a, button')) clearItem(ci);
    if (action === 'signout') {
      await api('/api/signout', 'POST'); await tick(); renderSettingsStatus();
    }
    const copy = e.target.closest('[data-copy]');
    if (copy) { navigator.clipboard?.writeText(copy.dataset.copy); copy.textContent = 'Copied!'; setTimeout(() => { copy.textContent = copy.dataset.copy; }, 900); }
  });

  // ------------------------------------------------------------ case preview drawer
  function findItem(ref) {
    const [kind, id] = [ref.slice(0, ref.indexOf(':')), ref.slice(ref.indexOf(':') + 1)];
    if (kind === 't') {
      for (const q of S.data.snQueues || []) { const t = q.items.find((x) => x.id === id); if (t) return { kind, t }; }
      const t = (S.data.tickets || []).find((x) => x.id === id); return t ? { kind, t } : null;
    }
    const c = (S.data.flexera || []).find((x) => String(x.number) === id); return c ? { kind, c } : null;
  }
  function openPreview(ref) {
    const it = findItem(ref); if (!it) return;
    const fmt = (iso) => (iso ? new Date(iso).toLocaleString(undefined, { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) : '–');
    let num, title, body;
    if (it.kind === 't') {
      const t = it.t, fx = (S.fxLinks && S.fxLinks.byTicket[t.id]) || [];
      num = t.number; title = t.title;
      body = `
        <div class="tags">
          <span class="tag p p${Math.min(5, Math.max(1, t.priority || 5))}">${esc(t.priorityText || '')}</span>
          ${t.state ? `<span class="tag">${esc(t.state)}</span>` : ''}${t.type ? `<span class="tag">${esc(t.type)}</span>` : ''}
          ${t.customerReplied ? '<span class="tag st-replied">↩ Customer replied</span>' : ''}${isQuiet(t) ? `<span class="tag st-quiet">Quiet ${Math.floor(daysSince(touchedAt(t)))}d</span>` : ''}
        </div>
        <dl class="facts">
          ${t.customer ? `<dt>Customer</dt><dd>${custLink(t.customer)}</dd>` : ''}
          ${t.caller ? `<dt>Raised by</dt><dd>${esc(t.caller)}</dd>` : ''}
          ${t.assignee ? `<dt>Assigned to</dt><dd>${esc(t.assignee)}</dd>` : ''}
          <dt>Opened</dt><dd>${fmt(t.time)} (${Math.floor(daysSince(t.time))}d ago)</dd>
          ${lastNote(t) ? `<dt>Latest note</dt><dd>${esc(noteLabel(lastNote(t)))}, ${fmt(lastNote(t).time)} (${ageText(lastNote(t).time)} ago)</dd>` : ''}
          <dt>Case last changed</dt><dd>${fmt(t.updated || t.time)} (${ageText(t.updated || t.time)} ago)</dd>
          ${fx.map((c) => `<dt>Flexera</dt><dd><button class="link-inline" data-preview="fx:${esc(c.number)}">#${esc(c.number)}</button> · ${esc(c.status)}</dd>`).join('')}
        </dl>
        ${t.description ? `<h4>Description</h4><p class="desc">${esc(t.description)}</p>` : ''}
        <h4>Latest activity</h4>
        ${(t.journal || []).length ? (t.journal || []).map((j) => `
          <div class="jentry${j.mine ? ' mine' : ''}${j.kind === 'Work note' ? ' note' : ''}">
            <div class="jhead"><strong>${esc(j.mine ? 'You' : j.by || 'Someone')}</strong><span>${esc(j.kind)} · ${fmt(j.time)}</span></div>
            <div class="jtext">${esc(j.text)}</div>
          </div>`).join('') : '<p class="muted small">No comments yet, or your ServiceNow role can\'t see them.</p>'}
        <div class="drawer-actions">
          <button class="btn primary" data-href="${esc(safeUrl(t.link))}">Open in ServiceNow ↗</button>
          <button class="btn ghost" data-snooze="${esc(CK.ticket(t))}" data-label="${esc(t.number + ' ' + t.title)}">⏰ Snooze</button>
          <button class="btn ghost" data-clear-key="${esc(CK.ticket(t))}">Clear from dashboard</button>
        </div>`;
    } else {
      const c = it.c, linked = (S.fxLinks && S.fxLinks.byFx[c.number]) || [];
      num = '#' + c.number + ' · Flexera'; title = c.title;
      body = `
        <div class="tags"><span class="tag ${{ New: 'st-new', 'Needs your reply': 'st-needs', Closed: 'st-closed' }[c.status] || ''}">${esc(c.status)}</span>${c.updates > 1 ? `<span class="tag">${c.updates} updates</span>` : ''}</div>
        <dl class="facts"><dt>Last update</dt><dd>${fmt(c.time)}</dd>
          ${linked.map((t) => `<dt>ServiceNow</dt><dd><button class="link-inline" data-preview="t:${esc(t.id)}">${esc(t.number)}</button> · ${esc(t.title)}</dd>`).join('')}</dl>
        ${c.preview ? `<h4>Latest update</h4><p class="desc">${esc(c.preview)}</p>` : ''}
        <p class="muted small">From Flexera's case emails. The full case history is in the Flexera portal.</p>
        <div class="drawer-actions">
          <button class="btn primary" data-portal="${esc(safeUrl(c.link))}">Open Flexera portal ↗</button>
          <button class="btn ghost" data-snooze="${esc(CK.fx(c))}" data-label="${esc('#' + c.number + ' ' + c.title)}">⏰ Snooze</button>
          <button class="btn ghost" data-clear-key="${esc(CK.fx(c))}">Clear from dashboard</button>
        </div>`;
    }
    $('drawerNum').textContent = num; $('drawerTitle').textContent = title;
    $('drawerBody').innerHTML = body;
    $('drawer').hidden = false;
  }
  const closePreview = () => { $('drawer').hidden = true; };
  $('drawerClose').addEventListener('click', closePreview);
  $('drawerBody').addEventListener('click', (e) => {
    const h = e.target.closest('[data-href]'); if (h) window.open(h.dataset.href, '_blank', 'noopener');
    const c = e.target.closest('[data-clear-key]');
    if (c) { S.cleared.add(c.dataset.clearKey); saveCleared(); closePreview(); render(); undoToast($('drawerTitle').textContent, c.dataset.clearKey); }
  });

  // ------------------------------------------------------------ snooze
  function saveSnoozed() { localStorage.setItem('orbit.snoozed', JSON.stringify(S.snoozed)); }
  function snoozeOptions() {
    const now = new Date(), opts = [];
    const at = (d, h, m = 0) => { const x = new Date(d); x.setHours(h, m, 0, 0); return x; };
    opts.push(['1 hour', new Date(now.getTime() + 3600e3)]);
    opts.push(['3 hours', new Date(now.getTime() + 3 * 3600e3)]);
    if (now.getHours() < 13) opts.push(['This afternoon (2pm)', at(now, 14)]);
    const tmw = new Date(now); tmw.setDate(tmw.getDate() + 1); opts.push(['Tomorrow morning (9am)', at(tmw, 9)]);
    const mon = new Date(now); mon.setDate(mon.getDate() + ((8 - mon.getDay()) % 7 || 7)); opts.push(['Next Monday (9am)', at(mon, 9)]);
    return opts;
  }
  function openSnooze(btn) {
    const menu = $('snoozeMenu');
    menu.innerHTML = `<div class="mute-head">Snooze until…</div>` + snoozeOptions().map(([label, d]) =>
      `<button data-until="${d.getTime()}">${esc(label)}<span>${d.toLocaleString(undefined, { weekday: 'short', hour: '2-digit', minute: '2-digit' })}</span></button>`).join('');
    menu.dataset.key = btn.dataset.snooze; menu.dataset.label = btn.dataset.label || '';
    const r = btn.getBoundingClientRect();
    menu.style.top = Math.min(window.innerHeight - 260, r.bottom + 6) + 'px';
    menu.style.left = Math.max(8, Math.min(window.innerWidth - 270, r.right - 260)) + 'px';
    menu.hidden = false;
  }
  $('snoozeMenu').addEventListener('click', (e) => {
    e.stopPropagation();
    const b = e.target.closest('[data-until]'); if (!b) return;
    const m = $('snoozeMenu'), until = Number(b.dataset.until);
    S.snoozed[m.dataset.key] = { until, label: m.dataset.label };
    saveSnoozed(); m.hidden = true; closePreview(); render();
    toast({ source: 'summary', title: 'Snoozed', detail: `${m.dataset.label} - back ${new Date(until).toLocaleString(undefined, { weekday: 'short', hour: '2-digit', minute: '2-digit' })}` });
  });
  // Snoozes that have run out: the item comes back, with a heads-up
  function checkSnoozes() {
    let changed = false;
    for (const [k, z] of Object.entries(S.snoozed)) {
      if (z.until <= Date.now()) {
        delete S.snoozed[k]; changed = true;
        if (!(S.alertState && S.alertState.quiet)) { toast({ source: 'summary', title: 'Back from snooze', detail: z.label || 'An item you snoozed' }); chime('summary'); }
      }
    }
    if (changed) { saveSnoozed(); render(); }
  }
  setInterval(checkSnoozes, 30e3);

  // ------------------------------------------------------------ search everything (Ctrl+K)
  function searchIndex() {
    const d = S.data || {}, rows = [];
    (d.emails || []).forEach((m) => rows.push({ kind: 'email', icon: ICONS.email, title: m.title, sub: m.from, text: [m.title, m.from, m.preview].join(' '), href: m.link, time: m.time }));
    (d.chats || []).forEach((c) => rows.push({ kind: 'chat', icon: ICONS.chat, title: c.name, sub: c.preview, text: [c.name, c.from, c.preview].join(' '), href: c.link, time: c.time }));
    const seen = new Set();
    (d.snQueues || []).flatMap((q) => q.items).concat(d.tickets || []).forEach((t) => {
      if (seen.has(t.id)) return; seen.add(t.id);
      rows.push({ kind: 'ticket', icon: ICONS.ticket, title: `${t.number} · ${t.title}`, sub: [t.customer, t.state].filter(Boolean).join(' · '),
        text: [t.number, t.title, t.customer, t.caller, t.description].concat((t.journal || []).map((j) => j.text)).join(' '), preview: 't:' + t.id, time: t.updated || t.time });
    });
    (d.flexera || []).forEach((c) => rows.push({ kind: 'flexera', icon: ICONS.flexera, title: `#${c.number} · ${c.title}`, sub: c.status, text: [c.number, c.title, c.preview].join(' '), preview: 'fx:' + c.number, time: c.time }));
    allCustomers(d).forEach((name) => rows.push({ kind: 'customer', icon: ICONS.atlas, title: name, sub: 'Customer view', text: name, customer: name, time: new Date(Date.now() + 1000).toISOString() }));
    return rows;
  }
  let searchRows = [], searchSel = 0;
  function runSearch() {
    const q = $('searchInput').value.trim().toLowerCase();
    const words = q.split(/\s+/).filter(Boolean);
    searchRows = !words.length ? [] : searchIndex().filter((r) => { const t = (r.text || '').toLowerCase(); return words.every((w) => t.includes(w)); })
      .sort((a, b) => new Date(b.time || 0) - new Date(a.time || 0)).slice(0, 30);
    searchSel = 0;
    $('searchResults').innerHTML = !words.length ? '<p class="muted small search-hint">Type to search across your inbox, chats, ServiceNow cases (including comments and customers) and Flexera cases.</p>'
      : !searchRows.length ? '<p class="muted small search-hint">No matches.</p>'
      : searchRows.map((r, i) => `<button class="search-row${i === 0 ? ' sel' : ''}" data-i="${i}" data-kind="${r.kind}"><span class="sr-ico">${r.icon || ''}</span>
          <span class="sr-main"><span class="sr-title">${esc(r.title)}</span><span class="sr-sub">${esc(r.sub || '')}</span></span><span class="when">${ago(r.time)}</span></button>`).join('');
  }
  function openSearch() { $('search').hidden = false; $('searchInput').value = ''; runSearch(); setTimeout(() => $('searchInput').focus(), 20); }
  function closeSearch() { $('search').hidden = true; }
  function pickSearch(i) {
    const r = searchRows[i]; if (!r) return;
    closeSearch();
    if (r.customer) openCustomer(r.customer); else if (r.preview) openPreview(r.preview); else if (r.href) window.open(safeUrl(r.href), '_blank', 'noopener');
  }
  $('searchInput').addEventListener('input', runSearch);
  $('searchInput').addEventListener('keydown', (e) => {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault(); searchSel = Math.max(0, Math.min(searchRows.length - 1, searchSel + (e.key === 'ArrowDown' ? 1 : -1)));
      $('searchResults').querySelectorAll('.search-row').forEach((b, i) => b.classList.toggle('sel', i === searchSel));
      $('searchResults').querySelector('.sel')?.scrollIntoView({ block: 'nearest' });
    }
    if (e.key === 'Enter') pickSearch(searchSel);
  });
  $('searchResults').addEventListener('click', (e) => { const b = e.target.closest('.search-row'); if (b) pickSearch(Number(b.dataset.i)); });
  $('search').addEventListener('mousedown', (e) => { if (e.target === $('search')) closeSearch(); });

  // ------------------------------------------------------------ this week's numbers
  function openStats() {
    const d = S.data || {}, seen = new Set(), open = [];
    (d.snQueues || []).flatMap((q) => q.items).forEach((t) => { if (!seen.has(t.id) && !isClosedState(t.state)) { seen.add(t.id); open.push(t); } });
    const st = d.snStats || {};
    const avgAge = open.length ? open.reduce((s, t) => s + daysSince(t.time), 0) / open.length : 0;
    const oldest = open.slice().sort((a, b) => new Date(a.time) - new Date(b.time))[0];
    const byCustomer = {}; open.forEach((t) => { const k = t.customer || 'No customer'; byCustomer[k] = (byCustomer[k] || 0) + 1; });
    const top = Object.entries(byCustomer).sort((a, b) => b[1] - a[1]).slice(0, 6);
    const num = (v) => (v === null || v === undefined ? '–' : v);
    const trend = st.closedThisWeek != null && st.closedLastWeek != null ? (st.closedThisWeek - st.closedLastWeek) : null;
    $('statsTitle').textContent = 'This week'; $('statsSub').textContent = 'Your ServiceNow cases at a glance';
    $('statsBody').innerHTML = `
      <div class="stat-grid">
        <div class="stat"><b>${num(st.openedThisWeek)}</b><span>Assigned to you this week</span></div>
        <div class="stat"><b>${num(st.closedThisWeek)}</b><span>Closed this week${trend === null ? '' : ` <em class="${trend >= 0 ? 'up' : 'down'}">${trend >= 0 ? '+' : ''}${trend} vs last week</em>`}</span></div>
        <div class="stat"><b>${open.length}</b><span>Open now</span></div>
        <div class="stat"><b>${avgAge ? avgAge.toFixed(1) + 'd' : '–'}</b><span>Average age of open cases</span></div>
        <div class="stat"><b>${open.filter((t) => t.customerReplied).length}</b><span>Customer replied, waiting on you</span></div>
        <div class="stat"><b>${open.filter(isQuiet).length}</b><span>Quiet for ${S.staleDays}+ days</span></div>
        <div class="stat"><b>${open.filter(isWaiting).length}</b><span>Waiting on customer ${S.waitDays}+ days</span></div>
      </div>
      ${oldest ? `<p class="small">Oldest open case:<button class="link-inline" data-preview="t:${esc(oldest.id)}">${esc(oldest.number)}</button> ${esc(oldest.title)} (${Math.floor(daysSince(oldest.time))} days)</p>` : ''}
      ${top.length ? `<h4>Busiest customers</h4><div class="bars">${top.map(([n, c]) => `<div class="bar-row"><span>${esc(n)}</span><i style="width:${Math.round(c / top[0][1] * 100)}%"></i><b>${c}</b></div>`).join('')}</div>` : ''}
      <label class="field stale-field"><span>Flag a case as "quiet" after</span>
        <select id="fStaleDays">${[2, 3, 5, 7, 10, 14].map((n) => `<option value="${n}"${n === S.staleDays ? ' selected' : ''}>${n} days without an update</option>`).join('')}</select></label>
      <label class="field stale-field"><span>Flag "waiting on customer" after</span>
        <select id="fWaitDays">${[1, 2, 3, 5, 7, 10, 14].map((n) => `<option value="${n}"${n === S.waitDays ? ' selected' : ''}>${n} day${n === 1 ? '' : 's'} without a reply</option>`).join('')}</select></label>
      <p class="muted small">${st.at ? `Weekly numbers from ServiceNow, updated ${ago(st.at)} ago.` : 'Weekly numbers appear once ServiceNow is connected (if your role allows ServiceNow\'s count reports).'}</p>`;
    $('stats').hidden = false;
  }
  // Queue numbers: click the Unassigned tab while it's selected. Same look as "This week", with a period filter.
  const QS_PERIODS = [['week', 'Week'], ['month', 'Month'], ['three', '3 months'], ['quarter', 'Quarter'], ['year', 'Year']];
  const QS_WHEN = { week: ['this week', 'last week'], month: ['this month', 'last month'], three: ['in the last 3 months', 'the 3 months before'], quarter: ['this quarter', 'last quarter'], year: ['this year', 'last year'] };
  S.qsPeriod = QS_PERIODS.some(([p]) => p === localStorage.getItem('orbit.qsPeriod')) ? localStorage.getItem('orbit.qsPeriod') : 'week';
  let qsAsk = 0;
  async function openQueueStats(queueId) {
    const q = ((S.data || {}).snQueues || []).find((x) => x.id === queueId); if (!q) return;
    const period = S.qsPeriod, [when, before] = QS_WHEN[period], ask = ++qsAsk;
    const mine = /\bmy\b|mine/i.test(q.name);   // "My Tickets": the same numbers, for cases assigned to you
    const chips = `<div class="chips qs-periods">${QS_PERIODS.map(([p, l]) => `<button data-qs-period="${p}" data-queue="${esc(queueId)}" class="${p === period ? 'on' : ''}">${l}</button>`).join('')}</div>`;
    $('statsTitle').textContent = q.name; $('statsSub').textContent = mine ? 'Your ServiceNow cases over time' : 'This ServiceNow queue at a glance';
    $('statsBody').innerHTML = `${chips}<div class="skel"></div><div class="skel"></div>`;
    $('stats').hidden = false;
    let r; try { r = await api(`/api/queue-stats?queue=${encodeURIComponent(queueId)}&period=${period}`); } catch (e) { r = { error: e.message }; }
    if (ask !== qsAsk || $('stats').hidden) return;
    const items = (q.items || []).filter((t) => !r.classes?.length || !t.cls || r.classes.includes(t.cls)), show = (v) => (v === null || v === undefined ? '–' : num(v));
    const avgAge = items.length ? items.reduce((s, t) => s + daysSince(t.time), 0) / items.length : 0;
    const oldest = items.slice().sort((a, b) => new Date(a.time) - new Date(b.time))[0];
    const change = r.cameIn != null && r.previous != null ? r.cameIn - r.previous : null;
    // Busiest customers for the period; if ServiceNow can't group them, fall back to who's waiting now (like "This week")
    let top = (r.customers || []).slice(0, 5), topLabel = `Top 5 customers by tickets raised ${when}`;
    if (!top.length) {
      const waiting = {}; items.forEach((t) => { const k = t.customer || 'No customer'; waiting[k] = (waiting[k] || 0) + 1; });
      top = Object.entries(waiting).map(([name, count]) => ({ name, count })).sort((a, b) => b.count - a.count).slice(0, 5);
      topLabel = 'Top 5 customers waiting now';
    }
    if (r.error === 'Not found') r.error = 'Quit ORBIT from the tray and reopen it to load these numbers.';
    const rows = items.slice().sort((a, b) => (a.priority || 5) - (b.priority || 5) || new Date(a.time) - new Date(b.time));
    $('statsBody').innerHTML = `${chips}
      ${r.error ? `<p class="err small">${esc(r.error)}</p>` : ''}
      <div class="stat-grid">
        <div class="stat"><b>${show(r.cameIn)}</b><span>${mine ? 'Tickets you\'ve had' : 'Tickets opened'} ${when}${change === null ? '' : ` <em class="qs-change">${change >= 0 ? '+' : ''}${change} vs ${before}</em>`}</span></div>
        <div class="stat"><b>${show(r.closed)}</b><span>Closed ${when}</span></div>
        <div class="stat"><b>${show(r.p1)}</b><span>P1 tickets raised ${when}</span></div>
        <div class="stat"><b>${avgAge ? avgAge.toFixed(1) + 'd' : '–'}</b><span>${mine ? 'Average age of your open cases' : 'Average age waiting'}</span></div>
        <div class="stat"><b>${r.avgCloseHours == null ? '–' : r.avgCloseHours < 24 ? Math.round(r.avgCloseHours) + 'h' : (r.avgCloseHours / 24).toFixed(1) + 'd'}</b><span>Average close time ${when}</span></div>
        <div class="stat"><b>${items.filter(isQuiet).length}</b><span>Quiet for ${S.staleDays}+ days</span></div>
      </div>
      ${oldest ? `<p class="small">Oldest ${mine ? 'open' : 'unassigned'} case: <button class="link-inline" data-preview="t:${esc(oldest.id)}">${esc(oldest.number)}</button> ${esc(oldest.title)} (${Math.floor(daysSince(oldest.time))} days)</p>` : ''}
      ${top.length ? `<h4>${esc(topLabel)}</h4><div class="bars">${top.map((c) => `<div class="bar-row"><span title="${esc(c.name)}">${esc(c.name)}</span><i style="width:${Math.round(c.count / top[0].count * 100)}%"></i><b>${num(c.count)}</b></div>`).join('')}</div>` : ''}
      <h4>All ${mine ? 'your open cases' : 'unassigned'}${r.now > items.length ? ` (first ${items.length} of ${num(r.now)})` : ` (${items.length})`}</h4>
      ${rows.length ? `<div class="qs-list">${rows.map((t) => `<button class="c360-row ticket pri${Math.min(5, Math.max(1, t.priority || 5))}" data-preview="t:${esc(t.id)}"><span class="c360-top"><span class="num">${esc(t.number)}</span><span class="when">${Math.floor(daysSince(t.time))}d waiting</span></span><span class="c360-t">${esc(t.title)}</span><span class="facts-line">${esc(t.priorityText || '')}${t.customer ? ' · ' + esc(t.customer) : ''}</span></button>`).join('')}</div>` : `<p class="muted small">${mine ? 'No open cases right now.' : 'Nothing unassigned right now.'}</p>`}
      <p class="muted small">${r.at ? `${r.classes && !r.classes.length && !S.data.demo ? 'Customer cases not identified yet, so all task types are counted. ' : 'Customer cases only. '}${r.closed > r.closeSample && r.closeSample ? `Average close time uses the latest ${num(r.closeSample)} closed cases. ` : ''}${r.widened ? (mine ? 'Counts cases opened in the period that are assigned to you now, including closed ones. ' : 'Tickets opened includes cases since picked up. ') : 'Tickets opened only counts cases still in this queue, as its filter can\'t be widened safely. '}From ServiceNow, updated ${ago(r.at) === 'now' ? 'just now' : ago(r.at) + ' ago'}.` : ''}</p>`;
  }
  $('statsBody').addEventListener('click', (e) => {
    const b = e.target.closest('[data-qs-period]'); if (!b) return;
    S.qsPeriod = b.dataset.qsPeriod; localStorage.setItem('orbit.qsPeriod', S.qsPeriod); openQueueStats(b.dataset.queue);
  });
  // Tickets: the filter button opens All / P1–P2 / Quiet / Replied and By customer
  function toggleFilter(open) {
    const p = $('filterPop'); open = open ?? p.hidden;
    p.hidden = !open; $('filterBtn').setAttribute('aria-expanded', String(open));
  }
  $('filterBtn').addEventListener('click', () => toggleFilter());
  $('snChips').addEventListener('click', () => toggleFilter(false));
  document.addEventListener('click', (e) => { if (!e.target.closest('#filterWrap')) toggleFilter(false); });
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape') toggleFilter(false); });
  $('statsClose').addEventListener('click', () => { $('stats').hidden = true; });
  $('stats').addEventListener('mousedown', (e) => { if (e.target === $('stats')) $('stats').hidden = true; });
  $('statsBody').addEventListener('change', (e) => {
    if (e.target.id === 'fWaitDays') { S.waitDays = Number(e.target.value); localStorage.setItem('orbit.waitDays', String(S.waitDays)); render(); openStats(); return; }
    if (e.target.id !== 'fStaleDays') return;
    S.staleDays = Number(e.target.value); localStorage.setItem('orbit.staleDays', String(S.staleDays)); render(); openStats();
  });
  $('statsBody').addEventListener('click', (e) => { const p = e.target.closest('[data-preview]'); if (p) { $('stats').hidden = true; openPreview(p.dataset.preview); } });

  // ------------------------------------------------------------ Customer report: inventory health and tickets raised
  // For everyone or one customer, over the last week, month, quarter or year. Shown in its own window; export as CSV or print / PDF.
  const RP_WORDS = { week: 'Last 7 days', month: 'Last 30 days', quarter: 'Last 3 months', year: 'Last 12 months' };
  S.rpPeriod = RP_WORDS[localStorage.getItem('orbit.rpPeriod')] ? localStorage.getItem('orbit.rpPeriod') : 'month';
  S.rpCustomer = 'all'; S.rpData = null;
  let rpAsk = 0;
  // Whole %, rounded down, so a customer under the 70% line never shows as 70%
  const pctText = (v) => (v === null || v === undefined ? '–' : Math.floor(Number(v) + 1e-9) + '%');
  const dayText = (ymd) => (ymd ? new Date(ymd + 'T12:00:00').toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' }) : '');
  const hoursText = (h) => (h === null || h === undefined ? '–' : h < 24 ? Math.round(h) + 'h' : (h / 24).toFixed(1) + 'd');
  // What "inventoried" means: Dedicated and Atlas each have their own "not inventoried after" days
  const staleText = (r) => (r.rows && r.atlasStaleDays && r.atlasStaleDays !== r.staleDays
    ? `"Inventoried" means a device reported in the last ${num(r.staleDays || 7)} days (Dedicated) or ${num(r.atlasStaleDays)} days (Atlas).`
    : `"Inventoried" means a device reported in the last ${num(r.staleDays || 7)} days.`);
  const orDash = (v) => (v === null || v === undefined ? '–' : num(v));
  function paintReportControls() {
    const list = S.rpData?.customers || [], sel = $('rpCustomer');
    const groups = new Map(); list.forEach((c) => { if (!groups.has(c.source)) groups.set(c.source, []); groups.get(c.source).push(c); });
    const html = '<option value="all">All customers</option>' + [...groups.entries()].sort((a, b) => a[0].localeCompare(b[0]))
      .map(([src, cs]) => `<optgroup label="${esc(src)}">${cs.map((c) => `<option value="${esc(c.key)}">${esc(c.name)}</option>`).join('')}</optgroup>`).join('');
    if (sel.dataset.html !== html) { sel.innerHTML = html; sel.dataset.html = html; }
    sel.value = list.some((c) => c.key === S.rpCustomer) ? S.rpCustomer : 'all';
    $('rpPeriods').querySelectorAll('[data-period]').forEach((b) => b.classList.toggle('on', b.dataset.period === S.rpPeriod));
    $('rpCsv').disabled = $('rpPdf').disabled = !S.rpData || !!S.rpData.error;
  }
  // byName: from Customer 360, where only the name is known (the first Dedicated or Atlas customer with that name)
  async function openReport(customer, byName) {
    if (customer) S.rpCustomer = customer;
    $('report').hidden = false; paintReportControls();
    $('rpBody').innerHTML = '<div class="skel"></div><div class="skel"></div><div class="skel"></div>';
    const ask = ++rpAsk;
    let r; try { [r] = await Promise.all([api(`/api/report?customer=${encodeURIComponent(byName ? 'all' : S.rpCustomer)}&period=${S.rpPeriod}`), loadTech()]); } catch (e) { r = { error: e.message }; }
    if (ask !== rpAsk || $('report').hidden) return;
    if (r.error === 'Not found') r = { error: 'Quit ORBIT from the tray and reopen it to use the customer report.' };
    if (byName && r.customers) {
      const k = custKey(byName), m = r.customers.find((c) => custKey(c.name) === k);
      if (m) { openReport(m.key); return; }
      S.rpCustomer = 'all';
    }
    S.rpData = r; paintReportControls();
    $('rpTitle').textContent = r.customer ? r.customer.name : 'Customer report';
    $('rpSub').textContent = `${r.customer ? r.customer.source + ' · ' : 'All customers · '}${RP_WORDS[r.period] || ''}${r.from ? ` (${dayText(r.from)} to ${dayText(r.to)})` : ''}`;
    $('rpBody').innerHTML = reportHtml(r);
    if (!$('rpPdf').disabled) $('rpPdf').textContent = r.customer ? 'Customer report (PDF)' : 'Export PDF';
    $('rpPdf').title = r.customer ? 'A PDF to send the customer: where their scores are and could be, what\'s broken, inventory, cases and licences' : 'Save a designed PDF of this report to your Downloads folder and open it';
    if (r.customer?.key) fillTechDetails(r.customer.key);
  }
  // ---- Technical details in a customer's report: Extenders, connectors, agent versions, DUJ and device counts (from ORBIT's
  // daily and weekly reads; names of Extenders and connectors only, no hostnames or settings)
  async function fillTechDetails(key) {
    let d; try { d = await api('/api/tech/detail?key=' + encodeURIComponent(key)); } catch { d = null; }
    const box = $('rpTech'); if (!box || box.dataset.key !== key) return;
    box.innerHTML = d ? techDetailsHtml(d) : '<p class="small muted">Restart ORBIT to see Technical details.</p>';
  }
  function techDetailsHtml(d) {
    const when = (s) => { const t = s ? new Date(s) : null; return t && !isNaN(t) ? t.toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) : 'never'; };
    const ago = (s) => { const t = s ? new Date(s) : null; if (!t || isNaN(t)) return 'not read yet'; const h = Math.round((Date.now() - t) / 36e5); return h < 1 ? 'read just now' : h < 48 ? `read ${h} hours ago` : `read ${Math.round(h / 24)} days ago`; };
    const dot = (c) => `<i class="td-dot ${c >= 1 ? 'ok' : c > 0 ? 'half' : 'bad'}"></i>`;
    const out = [];
    // Extenders (Atlas)
    if (d.extenders) {
      const x = d.extenders, rel = (c) => (c === null || c === undefined ? 'release unknown' : c >= 1 ? 'current release' : c > 0 ? 'two releases behind' : 'old release');
      out.push(`<div class="td-block"><h5>Snow Extenders <span class="muted small">${esc(ago(d.extAt))}${x.latest ? ` · Flexera's latest: ${esc(x.latest)}` : ''}</span></h5>${x.status !== 'ok'
        ? `<p class="small muted">${esc(x.error || (d.extAt ? 'Not readable for this customer (needs their tenant ID and the application management permission).' : 'Read once a day: not read yet.'))}</p>`
        : !(x.items || []).length ? '<p class="small muted">No Snow Extenders.</p>'
        : `<table class="td-table"><tbody>${x.items.map((e, i) => `<tr${e.disabled ? ' class="na"' : ''}><td>${dot(e.disabled ? 1 : e.credit)}${esc(e.name || 'Extender ' + (i + 1))}</td><td>${esc(e.status || '?')}${e.disabled ? ' (disabled)' : ''}</td><td>${esc(e.version || '?')} <span class="muted small">${esc(rel(e.releaseCredit))}</span></td><td class="muted small">heartbeat ${esc(when(e.lastHeartbeat))}</td></tr>${(e.modules || []).length ? `<tr class="td-mods"><td colspan="4"><details><summary class="small muted">Show modules (for information)</summary><span class="small">${e.modules.map((m) => `${esc(m.module || '?')}: ${esc(m.status || '?')}`).join(' · ')}</span></details></td></tr>` : ''}`).join('')}</tbody></table>`}</div>`);
    }
    // Connectors (Atlas)
    if (d.connectors) {
      const c = d.connectors, items = c.items || [], bad = items.filter((i) => i.credit === 0).length;
      out.push(`<div class="td-block"><h5>SaaS and cloud connectors <span class="muted small">${esc(ago(d.extAt))}${items.length ? ` · ${items.length} connector${items.length === 1 ? '' : 's'}${bad ? `, <b class="bad-t">${bad} failing</b>` : ', all working'}` : ''}</span></h5>${c.status !== 'ok'
        ? `<p class="small muted">${esc(c.error || (d.extAt ? 'Not readable for this customer.' : 'Read once a day: not read yet.'))}</p>`
        : !items.length ? '<p class="small muted">No SaaS or cloud connectors.</p>'
        : `<table class="td-table"><tbody>${items.map((i) => `<tr><td>${dot(i.credit)}${esc(i.name || '(no name)')}${i.type ? ` <span class="muted small">${esc(i.type)}</span>` : ''}</td><td>settings ${esc(i.settings || '?')}</td><td>last run ${esc(i.sync || '?')} <span class="muted small">${esc(when(i.lastSync))}</span></td><td class="small">${i.message ? `<span class="muted">Atlas says: ${esc(i.message)}</span>` : ''}</td></tr>`).join('')}</tbody></table>`}</div>`);
      const k = d.containers; if (k && k.status === 'ok' && (k.items || []).length) out.push(`<div class="td-block"><h5>Container connectors</h5><p class="small">${k.items.map((i) => `${esc(i.name || '?')}: ${esc(i.status || '?')}`).join(' · ')}</p></div>`);
    }
    // DUJ and device counts (Dedicated)
    if (d.duj || d.devices) {
      const j = d.duj, v = d.devices;
      out.push(`<div class="td-block"><h5>DUJ and devices</h5>${j ? `<p class="small">${dot(d.dujOk ? 1 : 0)}DUJ <b>${esc(j.state || 'status unknown')}</b>${j.start ? `, last started ${esc(when(j.start))}` : ''}${j.took ? `, ran for ${esc(j.took)}` : ''}${j.running ? ', <b>running now</b>' : ''}. ${d.dujOk ? `OK (within ${d.dujHours} hours).` : `<span class="bad-t">Not OK within ${d.dujHours} hours.</span>`}</p>` : '<p class="small muted">This site doesn\'t give its DUJ status: judged by new inventory arriving.</p>'}
        ${v && v.quarantined !== null && v.quarantined !== undefined ? `<p class="small">${num(v.active)} active (${num(v.activeStale)} not reporting) · ${num(v.quarantined)} quarantined · ${num(v.inactive)} inactive · ${num(v.all)} in total. Only active devices count in the score.${v.quarantined ? ' <span class="warn">Worth reviewing the quarantined ones with the customer.</span>' : ''}</p>` : ''}</div>`);
    }
    // Reporting by organisation (Dedicated, 1 Dec 2026): where the devices that aren't reporting sit
    if (d.duj !== undefined || d.devices || d.orgs) {
      const o = d.orgs, line = reportLine(S.data?.snow), items = (o?.items || []).filter((x) => x.total > 0).map((x) => Object.assign({}, x, { pct: Math.floor(100 * (x.total - x.stale) / x.total) })).sort((a, b) => a.pct - b.pct || b.total - a.total);
      out.push(`<div class="td-block"><h5>Reporting by organisation <span class="muted small">${o ? `${esc(ago(o.at))} · ${num(o.checked)} active devices${o.truncated ? ' (the first 10,000)' : ''}` : 'read once a day with the engagement check'}</span></h5>${!o
        ? '<p class="small muted">Not read yet: it comes with the next daily read.</p>'
        : items.length <= 1 ? `<p class="small muted">${items.length ? `All devices are in one organisation (${esc(items[0].name || 'none set')}), so there's nothing to compare. Setting up an organisation structure in Snow License Manager would show where devices stop reporting.` : 'No active devices.'}</p>`
        : `<div class="td-agents">${items.slice(0, 12).map((x) => `<div class="td-ag"><span title="${esc(x.name)}">${esc(orgLabel(x.name))}</span><span class="td-agbar"><i class="${x.pct >= 90 ? 'ok' : x.pct >= line ? 'half' : 'bad'}" style="width:${Math.max(2, x.pct)}%"></i></span><span class="small">${x.pct}% <span class="muted">reporting</span></span><span class="small muted">${num(x.stale)} of ${num(x.total)} not</span></div>`).join('')}</div>${items.length > 12 ? `<p class="small muted">And ${items.length - 12} smaller organisations.</p>` : ''}`}</div>`);
    }
    if (d.cert) {
      const cd = Math.floor((new Date(d.cert.expires) - Date.now()) / 864e5);
      out.push(`<div class="td-block"><h5>Site SSL certificate</h5><p class="small">${dot(cd > 30 ? 1 : cd > 7 ? 0.5 : 0)}${cd < 0 ? `<b class="bad-t">Expired ${-cd} days ago</b>` : `<b>${cd} days left</b>`} · runs out ${esc(new Date(d.cert.expires).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }))} · ${esc(d.cert.subject || '')}, issued by ${esc(d.cert.issuer || '?')}. ORBIT alerts at 30, 14, 7 and 1 days.</p></div>`);
    }
    // Agent versions
    const ag = d.agents || [], total = ag.reduce((n, a) => n + a.count, 0), max = Math.max(1, ...ag.map((a) => a.count));
    out.push(`<div class="td-block"><h5>Snow agent versions <span class="muted small">${esc(ago(d.agentsAt))}${total ? ` · ${num(d.agentsChecked || total)} devices${d.agentsHow === 'sample' ? ' (the 200 most recently scanned)' : ''}` : ''}${(d.newestAgents || []).length ? ` · current: ${esc(d.newestAgents[d.newestAgents.length - 1])} or newer (the newest versions in wide use across customers)` : ''}</span></h5>${!ag.length
      ? `<p class="small muted">${d.agentsAt ? 'No agent versions found for this customer.' : 'Read once a week: not read yet.'}</p>`
      : `<div class="td-agents">${ag.map((a) => `<div class="td-ag"><span>${esc(a.version)}</span><span class="td-agbar"><i class="${a.credit >= 1 ? 'ok' : a.credit > 0 ? 'half' : 'bad'}" style="width:${Math.max(2, Math.round(100 * a.count / max))}%"></i></span><span class="small">${num(a.count)} <span class="muted">(${Math.floor(100 * a.count / Math.max(1, total))}%)</span></span><span class="small muted">${a.credit >= 1 ? 'current' : a.credit > 0 ? 'half credit' : 'out of date'}</span></div>`).join('')}</div>`}</div>`);
    return out.join('');
  }
  // Customer contacts, one line (edited in the customer view)
  function contactsLine(name) {
    const nt = notesFor(name); if (!nt) return '';
    const bits = [nt.contact && `Contact: <b>${esc(nt.contact)}</b>`, nt.accountManager && `Account manager: <b>${esc(nt.accountManager)}</b>`, nt.renewalOwner && `Renewal owner: <b>${esc(nt.renewalOwner)}</b>`, nt.softcatRenewal && `Softcat service renews: <b>${esc(ymdText(nt.softcatRenewal))}</b>`].filter(Boolean);
    return bits.length || nt.notes ? `<p class="small rp-contacts">${bits.join(' · ')}${nt.notes ? `<br><span class="muted">${esc(nt.notes).replace(/\n/g, '<br>')}</span>` : ''}</p>` : '';
  }
  // ---- Snow agent versions (on demand): old agents are a common reason devices stop inventorying
  S.agentCache = {};
  function agentsHtml(a) {
    if (!a) return '<p class="small muted">Checks the agent versions on the most recently scanned devices (up to 10,000). <button class="chip-btn" data-rp-agents>Check agent versions</button></p>';
    if (a.error) return `<p class="small muted">${esc(a.error)} <button class="chip-btn" data-rp-agents>Try again</button></p>`;
    const max = Math.max(1, ...a.versions.map((v) => v.count));
    return `<p class="small">${a.outdated ? `<b class="warn">${num(a.outdated)}</b> of ${num(a.checked)} devices checked are on older agents (not one of the two newest versions seen). ` : `All ${num(a.checked)} devices checked are on the two newest agent versions. `}Newest seen: <b>${esc(a.latest)}</b>.${a.truncated ? ' (The most recently scanned devices only.)' : ''}</p>
      <div class="bars">${a.versions.map((v) => `<div class="bar-row${v.outdated ? ' old' : ''}"><span>${esc(v.version)}${v.outdated ? ' · older' : ''}</span><i style="width:${Math.round(v.count / max * 100)}%"></i><b>${num(v.count)}</b></div>`).join('')}</div>`;
  }
  async function loadAgents(key, quiet) {
    try { const a = await api('/api/agents?customer=' + encodeURIComponent(key)); if (a.error === 'Not found') throw new Error('Quit ORBIT from the tray and reopen it to use this.'); S.agentCache[key] = a; }
    catch (err) { if (!quiet) S.agentCache[key] = { error: err.message }; }
    return S.agentCache[key];
  }
  // What the dashboard already knows about a report customer: their Atlas row (licences, status) or Dedicated row (retired count)
  function entityFor(key, name, nowPct, avgPct) {
    const d = S.data || {}; let tenant = null, retired = null, late = false;
    if (/^atlas:/.test(key)) { tenant = (d.atlas?.tenants || []).find((t) => 'atlas:' + t.id === key) || null; if (tenant) { retired = tenant.retired; late = tenant.status === 'late'; } }
    else { const m = String(key).match(/^spe:([^:]+):(.*)$/), s = m && (d.snow?.sites || []).find((x) => x.id === m[1]), c = s && (s.customers || []).find((x) => x.name === m[2]); if (c) retired = c.retired; }
    return { key, name, nowPct, avgPct, tenant, late, retired };
  }
  const reportEntity = (r) => entityFor(r.customer.key, r.customer.name, r.health?.nowPct, r.health?.avgPct);
  // Agreed actions per customer, for the OrbPack (kept in this browser only)
  // Agreed actions per customer, for the OrbPack: kept by ORBIT with the QBR date (so they're in backups and team files).
  // Older copies kept in this browser are used until they've been moved across.
  const localActions = () => { try { return JSON.parse(localStorage.getItem('orbit.qbrActions') || '{}'); } catch { return {}; } };
  const qbrActions = () => {
    const o = Object.assign({}, localActions());
    Object.entries(S.data?.qbr || {}).forEach(([k, v]) => { if (v && typeof v.actions === 'string') o[k] = v.actions; });
    return o;
  };
  // Once ORBIT can keep them (after a restart), move any agreed actions still in this browser across, then forget the browser copy
  let actionsMoving = false;
  async function moveLocalActions() {
    const local = localActions(), keys = Object.keys(local);
    if (actionsMoving || !keys.length || (S.data?.version?.level || 0) < 10) return;
    actionsMoving = true;
    try {
      for (const k of keys) {
        if (!(S.data.qbr || {})[k]?.actions) { const r = await api('/api/qbr', 'POST', { key: k, actions: local[k] }); if (r.error) throw new Error(r.error); S.data.qbr = r.qbr; }
      }
      localStorage.removeItem('orbit.qbrActions');
    } catch { /* try again on the next refresh */ } finally { actionsMoving = false; }
  }
  const fileSafe = (s) => String(s || '').replace(/[^A-Za-z0-9]+/g, '-').replace(/^-|-$/g, '').toLowerCase();
  function downloadText(text, name, type) {
    const a = document.createElement('a'); a.href = URL.createObjectURL(new Blob([text], { type })); a.download = name;
    document.body.appendChild(a); a.click(); setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 1000);
  }
  // The email to the customer: plain words, the numbers, and what to do (ORBIT never sends it)
  function customerEmail(r, deviceCount) {
    const h = r.health || {}, e = reportEntity(r), c = caseFor(r.customer.name), days = r.staleDays || 7;
    const lines = [`Subject: Snow inventory for ${r.customer.name}`, '', 'Hi,', '',
      `We've been reviewing ${r.customer.name}'s Snow inventory. At the moment ${pctText(h.nowPct)} of your ${num(h.total)} devices have reported in the last ${num(days)} days, so ${num(h.stale)} haven't.`];
    if (e.retired) lines.push('', `${num(e.retired)} of these haven't been seen for over 90 days. They're probably retired or rebuilt, so it would help a lot if they could be removed from Snow.`);
    lines.push('', `I've attached a list of the ${deviceCount ? num(deviceCount) + ' ' : ''}devices that aren't reporting, with when each was last seen. Could your team check they're switched on, connected to the network and have the Snow agent running?`);
    if (c) lines.push('', `We're tracking this under case ${c.number}.`);
    lines.push('', 'Thanks,', greetName() || '');
    return lines.join('\n');
  }
  // % of devices inventoried per reading, with the "too many not inventoried" line. One series, so no legend: the heading names it.
  function healthChart(points, line) {
    if (!points || points.length < 2) return '';
    const w = 600, h = 150, pad = 4, lo = Math.max(0, Math.min(line, ...points.map((p) => p.p)) - 5);
    const x = (i) => pad + (i / (points.length - 1)) * (w - pad * 2), y = (v) => pad + (1 - (v - lo) / (100 - lo)) * (h - pad * 2);
    const pts = points.map((p, i) => `${x(i).toFixed(1)},${y(p.p).toFixed(1)}`).join(' ');
    const step = (w - pad * 2) / Math.max(1, points.length - 1);
    const hits = points.map((p, i) => `<rect class="rp-hit" x="${(x(i) - step / 2).toFixed(1)}" y="0" width="${step.toFixed(1)}" height="${h}"><title>${esc(dayText(p.d))}: ${pctText(p.p)} inventoried</title></rect>`).join('');
    return `<h4>Devices inventoried, ${points.length} readings</h4>
      <div class="rp-chart"><svg viewBox="0 0 ${w} ${h}" preserveAspectRatio="none" role="img" aria-label="Devices inventoried: from ${pctText(points[0].p)} to ${pctText(points[points.length - 1].p)}">
        <line class="rp-line-limit" x1="0" x2="${w}" y1="${y(line).toFixed(1)}" y2="${y(line).toFixed(1)}" vector-effect="non-scaling-stroke"/>
        <polyline class="rp-line" points="${pts}" vector-effect="non-scaling-stroke"/>${hits}</svg>
        <div class="rp-axis"><span>${esc(dayText(points[0].d))}</span><span class="rp-limit-key">Dashed: the ${line}% reporting line</span><span>${esc(dayText(points[points.length - 1].d))}</span></div></div>`;
  }
  // ---- Where they are and where they could be (Rob, 7 Dec 2026): each score now, what's holding it back (worded as what's broken,
  // never how to fix it, so the same list can go to the customer), the points each item is missing, and what the score could be.
  // Technical problems in the same part count once (the part's missing points); "could be" is capped at 100.
  const JR_PART = [['inventory', /not reporting|reporting|inventor|retired|devices not/i], ['connectors', /extender|connector|heartbeat/i], ['agents', /agent version|older agent|agents? (?:are |is )?(?:old|out of date|behind)|version/i], ['data', /duj|scan|import|process|data/i]];
  const jrPartOf = (...txts) => { for (const t of txts) { const hit = JR_PART.find(([, rx]) => rx.test(t || '')); if (hit) return hit[0]; } return null; };
  // Engagement actions read "what's wrong: what to do", or "What's wrong. What to do (how)." Keep only the first half.
  const findingOf = (s, isAction) => {
    s = String(s || ''); const i = s.indexOf(': ');
    if (i >= 10) s = s.slice(0, i);
    else if (isAction) { const ps = s.split(/(?<=\.)\s+(?=[A-Z])/); if (ps.length > 1) s = ps.slice(0, -1).join(' '); }
    return s.replace(/\.$/, '').trim();
  };
  const jrBand = (s) => (s == null ? 'n' : s >= 75 ? 'g' : s >= 50 ? 'a' : 'r');
  const JR_WORD = { r: 'red', a: 'amber', g: 'green', n: 'no score' };
  // One short line per part (also used by the customer page): the first clause, at most about 60 characters
  const shortLine = (s) => { s = String(s || '').split(/(?<=[.;])\s|\s[–—]\s|\s\(/)[0].replace(/[.;]$/, '').trim(); return s.length > 60 ? s.slice(0, 58).replace(/\s+\S*$/, '') + '…' : s; };
  // Engagement's parts shown as 4 themes (display only: scoring is unchanged). A part that isn't in a theme (a new platform's) still shows.
  const ENG_THEMES = [['Using it', ['people', 'self', 'reports']], ['Licence coverage', ['owns', 'licensing']], ['Set-up depth', ['setup']], ['Inventory reporting', ['inventory']]];
  function engThemes(parts) {
    const used = new Set(), out = [];
    ENG_THEMES.forEach(([name, keys]) => {
      const ps = keys.map((k) => parts.find((x) => x.key === k)).filter(Boolean); if (!ps.length) return;
      ps.forEach((x) => used.add(x.key));
      const read = ps.filter((x) => x.got != null), ls = ps.map((x) => shortLine(x.note)).filter(Boolean), two = ls.slice(0, 2).join(' · ');
      out.push({ name, max: ps.reduce((a, x) => a + x.max, 0), got: read.length ? read.reduce((a, x) => a + x.got, 0) : null,
        line: two.length <= 64 ? two : (ls[0] || ''), full: ps.map((x) => `${x.name}: ${x.note || ''}`).join('\n') });
    });
    return out.concat(parts.filter((x) => !used.has(x.key)));
  }
  function journeyFor(name, key) {
    const mk = (now, items, week) => ({ now, week, items: items.sort((a, b) => (b.gain ?? -1) - (a.gain ?? -1)), could: Math.min(100, now + items.reduce((a, x) => a + (x.gain || 0), 0)) });
    const out = {}, t = S.tech?.scores?.[key], e = engFor(name);
    if (t && t.score != null) {
      const parts = t.parts || [], by = new Map(), loose = [];
      (t.issues || []).forEach((i) => {
        const pk = jrPartOf(i.text, i.do), p = parts.find((x) => x.key === pk), miss = p && p.got != null ? Math.round(p.max - p.got) : 0;
        if (miss > 0) { if (!by.has(pk)) by.set(pk, { gain: miss, texts: [] }); by.get(pk).texts.push(findingOf(i.text)); }
        else loose.push({ gain: null, text: findingOf(i.text) });
      });
      out.tech = mk(t.score, [...by.values()].map((x) => ({ gain: x.gain, text: x.texts.join('; ') })).concat(loose), t.week?.change ?? null);
      out.tech.parts = parts; out.tech.held = t.held || '';
    }
    if (e && e.score != null) { out.eng = mk(e.score, (e.actions || []).map((a) => ({ gain: a.points ?? null, text: findingOf(a.text, true) })), e.week?.change ?? null); out.eng.parts = e.parts || []; }
    return out;
  }
  // The bar: red / amber / green zones, the score filled in, then one striped segment per item up to "could be"
  function jrTrack(j) {
    let at = j.now;
    const segs = j.items.filter((x) => x.gain).map((x) => { const w = Math.max(0, Math.min(x.gain, 100 - at)), s = w ? `<span class="jr-seg" style="left:${at}%;width:${w}%" title="+${x.gain}"></span>` : ''; at += w; return s; }).join('');
    return `<div class="jr-track"><span class="jr-z r" style="width:50%"></span><span class="jr-z a" style="width:25%"></span><span class="jr-z g" style="width:25%"></span><span class="jr-fill ${jrBand(j.now)}" style="width:${j.now}%"></span>${segs}</div>
      <div class="jr-ticks"><span style="left:0;transform:none">0</span><span style="left:50%">50 amber</span><span style="left:75%">75 green</span><span style="left:100%;transform:translateX(-100%)">100</span></div>`;
  }
  const jrHold = (j) => (j.items.length ? `<div class="jr-hold">${j.items.map((x) => `<div><em>${x.gain ? '+' + x.gain : '•'}</em><span>${esc(x.text)}</span></div>`).join('')}</div>` : '<p class="jr-none">Nothing holding it back: every point ORBIT can see is earned.</p>');
  function journeyHtml(name, key) {
    const j = journeyFor(name, key);
    const card = (k, x) => (x ? `<div class="jr-card"><span class="jr-kind ${k}">${k === 't' ? 'Technical health' : 'Engagement'}</span>
        <div class="jr-head"><div><small>Now</small><b class="c-${jrBand(x.now)}">${x.now}</b>${x.week ? ` ${mvHtml(x.week, ' this week')}` : ''}</div><div class="jr-to"><small>Could be</small><b class="c-${jrBand(x.could)}">${x.could}</b></div></div>
        ${jrTrack(x)}<div class="jr-hl">What's holding it back</div>${jrHold(x)}${x.held ? `<p class="jr-none">${esc(x.held)}.</p>` : ''}</div>`
      : `<div class="jr-card"><span class="jr-kind ${k}">${k === 't' ? 'Technical health' : 'Engagement'}</span><p class="jr-none">No ${k === 't' ? 'technical health' : 'engagement'} score yet.</p></div>`);
    return `<div class="jr-two">${card('t', j.tech)}${card('e', j.eng)}</div>`;
  }
  function reportHtml(r) {
    if (r.error && !r.rows && !r.customer) return `<p class="err small">${esc(r.error)}</p>`;
    const limit = reportLine(r);
    const flaggedText = (f, n) => (n ? `${num(f)} of ${num(n)}` : '–');
    if (r.rows) {
      const rows = r.rows.slice().sort((a, b) => (a.nowPct ?? 101) - (b.nowPct ?? 101) || a.name.localeCompare(b.name));
      if (!rows.length) return '<div class="empty"><h3>No customers yet</h3><p>Add Dedicated sites or Atlas customers in Connections.</p></div>';
      const low = rows.filter((x) => x.nowPct !== null && x.nowPct !== undefined && x.nowPct < limit).length;
      const raised = rows.reduce((n, x) => n + (x.raised || 0), 0);
      return `<div class="stat-grid">
          <div class="stat"><b>${num(rows.length)}</b><span>Customers</span></div>
          <div class="stat"><b>${num(low)}</b><span>under ${reportLine(r)}% inventoried now</span></div>
          <div class="stat"><b>${r.ticketError ? '–' : num(raised)}</b><span>Tickets raised, ${esc((RP_WORDS[r.period] || '').toLowerCase())}</span></div>
        </div>
        ${r.ticketError ? `<p class="muted small">${esc(r.ticketError)}</p>` : ''}
        <div class="rp-scroll"><table class="rp-table"><thead><tr><th>Customer</th><th>Where</th><th class="n" title="Technical health, 0–100: inventory health, data processing, agent versions, Extenders and connectors">Score</th><th class="n">Devices</th><th class="n">Inventoried now</th><th class="n">Average</th><th class="n">Lowest</th><th class="n" title="Daily readings (weekly beyond 3 months) with under ${reportLine(r)}% inventoried">Readings below the line</th><th class="n">Tickets raised</th><th class="n">Open now</th></tr></thead>
        <tbody>${rows.map((x) => `<tr class="${x.nowPct !== null && x.nowPct !== undefined && x.nowPct <= limit ? 'bad' : ''}"><td><button class="link-inline" data-rp-key="${esc(x.key)}">${esc(x.name)}</button>${caseFor(x.name) ? ' <span class="case-mini" title="Case raised">✓ case</span>' : ''}</td><td>${esc(x.source)}</td><td class="n">${(() => { const s = healthScore(entityFor(x.key, x.name, x.nowPct, x.avgPct)); return `<span class="score-mini ${scoreCls(s)}">${s === null ? '–' : s}</span>`; })()}</td><td class="n">${orDash(x.total)}</td><td class="n">${pctText(x.nowPct)}</td><td class="n">${pctText(x.avgPct)}</td><td class="n">${pctText(x.lowPct)}</td><td class="n">${flaggedText(x.flagged, x.readings)}</td><td class="n">${orDash(x.raised)}</td><td class="n">${orDash(x.open)}</td></tr>`).join('')}</tbody></table></div>
        <p class="muted small">Worst first. ${staleText(r)} Averages come from ORBIT's own daily readings, so they start from when ORBIT began keeping them. Tickets are matched to customers by ServiceNow account name. Click a customer for their report.</p>`;
    }
    const h = r.health || {}, t = r.tickets || {}, change = t.raised != null && t.previous != null ? t.raised - t.previous : null;
    const since = h.since && h.since > r.from ? `<p class="muted small">ORBIT has readings for this customer from ${esc(dayText(h.since))}, so earlier days aren't included.</p>` : '';
    const ent = reportEntity(r), score = healthScore(ent), qd = (S.data?.qbr || {})[r.customer.key];
    const lu = ent.tenant ? licenceUse(ent.tenant) : null, retired = ent.retired;
    return `${r.error ? `<p class="err small">${esc(r.error)}</p>` : ''}
      <div class="rp-actions">
        <button class="chip-btn" data-rp-devices title="The devices that haven't inventoried, with when each was last seen, as a CSV to send the customer">Devices not reporting (CSV)</button>
        <button class="chip-btn" data-rp-email title="Copy an email to the customer about their inventory, ready to paste">Copy email</button>
        <button class="chip-btn rp-qbr-btn" data-rp-qbr title="The last 3 months as a OrbPack PDF: summary, health score, licences, cases by theme and agreed actions">OrbPack (PDF)</button>
        <label class="rp-qbr-date" title="ORBIT reminds you two weeks before">Next QBR <input type="date" id="rpQbrDate" value="${esc(qd?.date || '')}"></label>
      </div>
      ${contactsLine(r.customer.name)}
      ${(() => { const mu = mutedFor(r.customer.name);
        if (mu?.reason === 'contacted') return `<div class="ct-evidence"><b>Contacted, no response</b><span>${esc(contactedText(mu))} Hidden from the daily feed until they're back at ${reportLine(S.data?.snow)}% reporting; the score below is unchanged.</span></div>`;
        if (mu) return `<p class="small"><span class="muted-chip">${esc(mutedText(mu))}</span></p>`;
        return `<p class="small muted">Reached out and no reply? <button class="link-inline" data-ct-mark="${esc(r.customer.name)}">Mark them as contacted in the customer view</button></p>`; })()}
      ${ent.tenant?.lapsed ? lapsedAsk(ent.tenant) : ''}
      ${nextActionsHtml(r.customer.name, ent)}
      ${journeyHtml(r.customer.name, r.customer.key)}
      <h4>Technical details</h4>
      <div id="rpTech" data-key="${esc(r.customer.key)}"><div class="skel"></div></div>
      <h4>Renewals</h4>
      ${renewalsHtml(r.customer.name, ent.tenant, String(r.customer.key).startsWith('atlas:'))}
      <h4>Inventory history</h4>
      ${retired ? `<p class="small muted">${num(retired)} of the devices not inventoried haven't been seen for 90+ days: probably retired, worth asking the customer to remove them.</p>` : ''}
      ${lu ? `<p class="small lic-use ${lu.state}">${esc(licenceUseText(lu))}</p>${lu.saas ? `<p class="small muted">${esc(saasUseText(lu))}</p>` : ''}` : ''}
      <div class="stat-grid">
        <div class="stat ${h.nowPct !== null && h.nowPct !== undefined && h.nowPct < limit ? 'bad' : ''}"><b>${pctText(h.nowPct)}</b><span>Inventoried now${typeof h.total === 'number' ? ` · ${num(h.stale)} of ${num(h.total)} not` : ''}</span></div>
        <div class="stat"><b>${pctText(h.avgPct)}</b><span>Average over the period</span></div>
        <div class="stat"><b>${pctText(h.lowPct)}</b><span>Lowest${h.lowDate ? ', ' + esc(dayText(h.lowDate)) : ''}</span></div>
        <div class="stat"><b>${flaggedText(h.flagged, h.readings)}</b><span>Readings under ${reportLine(r)}% inventoried</span></div>
      </div>
      ${healthChart(h.points, limit)}
      ${h.readings ? since : '<p class="muted small">No readings yet. ORBIT keeps one a day from each check, so this fills in over time.</p>'}
      ${(t.themes || []).length ? `<h4>What the cases were about</h4><div class="bars">${t.themes.map((x) => `<div class="bar-row"><span title="${esc(x.name)}">${esc(x.name)}</span><i style="width:${Math.round(x.count / Math.max(1, ...t.themes.map((y) => y.count)) * 100)}%"></i><b>${num(x.count)}</b></div>`).join('')}</div>` : ''}
      <h4>Agreed actions <span class="muted small">(for the OrbPack · kept on this PC)</span></h4>
      <textarea id="rpActions" class="rp-actions-text" rows="3" maxlength="2000" placeholder="e.g. Customer to remove 312 retired devices by end of January">${esc(qbrActions()[r.customer.key] || '')}</textarea>
      <h4>Tickets${t.account ? ` · account or company starting “${esc(t.account)}”` : ''}</h4>
      ${t.error ? `<p class="muted small">${esc(t.error)}</p>` : `<div class="stat-grid">
        <div class="stat"><b>${orDash(t.raised)}</b><span>Raised (opened) in the period${change === null ? '' : ` <em class="qs-change">${change >= 0 ? '+' : ''}${change} vs the period before</em>`}</span></div>
        <div class="stat"><b>${orDash(t.raisedOpen)}</b><span>Of those, still open</span></div>
        <div class="stat"><b>${orDash(t.closed)}</b><span>Closed in the period, including cases raised earlier</span></div>
        <div class="stat"><b>${orDash(t.open)}</b><span>Open now, of any age</span></div>
        <div class="stat"><b>${orDash(t.high)}</b><span>P1–P2 raised</span></div>
        <div class="stat"><b>${hoursText(t.avgCloseHours)}</b><span>Average close time</span></div>
      </div>
      <p class="small rp-how">Counted from ServiceNow's <code>${esc(t.table || 'case')}</code> table: every case whose account or company name starts with “${esc(t.account || '')}”, opened in the last ${num(t.days || r.days)} days, whoever it's assigned to. ORBIT sees what your own ServiceNow sign-in can see.
        ${t.listUrl ? `<a href="${esc(safeUrl(t.listUrl))}" target="_blank" rel="noopener">Open this list in ServiceNow</a>` : ''}</p>
      ${(t.list || []).length ? `<div class="rp-scroll"><table class="rp-table"><thead><tr><th>Case</th><th>Opened</th><th>Title</th><th>Priority</th><th>State</th></tr></thead><tbody>${t.list.map((c) => `<tr><td>${c.link ? `<a href="${esc(safeUrl(c.link))}" target="_blank" rel="noopener">${esc(c.number)}</a>` : esc(c.number)}</td><td>${esc(dayText(c.opened))}</td><td>${esc(c.title)}</td><td>${esc(c.priority)}</td><td>${esc(c.state)}</td></tr>`).join('')}</tbody></table></div>` : '<p class="muted small">No tickets raised in this period.</p>'}`}`;
  }
  // CSV: what's on screen, as plain rows (opens in Excel). Cells that could be read as formulas are made safe.
  function reportCsv(r) {
    const cell = (v) => { let s = v === null || v === undefined ? '' : String(v); if (/^[=+\-@\t\r]/.test(s)) s = "'" + s; return /[",\r\n]/.test(s) ? '"' + s.replace(/"/g, '""') + '"' : s; };
    const line = (a) => a.map(cell).join(',');
    const out = [line(['Customer report', r.customer ? r.customer.name : 'All customers']), line(['Period', `${RP_WORDS[r.period]} (${r.from} to ${r.to})`]), ''];
    if (r.rows) {
      out.push(line(['Customer', 'Where', 'Devices', 'Not inventoried', 'Inventoried now %', 'Average %', 'Lowest %', `Readings under ${reportLine(r)}% inventoried`, 'Readings', 'Tickets raised', 'Open now']));
      r.rows.forEach((x) => out.push(line([x.name, x.source, x.total, x.stale, x.nowPct, x.avgPct, x.lowPct, x.flagged, x.readings, x.raised, x.open])));
    } else {
      const h = r.health || {}, t = r.tickets || {};
      out.push(line(['Inventory health']), line(['Devices', h.total]), line(['Not inventoried', h.stale]), line(['Inventoried now %', h.nowPct]), line(['Average %', h.avgPct]),
        line(['Lowest %', h.lowPct, h.lowDate]), line([`Readings under ${reportLine(r)}% inventoried`, h.flagged, `of ${h.readings || 0}`]), '');
      out.push(line(['Date', 'Inventoried %'])); (h.points || []).forEach((p) => out.push(line([p.d, p.p]))); out.push('');
      if (t.error) out.push(line(['Tickets', t.error]));
      else {
        out.push(line(['Tickets']), line(['Raised (opened) in the period', t.raised]), line(['Of those, still open', t.raisedOpen]), line(['Raised in the period before', t.previous]), line(['Closed in the period (any opened date)', t.closed]), line(['Open now (any age)', t.open]), line(['P1-P2 raised', t.high]), line(['Average close time (hours)', t.avgCloseHours]), '');
        out.push(line(['Case', 'Opened', 'Title', 'Priority', 'State'])); (t.list || []).forEach((c) => out.push(line([c.number, c.opened, c.title, c.priority, c.state])));
      }
    }
    return '﻿' + out.join('\r\n');
  }
  $('rpCsv').addEventListener('click', () => {
    const r = S.rpData; if (!r || r.error) return;
    const name = (r.customer ? r.customer.name : 'all-customers').replace(/[^A-Za-z0-9]+/g, '-').replace(/^-|-$/g, '').toLowerCase();
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob([reportCsv(r)], { type: 'text/csv;charset=utf-8' }));
    a.download = `orbit-report-${name}-${r.period}-${r.to}.csv`; document.body.appendChild(a); a.click();
    setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 1000);
  });
  // ---- The PDF: a designed A4 document (ORBIT colours, header band, cards, chart, tables), made into a PDF by ORBIT with Edge.
  // Self-contained: inline styles and SVG only, no scripts or links, and a policy that blocks loading anything.
  const PDF_LOGO = `<svg viewBox="0 0 200 200" width="46" height="46" aria-hidden="true"><defs><linearGradient id="pO" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#FFD1F0"/><stop offset=".5" stop-color="#ffffff"/><stop offset="1" stop-color="#E4D6FF"/></linearGradient></defs>
    <g transform="rotate(-24 100 100)"><path d="M10 100A90 24 0 0 1 190 100" fill="none" stroke="#fff" stroke-opacity=".45" stroke-width="3"/></g>
    <circle cx="100" cy="100" r="54" fill="none" stroke="url(#pO)" stroke-width="23"/>
    <g transform="rotate(-24 100 100)"><path d="M190 100A90 24 0 0 1 10 100" fill="none" stroke="#fff" stroke-width="5" stroke-linecap="round"/><circle cx="178" cy="112" r="9" fill="#fff"/></g></svg>`;
  function pdfStatus(notPct, line) {
    if (notPct === null || notPct === undefined) return { cls: 'na', word: 'No data yet', icon: '•' };
    if (notPct > line) return { cls: 'bad', word: 'Needs attention', icon: '!' };
    if (notPct >= 10) return { cls: 'warn', word: 'Worth watching', icon: '~' };
    return { cls: 'good', word: 'Healthy', icon: '✓' };
  }
  // A ring showing % inventoried, coloured by status
  function pdfRing(pct, cls) {
    const r = 34, c = 2 * Math.PI * r, v = Math.max(0, Math.min(100, pct || 0));
    return `<svg class="ring ${cls}" viewBox="0 0 90 90" width="92" height="92" role="img" aria-label="${pctText(pct)} inventoried"><circle cx="45" cy="45" r="${r}" class="ring-bg"/>
      <circle cx="45" cy="45" r="${r}" class="ring-fg" stroke-dasharray="${(c * v / 100).toFixed(1)} ${c.toFixed(1)}" transform="rotate(-90 45 45)"/>
      <text x="45" y="50" text-anchor="middle">${esc(pctText(pct))}</text></svg>`;
  }
  // % inventoried per reading: one series (area + line), the "too many not inventoried" line dashed and labelled, latest value labelled
  function pdfChart(points, line) {
    if (!points || points.length < 2) return '<p class="muted">The chart appears once ORBIT has two or more readings for this customer.</p>';
    const w = 720, h = 210, l = 40, rt = 64, t = 14, b = 30, lo = Math.max(0, Math.floor((Math.min(line, ...points.map((p) => p.p)) - 5) / 10) * 10);
    const x = (i) => l + (i / (points.length - 1)) * (w - l - rt), y = (v) => t + (1 - (v - lo) / (100 - lo)) * (h - t - b);
    const pts = points.map((p, i) => `${x(i).toFixed(1)},${y(p.p).toFixed(1)}`).join(' ');
    const ticks = [lo, Math.round((lo + 100) / 2), 100];
    const last = points[points.length - 1];
    const dates = [0, Math.floor((points.length - 1) / 2), points.length - 1];
    return `<svg class="chart" viewBox="0 0 ${w} ${h}" role="img" aria-label="Devices inventoried from ${pctText(points[0].p)} to ${pctText(last.p)}">
      <defs><linearGradient id="pArea" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#B8218E" stop-opacity=".28"/><stop offset="1" stop-color="#7A3FF1" stop-opacity=".02"/></linearGradient>
        <linearGradient id="pLine" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="#7A3FF1"/><stop offset="1" stop-color="#C2188B"/></linearGradient></defs>
      ${ticks.map((v) => `<line class="grid" x1="${l}" x2="${w - rt}" y1="${y(v).toFixed(1)}" y2="${y(v).toFixed(1)}"/><text class="axis" x="${l - 8}" y="${(y(v) + 4).toFixed(1)}" text-anchor="end">${v}%</text>`).join('')}
      <polygon points="${x(0).toFixed(1)},${y(lo).toFixed(1)} ${pts} ${x(points.length - 1).toFixed(1)},${y(lo).toFixed(1)}" fill="url(#pArea)"/>
      <line class="limit" x1="${l}" x2="${w - rt}" y1="${y(line).toFixed(1)}" y2="${y(line).toFixed(1)}"/>
      <text class="limit-t" x="${l + 6}" y="${(y(line) - 5).toFixed(1)}">Flag line: ${line}% reporting</text>
      <polyline points="${pts}" fill="none" stroke="url(#pLine)" stroke-width="2.5" stroke-linejoin="round" stroke-linecap="round"/>
      <circle cx="${x(points.length - 1).toFixed(1)}" cy="${y(last.p).toFixed(1)}" r="4.5" class="dot"/>
      <text class="last" x="${(x(points.length - 1) + 8).toFixed(1)}" y="${(y(last.p) - 8).toFixed(1)}">${esc(pctText(last.p))}</text>
      ${dates.map((i, n) => `<text class="axis" x="${x(i).toFixed(1)}" y="${h - 8}" text-anchor="${n === 0 ? 'start' : n === 2 ? 'end' : 'middle'}">${esc(dayText(points[i].d))}</text>`).join('')}
    </svg>`;
  }
  const PDF_CSS = `
    @page { size: A4; margin: 12mm 0 12mm; } @page :first { margin-top: 0; }
    * { box-sizing: border-box; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
    body { margin: 0; font: 10.5pt/1.45 "Segoe UI", Arial, sans-serif; color: #1E1832; background: #fff; }
    .hero { background: linear-gradient(120deg, #2A0E4A 0%, #7A1D7E 45%, #C2188B 80%, #F06BC8 100%); color: #fff; padding: 26px 34px 30px; position: relative; overflow: hidden; }
    .hero::after { content: ""; position: absolute; right: -60px; top: -70px; width: 260px; height: 260px; border-radius: 50%; border: 2px solid rgba(255,255,255,.18); }
    .hero::before { content: ""; position: absolute; right: 40px; bottom: -120px; width: 300px; height: 300px; border-radius: 50%; background: radial-gradient(circle, rgba(255,255,255,.14), transparent 70%); }
    .brand { display: flex; align-items: center; gap: 10px; font-weight: 700; letter-spacing: .32em; font-size: 10pt; opacity: .95; }
    .kicker { margin: 18px 0 2px; font-size: 9.5pt; text-transform: uppercase; letter-spacing: .14em; opacity: .85; }
    h1 { margin: 0; font-size: 24pt; line-height: 1.15; font-weight: 700; }
    .meta { margin-top: 8px; display: flex; flex-wrap: wrap; gap: 6px; }
    .chip { background: rgba(255,255,255,.16); border: 1px solid rgba(255,255,255,.28); border-radius: 999px; padding: 3px 11px; font-size: 8.5pt; }
    main { padding: 22px 34px 60px; }
    .banner { display: flex; align-items: center; gap: 14px; border-radius: 14px; padding: 13px 16px; margin-bottom: 18px; border: 1px solid; }
    .banner .ic { width: 30px; height: 30px; border-radius: 50%; display: grid; place-items: center; color: #fff; font-weight: 800; font-size: 13pt; flex: none; }
    .banner b { font-size: 12pt; } .banner span { color: #4A4560; }
    .good.banner { background: #EAF8F2; border-color: #A9E2CB; } .good .ic { background: #13795B; }
    .warn.banner { background: #FFF5E6; border-color: #F3D19A; } .warn .ic { background: #B26A00; }
    .bad.banner { background: #FDECEF; border-color: #F2AEB9; } .bad .ic { background: #C62F45; }
    .na.banner { background: #F4F2F8; border-color: #E2DDEB; } .na .ic { background: #8A84A0; }
    h2 { font-size: 11pt; text-transform: uppercase; letter-spacing: .1em; color: #7A1D7E; margin: 22px 0 10px; display: flex; align-items: center; gap: 8px; }
    h2::before { content: ""; width: 4px; height: 14px; border-radius: 2px; background: linear-gradient(#F06BC8, #7A3FF1); }
    .cards { display: grid; grid-template-columns: repeat(4, 1fr); gap: 10px; }
    .cards.three { grid-template-columns: repeat(3, 1fr); }
    .summary { border-radius: 14px; padding: 12px 16px; background: linear-gradient(135deg, #F7F1FD, #FDF1F8); border: 1px solid #EBDDF5; break-inside: avoid; }
    .summary p { margin: 0 0 6px; } .summary p:last-child { margin: 0; }
    .score-good { color: #13795B; } .score-warn { color: #B26A00; } .score-bad { color: #C62F45; } .score-na { color: #8A84A0; }
    .tbar { display: grid; grid-template-columns: 180px 1fr 40px; gap: 10px; align-items: center; padding: 4px 0; }
    .tbar i { display: block; height: 8px; border-radius: 4px; background: #EEE9F5; overflow: hidden; } .tbar i b { display: block; height: 100%; border-radius: 4px; background: linear-gradient(90deg, #7A3FF1, #C2188B); }
    .tbar em { font-style: normal; text-align: right; font-weight: 600; }
    .actions { min-height: 60px; white-space: normal; }
    .card { border: 1px solid #E8E3F1; border-radius: 14px; padding: 12px 13px; background: linear-gradient(180deg, #FFFFFF, #FAF8FD); break-inside: avoid; }
    .card .v { font-size: 19pt; font-weight: 700; color: #1E1832; line-height: 1.1; }
    .card .l { font-size: 8.5pt; color: #6B6680; margin-top: 3px; }
    .card .d { display: inline-block; margin-top: 6px; font-size: 8pt; font-weight: 600; padding: 2px 8px; border-radius: 999px; background: #F2EDFA; color: #5B3BA8; }
    .card.hl { display: flex; align-items: center; gap: 12px; grid-column: span 1; }
    .ring-bg { fill: none; stroke: #EEE9F5; stroke-width: 10; } .ring-fg { fill: none; stroke-width: 10; stroke-linecap: round; }
    .ring text { font-size: 15px; font-weight: 700; fill: #1E1832; }
    .ring.good .ring-fg { stroke: #13795B; } .ring.warn .ring-fg { stroke: #D98200; } .ring.bad .ring-fg { stroke: #C62F45; } .ring.na .ring-fg { stroke: #8A84A0; }
    .panel { border: 1px solid #E8E3F1; border-radius: 14px; padding: 14px 16px; break-inside: avoid; }
    .chart { width: 100%; height: auto; display: block; }
    .chart .grid { stroke: #EEEAF4; stroke-width: 1; } .chart .axis { font-size: 10px; fill: #8A84A0; }
    .chart .limit { stroke: #C62F45; stroke-width: 1.2; stroke-dasharray: 5 4; } .chart .limit-t { font-size: 10px; fill: #C62F45; font-weight: 600; }
    .chart .dot { fill: #C2188B; stroke: #fff; stroke-width: 2; } .chart .last { font-size: 11px; font-weight: 700; fill: #1E1832; }
    .two { display: grid; grid-template-columns: 1.25fr 1fr; gap: 12px; }
    table { width: 100%; border-collapse: separate; border-spacing: 0; font-size: 9pt; }
    thead th { background: linear-gradient(90deg, #2A0E4A, #7A1D7E); color: #fff; text-align: left; font-weight: 600; padding: 7px 9px; }
    thead th:first-child { border-top-left-radius: 10px; } thead th:last-child { border-top-right-radius: 10px; }
    tbody td { padding: 6px 9px; border-bottom: 1px solid #EFEBF5; vertical-align: middle; }
    tbody tr:nth-child(even) td { background: #FAF8FD; }
    tr { break-inside: avoid; }
    .n { text-align: right; white-space: nowrap; font-variant-numeric: tabular-nums; }
    .pill { display: inline-block; padding: 1px 8px; border-radius: 999px; font-size: 8pt; font-weight: 600; white-space: nowrap; }
    .pill.good { background: #E3F6EE; color: #0E6B4F; } .pill.warn { background: #FFF0D9; color: #8F5600; } .pill.bad { background: #FDE3E8; color: #A6253A; } .pill.na { background: #F0EEF5; color: #6B6680; }
    .bar { display: flex; align-items: center; gap: 7px; justify-content: flex-end; }
    .bar i { display: block; width: 70px; height: 7px; border-radius: 4px; background: #EEE9F5; overflow: hidden; }
    .bar i b { display: block; height: 100%; border-radius: 4px; }
    .bar.good i b { background: #13795B; } .bar.warn i b { background: #D98200; } .bar.bad i b { background: #C62F45; } .bar.na i b { background: #8A84A0; }
    .lic { display: flex; justify-content: space-between; gap: 10px; padding: 7px 0; border-bottom: 1px solid #EFEBF5; } .lic:last-child { border-bottom: 0; }
    .lic .nm { font-weight: 600; } .lic .sub { color: #6B6680; font-size: 8.5pt; }
    .attn { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 8px; }
    .attn div { border-radius: 12px; padding: 9px 11px; background: #FDECEF; border: 1px solid #F2AEB9; break-inside: avoid; }
    .attn b { display: block; font-size: 9.5pt; } .attn span { color: #A6253A; font-weight: 700; font-size: 13pt; }
    .muted { color: #6B6680; } .small { font-size: 8.5pt; }
    .note { margin-top: 18px; padding: 10px 13px; border-radius: 12px; background: #F6F3FB; color: #5B566E; font-size: 8.3pt; break-inside: avoid; }
    footer { margin: 18px 34px 0; padding: 10px 0 0; break-inside: avoid; display: flex; align-items: center; justify-content: space-between; font-size: 7.8pt; color: #8A84A0; border-top: 3px solid; border-image: linear-gradient(90deg, #7A3FF1, #C2188B, #F06BC8) 1; }
    main { padding-bottom: 0; }`;
  // The OrbPack's extra sections: a written summary (fixed sentences filled in with the figures, no AI), the health score,
  // licence use, retired devices, what the cases were about, Snow Atlas setting changes, and the agreed actions you typed
  function qbrSections(r) {
    const h = r.health || {}, t = r.tickets || {}, e = reportEntity(r), score = healthScore(e), u = e.tenant ? licenceUse(e.tenant) : null;
    const c = caseFor(r.customer.name), qd = (S.data?.qbr || {})[r.customer.key], name = r.customer.name;
    const next = r.licence ? nextLicence(r.licence) : null, change = t.raised != null && t.previous != null ? t.raised - t.previous : null;
    const s = [];
    if (h.nowPct !== null && h.nowPct !== undefined) s.push(`${name}'s devices were ${pctText(h.nowPct)} inventoried at the end of the quarter${h.avgPct !== null && h.avgPct !== undefined ? `, against an average of ${pctText(h.avgPct)} over the period` : ''}${h.lowDate ? ` (lowest ${pctText(h.lowPct)} on ${dayText(h.lowDate)})` : ''}.`);
    if (e.retired) s.push(`${num(e.retired)} devices haven't been seen for over 90 days and are probably retired; removing them would give a truer picture.`);
    if (!t.error && t.raised != null) s.push(`${num(t.raised)} case${t.raised === 1 ? ' was' : 's were'} raised${change === null ? '' : change === 0 ? ', the same as the quarter before' : `, ${Math.abs(change)} ${change > 0 ? 'more' : 'fewer'} than the quarter before`}; ${num(t.closed)} closed in the quarter and ${num(t.open)} ${t.open === 1 ? 'is' : 'are'} open now${t.avgCloseHours != null ? `, with an average close time of ${hoursText(t.avgCloseHours)}` : ''}.`);
    if (c) s.push(`Inventory is being followed up under case ${c.number}.`);
    const mu = mutedFor(name); if (mu?.reason === 'contacted') s.push(`We contacted ${name} about their inventory on ${new Date(mu.contactedOn + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric' })}${mu.caseNumber ? ` (case ${mu.caseNumber})` : ''} and didn't receive a response.${mu.note ? ' ' + mu.note + (/[.!?]$/.test(mu.note) ? '' : '.') : ''}`);
    if (u) s.push(`Snow Atlas counts ${num(u.devices)} devices against their ${num(u.qty)} computer licences: ${u.pct}% used${u.state === 'over' ? `, ${num(u.over)} more than licensed${u.stale ? `. ${num(u.stale)} of their devices haven't been scanned for ${S.data?.atlas?.staleDays || 7}+ days; retiring the ones that are gone would bring this down${afterText(u)}` : ''}` : u.state === 'under' ? ', leaving a lot of licences unused' : ''}.`);
    if (next) s.push(`Their next Snow Atlas licence renewal is on ${ymdText(next)}${daysTo(next) >= 0 ? `, in ${num(daysTo(next))} days` : ''}.`);
    if (qd?.date) s.push(`Next QBR: ${dayText(qd.date)}.`);
    const summary = `<h2>Summary</h2><div class="summary">${s.map((x) => `<p>${esc(x)}</p>`).join('')}</div>`;
    const cards = `<div class="cards three" style="margin-top:10px">
        <div class="card"><div class="v score-${scoreCls(score)}">${score === null ? '–' : score}<span class="muted" style="font-size:11pt"> / 100</span></div><div class="l">Technical health</div></div>
        <div class="card"><div class="v">${u ? u.pct + '%' : '–'}</div><div class="l">${u ? `Of ${num(u.qty)} computer licences: ${num(u.devices)} devices counted by Snow Atlas${u.state === 'over' ? ` (${num(u.over)} over${u.after != null ? `; about ${u.after}% after retiring stale devices` : ''})` : ''}` : 'Licence use (Snow Atlas only)'}</div></div>
        <div class="card"><div class="v">${e.retired == null ? '–' : num(e.retired)}</div><div class="l">Devices not seen for 90+ days (probably retired)</div></div>
      </div>`;
    const themes = (t.themes || []).length ? `<h2>What the cases were about</h2><div class="panel">${t.themes.map((x) => `<div class="tbar"><span>${esc(x.name)}</span><i><b style="width:${Math.round(x.count / Math.max(1, ...t.themes.map((y) => y.count)) * 100)}%"></b></i><em>${num(x.count)}</em></div>`).join('')}</div>` : '';
    const audit = e.tenant?.audit && !e.tenant.audit.error && (e.tenant.audit.recent || []).length
      ? `<h2>Snow Atlas setting changes (last 7 days)</h2><div class="panel">${e.tenant.audit.recent.map((x) => `<div class="lic"><div><div class="nm">${esc(x.type)}</div><div class="sub">${esc(x.what || '')}</div></div><div class="sub">${esc(new Date(x.when).toLocaleDateString(undefined, { day: 'numeric', month: 'short' }))}${x.important ? ' · <span class="pill warn">worth checking</span>' : ''}</div></div>`).join('')}</div>` : '';
    const acts = (qbrActions()[r.customer.key] || '').trim();
    const ag = S.agentCache[r.customer.key], nt = notesFor(name);
    const agents = ag && !ag.error ? `<h2>Snow agent versions</h2><div class="panel"><p class="small" style="margin:0 0 8px">${ag.outdated ? `${num(ag.outdated)} of ${num(ag.checked)} devices checked are on older agents (not one of the two newest versions). ` : `All ${num(ag.checked)} devices checked are on the two newest agent versions. `}Newest seen: ${esc(ag.latest)}.</p>${ag.versions.map((v) => `<div class="tbar"><span>${esc(v.version)}${v.outdated ? ' · older' : ''}</span><i><b style="width:${Math.round(v.count / Math.max(1, ...ag.versions.map((y) => y.count)) * 100)}%;${v.outdated ? 'background:#D98200' : ''}"></b></i><em>${num(v.count)}</em></div>`).join('')}</div>` : '';
    const contacts = nt && (nt.contact || nt.accountManager || nt.renewalOwner || nt.notes) ? `<h2>Contacts and notes</h2><div class="panel">${[['Customer contact', nt.contact], ['Account manager', nt.accountManager], ['Renewal owner', nt.renewalOwner]].filter((x) => x[1]).map((x) => `<div class="lic"><div class="sub">${x[0]}</div><div class="nm">${esc(x[1])}</div></div>`).join('')}${nt.notes ? `<p class="small" style="margin:8px 0 0">${esc(nt.notes).replace(/\n/g, '<br>')}</p>` : ''}</div>` : '';
    const tail = `${themes}${audit}${agents}${contacts}<h2>Agreed actions</h2><div class="panel actions">${acts ? esc(acts).replace(/\n/g, '<br>') : '<span class="muted">To be agreed at the QBR.</span>'}</div>`;
    return { summary, cards, tail };
  }
  function reportDocument(r, opts = {}) {
    const line = 100 - reportLine(r), made = new Date().toLocaleString(undefined, { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });
    const who = r.customer ? r.customer.name : 'All customers';
    const chips = [r.customer ? r.customer.source : `${num((r.rows || []).length)} customers`, `${RP_WORDS[r.period]}`, `${dayText(r.from)} – ${dayText(r.to)}`, `Generated ${made}`].map((x) => `<span class="chip">${esc(x)}</span>`).join('');
    const notOf = (x) => (x.nowPct === null || x.nowPct === undefined ? null : Math.round((100 - x.nowPct) * 10) / 10);
    let body = '';
    if (r.rows) {
      const rows = r.rows.slice().sort((a, b) => (a.nowPct ?? 101) - (b.nowPct ?? 101) || a.name.localeCompare(b.name));
      const known = rows.filter((x) => typeof x.total === 'number' && typeof x.stale === 'number');
      const dev = known.reduce((n, x) => n + x.total, 0), inv = known.reduce((n, x) => n + x.total - x.stale, 0);
      const overall = dev ? Math.floor(inv * 1000 / dev) / 10 : null;
      const bad = rows.filter((x) => pdfStatus(notOf(x), line).cls === 'bad'), watch = rows.filter((x) => pdfStatus(notOf(x), line).cls === 'warn');
      const raised = r.ticketError ? null : rows.reduce((n, x) => n + (x.raised || 0), 0);
      const st = bad.length ? { cls: 'bad', word: `${bad.length} customer${bad.length === 1 ? ' needs' : 's need'} attention`, icon: '!' } : watch.length ? { cls: 'warn', word: `${watch.length} worth watching`, icon: '~' } : { cls: 'good', word: 'All customers healthy', icon: '✓' };
      body = `<div class="banner ${st.cls}"><div class="ic">${st.icon}</div><div><b>${esc(st.word)}</b><br><span>${num(dev)} devices across ${num(rows.length)} customers, ${pctText(overall)} inventoried.</span></div></div>
        <div class="cards">
          <div class="card hl">${pdfRing(overall, pdfStatus(overall === null ? null : 100 - overall, line).cls)}<div><div class="l">Inventoried now, all devices</div></div></div>
          <div class="card"><div class="v">${num(rows.length)}</div><div class="l">Customers</div></div>
          <div class="card"><div class="v" style="color:#C62F45">${num(bad.length)}</div><div class="l">${line}%+ not inventoried</div><span class="d">${num(watch.length)} worth watching</span></div>
          <div class="card"><div class="v">${raised === null ? '–' : num(raised)}</div><div class="l">Tickets raised</div></div>
        </div>
        ${bad.length ? `<h2>Needs attention</h2><div class="attn">${bad.slice(0, 12).map((x) => `<div><b>${esc(x.name)}</b><span>${pctText(notOf(x))}</span> <em class="small muted">not inventoried</em></div>`).join('')}</div>` : ''}
        <h2>Every customer</h2>
        <table><thead><tr><th>Customer</th><th>Where</th><th class="n">Devices</th><th class="n">Inventoried now</th><th class="n">Average</th><th class="n">Lowest</th><th class="n">Tickets</th><th class="n">Open</th></tr></thead>
        <tbody>${rows.map((x) => { const s = pdfStatus(notOf(x), line); return `<tr><td><b>${esc(x.name)}</b></td><td class="muted" style="white-space:nowrap">${esc(x.source)}</td><td class="n">${orDash(x.total)}</td>
          <td class="n"><span class="bar ${s.cls}"><i><b style="width:${Math.max(0, Math.min(100, x.nowPct || 0))}%"></b></i>${pctText(x.nowPct)}</span></td><td class="n">${pctText(x.avgPct)}</td><td class="n">${pctText(x.lowPct)}</td><td class="n">${orDash(x.raised)}</td><td class="n">${orDash(x.open)}</td></tr>`; }).join('')}</tbody></table>
        ${r.ticketError ? `<p class="small muted">${esc(r.ticketError)}</p>` : ''}`;
    } else {
      const h = r.health || {}, t = r.tickets || {}, s = pdfStatus(h.nowPct === null || h.nowPct === undefined ? null : Math.round((100 - h.nowPct) * 10) / 10, line);
      const change = t.raised != null && t.previous != null ? t.raised - t.previous : null;
      const lic = r.licence ? liveLicences(r.licence) : [];
      const qbr = opts.qbr ? qbrSections(r) : null;
      body = `${qbr ? qbr.summary : ''}<div class="banner ${s.cls}"><div class="ic">${s.icon}</div><div><b>${esc(s.word)}</b><br><span>${typeof h.total === 'number' ? `${num(h.total - h.stale)} of ${num(h.total)} devices inventoried in the last ${num(r.staleDays || 7)} days; ${num(h.stale)} not.` : 'No device figures yet.'}</span></div></div>
        <div class="cards">
          <div class="card hl">${pdfRing(h.nowPct, s.cls)}<div><div class="l">Inventoried now</div></div></div>
          <div class="card"><div class="v">${pctText(h.avgPct)}</div><div class="l">Average over the period</div></div>
          <div class="card"><div class="v">${pctText(h.lowPct)}</div><div class="l">Lowest${h.lowDate ? ', ' + esc(dayText(h.lowDate)) : ''}</div></div>
          <div class="card"><div class="v">${h.readings ? `${num(h.flagged)}<span class="muted" style="font-size:11pt"> / ${num(h.readings)}</span>` : '–'}</div><div class="l">Readings with ${line}%+ not inventoried</div></div>
        </div>
        ${qbr ? qbr.cards : ''}
        <h2>Devices inventoried</h2>
        <div class="panel">${pdfChart(h.points, 100 - line)}${h.since && h.since > r.from ? `<p class="small muted" style="margin:6px 0 0">ORBIT has readings for this customer from ${esc(dayText(h.since))}.</p>` : ''}</div>
        <h2>Tickets</h2>
        ${t.error ? `<p class="muted">${esc(t.error)}</p>` : `<div class="cards three">
          <div class="card"><div class="v">${orDash(t.raised)}</div><div class="l">Raised (opened) in the period</div>${change === null ? '' : `<span class="d">${change >= 0 ? '+' : ''}${change} vs period before</span>`}</div>
          <div class="card"><div class="v">${orDash(t.raisedOpen)}</div><div class="l">Of those, still open</div></div>
          <div class="card"><div class="v">${orDash(t.closed)}</div><div class="l">Closed in the period, incl. cases raised earlier</div></div>
          <div class="card"><div class="v">${orDash(t.open)}</div><div class="l">Open now, of any age</div></div>
          <div class="card"><div class="v">${orDash(t.high)}</div><div class="l">P1–P2 raised</div></div>
          <div class="card"><div class="v">${hoursText(t.avgCloseHours)}</div><div class="l">Average close time</div></div>
        </div>
        ${(t.list || []).length ? `<table style="margin-top:12px"><thead><tr><th>Case</th><th>Opened</th><th>Title</th><th>Priority</th><th>State</th></tr></thead><tbody>${t.list.map((c) => `<tr><td><b>${esc(c.number)}</b></td><td class="muted" style="white-space:nowrap">${esc(dayText(c.opened))}</td><td>${esc(c.title)}</td><td>${esc(c.priority)}</td><td><span class="pill ${isClosedState(c.state) ? 'good' : /await|pending|hold/i.test(c.state || '') ? 'warn' : 'na'}">${esc(c.state)}</span></td></tr>`).join('')}</tbody></table>` : '<p class="muted">No tickets raised in this period.</p>'}`}
        ${lic.length ? `<h2>Snow Atlas licences</h2><div class="panel">${lic.map((x) => { const d = daysTo(x.expires), c = d < 0 ? 'bad' : d <= 30 ? 'bad' : d <= 90 ? 'warn' : 'good'; return `<div class="lic"><div><div class="nm">${esc(x.name)}</div><div class="sub">${typeof x.quantity === 'number' ? num(x.quantity) + ' · ' : ''}${esc(x.sku || '')}</div></div><div style="text-align:right"><span class="pill ${c}">${d < 0 ? 'Expired' : d + ' days left'}</span><div class="sub">${esc(ymdText(x.expires))}</div></div></div>`; }).join('')}</div>` : ''}`;
    }
    return `<!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src data:">
      <title>${esc(who)} – ORBIT customer report</title><style>${PDF_CSS}</style></head><body>
      <header class="hero"><div class="brand">${PDF_LOGO}ORBIT</div><div class="kicker">${opts.qbr ? 'OrbPack · Quarterly business review' : 'Customer health report'}</div><h1>${esc(who)}</h1><div class="meta">${chips}</div></header>
      <main>${body}
        ${opts.qbr && r.customer ? qbrSections(r).tail : ''}
        <div class="note">${staleText(r)} Customers are flagged when ${line}% or more of their devices haven't. Averages and lowest figures come from ORBIT's daily readings (weekly after 3 months). Tickets are ServiceNow cases assigned to Asset Intelligence: SAM Technical whose account or company name matches the customer.</div></main>
      <footer><span>ORBIT · ${esc(who)} · ${esc(RP_WORDS[r.period])}</span><span>Generated ${esc(made)}</span></footer></body></html>`;
  }
  // ---- The customer report PDF (Rob, 7 Dec 2026): made to send to the customer. Where each score is and where it could be, what's
  // broken (never how to fix it), the score breakdown, inventory and devices, cases and licences. Same colours as the customer page.
  const CR_CSS = `
    .c-r { color: #c9304f; } .c-a { color: #b07408; } .c-g { color: #16875a; } .c-n { color: #8A84A0; }
    .kind { font-size: 8pt; font-weight: 700; letter-spacing: .08em; text-transform: uppercase; } .kind.t { color: #3b5fc0; } .kind.e { color: #a3287f; }
    .bchip { display: inline-block; font-size: 7.5pt; font-weight: 700; letter-spacing: .06em; text-transform: uppercase; padding: 1px 8px; border-radius: 6px; margin-top: 3px; }
    .bchip.r { color: #c9304f; background: #fbe9ed; } .bchip.a { color: #b07408; background: #fbf1df; } .bchip.g { color: #16875a; background: #e4f4ec; } .bchip.n { color: #6B6680; background: #F0EEF5; }
    .js { border: 1px solid #E8E3F1; border-radius: 14px; padding: 14px 16px; break-inside: avoid; } .js + .js { margin-top: 10px; }
    .js-top { display: flex; align-items: center; gap: 14px; }
    .nc { display: flex; align-items: center; gap: 14px; margin-left: auto; } .nc div { text-align: center; } .nc b { display: block; font-size: 22pt; line-height: 1; }
    .nc small { font-size: 7pt; text-transform: uppercase; letter-spacing: .08em; color: #8A84A0; font-weight: 700; } .nc .arr { font-size: 15pt; color: #8A84A0; }
    .jt { position: relative; height: 14px; border-radius: 99px; display: flex; overflow: hidden; margin: 12px 0 4px; }
    .jt .z.r { background: #f6dde3; } .jt .z.a { background: #f6ead4; } .jt .z.g { background: #d9efe4; }
    .jt .f { position: absolute; top: 0; bottom: 0; left: 0; border-radius: 99px 0 0 99px; } .jt .f.r { background: #c9304f; } .jt .f.a { background: #b07408; } .jt .f.g { background: #16875a; } .jt .f.n { background: #8A84A0; }
    .jt .s { position: absolute; top: 3px; bottom: 3px; border-right: 2px solid #fff; background: repeating-linear-gradient(135deg, #16875a, #16875a 3px, #8fcfb2 3px 6px); }
    .jk { position: relative; height: 12px; font-size: 7pt; color: #8A84A0; } .jk span { position: absolute; transform: translateX(-50%); }
    .call { margin-top: 8px; background: #F6F3FB; border-radius: 10px; padding: 7px 11px; font-size: 9pt; color: #4A4560; } .call b { color: #1E1832; }
    .hold { margin-top: 8px; } .hold div { display: flex; gap: 10px; align-items: baseline; font-size: 9pt; padding: 2px 0; } .hold em { font-style: normal; font-weight: 700; width: 30px; flex: none; color: #16875a; } .hold span { color: #4A4560; }
    .bd { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; }
    .pt { padding: 4px 0; } .pt .t { display: flex; justify-content: space-between; font-size: 9pt; } .pt .t b { font-weight: 600; } .pt .t span { color: #6B6680; }
    .pt .pb { height: 6px; border-radius: 99px; background: #EEE9F5; overflow: hidden; margin: 3px 0 2px; } .pt .pb i { display: block; height: 100%; border-radius: 99px; }
    .pb i.r { background: #c9304f; } .pb i.a { background: #b07408; } .pb i.g { background: #16875a; } .pb i.n { background: transparent; }
    .pt small { color: #6B6680; font-size: 7.8pt; }
    .tbar.r i b { background: #c9304f; } .tbar.a i b { background: #b07408; } .tbar.g i b { background: #16875a; }
    .tiles { display: grid; grid-template-columns: repeat(4, 1fr); gap: 10px; } .tiles.two { grid-template-columns: 1fr 1fr; }
    .tile { border: 1px solid #E8E3F1; border-radius: 12px; padding: 9px 11px; break-inside: avoid; } .tile b { display: block; font-size: 16pt; line-height: 1.15; } .tile small { color: #6B6680; font-size: 7.8pt; }
    .sec { break-inside: avoid; } h2 { break-after: avoid; }`;
  function customerReportDoc(r, det) {
    const name = r.customer.name, h = r.health || {}, t = r.tickets || {}, ent = reportEntity(r), j = journeyFor(name, r.customer.key);
    const made = new Date().toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
    const goal = reportLine(r), days = r.staleDays || 7, change = t.raised != null && t.previous != null ? t.raised - t.previous : null;
    const u = ent.tenant ? licenceUse(ent.tenant) : null, next = r.licence ? nextLicence(r.licence) : null, lic = r.licence ? liveLicences(r.licence) : [];
    const sw = (x) => `${x.now} (${JR_WORD[jrBand(x.now)]})`, cw = (x) => `${x.could} (${JR_WORD[jrBand(x.could)]})`;
    // Summary: fixed sentences filled in with their figures (no AI, no advice)
    const s = [];
    if (j.tech || j.eng) {
      const now = [j.tech && `Technical health is ${sw(j.tech)}`, j.eng && `Engagement is ${sw(j.eng)}`].filter(Boolean).join(' and ');
      const up = [j.tech && j.tech.could > j.tech.now && 'Technical health to ' + cw(j.tech), j.eng && j.eng.could > j.eng.now && 'Engagement to ' + cw(j.eng)].filter(Boolean);
      s.push(`${now}.${up.length ? ` Resolving the items below could take ${up.join(' and ')}.` : ''}`);
    }
    if (typeof h.total === 'number') s.push(`${num(h.total - h.stale)} of ${name}'s ${num(h.total)} devices (${pctText(h.nowPct)}) have inventoried in the last ${num(days)} days${h.avgPct != null ? `, against an average of ${pctText(h.avgPct)} over the period` : ''}${h.lowDate ? ` (lowest ${pctText(h.lowPct)} on ${dayText(h.lowDate)})` : ''}.`);
    if (ent.retired) s.push(`${num(ent.retired)} devices haven't been seen for over 90 days.`);
    if (!t.error && t.raised != null) s.push(`${num(t.raised)} case${t.raised === 1 ? ' was' : 's were'} raised${change === null ? '' : change === 0 ? ', the same as the period before' : `, ${Math.abs(change)} ${change > 0 ? 'more' : 'fewer'} than the period before`}; ${num(t.open)} ${t.open === 1 ? 'is' : 'are'} open now.`);
    if (u) s.push(`Snow Atlas counts ${num(u.devices)} devices against ${num(u.qty)} computer licences (${u.pct}% used).`);
    if (next) s.push(`The next Snow Atlas licence renewal is on ${ymdText(next)}${daysTo(next) >= 0 ? `, in ${num(daysTo(next))} days` : ''}.`);
    // Where you are, and where you could be
    const track = (x) => { let at = x.now; const segs = x.items.filter((i) => i.gain).map((i) => { const w = Math.max(0, Math.min(i.gain, 100 - at)), o = w ? `<span class="s" style="left:${at}%;width:${w}%"></span>` : ''; at += w; return o; }).join('');
      return `<div class="jt"><span class="z r" style="width:50%"></span><span class="z a" style="width:25%"></span><span class="z g" style="width:25%"></span><span class="f ${jrBand(x.now)}" style="width:${x.now}%"></span>${segs}</div>
        <div class="jk"><span style="left:0;transform:none">0</span><span style="left:50%">50 amber</span><span style="left:75%">75 green</span><span style="left:100%;transform:translateX(-100%)">100</span></div>`; };
    const score = (k, x) => (x ? `<div class="js"><div class="js-top"><div><span class="kind ${k}">${k === 't' ? 'Technical health' : 'Engagement'}</span><br><span class="bchip ${jrBand(x.now)}">${JR_WORD[jrBand(x.now)]}</span></div>
        <div class="nc"><div><b class="c-${jrBand(x.now)}">${x.now}</b><small>You are here</small></div>${x.could > x.now ? `<span class="arr">→</span><div><b class="c-${jrBand(x.could)}">${x.could}</b><small>Could be</small></div>` : ''}</div></div>
      ${track(x)}
      <div class="call">${x.could > x.now ? `You're at <b>${x.now}</b> today. Resolving the ${x.items.length} item${x.items.length === 1 ? '' : 's'} below could take you to <b>${cw(x)}</b>.` : x.items.length ? `You're at <b>${x.now}</b> today.` : `You're at <b>${x.now}</b> today, with every point we can measure earned.`}</div>
      ${x.items.length ? `<div class="hold">${x.items.map((i) => `<div><em>${i.gain ? '+' + i.gain : '•'}</em><span>${esc(i.text)}</span></div>`).join('')}</div>` : ''}</div>` : '');
    const part = (p) => { const got = p.got == null ? null : Math.round(p.got), f = got == null ? 0 : got / p.max, b = got == null ? 'n' : f >= .75 ? 'g' : f >= .5 ? 'a' : 'r';
      return `<div class="pt"><div class="t"><b>${esc(p.name)}</b><span>${got == null ? '–' : `${got} / ${Math.round(p.max)}`}</span></div><div class="pb"><i class="${b}" style="width:${got == null ? 0 : Math.max(2, 100 * f)}%"></i></div><small>${got == null ? 'Not measured yet' : esc(p.line != null ? p.line : shortLine(p.note))}</small></div>`; };
    const TN = { inventory: 'Inventory health', data: 'Data processing', agents: 'Agent versions', connectors: 'Extenders and connectors' };
    const tParts = (j.tech?.parts || []).map((p) => Object.assign({}, p, { name: TN[p.key] || p.name }));
    const breakdown = j.tech || j.eng ? `<h2>Score breakdown</h2><div class="bd">${j.tech ? `<div class="panel"><div class="kind t">Technical health</div>${tParts.map(part).join('')}</div>` : ''}${j.eng ? `<div class="panel"><div class="kind e">Engagement</div>${engThemes(j.eng.parts).map(part).join('')}</div>` : ''}</div>` : '';
    // Agent versions, from ORBIT's weekly read
    const ag = (det && det.agents) || [], agTotal = ag.reduce((n, a) => n + a.count, 0), agMax = Math.max(1, ...ag.map((a) => a.count)), agOld = ag.filter((a) => !(a.credit >= 1)).reduce((n, a) => n + a.count, 0);
    const agents = ag.length ? `<div class="panel" style="margin-top:10px"><div class="small" style="margin-bottom:6px"><b>Snow agent versions</b> <span class="muted">· ${agOld ? `${num(agOld)} of ${num(agTotal)} devices checked on an older agent` : `all ${num(agTotal)} devices checked on a current agent`}</span></div>
      ${ag.map((a) => `<div class="tbar ${a.credit >= 1 ? 'g' : a.credit > 0 ? 'a' : 'r'}"><span>${esc(a.version)}${a.credit >= 1 ? '' : a.credit > 0 ? ' · a release behind' : ' · older'}</span><i><b style="width:${Math.max(2, Math.round(100 * a.count / agMax))}%"></b></i><em>${num(a.count)}</em></div>`).join('')}</div>` : '';
    const inv = `<h2>Inventory and devices</h2><div class="tiles">
        <div class="tile"><b class="c-${h.nowPct == null ? 'n' : h.nowPct >= goal ? 'g' : h.nowPct >= goal / 2 ? 'a' : 'r'}">${pctText(h.nowPct)}</b><small>Inventoried in the last ${num(days)} days</small></div>
        <div class="tile"><b>${pctText(h.avgPct)}</b><small>Average over the period</small></div>
        <div class="tile"><b>${typeof h.stale === 'number' ? num(h.stale) : '–'}</b><small>Devices not reporting${typeof h.total === 'number' ? `, of ${num(h.total)}` : ''}</small></div>
        <div class="tile"><b>${ent.retired == null ? '–' : num(ent.retired)}</b><small>Not seen for 90+ days</small></div></div>
      <div class="panel" style="margin-top:10px">${pdfChart(h.points, goal)}</div>${agents}`;
    const cases = t.error ? '' : `<div class="panel"><div class="tiles two"><div class="tile"><b>${orDash(t.raised)}</b><small>Raised${change === null ? '' : change === 0 ? ' (same as the period before)' : ` (${Math.abs(change)} ${change > 0 ? 'more' : 'fewer'} than the period before)`}</small></div><div class="tile"><b>${orDash(t.open)}</b><small>Open now</small></div>
        <div class="tile"><b>${orDash(t.closed)}</b><small>Closed in the period</small></div><div class="tile"><b>${hoursText(t.avgCloseHours)}</b><small>Average close time</small></div></div>
      ${(t.themes || []).length ? `<div class="small muted" style="margin:10px 0 4px">What they were about</div>${t.themes.slice(0, 5).map((x) => `<div class="tbar" style="grid-template-columns:110px 1fr 26px"><span>${esc(x.name)}</span><i><b style="width:${Math.round(x.count / Math.max(1, ...t.themes.map((y) => y.count)) * 100)}%"></b></i><em>${num(x.count)}</em></div>`).join('')}` : ''}</div>`;
    const lics = lic.length || u ? `<div class="panel">${lic.map((x) => { const d = daysTo(x.expires), c = d < 0 || d <= 30 ? 'bad' : d <= 90 ? 'warn' : 'good'; return `<div class="lic"><div><div class="nm">${esc(x.name)}</div><div class="sub">${typeof x.quantity === 'number' ? num(x.quantity) + ' · ' : ''}${esc(x.sku || '')}</div></div><div style="text-align:right"><span class="pill ${c}">${d < 0 ? 'Expired' : d + ' days left'}</span><div class="sub">${esc(ymdText(x.expires))}</div></div></div>`; }).join('')}
      ${u ? `<div class="lic"><div><div class="nm">Licence use</div><div class="sub">${num(u.devices)} devices counted by Snow Atlas</div></div><div style="text-align:right"><b>${u.pct}%</b><div class="sub">of ${num(u.qty)} computer licences</div></div></div>` : ''}</div>` : '';
    const chips = [r.customer.source, RP_WORDS[r.period], `${dayText(r.from)} – ${dayText(r.to)}`, `Prepared ${made}`].map((x) => `<span class="chip">${esc(x)}</span>`).join('');
    return `<!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src data:">
      <title>${esc(name)} – customer health report</title><style>${PDF_CSS}${CR_CSS}</style></head><body>
      <header class="hero"><div class="brand">${PDF_LOGO}ORBIT</div><div class="kicker">Customer health report</div><h1>${esc(name)}</h1><div class="meta">${chips}</div></header>
      <main>
        ${s.length ? `<h2>Summary</h2><div class="summary">${s.map((x) => `<p>${esc(x)}</p>`).join('')}</div>` : ''}
        ${j.tech || j.eng ? `<h2>Where you are, and where you could be</h2>${score('t', j.tech)}${score('e', j.eng)}` : ''}
        ${breakdown}
        ${inv}
        ${cases || lics ? `<div class="sec"><h2>Cases and licences</h2><div class="bd">${cases}${lics}</div></div>` : ''}
        <div class="note">Scores are out of 100: green is 75 and up, amber 50 to 74, red under 50. "Could be" adds the points each item is currently missing (several technical items in one area count once), up to 100. Devices count as inventoried if they've reported in the last ${num(days)} days; the chart's line is ${goal}% reporting. Cases are ServiceNow cases with Softcat's SAM Technical team.</div></main>
      <footer><span>ORBIT · ${esc(name)} · ${esc(RP_WORDS[r.period])}</span><span>Prepared ${esc(made)}</span></footer></body></html>`;
  }
  $('rpPdf').addEventListener('click', async () => {
    const r = S.rpData, b = $('rpPdf'); if (!r || r.error) return;
    const name = (r.customer ? r.customer.name : 'all-customers').replace(/[^A-Za-z0-9]+/g, '-').replace(/^-|-$/g, '').toLowerCase() + '-' + r.period + '-' + r.to;
    const was = b.textContent; b.disabled = true; b.textContent = 'Making PDF…';
    try {
      let html;
      if (r.customer) { let det = null; try { det = await api('/api/tech/detail?key=' + encodeURIComponent(r.customer.key)); } catch { /* no agent versions then */ } html = customerReportDoc(r, det); }
      else html = reportDocument(r);
      const res = await api('/api/report/pdf', 'POST', { html, name });
      if (res?.error) caseNote("Couldn't make the PDF", res.error === 'Not found' ? 'Quit ORBIT from the tray and reopen it to export PDFs.' : res.error);
      else caseNote('PDF saved', `${res.file} is in your Downloads folder and has opened.`);
    } catch (e) { caseNote("Couldn't make the PDF", /404|not found/i.test(e.message) ? 'Quit ORBIT from the tray and reopen it to export PDFs.' : e.message); }
    finally { b.disabled = false; b.textContent = was; }
  });
  $('rpCustomer').addEventListener('change', (e) => openReport(e.target.value));
  $('rpPeriods').addEventListener('click', (e) => { const b = e.target.closest('[data-period]'); if (!b) return; S.rpPeriod = b.dataset.period; localStorage.setItem('orbit.rpPeriod', S.rpPeriod); openReport(); });
  $('rpBody').addEventListener('click', (e) => { const b = e.target.closest('[data-rp-key]'); if (b) openReport(b.dataset.rpKey); });
  // ---- Customers page: every customer as a tile (health score, inventory, case, licences, QBR); click one for its report
  S.cp = { rows: [], filter: 'all', sort: 'score', q: '' };
  async function openCustomersPage() {
    $('custPage').hidden = false; $('cpGrid').innerHTML = '<div class="skel"></div><div class="skel"></div><div class="skel"></div>';
    let r; try { [r] = await Promise.all([api('/api/report?customer=all&period=month'), loadTech()]); } catch (e) { r = { error: e.message }; }
    if (r.error || !r.rows) { $('cpGrid').innerHTML = `<p class="err small">${esc(r.error === 'Not found' ? 'Quit ORBIT from the tray and reopen it to use the Customers page.' : r.error || 'No customers yet.')}</p>`; return; }
    S.cp.rows = r.rows.map((x) => { const e = entityFor(x.key, x.name, x.nowPct, x.avgPct); return Object.assign({}, x, { ent: e, score: healthScore(e) }); });
    $('cpSub').textContent = `${num(S.cp.rows.length)} customers · inventory over the last 30 days · click one for its report`;
    drawCustomersPage();
  }
  function cpTags(x) {
    const tags = [], line = reportLine(S.data?.snow), c = caseFor(x.name), t = x.ent.tenant, u = t ? licenceUse(t) : null, next = t?.licence ? nextLicence(t.licence) : null, qd = (S.data?.qbr || {})[x.key];
    if (c) tags.push(`<span class="cp-tag case">✓ ${esc(c.number)}</span>`);
    else if (x.nowPct !== null && x.nowPct !== undefined && x.nowPct < line) tags.push('<span class="cp-tag bad">Not inventorying</span>');
    if (x.ent.late && !c) tags.push('<span class="cp-tag bad">No new scans</span>');
    if (u && u.state !== 'ok') tags.push(`<span class="cp-tag ${u.state === 'over' ? 'warn' : 'info'}">${u.pct}% of licences used</span>`);
    if (next && daysTo(next) <= 90) tags.push(`<span class="cp-tag ${daysTo(next) <= 30 ? 'bad' : 'warn'}">Renewal ${daysTo(next) < 0 ? 'overdue' : 'in ' + daysTo(next) + 'd'}</span>`);
    if (x.ent.retired) tags.push(`<span class="cp-tag info">${num(x.ent.retired)} probably retired</span>`);
    const cm = typeof comFor === 'function' ? comFor(x.name) : null;
    if (cm) {
      const nx = (cm.renewals || []).map((r) => daysLeft(r.ends)).filter((n) => n >= 0).sort((a, b) => a - b)[0];
      if (nx != null && nx <= 90) tags.push(`<span class="cp-tag ${nx <= 30 ? 'bad' : 'warn'}">Renewal in ${nx}d</span>`);
      if (cm.java?.oracle) tags.push(`<span class="cp-tag" style="background:rgba(255,179,107,.16);color:#ffc48f">Oracle Java ${num(cm.java.oracle)}</span>`);
    }
    if (mutedFor(x.name)) tags.push(`<span class="cp-tag muted">${esc(mutedText(mutedFor(x.name)))}</span>`);
    if (qd?.date && daysTo(qd.date) >= 0) tags.push(`<span class="cp-tag qbr">QBR ${esc(dayText(qd.date))}</span>`);
    return tags.join('');
  }
  function cpMatch(x, f) {
    const line = reportLine(S.data?.snow), c = caseFor(x.name), u = x.ent.tenant ? licenceUse(x.ent.tenant) : null, next = x.ent.tenant?.licence ? nextLicence(x.ent.tenant.licence) : null, qd = (S.data?.qbr || {})[x.key];
    if (f === 'attention') return !c && !mutedFor(x.name) && (x.ent.late || (x.nowPct !== null && x.nowPct !== undefined && x.nowPct < line) || (x.score !== null && x.score < 50));
    if (f === 'watch') return x.score !== null && x.score >= 50 && x.score < 75;
    if (f === 'case') return !!c;
    if (f === 'licence') return !!((u && u.state !== 'ok') || (next && daysTo(next) <= 90));
    if (f === 'qbr') return !!(qd?.date && daysTo(qd.date) >= 0 && daysTo(qd.date) <= 30);
    return true;
  }
  function drawCustomersPage() {
    drawTechAttention();
    const q = S.cp.q.trim().toLowerCase();
    const list = S.cp.rows.filter((x) => cpMatch(x, S.cp.filter) && (!q || x.name.toLowerCase().includes(q) || x.source.toLowerCase().includes(q)))
      .sort((a, b) => S.cp.sort === 'name' ? a.name.localeCompare(b.name) : S.cp.sort === 'inv' ? (a.nowPct ?? 101) - (b.nowPct ?? 101) : (a.score ?? 101) - (b.score ?? 101) || a.name.localeCompare(b.name));
    $('cpFilters').querySelectorAll('[data-f]').forEach((b) => b.classList.toggle('on', b.dataset.f === S.cp.filter));
    $('cpGrid').innerHTML = list.length ? list.map((x) => {
      const cls = caseFor(x.name) && x.score !== null && x.score < 75 ? 'case' : scoreCls(x.score);
      return `<button class="cp-tile ${cls}" data-cp-key="${esc(x.key)}" title="Open ${esc(x.name)}'s report">
        <span class="cp-top"><span class="cp-score ${scoreCls(x.score)}">${x.score === null ? '–' : x.score}</span><span class="cp-name"><b>${esc(x.name)}</b><em>${esc(x.source)}</em></span></span>
        <span class="cp-bar"><i class="${scoreCls(x.score)}" style="width:${Math.max(0, Math.min(100, x.nowPct || 0))}%"></i></span>
        <span class="cp-line">${weekArrow(S.tech?.scores?.[x.key]?.week)}${x.nowPct === null || x.nowPct === undefined ? 'No inventory figures yet' : `${pctText(x.nowPct)} inventoried · ${num(x.total)} devices`}${x.raised != null ? ` · ${num(x.raised)} case${x.raised === 1 ? '' : 's'} in 30 days` : ''}</span>
        <span class="cp-tags">${cpTags(x)}</span></button>`;
    }).join('') : '<div class="empty"><h3>No customers here</h3><p>Try another filter or search.</p></div>';
  }
  $('cpClose').addEventListener('click', () => { $('custPage').hidden = true; });
  $('cpFilters').addEventListener('click', (e) => { const b = e.target.closest('[data-f]'); if (b) { S.cp.filter = b.dataset.f; drawCustomersPage(); } });
  $('cpSort').addEventListener('change', (e) => { S.cp.sort = e.target.value; drawCustomersPage(); });
  $('cpSearch').addEventListener('input', (e) => { S.cp.q = e.target.value; drawCustomersPage(); });
  $('cpGrid').addEventListener('click', (e) => { const t = e.target.closest('[data-cp-key]'); if (t) openReport(t.dataset.cpKey); });
  $('cpAttention').addEventListener('click', (e) => { const t = e.target.closest('[data-cp-key]'); if (t) openReport(t.dataset.cpKey); });
  // "Needs attention": every customer with a failing Extender or connector, older agents or a DUJ / scan problem, worst first
  function drawTechAttention() {
    const box = $('cpAttention'); const names = new Map(S.cp.rows.map((x) => [x.key, x]));
    // Red problems, and amber ones other than "between the line and 90% reporting" (that's on every tile already)
    const worth = (i) => i && (i.level === 'red' || !/devices not reporting/.test(i.text || ''));
    const list = Object.entries(S.tech?.scores || {}).map(([k, t]) => ({ k, t: Object.assign({}, t, { issues: (t.issues || []).filter(worth) }), x: names.get(k) }))
      .filter(({ k, t, x }) => t.issues.length && x && !mutedFor(x.name))
      .sort((a, b) => b.t.issues.filter((i) => i.level === 'red').length - a.t.issues.filter((i) => i.level === 'red').length || b.t.issues.length - a.t.issues.length || (a.t.score ?? 101) - (b.t.score ?? 101));
    box.hidden = !list.length; if (!list.length) { box.innerHTML = ''; return; }
    const issueCount = list.reduce((n, i) => n + i.t.issues.length, 0);
    box.innerHTML = `<details${S.cp.attnOpen ? ' open' : ''}><summary><b>Needs attention</b> <span class="muted small">${num(list.length)} customer${list.length === 1 ? '' : 's'}, ${num(issueCount)} technical problem${issueCount === 1 ? '' : 's'}: failing Extenders or connectors, older agents, DUJ or scan problems</span></summary>
      <div class="cpa-list">${list.map(({ k, t, x }) => `<button class="cpa-item" data-cp-key="${esc(k)}"><span class="cp-score ${scoreCls(t.score)}">${t.score === null ? '–' : t.score}</span><span class="cpa-text"><b>${esc(x.name)}</b> <em class="muted">${esc(x.source)}</em><span class="small">${t.issues.slice(0, 4).map((i) => `<span style="color:${BAND_COL[i.level] || BAND_COL.amber}">●</span> ${esc(i.text)}`).join(' · ')}${t.issues.length > 4 ? ` · and ${t.issues.length - 4} more` : ''}</span></span></button>`).join('')}</div></details>`;
    box.querySelector('details').addEventListener('toggle', (e) => { S.cp.attnOpen = e.target.open; });
  }
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && $('report').hidden) $('custPage').hidden = true; }, true);   // before the report's own Esc, so Esc closes one at a time
  // Devices not reporting, as a CSV for the customer (fetched when you click; ORBIT doesn't keep it)
  async function deviceCsv(r, btn) {
    const was = btn.textContent; btn.disabled = true; btn.textContent = 'Fetching devices…';
    try {
      const d = await api('/api/devices?customer=' + encodeURIComponent(r.customer.key));
      if (d.error) { caseNote("Couldn't get the devices", d.error === 'Not found' ? 'Quit ORBIT from the tray and reopen it to use this.' : d.error); return null; }
      const cell = (v) => { let s = v === null || v === undefined ? '' : String(v); if (/^[=+\-@\t\r]/.test(s)) s = "'" + s; return /[",\r\n]/.test(s) ? '"' + s.replace(/"/g, '""') + '"' : s; };
      const rows = [['Device', 'Last inventoried', 'Days since', 'Operating system', 'Snow agent version', 'Probably retired (90+ days)']].concat((d.items || []).map((x) => [x.name, x.lastSeen ? x.lastSeen.slice(0, 10) : 'Never', x.lastSeen ? Math.floor(daysSince(x.lastSeen)) : '', x.os, x.agent || '', x.retired ? 'Yes' : '']));
      downloadText('﻿' + rows.map((x) => x.map(cell).join(',')).join('\r\n'), `${fileSafe(r.customer.name)}-devices-not-reporting-${new Date().toISOString().slice(0, 10)}.csv`, 'text/csv;charset=utf-8');
      caseNote('Device list saved', `${num((d.items || []).length)} devices${d.truncated ? ' (the first 5,000)' : ''}, ${num((d.items || []).filter((x) => x.retired).length)} probably retired.`);
      return d;
    } catch (err) { caseNote("Couldn't get the devices", /not found/i.test(err.message) ? 'Quit ORBIT from the tray and reopen it to use this.' : err.message); return null; }
    finally { btn.disabled = false; btn.textContent = was; }
  }
  $('rpBody').addEventListener('click', async (e) => {
    const r = S.rpData; if (!r || !r.customer) return;
    const ag = e.target.closest('[data-rp-agents]');
    if (ag) { ag.disabled = true; ag.textContent = 'Checking…'; await loadAgents(r.customer.key); if (S.rpData === r) $('rpAgents').innerHTML = agentsHtml(S.agentCache[r.customer.key]); return; }
    const dv = e.target.closest('[data-rp-devices]'), em = e.target.closest('[data-rp-email]'), qb = e.target.closest('[data-rp-qbr]');
    if (dv) deviceCsv(r, dv);
    if (em) {
      const text = customerEmail(r);
      try { await navigator.clipboard.writeText(text); caseNote('Email copied', 'Paste it into Outlook. Use "Devices not reporting (CSV)" for the attachment.'); }
      catch { caseNote("Couldn't copy", 'Your browser blocked the clipboard.'); }
    }
    if (qb) qbrPack(r, qb);
  });
  $('rpBody').addEventListener('input', (e) => {
    if (e.target.id !== 'rpActions' || !S.rpData?.customer) return;
    // Saved to ORBIT a moment after you stop typing
    const c = S.rpData.customer, text = e.target.value;
    clearTimeout(S.actionsTimer);
    S.actionsTimer = setTimeout(async () => {
      try {
        const r = await api('/api/qbr', 'POST', { key: c.key, name: c.name, actions: text });
        if (r.error) { caseNote("Couldn't save the agreed actions", r.error); return; }
        S.data.qbr = r.qbr;
      } catch (err) { caseNote("Couldn't save the agreed actions", /not found/i.test(err.message) ? 'Quit ORBIT from the tray and reopen it to use this.' : err.message); }
    }, 800);
  });
  $('rpBody').addEventListener('change', async (e) => {
    if (e.target.id !== 'rpQbrDate' || !S.rpData?.customer) return;
    const c = S.rpData.customer;
    try {
      const res = await api('/api/qbr', 'POST', { key: c.key, name: c.name, date: e.target.value });
      if (res.error) { caseNote("Couldn't save the QBR date", res.error); return; }
      S.data.qbr = res.qbr; caseNote(e.target.value ? 'QBR date saved' : 'QBR date cleared', e.target.value ? `ORBIT will remind you two weeks before ${dayText(e.target.value)}. Preparing the QBR email…` : '');
      // The OrbPack email to the SAM technical team, ready to send. A date already within two weeks counts as the two-week one too.
      if (e.target.value && (S.data?.version?.level || 0) >= 11) { S.qbrAuto.add(c.key + e.target.value); qbrEmail(c.key, c.name, daysTo(e.target.value) <= 14 ? 'two-weeks' : 'set'); }
    } catch (err) { caseNote("Couldn't save the QBR date", /not found/i.test(err.message) ? 'Quit ORBIT from the tray and reopen it to use this.' : err.message); }
  });
  // ---- OrbPack email to the SAM technical team: made when you set a QBR date, and again two weeks before it.
  // ORBIT makes the PDF and an Outlook email ready to send with it attached; you press Send (ORBIT never sends email).
  function qbrEmailText(q) {
    const h = q.health || {}, t = q.tickets || {}, e = reportEntity(q), s = healthScore(e), u = e.tenant ? licenceUse(e.tenant) : null;
    const next = q.licence ? nextLicence(q.licence) : null, c = caseFor(q.customer.name), qd = (S.data?.qbr || {})[q.customer.key], acts = (qbrActions()[q.customer.key] || '').trim();
    const L = ['Hi team,', '', `Please find attached the OrbPack for ${q.customer.name}${qd?.date ? `, ahead of their QBR on ${dayText(qd.date)}` : ''}.`, '', 'At a glance (last 3 months):'];
    if (s !== null) L.push(`- Technical health: ${s}/100`);
    if (h.nowPct !== null && h.nowPct !== undefined) L.push(`- Devices inventoried: ${pctText(h.nowPct)} now${h.avgPct != null ? ` (average ${pctText(h.avgPct)})` : ''}, ${num(h.stale)} of ${num(h.total)} not`);
    if (e.retired) L.push(`- Probably retired (not seen for 90+ days): ${num(e.retired)}`);
    if (!t.error && t.raised != null) L.push(`- Cases: ${num(t.raised)} raised, ${num(t.open)} open now`);
    if (u) L.push(`- Licences: ${u.pct}% of ${num(u.qty)} computer licences used (${num(u.devices)} devices counted by Snow Atlas)${licenceNote(u) ? `: ${licenceNote(u)}` : ''}`);
    if (next) L.push(`- Next Snow Atlas licence renewal: ${ymdText(next)}`);
    if (c) L.push(`- Inventory case open: ${c.number}`);
    const ag = S.agentCache[q.customer.key]; if (ag && !ag.error && ag.outdated) L.push(`- Snow agents: ${num(ag.outdated)} of ${num(ag.checked)} devices checked are on older versions (newest ${ag.latest})`);
    const nt = notesFor(q.customer.name); if (nt?.contact) L.push(`- Customer contact: ${nt.contact}`);
    if (acts) L.push('', 'Agreed actions so far:', ...acts.split('\n').map((x) => '- ' + x.replace(/^[-•]\s*/, '')));
    L.push('', `Prepared by ORBIT${greetName() ? ' for ' + greetName() : ''}.`);
    return L.join('\r\n');
  }
  async function qbrEmail(key, name, stage) {
    try {
      const q = await api(`/api/report?customer=${encodeURIComponent(key)}&period=quarter`);
      if (!S.agentCache[key] && (S.data?.version?.level || 0) >= 12) await loadAgents(key, true);   // agent versions for the OrbPack (best effort)
      if (q.error || !q.customer) { caseNote("Couldn't prepare the QBR email", q.error || 'No data for this customer.'); return; }
      const qd = (S.data?.qbr || {})[key];
      const res = await api('/api/qbr/email', 'POST', { key, stage, name: `orbpack-${fileSafe(q.customer.name)}-${q.to}`, html: reportDocument(q, { qbr: true }),
        subject: `OrbPack: ${q.customer.name}${qd?.date ? `, QBR on ${dayText(qd.date)}` : ''}`, body: qbrEmailText(q) });
      if (res.error) { caseNote("Couldn't prepare the QBR email", res.error === 'Not found' ? 'Quit ORBIT from the tray and reopen it to use this.' : res.error); return; }
      if (res.qbr) S.data.qbr = res.qbr;
      caseNote(stage === 'two-weeks' ? `QBR in two weeks: email ready for ${q.customer.name}` : 'QBR email ready in Outlook', `To ${res.to}, with the OrbPack attached. Check it and press Send. (Also saved in Downloads: ${res.file})`);
    } catch (err) { caseNote("Couldn't prepare the QBR email", /not found/i.test(err.message) ? 'Quit ORBIT from the tray and reopen it to use this.' : err.message); }
  }
  // Two weeks before each QBR: prepare the email once (only in the main window, once per QBR date)
  S.qbrAuto = new Set();
  function stepQbrEmails() {
    if ((S.data?.version?.level || 0) < 11) return;
    Object.entries(S.data?.qbr || {}).forEach(([key, v]) => {
      if (!v?.date || v.emailedTwoWeeks === v.date || S.qbrAuto.has(key + v.date)) return;
      const d = daysTo(v.date); if (d < 0 || d > 14) return;
      S.qbrAuto.add(key + v.date); qbrEmail(key, v.name, 'two-weeks');
    });
  }
  // The OrbPack: always the last 3 months, as the designed PDF with the QBR sections
  async function qbrPack(r, btn) {
    const was = btn.textContent; btn.disabled = true; btn.textContent = 'Making OrbPack…';
    try {
      const q = r.period === 'quarter' ? r : await api(`/api/report?customer=${encodeURIComponent(r.customer.key)}&period=quarter`);
      if (!S.agentCache[r.customer.key] && (S.data?.version?.level || 0) >= 12) { btn.textContent = 'Checking agent versions…'; await loadAgents(r.customer.key, true); btn.textContent = 'Making OrbPack…'; }
      if (q.error || !q.customer) { caseNote("Couldn't make the OrbPack", q.error || 'No data.'); return; }
      const res = await api('/api/report/pdf', 'POST', { html: reportDocument(q, { qbr: true }), name: `orbpack-${fileSafe(q.customer.name)}-${q.to}` });
      if (res?.error) caseNote("Couldn't make the OrbPack", res.error);
      else caseNote('OrbPack saved', `${res.file} is in your Downloads folder and has opened.`);
    } catch (err) { caseNote("Couldn't make the OrbPack", /not found/i.test(err.message) ? 'Quit ORBIT from the tray and reopen it to use this.' : err.message); }
    finally { btn.disabled = false; btn.textContent = was; }
  }
  $('rpClose').addEventListener('click', () => { $('report').hidden = true; });
  $('report').addEventListener('mousedown', (e) => { if (e.target === $('report')) $('report').hidden = true; });
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape') $('report').hidden = true; });
  document.addEventListener('click', (e) => {
    const b = e.target.closest('[data-report], [data-report-name]'); if (!b) return;
    e.preventDefault(); e.stopPropagation();
    if (b.dataset.reportName) { closePreview(); openReport(null, b.dataset.reportName); } else openReport(b.dataset.report);
  }, true);

  // Group-by-customer toggle
  $('groupBtn').addEventListener('click', () => { S.groupTickets = !S.groupTickets; localStorage.setItem('orbit.groupTickets', S.groupTickets ? '1' : '0'); render(); });

  // From a customer's report: close it (and the Technical health page) and open the customer view at "Contacted, no response"
  document.addEventListener('click', (e) => {
    const b = e.target.closest('[data-ct-mark]'); if (!b) return;
    e.preventDefault(); $('report').hidden = true; $('custPage').hidden = true; openCustomer(b.dataset.ctMark);
    setTimeout(() => { const f = document.querySelector('.c360-notes .ct-form'); if (f) { f.hidden = false; f.scrollIntoView({ block: 'center' }); f.querySelector('.ct-case')?.focus(); } }, 150);
  });
  // Preview / snooze buttons anywhere (cards, drawer links); Ctrl+K / Esc
  document.addEventListener('click', (e) => {
    const cu = e.target.closest('[data-customer]');
    if (cu) { e.stopPropagation(); e.preventDefault(); openCustomer(cu.dataset.customer); return; }
    const pv = e.target.closest('[data-preview]');
    if (pv && !e.target.closest('#statsBody')) {
      e.stopPropagation();
      const back = e.target.closest('.c360') ? $('drawerTitle').textContent : null;   // opened from Customer 360: offer the way back
      openPreview(pv.dataset.preview);
      if (back) $('drawerBody').insertAdjacentHTML('afterbegin', `<p class="c360-back"><button class="link-inline" data-customer="${esc(back)}">← Back to ${esc(back)}</button></p>`);
      return;
    }
    const sz = e.target.closest('[data-snooze]');
    if (sz) { e.stopPropagation(); openSnooze(sz); return; }
    if (!e.target.closest('#snoozeMenu')) $('snoozeMenu').hidden = true;
  }, true);
  document.addEventListener('keydown', (e) => {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); openSearch(); }
    if (e.key === '/' && !/input|textarea|select/i.test(document.activeElement.tagName)) { e.preventDefault(); openSearch(); }
    if (e.key === 'Escape') { closeSearch(); closePreview(); $('snoozeMenu').hidden = true; $('stats').hidden = true; }
  });

  // ------------------------------------------------------------ first-launch welcome
  const welcome = $('welcome');
  let wStep = 1, wShown = false;

  // Five steps: 1 welcome (name, team file), 2 accounts, 3 Snow (Dedicated sites, Atlas), 4 preferences, 5 quick tour
  function wGo(n) {
    wStep = n;
    welcome.querySelectorAll('.w-step').forEach((s) => { s.hidden = Number(s.dataset.step) !== n; });
    [...$('wSteps').children].forEach((dot, i) => { dot.className = i + 1 === n ? 'on' : i + 1 < n ? 'done' : ''; });
    if (n === 1) setTimeout(() => $('wName').focus(), 50);
    if (n === 3) drawWizardSnow();
    if (n === 4) fillWizardPrefs();
    if (n === 5) { const nm = $('wName').value.trim(); $('wName3').textContent = nm ? `, ${nm}` : ''; }
    renderWelcome();
  }

  async function showWelcome() {
    wShown = true;
    settings = await api('/api/settings').catch(() => settings);
    $('wAppName').textContent = S.data?.appName || 'ORBIT';
    $('wName').value = settings?.displayName || '';
    $('wLocal').checked = settings ? !!settings.localNotifications : true;
    $('wFx').checked = settings ? !!settings.flexera?.enabled : true;
    $('wTeamBox').hidden = true; $('wTeamMsg').hidden = true; wTeam = null;
    welcome.hidden = false;
    wGo(1);
  }

  // ---- step 1: import a team file (the same as Settings → Restore, with the password asked for here)
  let wTeam = null;
  const wTeamSay = (text, bad) => { $('wTeamMsg').textContent = text; $('wTeamMsg').className = 'small ' + (bad ? 'err' : 'ok-msg'); $('wTeamMsg').hidden = false; };
  $('wTeamPick').addEventListener('click', () => { $('wTeamFile').value = ''; $('wTeamFile').click(); });
  $('wTeamFile').addEventListener('change', async () => {
    const f = $('wTeamFile').files[0]; if (!f) return;
    try {
      const b = await readBackupFile(f), s = b.settings;
      await applyBackup(b);
      settings = await api('/api/settings').catch(() => settings);
      if (!$('wName').value.trim() && settings?.displayName) $('wName').value = settings.displayName;
      const counts = `${(s.snow?.sites || []).length} Dedicated sites and ${(s.atlas?.tenants || []).length} Atlas customers`;
      if (b.secrets && typeof b.secrets === 'object') { wTeam = b; $('wTeamBox').hidden = false; wTeamSay(`Added ${counts}. Now type the team file's password to add their secrets.`); setTimeout(() => $('wTeamPass').focus(), 50); }
      else wTeamSay(`Added ${counts}. This file has no secrets, so you'll add each site's account in the Snow step.`);
      tick();
    } catch (e) { wTeamSay(e.message, true); }
  });
  const wTeamUnlock = async () => {
    if (!wTeam) return;
    const r = await api('/api/backup/secrets-import', 'POST', { passphrase: $('wTeamPass').value, secrets: wTeam.secrets }).catch(() => ({ error: 'Quit ORBIT from the tray and reopen it, then try again.' }));
    if (r?.error) { wTeamSay(r.error, true); return; }
    $('wTeamPass').value = ''; $('wTeamBox').hidden = true; wTeam = null;
    wTeamSay(`Secrets added: ${r.atlas} Atlas, ${r.snow} Dedicated${r.servicenow ? ', and the ServiceNow sign-in app' : ''}.${r.skipped ? ` ${r.skipped} skipped.` : ''} You're nearly set up.`);
    settings = await api('/api/settings').catch(() => settings); tick();
  };
  $('wTeamGo').addEventListener('click', wTeamUnlock);
  $('wTeamPass').addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); wTeamUnlock(); } });

  // ---- step 3: Dedicated sites (API account per site, Needs VPN) and a word on Atlas customers
  function drawWizardSnow() {
    const sites = settings?.snow?.sites || [];
    $('wSnowRows').innerHTML = sites.length ? sites.map((s, i) => `<div class="w-site" data-i="${i}">
        <div class="w-site-name"><strong>${esc(s.name)}</strong><span class="muted small">${esc(s.host)}</span></div>
        <input class="w-su" placeholder="API username" value="${esc(s.username || '')}" autocomplete="off">
        <input class="w-sp" type="password" placeholder="${s.hasPassword ? 'Stored · type to replace' : 'Password'}" autocomplete="new-password">
        <label class="w-vpn" title="Only reachable on the work VPN"><input type="checkbox" class="w-sv"${s.vpn ? ' checked' : ''}> Needs VPN</label>
        <span class="w-site-state ${s.username && s.hasPassword ? 'ok' : ''}">${s.username && s.hasPassword ? '✓ Set up' : ''}</span>
      </div>`).join('') : '<p class="small muted">No Dedicated sites. You can add them in Connections.</p>';
    $('wSnowMsg').textContent = '';
    const t = settings?.atlas?.tenants || [], ready = t.filter((x) => x.clientId && x.hasSecret).length;
    $('wAtlasSum').innerHTML = t.length
      ? `<strong>${num(t.length)}</strong> Atlas customer${t.length === 1 ? '' : 's'} set up${ready < t.length ? `, ${num(t.length - ready)} still need${t.length - ready === 1 ? 's' : ''} a client secret` : ''}. You can add more under <strong>Connections → Snow Atlas</strong>.`
      : 'No Atlas customers yet. Add each one under <strong>Connections → Snow Atlas</strong> with the client ID and secret from their Snow Atlas (or import a team file in step 1).';
  }
  $('wSnowSave').addEventListener('click', async () => {
    const rows = [...$('wSnowRows').querySelectorAll('.w-site')];
    const sites = (settings?.snow?.sites || []).map((s, i) => {
      const r = rows[i], pass = r?.querySelector('.w-sp').value || '';
      return { id: s.id, name: s.name, host: s.host, username: (r?.querySelector('.w-su').value || '').trim(), vpn: !!r?.querySelector('.w-sv').checked, password: pass || undefined };
    });
    $('wSnowSave').disabled = true; $('wSnowMsg').textContent = 'Saving…';
    const r = await api('/api/settings', 'POST', { snow: { sites } }).catch(() => null);
    $('wSnowSave').disabled = false;
    if (!r?.settings) { $('wSnowMsg').textContent = "Couldn't save."; return; }
    settings = r.settings; drawWizardSnow(); $('wSnowMsg').textContent = 'Saved. ORBIT checks them in the next few minutes.'; tick();
  });

  // ---- step 4: preferences
  function fillWizardPrefs() {
    wAlertsState();
    $('wStartup').checked = !!settings?.startWithWindows;
    const ms = settings?.morningSummary || {};
    $('wSum').checked = !!ms.enabled; $('wSumTime').value = ms.time || '09:00';
    $('wQbrTo').value = settings?.qbrEmailTo || 'Samtechnical@softcat.com';
  }
  const wSave = async (patch) => { const r = await api('/api/settings', 'POST', patch).catch(() => null); if (r?.settings) settings = r.settings; return r; };
  $('wStartup').addEventListener('change', () => wSave({ startWithWindows: $('wStartup').checked }));
  const wSum = () => wSave({ morningSummary: { enabled: $('wSum').checked, time: $('wSumTime').value || '09:00', weekdaysOnly: settings?.morningSummary?.weekdaysOnly !== false } });
  $('wSum').addEventListener('change', wSum); $('wSumTime').addEventListener('change', wSum);
  $('wQbrTo').addEventListener('change', async () => {
    const v = $('wQbrTo').value.trim();
    if (v && !/^[^@\s<>"]+@[^@\s<>"]+\.[A-Za-z]{2,}$/.test(v)) { $('wQbrTo').setCustomValidity('Enter an email address'); $('wQbrTo').reportValidity(); return; }
    $('wQbrTo').setCustomValidity('');
    await wSave({ qbrEmailTo: v });
  });

  async function finishWelcome() {
    await api('/api/settings', 'POST', { setupComplete: true }).catch(() => {});
    welcome.hidden = true;
    await tick();
  }

  // ServiceNow is "ready to sign in" when the team installer already carries the instance + sign-in app
  const snTeamReady = () => {
    const sn = settings?.serviceNow;
    return !!(sn && sn.instance && sn.oauthClientId && sn.hasOauthClientSecret);
  };

  function renderWelcome() {
    if (welcome.hidden || !S.data) return;
    const d = S.data;
    // Microsoft
    let ms;
    if (d.ms.status === 'signed_in') ms = `<span class="w-ok">${esc(d.ms.user || 'Connected')}</span>`;
    else ms = `<button class="btn" data-action="login">Sign in</button>`;
    setHtml($('wMs'), ms);
    // ServiceNow
    let sn, txt;
    if (d.sn.status === 'connected') { sn = '<span class="w-ok">Connected</span>'; txt = esc(d.sn.instance || 'Your ticket queue.'); }
    else if (snTeamReady()) { sn = '<button class="btn" data-action="sn-login">Sign in</button>'; txt = `Your ticket queue on ${esc(settings.serviceNow.instance)}.`; }
    else { sn = '<button class="btn ghost" data-action="settings-sn">Set up</button>'; txt = 'Your ticket queue. Needs your ServiceNow address and sign-in details.'; }
    setHtml($('wSn'), sn);
    $('wSnText').innerHTML = txt;
  }

  function wAlertsState() {
    const on = S.alerts;
    $('wAlerts').textContent = on ? 'Desktop alerts are on' : 'Turn on desktop alerts';
    $('wAlerts').disabled = on;
    $('wAlertsState').textContent = on ? '' : 'Your browser will ask you to allow notifications.';
  }

  $('wNext1').addEventListener('click', async () => {
    const nm = $('wName').value.trim();
    if (!nm) { $('wName').focus(); $('wName').placeholder = 'Please enter your name'; return; }
    await api('/api/settings', 'POST', { displayName: nm }).catch(() => {});
    tick();
    wGo(2);
  });
  $('wName').addEventListener('keydown', (e) => { if (e.key === 'Enter') $('wNext1').click(); });
  $('wFx').addEventListener('change', async () => {
    const r = await api('/api/settings', 'POST', { flexera: { enabled: $('wFx').checked } }).catch(() => null);
    if (r) settings = r.settings;
    tick();
  });
  $('wLocal').addEventListener('change', async () => {
    await api('/api/settings', 'POST', { localNotifications: $('wLocal').checked }).catch(() => {});
    tick();
  });
  $('wBack2').addEventListener('click', () => wGo(1));
  $('wNext2').addEventListener('click', () => wGo(3));
  $('wBack3').addEventListener('click', () => wGo(2));
  $('wNext3').addEventListener('click', () => wGo(4));
  $('wBack4').addEventListener('click', () => wGo(3));
  $('wNext4').addEventListener('click', () => wGo(5));
  $('wBack5').addEventListener('click', () => wGo(4));
  $('wAlerts').addEventListener('click', async () => { await toggleAlerts(); wAlertsState(); });
  $('wFinish').addEventListener('click', finishWelcome);
  $('wSkip').addEventListener('click', finishWelcome);
  // Settings → Run setup again: the same steps, with what's already set filled in
  $('btnRerunSetup').addEventListener('click', () => { closeSettings(); showWelcome(); });

  // ---- Settings → Diagnostics: is everything running? (uses the numbers window)
  async function openDiagnostics() {
    closeSettings();
    $('statsTitle').textContent = 'Diagnostics'; $('statsSub').textContent = 'What ORBIT is doing, and anything that went wrong lately';
    $('statsBody').innerHTML = '<div class="skel"></div><div class="skel"></div>'; $('stats').hidden = false;
    let d; try { d = await api('/api/diagnostics'); } catch (e) { d = { error: /not found/i.test(e.message) ? 'Quit ORBIT from the tray and reopen it to use Diagnostics.' : e.message }; }
    if (d.error) { $('statsBody').innerHTML = `<p class="err small">${esc(d.error)}</p>`; return; }
    const when = (iso) => (iso ? `${new Date(iso).toLocaleString(undefined, { weekday: 'short', day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' })}` : '–');
    const st = (ok, text) => `<span class="dg-st ${ok ? 'ok' : 'bad'}">${esc(text)}</span>`;
    const rows = (list) => list.map((x) => `<tr><td>${esc(x.name)}</td><td>${x.ready ? st(!x.error && x.status !== 'late', x.error ? 'Error' : x.status || '–') : '<span class="muted">Not set up</span>'}</td><td>${esc(when(x.checkedAt))}</td><td class="muted small">${esc(x.error || '')}</td></tr>`).join('');
    S.diagText = [`ORBIT diagnostics, ${new Date().toLocaleString()}`, `${d.version}. Started ${when(d.started)}. Last refresh ${when(d.lastRefresh)}.`,
      `Microsoft: ${d.microsoft.status}${d.microsoft.error ? ' (' + d.microsoft.error + ')' : ''}`, `ServiceNow: ${d.servicenow.status}${d.servicenow.error ? ' (' + d.servicenow.error + ')' : ''}`,
      d.vpn.needed ? `Work VPN: ${d.vpn.on ? 'on' : 'off'}` : 'Work VPN: not needed', `Next Dedicated check ${when(d.snowNext)}, next Atlas check ${when(d.atlasNext)}.`,
      ...d.snow.map((x) => `Dedicated ${x.name}: ${x.ready ? x.status : 'not set up'}, checked ${when(x.checkedAt)}${x.error ? ', ' + x.error : ''}`),
      ...d.atlas.map((x) => `Atlas ${x.name}: ${x.ready ? x.status : 'not set up'}, checked ${when(x.checkedAt)}${x.error ? ', ' + x.error : ''}`),
      ...(d.apiWarnings || []).map((w) => `Snow Atlas API change: ${w.api} (missing ${w.missing}), seen on ${w.customer} ${when(w.seen)}`),
      '', 'Recent log:', ...(d.log || [])].join('\r\n');
    $('statsBody').innerHTML = `
      <div class="stat-grid">
        <div class="stat"><b>${esc(when(d.started).split(',')[0] || '–')}</b><span>Running since ${esc(when(d.started))}</span></div>
        <div class="stat"><b>${d.microsoft.status === 'signed_in' ? '✓' : '–'}</b><span>Microsoft: ${esc(d.microsoft.status)}</span></div>
        <div class="stat"><b>${d.servicenow.status === 'connected' ? '✓' : '!'}</b><span>ServiceNow: ${esc(d.servicenow.status)}</span></div>
      </div>
      ${d.microsoft.error || d.servicenow.error ? `<p class="small err">${esc([d.microsoft.error, d.servicenow.error].filter(Boolean).join(' · '))}</p>` : ''}
      <p class="small">Last refresh ${esc(when(d.lastRefresh))} · next Dedicated check ${esc(when(d.snowNext))} · next Atlas check ${esc(when(d.atlasNext))}${d.vpn.needed ? ` · work VPN ${d.vpn.on ? 'on' : '<b class="warn">off</b>'}` : ''}</p>
      ${(d.apiWarnings || []).length ? `<h4>Snow Atlas API changes</h4>${d.apiWarnings.map((w) => `<p class="small err">Snow Atlas changed its <b>${esc(w.api)}</b> answer (missing ${esc(w.missing)}), seen on ${esc(w.customer)} ${esc(when(w.seen))}. ORBIT's ${esc(w.affects)} may be wrong until ORBIT is updated.</p>`).join('')}` : ''}
      ${d.snow.length ? `<h4>Dedicated sites</h4><div class="rp-scroll"><table class="rp-table"><tbody>${rows(d.snow)}</tbody></table></div>` : ''}
      ${d.atlas.length ? `<h4>Atlas customers</h4><div class="rp-scroll"><table class="rp-table"><tbody>${rows(d.atlas)}</tbody></table></div>` : ''}
      <h4>Recent log</h4>
      <pre class="dg-log">${esc((d.log || []).slice(-25).join('\n') || 'Nothing logged yet.')}</pre>
      <div class="actions"><button class="btn" id="dgCopy">Copy for support</button><span class="small muted">Full log: ${esc(d.logPath || '')}</span></div>`;
  }
  $('btnDiagnostics').addEventListener('click', openDiagnostics);
  document.addEventListener('click', async (e) => {
    if (!e.target.closest('#dgCopy')) return;
    try { await navigator.clipboard.writeText(S.diagText || ''); caseNote('Copied', 'Diagnostics copied. Paste them into a message or ticket.'); } catch { caseNote("Couldn't copy", 'Your browser blocked the clipboard.'); }
  });

  // ------------------------------------------------------------ share with your team
  $('btnShare').addEventListener('click', async () => {
    const b = $('btnShare'); b.disabled = true; b.textContent = 'Creating…';
    $('shareError').hidden = true; $('shareDone').hidden = true;
    try {
      const r = await api('/api/share', 'POST', {});
      $('shareDone').textContent = `Saved: ${r.path}. Send this file to your team. It's opened in File Explorer for you.`;
      $('shareDone').hidden = false;
    } catch (err) { $('shareError').textContent = err.message; $('shareError').hidden = false; }
    b.disabled = false; b.textContent = 'Create team installer';
  });

  // ------------------------------------------------------------ updates
  // New dashboard files: the page reloads itself (when you're not typing or in a panel), keeping your theme, filters
  // and cleared items. New background code: a bar asks you to restart ORBIT, because only a restart loads it.
  const API_LEVEL = 7;   // background features this page expects; bump when the server side gains something new
  let reloadAt = 0;
  const busy = () => {
    const a = document.activeElement;
    return (a && /^(INPUT|TEXTAREA|SELECT)$/.test(a.tagName)) || !modal.hidden || !$('whatsNew').hidden || !$('search').hidden || !$('welcome').hidden || !$('actPop').hidden;
  };
  function checkVersion(d) {
    const v = d.version;
    $('updateBar').hidden = !(!v || v.level < API_LEVEL || v.restartNeeded);
    if (!v?.web) return;
    if (S.webVersion === undefined) { S.webVersion = v.web; return; }
    if (v.web === S.webVersion || busy()) { reloadAt = 0; return; }
    if (!reloadAt) {
      reloadAt = Date.now() + 2500;
      if (!S.updateToast) { S.updateToast = true; toast({ source: 'summary', title: 'ORBIT updated', detail: 'Reloading to show the latest version…' }); }
    } else if (Date.now() >= reloadAt) location.reload();
  }

  // ------------------------------------------------------------ Customer 360: everything ORBIT knows about one customer
  // Names are matched exactly after tidying ("Adventure Works Ltd (The Adventure Works Group)" and "The Adventure Works Group" both become "adventure works").
  // No guessing between similar names: showing another customer's data would be worse than showing less.
  function baseKey(n) {
    const raw = String(n || '').toLowerCase();
    const k = raw.replace(/\(.*?\)/g, ' ').replace(/&/g, ' and ').replace(/[^a-z0-9 ]+/g, ' ')
      .replace(/\b(the|ltd|limited|plc|llc|inc|incorporated|corp|corporation|co|company|uk|group|holdings?)\b/g, ' ').replace(/\s+/g, ' ').trim();
    return k || raw.trim();
  }
  // A customer's "ServiceNow account" (Contacts and notes, 30 Nov 2026) makes that account name match the customer everywhere:
  // tickets, cases, Customer 360 and reports
  let aliasSrc = null, aliasMap = {};
  function custKey(n) {
    const k = baseKey(n), notes = S.data?.customerNotes;
    if (notes !== aliasSrc) { aliasSrc = notes; aliasMap = {}; Object.entries(notes || {}).forEach(([key, v]) => { if (v?.snAccount) { const a = baseKey(v.snAccount); if (a && a !== key) aliasMap[a] = key; } }); }
    return aliasMap[k] && !(notes && notes[k]) ? aliasMap[k] : k;
  }
  // ---- Customer contacts and notes, and mute: shown and edited in the customer view, kept by ORBIT per customer name
  function customerNotesCard(name, canMute) {
    const nt = notesFor(name), mu = mutedFor(name);
    const row = (label, v) => (v ? `<div class="nt-row"><span>${label}</span><b>${esc(v)}</b></div>` : '');
    return `<div class="c360-card c360-notes" data-notes-for="${esc(name)}">
      <div class="c360-top"><strong>Contacts and notes</strong><button class="link-inline" data-notes-edit>${nt ? 'Edit' : 'Add'}</button></div>
      <div class="nt-view">${nt ? `${row('Customer contact', nt.contact)}${row('Account manager', nt.accountManager)}${row('Renewal owner', nt.renewalOwner)}${nt.softcatRenewal ? row('Softcat service renews', `${ymdText(nt.softcatRenewal)} (${daysTo(nt.softcatRenewal) < 0 ? 'passed' : 'in ' + daysTo(nt.softcatRenewal) + ' days'})`) : ''}${row('ServiceNow account', nt.snAccount)}${nt.snowRenewal ? row('Snow licence renews', `${ymdText(nt.snowRenewal)} (${daysTo(nt.snowRenewal) < 0 ? 'passed' : 'in ' + daysTo(nt.snowRenewal) + ' days'})`) : ''}${nt.licensedQty ? row('Licensed devices', num(nt.licensedQty)) : ''}${nt.notes ? `<p class="nt-notes">${esc(nt.notes).replace(/\n/g, '<br>')}</p>` : ''}<p class="muted small">Updated ${esc(dayText(nt.updated))}</p>` : '<p class="muted small">No contacts or notes yet. They show here and in the OrbPack.</p>'}</div>
      <div class="nt-form" hidden>
        <label class="field"><span>Customer contact</span><input class="nt-contact" maxlength="200" placeholder="Name, email or phone" value="${esc(nt?.contact || '')}"></label>
        <label class="field"><span>Account manager</span><input class="nt-am" maxlength="120" value="${esc(nt?.accountManager || '')}"></label>
        <label class="field"><span>Renewal owner</span><input class="nt-ro" maxlength="120" value="${esc(nt?.renewalOwner || '')}"></label>
        <label class="field"><span>Softcat service renews (managed service and support contract)</span><input class="nt-sr" type="date" value="${esc(nt?.softcatRenewal || '')}"></label>
        <label class="field"><span>ServiceNow account: its number (exact) or name, if it isn't named like this customer</span><input class="nt-sn" maxlength="100" placeholder="e.g. ACCT0000000 or Contoso Ltd" value="${esc(nt?.snAccount || '')}"></label>
        <div class="sw-grid two"><label class="field"><span>Snow licence renews (Dedicated)</span><input class="nt-snr" type="date" value="${esc(nt?.snowRenewal || '')}"></label>
          <label class="field"><span>Licensed devices (Dedicated)</span><input class="nt-qty" type="number" min="1" step="1" value="${esc(nt?.licensedQty ?? '')}"></label></div>
        <label class="field"><span>Notes</span><textarea class="nt-text" rows="3" maxlength="2000">${esc(nt?.notes || '')}</textarea></label>
        <div class="actions"><button class="btn" data-notes-save>Save</button><button class="btn ghost" data-notes-cancel>Cancel</button></div>
      </div>
      ${canMute ? `<div class="mute-line">${mu ? (mu.reason === 'contacted'
          ? `<span class="muted-chip">${esc(mutedText(mu))}</span> ${esc(contactedText(mu))} Hidden from the daily feed until they're back at ${reportLine(S.data?.snow)}% reporting (at most until ${esc(new Date(mu.until).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }))}); the score is unchanged. <button class="link-inline" data-mute="0">Remove</button>`
          : `<span class="muted-chip">${esc(mutedText(mu))}</span> No alerts, and not counted as needing attention. <button class="link-inline" data-mute="0">Unmute</button>`)
        : `<span class="muted small">Known outage or migration? Mute alerts for</span> <button class="chip-btn" data-mute="1">1 day</button><button class="chip-btn" data-mute="7">7 days</button><button class="chip-btn" data-mute="30">30 days</button>
          <span class="muted small">· We reached out and they didn't reply?</span> <button class="chip-btn" data-contacted-open>Contacted, no response…</button>
          <div class="ct-form" hidden>
            <p class="small muted">Hides them from the daily feed (alerts, morning summary, Needs attention) but keeps their score. Clears itself when they're back at ${reportLine(S.data?.snow)}% reporting, or after 90 days. Shown on their report, OrbPack and the Summary as evidence.</p>
            <div class="sw-grid three">
              <label class="field"><span>Contacted on</span><input type="date" class="ct-date" value="${new Date().toISOString().slice(0, 10)}" max="${new Date().toISOString().slice(0, 10)}"></label>
              <label class="field"><span>Case number</span><input class="ct-case" maxlength="40" list="ctCases-${esc(custKey(name))}" placeholder="e.g. CS0012345" autocomplete="off"><datalist id="ctCases-${esc(custKey(name))}">${(S.data ? allTickets(visibleData(S.data)) : []).filter((t) => custKey(t.customer) === custKey(name)).slice(0, 20).map((t) => `<option value="${esc(t.number)}">${esc(t.title || '')}</option>`).join('')}</datalist></label>
              <label class="field"><span>Note (optional)</span><input class="ct-note" maxlength="300" placeholder="e.g. Case auto-closed after 3 reminders"></label>
            </div>
            <div class="actions"><button class="btn" data-contacted-save>Mark as contacted</button><button class="btn ghost" data-contacted-cancel>Cancel</button></div>
          </div>`}</div>` : ''}
      ${isDedicated(name) || nt?.archived ? `<div class="mute-line">${nt?.archived
        ? `<span class="muted-chip">No longer a customer</span> Archived ${esc(ymdText(nt.archived))}: hidden from Technical health, Engagement, alerts and reports (history kept). <button class="link-inline" data-ded-archive="0">Restore</button>`
        : `<span class="muted small">Dedicated customer who has left?</span> <button class="chip-btn" data-ded-archive="1">No longer a customer</button>`}</div>` : ''}
    </div>`;
  }
  // Is this one of the customers on a Dedicated (SPE or hosted) site?
  const isDedicated = (name) => (S.data?.snow?.sites || []).some((s) => (s.customers || []).some((c) => custKey(c.name) === custKey(name)));
  // Save Contacts and notes with some fields changed, keeping the rest as they are
  function saveNotesPatch(name, patch) {
    const nt = notesFor(name) || {};
    return api('/api/customer-notes', 'POST', Object.assign({ name, contact: nt.contact || '', accountManager: nt.accountManager || '', renewalOwner: nt.renewalOwner || '', softcatRenewal: nt.softcatRenewal || '', notes: nt.notes || '' }, patch));
  }
  document.addEventListener('click', async (e) => {
    const card = e.target.closest('[data-notes-for]'); if (!card) return;
    const name = card.dataset.notesFor;
    if (e.target.closest('[data-notes-edit]')) { card.querySelector('.nt-form').hidden = false; card.querySelector('.nt-view').hidden = true; card.querySelector('.nt-contact').focus(); return; }
    if (e.target.closest('[data-notes-cancel]')) { card.querySelector('.nt-form').hidden = true; card.querySelector('.nt-view').hidden = false; return; }
    if (e.target.closest('[data-contacted-open]')) { const f = card.querySelector('.ct-form'); if (f) { f.hidden = false; f.querySelector('.ct-case')?.focus(); } return; }
    if (e.target.closest('[data-contacted-cancel]')) { const f = card.querySelector('.ct-form'); if (f) f.hidden = true; return; }
    const sv = e.target.closest('[data-notes-save]'), mu = e.target.closest('[data-mute]'), ct = e.target.closest('[data-contacted-save]'), ar = e.target.closest('[data-ded-archive]');
    try {
      if (ar) {
        const on = ar.dataset.dedArchive === '1';
        if (on && !confirm(`Archive ${name}? ORBIT stops scoring and alerting on them and hides them from reports. Their history is kept and you can restore them here.`)) return;
        ar.disabled = true;
        const r = await saveNotesPatch(name, { archived: on ? new Date().toISOString().slice(0, 10) : '' });
        if (r.error) { caseNote("Couldn't save", r.error); ar.disabled = false; return; }
        S.data.customerNotes = r.customerNotes;
        caseNote(on ? `${name} archived` : `${name} restored`, on ? 'Hidden from Technical health, Engagement, alerts and reports.' : 'Back in Technical health, Engagement and alerts.');
        loadTech(true); loadEngagement(); openCustomer(name); render(); return;
      }
      if (ct) {
        ct.disabled = true;
        const r = await api('/api/mute', 'POST', { name, reason: 'contacted', contactedOn: card.querySelector('.ct-date').value, caseNumber: card.querySelector('.ct-case').value.trim(), note: card.querySelector('.ct-note').value.trim() });
        if (r.error) { caseNote("Couldn't save", r.error); ct.disabled = false; return; }
        S.data.muted = r.muted;
        caseNote(`${name}: marked as contacted, no response`, `Hidden from the daily feed until they're back at ${reportLine(S.data?.snow)}% reporting (or 90 days). Their score stays as it is.`);
        openCustomer(name); render(); return;
      }
      if (sv) {
        sv.disabled = true;
        const r = await api('/api/customer-notes', 'POST', { name, contact: card.querySelector('.nt-contact').value, accountManager: card.querySelector('.nt-am').value, renewalOwner: card.querySelector('.nt-ro').value, softcatRenewal: card.querySelector('.nt-sr')?.value || '', notes: card.querySelector('.nt-text').value,
          snAccount: card.querySelector('.nt-sn').value.trim(), snowRenewal: card.querySelector('.nt-snr').value || '', licensedQty: card.querySelector('.nt-qty').value || '' });
        if (r.error) { caseNote("Couldn't save", r.error); sv.disabled = false; return; }
        S.data.customerNotes = r.customerNotes;
      } else if (mu) {
        const r = await api('/api/mute', 'POST', { name, days: Number(mu.dataset.mute) });
        if (r.error) { caseNote("Couldn't change", r.error); return; }
        S.data.muted = r.muted;
        caseNote(Number(mu.dataset.mute) ? `${name} muted for ${mu.dataset.mute} day${mu.dataset.mute === '1' ? '' : 's'}` : `${name} unmuted`, Number(mu.dataset.mute) ? 'No alerts for this customer, and it isn\'t counted as needing attention, until then.' : 'Alerts are back on.');
      } else return;
      openCustomer(name); render();
    } catch (err) { caseNote("Couldn't save", /not found/i.test(err.message) ? 'Quit ORBIT from the tray and reopen it to use this.' : err.message); }
  });
  function custLink(name) { return `<button class="cust-link" data-customer="${esc(name)}" title="Open customer view">${esc(name)}</button>`; }
  function allTickets(d) {
    const seen = new Set();
    return (d.snQueues || []).flatMap((q) => q.items).concat(d.tickets || []).filter((t) => !seen.has(t.id) && seen.add(t.id));
  }
  function allCustomers(d) {
    const m = new Map();
    allTickets(d).forEach((t) => { if (t.customer) m.set(custKey(t.customer), t.customer); });
    (d.snow?.sites || []).forEach((s) => (s.customers || []).forEach((c) => { const k = custKey(c.name); if (!m.has(k)) m.set(k, c.name); }));
    (d.atlas?.tenants || []).forEach((t) => m.set(custKey(t.name), t.name));
    return [...m.values()];
  }
  // A name can only be spotted in email text if it's distinctive: "Access" appears in plenty of emails that aren't about them
  const COMMON_NAMES = new Set(['access', 'circle', 'health', 'bank', 'city', 'council', 'national', 'global', 'royal', 'first', 'general', 'central', 'british', 'university', 'trust', 'energy', 'care', 'data', 'services', 'systems', 'solutions', 'technology', 'teams', 'server']);
  function mentionRegex(key) {
    if (key.length < 5 || (!key.includes(' ') && COMMON_NAMES.has(key))) return null;
    return new RegExp('\\b' + key.replace(/[.*+?^${}()|[\]\\]/g, '\\$&').replace(/ /g, '\\s+') + '\\b', 'i');
  }
  // A Dedicated customer's Snow licence (2 Dec 2026): Snow License Manager doesn't hold it, so it's what's typed in Contacts and
  // notes; when nothing is, a clear prompt with a button that opens the form at the date field
  function dedLicenceHtml(name) {
    const nt = notesFor(name), u = dedLicenceUse({ name });
    if (!nt?.snowRenewal) return `<div class="c360-card ded-lic none"><p class="small"><b>No Snow licence date yet.</b> Snow License Manager doesn't hold its own licence, so ORBIT can't read it: add the renewal date and licensed devices once and it shows here, in renewals and in Renewal risk.</p><button class="chip-btn glow" data-snowlic-add>Add Snow licence</button></div>`;
    const n = daysTo(nt.snowRenewal), cls = n < 0 ? 'st-late' : n <= 90 ? 'p2' : 'st-ok';
    return `<div class="c360-card ded-lic"><div class="c360-top"><strong>Renews ${esc(ymdText(nt.snowRenewal))}</strong><span class="tag ${cls}">${n < 0 ? 'Passed ' + -n + ' days ago' : n === 0 ? 'Today' : 'In ' + n + ' days'}</span></div>
      <p class="small muted">${nt.licensedQty ? `${num(nt.licensedQty)} devices licensed${u ? ` · ${num(u.devices)} active devices, ${u.pct}% used` : ''}` : 'Licensed devices not added yet.'} · from Contacts and notes <button class="link-inline" data-snowlic-add>Edit</button></p></div>`;
  }
  $('drawerBody').addEventListener('click', (e) => {
    if (!e.target.closest('[data-snowlic-add]')) return;
    const card = $('drawerBody').querySelector('.c360-notes'); if (!card) return;
    card.querySelector('[data-notes-edit]')?.click(); card.scrollIntoView({ behavior: 'smooth', block: 'start' });
    setTimeout(() => card.querySelector('.nt-snr')?.focus(), 250);
  });
  function openCustomer(name) {
    if (!S.data) return;
    const d = visibleData(S.data), key = custKey(name);
    const tickets = allTickets(d).filter((t) => custKey(t.customer) === key).sort((a, b) => (a.priority || 5) - (b.priority || 5));
    const fxSeen = new Set(), fx = [];
    tickets.forEach((t) => ((S.fxLinks && S.fxLinks.byTicket[t.id]) || []).forEach((c) => { if (!fxSeen.has(c.number)) { fxSeen.add(c.number); fx.push(c); } }));
    const re = mentionRegex(key), hit = (...p) => !!re && re.test(p.join(' '));
    (d.flexera || []).forEach((c) => { if (!fxSeen.has(c.number) && hit(c.title, c.preview)) { fxSeen.add(c.number); fx.push(c); } });
    const atlas = (d.atlas?.tenants || []).filter((t) => custKey(t.name) === key);
    const spe = [];
    (d.snow?.sites || []).forEach((s) => (s.customers || []).forEach((c) => { if (custKey(c.name) === key) spe.push({ site: s.name, siteId: s.id, ...c }); }));
    const sites = (d.snow?.sites || []).filter((s) => custKey(s.name) === key);
    const mails = (d.emails || []).filter((m) => hit(m.title, m.preview, m.from)).slice(0, 6);
    const chats = (d.chats || []).filter((c) => hit(c.name, c.preview)).slice(0, 6);
    const high = tickets.filter((t) => t.priority <= 2).length, replied = tickets.filter((t) => t.customerReplied).length;
    const bad = atlas.filter(atlasAttention).length + sites.filter((x) => x.status === 'late' || x.status === 'error').length;
    const stale = atlas.concat(spe).reduce((n, x) => n + (typeof x.stale === 'number' ? x.stale : 0), 0);
    const tile = (v, l, c) => `<div class="c360-tile${c ? ' ' + c : ''}"><b>${esc(String(v))}</b><span>${l}</span></div>`;
    const ticketRow = (t) => `<button class="c360-row ticket pri${Math.min(5, Math.max(1, t.priority || 5))}" data-preview="t:${esc(t.id)}"><span class="c360-top"><span class="num">${esc(t.number)}</span><span class="when">${esc(whenLine(t))}</span></span><span class="c360-t">${esc(t.title)}</span><span class="facts-line"><span class="pri pri-${Math.min(5, Math.max(1, t.priority || 5))}">${esc(t.priorityText || 'P' + t.priority)}</span>${t.state ? `<span class="fact-sep">·</span><span>${esc(t.state)}</span>` : ''}${t.customerReplied ? '<span class="fact-sep">·</span><span class="fact-replied">↩ Customer replied</span>' : ''}</span></button>`;
    const section = (title, rows) => (rows.length ? `<h4>${title}</h4>${rows.join('')}` : '');
    const statusTag = (map, x) => { const [l, c] = map[x.status] || ['', '']; return l ? `<span class="tag ${c}">${l}</span>` : ''; };
    const anything = tickets.length + fx.length + atlas.length + spe.length + sites.length + mails.length + chats.length;
    const canReport = (atlas.length || spe.length) && (S.data.version?.level || 0) >= 8;
    const body = `<div class="c360">
      ${canReport ? `<p class="c360-actions"><button class="chip-btn" data-report-name="${esc(name)}" title="Inventory health and tickets raised, by week, month, quarter or year">Customer report</button>${(atlas[0] || spe[0]) && S.tech?.scores?.[atlas[0] ? 'atlas:' + atlas[0].id : `spe:${spe[0].siteId}:${spe[0].name}`] ? `<button class="chip-btn glow" data-pack="${esc(atlas[0] ? 'atlas:' + atlas[0].id : `spe:${spe[0].siteId}:${spe[0].name}`)}" title="Both scores, where they sit on the health map, the week's movement, top three actions, renewals and cases, on one A4 page">Health summary (1 page)</button>` : ''}</p>` : ''}
      ${(S.data.version?.level || 0) >= 12 ? customerNotesCard(name, !!(atlas.length || spe.length)) : ''}
      <div class="c360-tiles">${tile(tickets.length, 'Open cases')}${tile(high, 'P1–P2', high ? 'hot' : '')}${tile(replied, 'Replied', replied ? 'warm' : '')}${tile(bad || stale ? (bad ? bad + '!' : num(stale)) : '✓', bad ? 'Snow problems' : stale ? 'Not scanned' : 'Snow', bad ? 'hot' : '')}</div>
      ${section('Snow Atlas', atlas.map((t) => `<div class="c360-card"><div class="c360-top"><strong>${esc(regionName(atlasRegion(t.host)))}</strong>${statusTag(ATLAS_STATUS, t)}${raiseCaseBtn(t)}</div>
        ${typeof t.total === 'number' ? `<div class="snow-stats"><span><b>${num(t.total)}</b> computers</span><span><b>${num(t.recent)}</b> scanned recently</span><span class="${t.stale ? 'warn' : ''}"><b>${num(t.stale)}</b> not scanned</span></div>` : ''}
        ${t.error ? `<div class="preview err">${esc(t.error)}</div>` : ''}${t.ready ? sparkline('atlas:' + t.id, 'Scanned per day') : ''}${licenceBlock(t.licence)}${auditBlock(t.audit)}</div>`))}
      ${section('Dedicated', spe.map((c) => `<div class="c360-card c360-line${isBadCust(c) ? (caseFor(c.name) ? ' raised' : ' bad') : ''}"><strong>${esc(c.site)}</strong><span>${isBadCust(c) ? `<b>${pctOf(c)}%</b> · ` : ''}<b>${num(c.stale)}</b> of ${num(c.total)} not inventoried</span>${snowCaseBtn(c.siteId, c)}</div>`).concat(sites.map((s) => `<div class="c360-card"><div class="c360-top"><strong>${esc(s.name)}</strong>${statusTag(SNOW_STATUS, s)}</div>${typeof s.total === 'number' ? `<div class="snow-stats"><span><b>${num(s.total)}</b> devices</span><span class="${s.stale ? 'warn' : ''}"><b>${num(s.stale)}</b> not inventoried</span></div>` : ''}${s.error ? `<div class="preview err">${esc(s.error)}</div>` : ''}</div>`)))}
      ${spe.length && !atlas.length ? `<h4>Snow licence</h4>${dedLicenceHtml(name)}` : ''}
      <div id="c360Cases">${section('ServiceNow cases', tickets.map(ticketRow))}</div>
      ${section('Flexera cases', fx.map((c) => `<button class="c360-row" data-preview="fx:${esc(c.number)}"><span class="c360-top"><span class="num fx-num">#${esc(c.number)}</span><span class="when">${esc(ago(c.time))}</span></span><span class="c360-t">${esc(c.title)}</span><span class="facts-line"><span>${esc(c.status)}</span></span></button>`))}
      ${section('Mentioned in email', mails.map((m) => `<button class="c360-row" data-href="${esc(safeUrl(m.link))}"><span class="c360-top"><strong>${esc(m.from)}</strong><span class="when">${esc(ago(m.time))}</span></span><span class="c360-t">${esc(m.title)}</span></button>`))}
      ${section('Mentioned in Teams', chats.map((c) => `<button class="c360-row" data-href="${esc(safeUrl(c.link))}"><span class="c360-top"><strong>${esc(c.name)}</strong><span class="when">${esc(ago(c.time))}</span></span><span class="c360-t">${esc(c.preview)}</span></button>`))}
      ${anything ? '' : '<div class="empty"><h3>Nothing linked yet</h3><p>ORBIT has no open cases or Snow data under this customer name.</p></div>'}
    </div>`;
    $('drawerNum').textContent = 'Customer 360'; $('drawerTitle').textContent = name;
    $('drawerBody').innerHTML = body; $('drawer').hidden = false;
    // Their open cases straight from ServiceNow (30 Nov 2026): your queues only hold some of them. Added below the ones already loaded.
    if ((S.data.version?.level || 0) >= 12 && snLiveNow()) {
      const ask = (S.c360Ask = (S.c360Ask || 0) + 1);
      api('/api/customer-cases?name=' + encodeURIComponent(name)).then((r) => {
        const box = $('c360Cases'); if (!box || ask !== S.c360Ask || r?.error) return;
        const have = new Set(tickets.map((t) => t.number)), extra = (r.cases || []).filter((c) => !have.has(c.number));
        if (!extra.length) return;
        const row = (c) => { const p = Number(String(c.priority).match(/\d/)?.[0]) || 5; return `<button class="c360-row ticket pri${p}" data-href="${esc(safeUrl(c.link))}"><span class="c360-top"><span class="num">${esc(c.number)}</span><span class="when">${c.updated ? 'upd ' + esc(ago(c.updated.replace(' ', 'T') + 'Z')) : ''}</span></span><span class="c360-t">${esc(c.title)}</span><span class="facts-line"><span class="pri pri-${p}">${esc(c.priority || '')}</span>${c.state ? `<span class="fact-sep">·</span><span>${esc(c.state)}</span>` : ''}</span></button>`; };
        box.innerHTML = section(`ServiceNow cases <span class="muted small">${tickets.length + extra.length} open</span>`, tickets.map(ticketRow).concat(extra.map(row)));
        const tl = $('drawerBody').querySelector('.c360-tiles .c360-tile b'); if (tl) tl.textContent = String(tickets.length + extra.length);
        $('drawerBody').querySelector('.c360 > .empty')?.remove();
      }).catch(() => { });
    }
  }

  // ------------------------------------------------------------ launch sequence: once each time the ORBIT window opens
  let launching = !sessionStorage.getItem('orbit.launched') && localStorage.getItem('orbit.launch') !== 'off' && !matchMedia('(prefers-reduced-motion: reduce)').matches;
  sessionStorage.setItem('orbit.launched', '1');
  if (!launching) document.documentElement.classList.remove('launching');   // boot.js's cover, if it guessed differently
  const launchStart = Date.now();
  let launchLit = false;
  function endLaunch() {
    if (!launching) return;
    launching = false;
    const l = $('launch'); l.classList.add('out');
    setTimeout(() => { document.documentElement.classList.remove('launching'); l.hidden = true; if (S.data) maybeWhatsNew(S.data); }, 480);
  }
  function launchReady(d) {
    if (!launching || launchLit) return;
    launchLit = true;
    if (!d.setupComplete && !d.demo) { endLaunch(); return; }   // first-time setup has its own welcome
    $('launchName').textContent = d.appName || 'ORBIT';
    // Test (30 Nov 2026): a greeting and one progress line instead of the list of apps
    $('launchGreet').textContent = 'ORBIT is preparing to take off…';
    $('launchGreet').classList.add('show');
    const wait = Math.max(0, 3000 - (Date.now() - launchStart));
    setTimeout(() => { $('launchBar').classList.add('done'); setTimeout(endLaunch, 700); }, wait);
  }
  if (launching) {
    $('launch').hidden = false;
    requestAnimationFrame(() => requestAnimationFrame(() => $('launchBar').classList.add('go')));
    $('launch').addEventListener('click', endLaunch);
    setTimeout(endLaunch, 8000);   // never hold the dashboard up, even if the first refresh is slow
  }
  $('fLaunch').checked = localStorage.getItem('orbit.launch') !== 'off';
  $('fLaunch').addEventListener('change', () => localStorage.setItem('orbit.launch', $('fLaunch').checked ? 'on' : 'off'));

  // ------------------------------------------------------------ Inbox and Teams: one column, two tabs
  function showComms(src) {
    $('comms').dataset.show = src;
    document.querySelectorAll('.comms-tabs .tab').forEach((b) => b.classList.toggle('on', b.dataset.comms === src));
    document.querySelectorAll('.ct[data-ct]').forEach((b) => { if (b.dataset.ct === src) b.classList.remove('hot'); });
    try { localStorage.setItem('orbit.comms', src); } catch { }
  }
  document.addEventListener('click', (e) => { const b = e.target.closest('[data-comms]'); if (b) showComms(b.dataset.comms); });
  try { const c = localStorage.getItem('orbit.comms'); if (c === 'chat' || c === 'email') showComms(c); } catch { }

  // ------------------------------------------------------------ Customer engagement (Snow Atlas)
  // Red under 50, amber 50-74, green 75+. Shown on the Engagement page and the new layout's pages.
  const ENG = { data: null };
  // SPE (Dedicated, Snow License Manager) customers: scored on data health only (30 Nov 2026)
  // Hosted (30 Nov 2026): the customer's own Snow License Manager that Softcat hosts; scored the same way as SPE
  const speTag = (c) => c?.kind === 'spe' ? ` <span class="spe-tag${c.hosted ? ' hosted' : ''}" title="${c.hosted ? 'Hosted by us' : 'SPE'}${c.siteName ? ' (' + esc(c.siteName) + ')' : ''}, Snow License Manager: scored on inventory, licences, agreements and set-up only">${c.hosted ? 'Hosted' : 'SPE'}</span>` : '';
  const platOf = (c) => c?.kind !== 'spe' ? 'atlas' : c.hosted ? 'hosted' : 'spe';
  async function loadEngagement() { const r = await api('/api/engagement').catch(() => null); if (r) { ENG.data = r; drawEngagement(); } }
  // The Engagement page's ↻ button (moved there from the old dashboard's engagement list, 10 Dec 2026) and the page itself
  function drawEngagement() {
    const d = ENG.data; if (!d) return;
    $('engCheckBtn').classList.toggle('reading', !!d.checking);
    $('engCheckBtn').title = d.checking ? 'Reading everyone\'s engagement now…' : 'Read everyone\'s engagement now';
    if (d.checking && !engWatch && typeof watchEngagement === 'function') watchEngagement();
    if (!$('engPage').hidden) drawEngPage();
  }

  // ---------- Engagement page (all customers) and one customer's dashboard
  const BAND_COL = { red: '#ff6b7f', amber: '#f5cf4a', green: '#36d399', none: '#8a84a0' };
  const EP = { filter: 'all', src: 'all', sort: 'score', q: '' };
  function scoreRing(score, band, size = 52) {
    const r = size / 2 - 5, c = 2 * Math.PI * r, v = score == null ? 0 : Math.max(0, Math.min(100, score));
    return `<svg class="ep-ring" viewBox="0 0 ${size} ${size}" style="width:${size}px;height:${size}px"><circle cx="${size / 2}" cy="${size / 2}" r="${r}" fill="none" stroke="rgba(255,255,255,.08)" stroke-width="5"/>
      <circle cx="${size / 2}" cy="${size / 2}" r="${r}" fill="none" stroke="${BAND_COL[band || 'none']}" stroke-width="5" stroke-linecap="round" stroke-dasharray="${(c * v / 100).toFixed(1)} ${c.toFixed(1)}" transform="rotate(-90 ${size / 2} ${size / 2})"/>
      <text x="50%" y="50%" text-anchor="middle" dominant-baseline="central">${score == null ? '–' : score}</text></svg>`;
  }
  const trendHtml = (t) => t == null ? '<span class="muted">No trend yet</span>' : `<span class="${t > 0 ? 'trend-up' : t < 0 ? 'trend-down' : 'muted'}">${t > 0 ? '▲ +' : t < 0 ? '▼ ' : '● '}${t} in a month</span>`;
  async function openEngPage() {
    $('engPage').hidden = false;
    if (!ENG.data) await loadEngagement();
    drawEngPage();
  }
  function drawEngPage() {
    const all = ENG.data?.customers || [], q = EP.q.trim().toLowerCase();
    const scored = all.filter((c) => c.score != null);
    const avg = scored.length ? Math.round(scored.reduce((s, c) => s + c.score, 0) / scored.length) : null;
    const n = (b) => scored.filter((c) => c.band === b).length;
    const nP = (k) => all.filter((c) => platOf(c) === k).length;
    $('epSub').textContent = `${num(all.length)} customers (${num(nP('atlas'))} Snow Atlas, ${num(nP('spe'))} SPE${nP('hosted') ? `, ${num(nP('hosted'))} hosted` : ''}) · read once a day · SPE and hosted are scored on data health only · click one for its dashboard`;
    const w = (b) => scored.length ? (100 * n(b) / scored.length).toFixed(1) : 0;
    $('epSummary').innerHTML = `<div class="ep-stat"><b>${avg ?? '–'}</b><span>Average score</span></div>
      <div class="ep-stat red"><b>${n('red')}</b><span>Red (under 50)</span></div><div class="ep-stat amber"><b>${n('amber')}</b><span>Amber (50–74)</span></div><div class="ep-stat green"><b>${n('green')}</b><span>Green (75+)</span></div>
      <div class="ep-stat ep-dist"><span>Spread</span><div class="ep-bar"><i class="r" style="width:${w('red')}%"></i><i class="a" style="width:${w('amber')}%"></i><i class="g" style="width:${w('green')}%"></i></div><span>${scored.filter((c) => (c.trend ?? 0) < 0).length} falling · ${scored.filter((c) => (c.trend ?? 0) > 0).length} rising</span></div>`;
    // Renewal risk for everyone scored: a stat, the radar, and the most at risk with their reasons
    all.forEach((c) => { c.risk = riskFor(c); });
    const risky = all.filter((c) => c.risk && c.risk.level !== 'low' && !c.muted).sort((a, b) => b.risk.priority - a.risk.priority);
    $('epSummary').insertAdjacentHTML('afterbegin', `<div class="ep-stat risk"><b style="color:#ff8a96" data-count="${all.filter((c) => c.risk?.level === 'high').length}">0</b><span>High risk of not renewing</span></div>`);
    const scoredR = all.filter((c) => c.risk);
    const rrSig = scoredR.map((c) => `${c.id}:${c.score}:${c.risk.days}:${c.risk.level}:${c.risk.risk}`).join('|') + '|' + HM.anon, keepMap = RRV && RRV.sig === rrSig ? $('rrMap') : null;
    $('epRisk').innerHTML = scoredR.length ? `<div class="ed-card rr-card" style="--i:0"><h3>Risk of not renewing<span class="sub">engagement against time to their next renewal (Snow Atlas or Softcat service) · bigger dot, more likely not to renew · point at a dot for details</span></h3><div class="rr3-host" id="rrMap"></div></div>
      <div class="ed-card rr-list" style="--i:1"><h3>Most likely not to renew<span class="sub">${risky.length} customer${risky.length === 1 ? '' : 's'}</span></h3>${risky.length ? risky.slice(0, 6).map((c) => `<button class="rr-item ${c.risk.level}" data-ep="${esc(c.id)}">
        <span class="rr-score" style="--rc:${RISK_COL[c.risk.level]}" title="${RISK_TXT[c.risk.level]}">${RISK_SHORT[c.risk.level]}</span><span class="rr-main"><b>${esc(c.name)}</b><span>${c.risk.reasons.slice(0, 2).map((r) => esc(r.t)).join(' · ')}</span></span>
        <span class="rr-days">${c.risk.days == null ? '' : c.risk.days < 0 ? 'renewal passed' : c.risk.days + 'd'}</span></button>`).join('') : '<p class="muted small">No one stands out. Nice.</p>'}</div>` : '';
    if (scoredR.length) { if (keepMap) $('rrMap').replaceWith(keepMap); else requestAnimationFrame(() => rrPlot($('rrMap'), scoredR, rrSig)); }
    animateIn($('engPage'));
    $('epFilters').querySelectorAll('[data-f]').forEach((b) => b.classList.toggle('on', b.dataset.f === EP.filter));
    $('epSrc').querySelectorAll('[data-src]').forEach((b) => b.classList.toggle('on', b.dataset.src === EP.src));
    const srcOk = (c) => EP.src === 'all' || platOf(c) === EP.src;
    const match = (c) => srcOk(c) && (EP.filter === 'all' || (EP.filter === 'risk' ? !!(c.risk && c.risk.level !== 'low') : EP.filter === 'none' ? c.score == null : EP.filter === 'down' ? (c.trend ?? 0) < 0 : c.band === EP.filter));
    const list = all.filter((c) => match(c) && (!q || c.name.toLowerCase().includes(q)))
      .sort((a, b) => EP.sort === 'name' ? a.name.localeCompare(b.name) : EP.sort === 'trend' ? (a.trend ?? 0) - (b.trend ?? 0) : (a.score ?? 101) - (b.score ?? 101) || a.name.localeCompare(b.name));
    $('epGrid').innerHTML = list.length ? list.map((c) => {
      const band = c.score == null ? 'none' : c.band, step = c.next?.steps?.[0];
      return `<button class="cp-tile ep-tile ${band}" data-ep="${esc(c.id)}" title="Open ${esc(c.name)}'s engagement dashboard">
        <span class="cp-top">${scoreRing(c.score, band)}<span class="cp-name"><b>${esc(c.name)}${speTag(c)}</b><em>${c.score == null ? (c.pending ? 'Waiting for the first daily read' : 'Not enough data yet') : `<span class="band-chip ${band}">${band}</span>${c.partial ? ' · partial' : ''}${c.muted ? ' · muted' : ''}`}</em></span></span>
        ${c.capped ? `<span class="cap-note small">⚠ Held at ${c.capped.to}: ${esc(c.capped.why.replace(/^Only /, 'only ').replace(/ of their computers are reporting into .*$/, ' reporting'))}</span>` : ''}
        <span class="ep-step">${step ? `To ${esc(c.next.band)}: ${esc(step.text)} <b>+${step.points}</b>` : c.win ? esc(c.win) : c.score != null ? 'Nothing to improve' : ''}</span>
        <span class="ep-meta">${trendHtml(c.trend)}<span>${c.risk && c.risk.level !== 'low' ? `<span class="risk-chip ${c.risk.level}" title="${RISK_TXT[c.risk.level]}">Not renewing: ${RISK_SHORT[c.risk.level]}</span>` : c.next ? `${c.next.gap} to ${esc(c.next.band)}` : ''}</span></span></button>`;
    }).join('') : '<div class="empty"><h3>No customers here</h3><p>Try another filter or search.</p></div>';
  }
  $('epClose').addEventListener('click', () => { $('engPage').hidden = true; });
  $('epFilters').addEventListener('click', (e) => { const b = e.target.closest('[data-f]'); if (b) { EP.filter = b.dataset.f; drawEngPage(); } });
  $('epSrc').addEventListener('click', (e) => { const b = e.target.closest('[data-src]'); if (b) { EP.src = b.dataset.src; drawEngPage(); } });
  $('epSort').addEventListener('change', (e) => { EP.sort = e.target.value; drawEngPage(); });
  $('epSearch').addEventListener('input', (e) => { EP.q = e.target.value; drawEngPage(); });
  $('engPage').addEventListener('click', (e) => { const t = e.target.closest('[data-ep]'); if (t) openEngDash(t.dataset.ep); });

  // The Technical health report's engagement section (Snow Atlas customers with a score): score, band, trend and the next steps
  function rpEngagement(name) {
    const c = (ENG.data?.customers || []).find((x) => custKey(x.name) === custKey(name));
    if (!c || c.score == null) return '';
    const band = c.band, steps = (c.next?.steps?.length ? c.next.steps : (c.actions || [])).slice(0, 3);
    return `<h4>Customer engagement</h4><div class="rp-eng ${band}"><div class="rp-eng-top">${scoreRing(c.score, band, 64)}
      <div><span class="band-chip ${band}">${band}</span> ${trendHtml(c.trend)}<p class="small muted" style="margin:6px 0 0">${c.next ? `${c.next.gap} points to ${esc(c.next.band)}` : 'In the top band'}${c.partial ? ' · partial score' : ''}</p></div>
      <button class="chip-btn" data-eng-open="${esc(c.id)}">Open engagement dashboard</button></div>
      ${steps.length ? `<ol class="ed-steps">${steps.map((s) => `<li><span>${esc(s.text)}</span><span class="pts">+${s.points}</span></li>`).join('')}</ol>` : ''}</div>`;
  }
  document.addEventListener('click', (e) => { const b = e.target.closest('[data-eng-open]'); if (b) { $('report').hidden = true; openEngDash(b.dataset.engOpen); } });

  // ---------- Renewals (Rob, 25 Nov 2026): only Softcat's Asset Intelligence service and the customer's Flexera / Snow licences.
  // Customer software agreements and Oracle Java are no longer read or shown. Built from Contacts and notes (Softcat date) and
  // each Snow Atlas customer's licence details, so nothing extra is read.
  const COM = { filter: '90', q: '' };
  const tenantFor = (name) => (S.data?.atlas?.tenants || []).find((t) => custKey(t.name) === custKey(name)) || null;
  // Every customer with a renewal date: Snow Atlas customers, plus anyone with a Softcat date in Contacts and notes
  function renewalCustomers() {
    const seen = new Map();
    (S.data?.atlas?.tenants || []).forEach((t) => seen.set(custKey(t.name), { name: t.name, tenant: t }));
    Object.values(S.data?.customerNotes || {}).forEach((n) => { if (n?.softcatRenewal && n.name && !seen.has(custKey(n.name))) seen.set(custKey(n.name), { name: n.name, tenant: null }); });
    return [...seen.values()];
  }
  // Kept for the Engagement dashboard, value tiles and monthly summary: the same Softcat + Flexera renewals, no Java
  const comFor = (name) => ({ renewals: renewalsFor(name, tenantFor(name)).map((r) => ({ ends: r.ends, name: r.name, kind: r.kind, vendor: r.kind, cost: null })), java: null });
  async function loadCommercial() {
    if (!$('campPage').hidden) drawCampPage();
  }
  const moneyFmt = (v, cur) => { if (v == null) return ''; try { return new Intl.NumberFormat('en-GB', { style: 'currency', currency: cur || 'GBP', maximumFractionDigits: 0 }).format(v); } catch { return num(Math.round(v)) + (cur ? ' ' + cur : ''); } };
  function renDateCls(n) { return n < 0 ? 'past' : n <= 30 ? 'now' : n <= 90 ? 'soon' : 'later'; }

  // ------------------------------------------------------------ Campaigns and renewal risk (26 Nov 2026, preview)
  // Campaigns: the same problem across many customers, so one piece of work covers them all. Built only from what ORBIT already has
  // (Technical health problems, licence use, renewals, Engagement sign-ins). Each customer has a ready email to copy (ORBIT never
  // sends email) and, for technical problems, Raise case.
  const CM = { tab: 'camp', open: new Set() };
  const engFor = (name) => (ENG.data?.customers || []).find((c) => custKey(c.name) === custKey(name)) || null;
  function campCustomers() {
    const scores = S.tech?.scores || {}, out = [];
    (S.data?.atlas?.tenants || []).forEach((t) => out.push({ key: 'atlas:' + t.id, name: t.name, tenant: t, tech: scores['atlas:' + t.id] || null }));
    Object.keys(scores).filter((k) => k.startsWith('spe:')).forEach((k) => { const m = k.match(/^spe:[^:]+:(.+)$/); if (m) out.push({ key: k, name: m[1], tenant: null, tech: scores[k] }); });
    return out;
  }
  const nextRenewal = (c) => renewalsFor(c.name, c.tenant).find((r) => daysLeft(r.ends) >= 0) || null;
  const issuesWhere = (c, f) => (c.tech?.issues || []).filter(f);
  const fromIssues = (f) => (c) => { const l = issuesWhere(c, f); return l.length ? l.map((i) => i.text).join('; ') : null; };
  const SIGN = '\n\nKind regards';
  const CAMPAIGNS = [
    { id: 'lapsed', title: 'Licences ended: still a customer?', level: 'red', test: (c) => (c.tenant?.lapsed ? `All Snow Atlas licences ended ${lapsedDate(c.tenant) || c.tenant.lapsed}` : null), how: 'Archive or keep each one from the Snow Atlas panel.' },
    { id: 'reporting', title: 'Devices not reporting', level: 'red', tech: true, test: fromIssues((i) => /Snow agents reporting|closer to 100%/.test(i.do)), how: 'Send each customer their devices-not-reporting list.',
      email: (c, d) => `Hi,\n\nWe've noticed that in your Snow Atlas ${d}. Devices that stop reporting drop out of your licence position and reports.\n\nCould you check the Snow agent is running on them? I can send you the list of devices not reporting.${SIGN}` },
    { id: 'noscans', title: 'No new inventory arriving', level: 'red', tech: true, test: fromIssues((i) => /^No new scans|DUJ hasn't run/.test(i.text)), how: 'Check agents, Extender and (Dedicated) the DUJ.',
      email: () => `Hi,\n\nNo new inventory has arrived in your Snow environment recently. Could you check your Snow agents and Extender are able to send data? Happy to help look into it.${SIGN}` },
    { id: 'extdown', title: 'Snow Extender not running', level: 'red', tech: true, test: fromIssues((i) => /Extender service/.test(i.do)), how: 'The Extender service on the customer\'s server needs checking.',
      email: (c, d) => `Hi,\n\nYour Snow Extender isn't running properly (${d}), so some of your inventory and connector data won't be reaching Snow Atlas.\n\nCould you check the Snow Extender service on its server is running?${SIGN}` },
    { id: 'extold', title: 'Snow Extender out of date', level: 'amber', tech: true, test: fromIssues((i) => /Upgrade the Snow Extender/.test(i.do)), how: 'Offer an Extender upgrade.',
      email: (c, d) => `Hi,\n\nYour Snow Extender is on an older release (${d}). Upgrading keeps discovery and connectors supported and picks up Flexera's fixes. Shall we plan the upgrade together?${SIGN}` },
    { id: 'conn', title: 'SaaS connectors failing', level: 'red', tech: true, test: fromIssues((i) => /connector/i.test(i.do)), how: 'Usually expired credentials: the customer re-enters them in Snow Atlas.',
      email: (c, d) => `Hi,\n\nSome of your Snow Atlas connectors are failing: ${d}.\n\nThis is usually expired or changed credentials. Could you re-enter or renew them in Snow Atlas (Settings > SaaS connectors)? Until then, those applications' users and costs won't update.${SIGN}` },
    { id: 'agents', title: 'Old Snow agents', level: 'amber', tech: true, test: fromIssues((i) => /^Update the Snow agent|^Upgrade these agents/.test(i.do)), how: 'Plan an agent update with the customer.',
      email: (c, d) => `Hi,\n\nIn your estate, ${d}. Updating the Snow agent keeps inventory accurate and supported. Shall we plan the update?${SIGN}` },
    { id: 'over', title: 'Over their device licence', level: 'amber', test: (c) => { const u = useFor(c); return u?.state === 'over' ? `${u.pct}% of ${num(u.qty)} licences used${u.stale ? `, ${num(u.stale)} devices not scanned for 7+ days${u.after != null ? ` (about ${u.after}% once retired)` : ''}` : ''}` : null; }, how: 'Mostly stale devices: retiring them brings it down before anyone talks true-up.',
      email: (c, d) => `Hi,\n\n${c.tenant ? 'Snow Atlas' : 'Snow License Manager'} is counting more devices than you're licensed for (${d}). Many of these are devices that haven't been seen for a while, and retiring them in ${c.tenant ? 'Snow Atlas' : 'Snow License Manager'} would bring the count down.\n\nShall we go through the list together?${SIGN}` },
    { id: 'quarantine', title: 'Quarantine management not set up', level: 'amber', test: (c) => { const e = engFor(c.name); if (!e || (c.tenant ? e.kind === 'spe' : e.kind !== 'spe')) return null; const a = (e.actions || []).find((x) => /Quarantine management/.test(x.text || '')); return a ? a.text : null; },
      how: 'Old computers pile up, dragging inventory down and pushing licence use up. Quarantine after 60 days without a scan, then delete or archive 30 days later.',
      email: (c) => `Hi,\n\nWe've noticed computers that haven't been seen for a long time are staying in your ${c.tenant ? 'Snow Atlas' : 'Snow License Manager'}. They lower your inventory figures and count towards your licence.\n\nCould we set up Quarantine management together? We'd suggest quarantining computers after 60 days without a scan, then deleting or archiving them 30 days later.${SIGN}` },
    { id: 'under', title: 'Lots of device licences unused', level: 'info', test: (c) => { const u = useFor(c); return u?.state === 'under' ? `${u.pct}% of ${num(u.qty)} licences used` : null; }, how: 'A value conversation: bring more devices in, or right-size at renewal.',
      email: (c, d) => `Hi,\n\nYou're using ${d} in ${c.tenant ? 'Snow Atlas' : 'Snow License Manager'}. Are there devices or sites not yet reporting in that we could bring in, so you get full value from your licences?${SIGN}` },
    { id: 'renew', title: 'Renewing in the next 90 days', level: 'amber', test: (c) => { const r = nextRenewal(c); return r && daysLeft(r.ends) <= 90 ? `${r.name} (${r.kind}) renews ${new Date(r.ends + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })}, in ${daysLeft(r.ends)} days` : null; }, how: 'Book a renewal review. See the Renewal risk tab for who needs it most.',
      email: (c, d) => `Hi,\n\n${d.replace(/^(.*?) \((\w+)\) renews (.*?), in (\d+) days$/, 'Your $1 renews on $3')}. Could we book a short review of how Snow Atlas is working for you before then?${SIGN}` },
    { id: 'quiet', title: 'Nobody from the customer signing in', level: 'amber', test: (c) => { if (!c.tenant) return null; const e = engFor(c.name); return e?.signals && e.signals.customerSignIns === 0 ? `No sign-ins by their own people in 30 days${e.signals.signIns ? ` (${e.signals.signIns} by Softcat or partners)` : ''}` : null; }, how: 'Offer a refresher on the reports that matter to them.',
      email: () => `Hi,\n\nWe noticed nobody from your team has signed in to Snow Atlas in the last 30 days. Would a short session on the reports most useful to you help? Happy to set one up.${SIGN}` }];
  function campaignRows() {
    const cs = campCustomers();
    // A customer on both Atlas and a Dedicated site shows once per campaign unless the two have different problems
    return CAMPAIGNS.map((g) => { const seen = new Set(); return { g, rows: cs.map((c) => ({ c, d: g.test(c) })).filter((x) => { if (!x.d) return false; const k = custKey(x.c.name) + '|' + x.d; if (seen.has(k)) return false; seen.add(k); return true; }).sort((a, b) => a.c.name.localeCompare(b.c.name)) }; });
  }
  // Renewal risk: everyone renewing in the next 90 days, scored on what tends to go wrong at renewal
  function riskRows() {
    const seen = new Set();
    return campCustomers().filter((c) => { const k = custKey(c.name); if (seen.has(k)) return false; seen.add(k); return true; }).map((c) => {
      const r = nextRenewal(c); if (!r || daysLeft(r.ends) > 90) return null;
      const e = engFor(c.name), u = useFor(c), why = []; let pts = 0;
      const add = (n, s) => { pts += n; why.push(s); };
      if (c.tech?.band === 'red') add(3, `Technical health red (${c.tech.score})`); else if (c.tech?.band === 'amber') add(1, `Technical health amber (${c.tech.score})`);
      if (e?.band === 'red') add(3, `Engagement red (${e.score})`); else if (e?.band === 'amber') add(1, `Engagement amber (${e.score})`);
      if (e?.trend != null && e.trend <= -5) add(1, `Engagement down ${-e.trend} in a month`);
      if (e?.signals && e.signals.customerSignIns === 0) add(2, 'Nobody from the customer signed in for 30 days');
      if ((c.tech?.issues || []).some((i) => i.level === 'red')) add(1, `${(c.tech.issues || []).filter((i) => i.level === 'red').length} red technical problem(s)`);
      if (u?.state === 'under') add(1, `Only ${u.pct}% of licences used`);
      if (u?.state === 'over') add(1, `${u.pct}% of licences used (true-up risk)`);
      return { c, r, e, pts, why, level: pts >= 5 ? 'high' : pts >= 3 ? 'medium' : 'low' };
    }).filter(Boolean).sort((a, b) => b.pts - a.pts || a.r.ends.localeCompare(b.r.ends));
  }
  function drawCampPage() {
    $('cmTabs').querySelectorAll('[data-t]').forEach((b) => b.classList.toggle('on', b.dataset.t === CM.tab));
    if (CM.tab === 'risk') {
      const rows = riskRows();
      $('cmSub').textContent = 'Everyone renewing in the next 90 days (Softcat and Flexera dates), ranked by what tends to go wrong at renewal · click a customer for their report';
      $('cmSummary').innerHTML = `<div class="ep-stat red"><b>${rows.filter((x) => x.level === 'high').length}</b><span>High risk</span></div><div class="ep-stat amber"><b>${rows.filter((x) => x.level === 'medium').length}</b><span>Medium</span></div><div class="ep-stat green"><b>${rows.filter((x) => x.level === 'low').length}</b><span>Low</span></div><div class="ep-stat"><b>${rows.length}</b><span>Renewing in 90 days</span></div>`;
      $('cmBody').innerHTML = rows.length ? `<table class="rp-table cm-risk"><thead><tr><th>Risk</th><th>Customer</th><th>Renews</th><th>Technical</th><th>Engagement</th><th>Why</th></tr></thead><tbody>${rows.map((x) => `<tr data-cm-cust="${esc(x.c.name)}">
        <td><span class="cm-risk-chip ${x.level}">${x.level}</span></td><td><b>${esc(x.c.name)}</b></td>
        <td>${esc(new Date(x.r.ends + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: '2-digit' }))} <span class="muted small">in ${daysLeft(x.r.ends)}d · ${esc(x.r.kind)}</span></td>
        <td>${x.c.tech?.score != null ? `<span class="score-${scoreCls(x.c.tech.score)}">${x.c.tech.score}</span>` : '–'}</td>
        <td>${x.e?.score != null ? `${x.e.score}${x.e.trend ? ` <span class="muted small">${x.e.trend > 0 ? '▲' : '▼'}${Math.abs(x.e.trend)}</span>` : ''}` : '–'}</td>
        <td class="small">${x.why.length ? esc(x.why.join(' · ')) : '<span class="muted">Nothing worrying</span>'}</td></tr>`).join('')}</tbody></table>` : '<div class="empty"><h3>Nobody renews in the next 90 days</h3><p>Add Softcat renewal dates in Contacts and notes to see them here.</p></div>';
      return;
    }
    const groups = campaignRows(), live = groups.filter((x) => x.rows.length);
    const custs = new Set(live.flatMap((x) => x.rows.map((r) => r.c.name)));
    $('cmSub').textContent = 'The same problem across many customers: one piece of work covers them all · copy an email per customer (ORBIT never sends it) or raise a case';
    $('cmSummary').innerHTML = `<div class="ep-stat"><b>${live.length}</b><span>Issues affecting customers</span></div><div class="ep-stat amber"><b>${custs.size}</b><span>Customers in at least one</span></div>
      <div class="ep-stat red"><b>${live.filter((x) => x.g.level === 'red').reduce((n, x) => n + x.rows.length, 0)}</b><span>Red problems to work through</span></div>`;
    $('cmBody').innerHTML = live.map(({ g, rows }) => `<details class="cm-group ${g.level}" data-cm="${g.id}"${CM.open.has(g.id) ? ' open' : ''}>
        <summary><span class="row-chev" aria-hidden="true"></span><b>${esc(g.title)}</b><em>${rows.length}</em><span class="muted small">${esc(g.how)}</span>
          <button class="chip-btn" data-cm-copylist="${g.id}">Copy list</button></summary>
        <div class="cm-rows">${rows.map(({ c, d }) => `<div class="cm-row"><span class="cm-name" data-cm-cust="${esc(c.name)}">${esc(c.name)}${mutedFor(c.name) ? ' <span class="muted-chip">muted</span>' : ''}</span><span class="cm-detail small">${esc(d)}</span>
          <span class="cm-acts">${g.email ? `<button class="chip-btn" data-cm-email="${g.id}" data-key="${esc(c.key)}">Copy email</button>` : ''}${g.tech ? `<button class="chip-btn" data-raise-tech="${esc(c.key)}">Raise case</button>` : ''}</span></div>`).join('')}</div>
      </details>`).join('') + (groups.length > live.length ? `<p class="rn-note">Nobody in: ${groups.filter((x) => !x.rows.length).map((x) => esc(x.g.title)).join(' · ')}.</p>` : '')
      || '<div class="empty"><h3>No recurring issues right now</h3><p>Every customer is clear of the problems ORBIT looks for.</p></div>';
  }
  async function openCampPage() { $('campPage').hidden = false; if (!ENG.data) await loadEngagement(); if (!S.tech) await loadTech(); drawCampPage(); }
  $('cmClose').addEventListener('click', () => { $('campPage').hidden = true; });
  $('cmTabs').addEventListener('click', (e) => { const b = e.target.closest('[data-t]'); if (b) { CM.tab = b.dataset.t; drawCampPage(); } });
  $('cmBody').addEventListener('toggle', (e) => { const d = e.target; if (d.matches?.('details.cm-group')) { if (d.open) CM.open.add(d.dataset.cm); else CM.open.delete(d.dataset.cm); } }, true);
  $('cmBody').addEventListener('click', (e) => {
    const cl = e.target.closest('[data-cm-copylist]');
    if (cl) { e.preventDefault(); const x = campaignRows().find((y) => y.g.id === cl.dataset.cmCopylist); navigator.clipboard?.writeText(`${x.g.title} (ORBIT, ${new Date().toLocaleDateString('en-GB')}):\n` + x.rows.map((r) => `- ${r.c.name}: ${r.d}`).join('\n')); caseNote('Copied', `${x.rows.length} customer${x.rows.length === 1 ? '' : 's'}: ${x.g.title}.`); return; }
    const em = e.target.closest('[data-cm-email]');
    if (em) { const x = campaignRows().find((y) => y.g.id === em.dataset.cmEmail), r = x?.rows.find((y) => y.c.key === em.dataset.key); if (r) { navigator.clipboard?.writeText(`Subject: ${r.c.name}: ${x.g.title}\n\n` + x.g.email(r.c, r.d)); caseNote('Email copied', `For ${r.c.name}. Paste it into Outlook and check it before sending.`); } return; }
    const cu = e.target.closest('[data-cm-cust]');
    if (cu) openReport(null, cu.dataset.cmCust);
  });
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !$('campPage').hidden && $('report').hidden) { $('campPage').hidden = true; } }, true);

  // Top 3 actions for one customer (top of their report): the most important things across Technical health, licences, renewals
  // and Engagement, in that order of urgency
  function nextActions(name, ent) {
    const c = { key: ent?.key, name, tenant: ent?.tenant || null, tech: techFor(ent) }, out = [];
    const add = (text, why, kind) => { if (out.length < 3 && !out.some((x) => x.text === text)) out.push({ text, why, kind }); };
    if (c.tenant?.lapsed) add('Confirm whether they\'re still a customer', `All Snow Atlas licences ended ${lapsedDate(c.tenant) || c.tenant.lapsed}`, 'red');
    (c.tech?.issues || []).filter((i) => i.level === 'red').forEach((i) => add(i.do, i.text, 'tech'));
    const r = nextRenewal(c), e = engFor(name), u = useFor(c);
    if (r && daysLeft(r.ends) <= 90 && (c.tech?.band !== 'green' || (e && e.band !== 'green'))) add(`Book a renewal review: ${r.name} renews in ${daysLeft(r.ends)} days`, 'Renewing soon and not all green', 'renew');
    if (u?.state === 'over' && u.stale) add(`Ask them to retire stale devices: ${num(u.stale)} not scanned for 7+ days`, `${u.pct}% of device licences used`, 'licence');
    if (e?.signals && e.signals.customerSignIns === 0) add('Offer a refresher session: none of their people signed in for 30 days', 'Engagement', 'eng');
    (c.tech?.issues || []).filter((i) => i.level !== 'red').forEach((i) => add(i.do, i.text, 'tech'));
    if (e?.actions?.length) add(e.actions[0].text, `Engagement +${e.actions[0].points}`, 'eng');
    return out;
  }
  function nextActionsHtml(name, ent) {
    const a = nextActions(name, ent);
    if (!a.length) return '';
    const hasTech = a.some((x) => x.kind === 'tech') && ent?.key;
    const KIND = { tech: 'Technical', eng: 'Engagement', renew: 'Renewal', licence: 'Licences', red: 'Customer' };
    return `<div class="na-box na-v2"><div class="na-head"><b>Top 3 actions</b><span class="na-for">For you · not in the customer PDF</span>${hasTech ? `<button class="chip-btn" data-raise-tech="${esc(ent.key)}" title="A pre-filled ServiceNow case with their Technical health problems">Raise case</button>` : ''}</div>
      <div class="na-cards">${a.map((x) => `<div class="na-card na-${x.kind}"><span class="na-kind">${KIND[x.kind] || ''}</span><b>${esc(x.text)}</b><small>${esc(x.why)}</small></div>`).join('')}</div></div>`;
  }
  setTimeout(loadCommercial, 3000); setInterval(loadCommercial, 60e3);

  // ---------- Renewal risk: how likely a customer is to leave, and how soon it matters
  // Likelihood (0-100) from engagement, its trend, one-person dependency, outside-driven use, quiet sign-ins, users removed, technical
  // health and open cases. Urgency from their Snow Atlas renewal date. Priority = likelihood x urgency.
  const atlasTenantFor = (name) => (S.data?.atlas?.tenants || []).find((t) => custKey(t.name) === custKey(name));
  function riskFor(c) {
    if (!c || c.score == null) return null;
    const s = c.signals || {}, reasons = []; let p = 0;
    const add = (n, t) => { p += n; reasons.push({ n, t }); };
    if (c.band === 'red') add(35, `Engagement is red (${c.score})`); else if (c.band === 'amber') add(15, `Engagement is amber (${c.score})`);
    if (c.trend != null && c.trend <= -10) add(15, `Score down ${-c.trend} in a month`); else if (c.trend != null && c.trend < 0) add(6, `Score slipping (${c.trend})`);
    if (s.people === 0) add(15, 'Nobody on their side uses it'); else if (s.people === 1) add(15, 'Only one person uses it');
    if (s.signIns > 0 && s.customerSignIns / s.signIns < 0.5) add(10, 'Mostly outside people sign in, not their team');
    const quiet = typeof s.lastCustomerSignIn === 'string' ? daysSince(s.lastCustomerSignIn) : null;
    if (quiet != null && quiet >= 14) add(12, `No sign-ins by their team for ${Math.floor(quiet)} days`);
    if (s.usersRemoved > 0) add(8, `${s.usersRemoved} user${s.usersRemoved === 1 ? '' : 's'} removed in 30 days`);
    const t = atlasTenantFor(c.name);
    if (t && atlasAttention(t)) add(10, 'Technical health needs attention');
    const tk = S.data ? allTickets(visibleData(S.data)).filter((x) => custKey(x.customer) === custKey(c.name)) : [];
    const hi = tk.filter((x) => x.priority <= 2).length;
    if (hi) add(10, `${hi} P1–P2 case${hi === 1 ? '' : 's'} open`); else if (tk.length >= 5) add(5, `${tk.length} open cases`);
    // The next renewal: their Snow Atlas licence (from Snow Atlas) or Softcat's own service (Contacts and notes), whichever comes first
    const today = new Date().toISOString().slice(0, 10);
    const cands = [[t?.licence ? nextLicence(t.licence) : null, 'Snow Atlas'], [notesFor(c.name)?.softcatRenewal || null, 'Softcat service'], [!t ? notesFor(c.name)?.snowRenewal || null : null, 'Snow licence']].filter(([d]) => d && d >= today).sort((a, b) => a[0].localeCompare(b[0]));
    const next = cands[0]?.[0] || null, renewalKind = cands[0]?.[1] || null, days = next ? daysTo(next) : null;
    const urg = days == null ? 0.6 : days <= 120 ? 1 : days <= 240 ? 0.75 : 0.5;
    const risk = Math.min(100, p);
    return { risk, level: risk >= 50 ? 'high' : risk >= 25 ? 'medium' : 'low', reasons: reasons.sort((a, b) => b.n - a.n), renewal: next, renewalKind, days, priority: Math.round(risk * urg), tickets: tk.length, hi };
  }
  const RISK_COL = { high: '#ff6b7f', medium: '#f5cf4a', low: '#36d399' };
  const RISK_TXT = { high: 'High risk of not renewing', medium: 'Some risk of not renewing', low: 'Low risk of not renewing' };  const RISK_SHORT = { high: 'High', medium: 'Some', low: 'Low' };
  // Risk of not renewing, drawn like the health map (10 Dec 2026, Rob: the old radar was impossible to read). Months to the next
  // renewal across (customers with no date in their own lane on the right), engagement up the side, four soft zones split at
  // 4 months and 50. Dots are coloured and sized by risk, nudged so none hides another; the riskiest get name pills; point at
  // one for its details, click to open it.
  const RR_DAYS = 120, RR_ENG = 50;
  const RR_Z = [
    { k: 'danger', t: 'Danger zone', col: 'var(--nl-r)', g: [0, 1] }, { k: 'soon', t: 'Renewing soon', col: 'var(--nl-b)', g: [0, 0] },
    { k: 'winback', t: 'Time to win back', col: 'var(--nl-a)', g: [1, 1] }, { k: 'safe', t: 'Safe for now', col: 'var(--nl-g)', g: [1, 0] }];
  const rrZoneOf = (c) => { const soon = c.risk.days != null && c.risk.days <= RR_DAYS, low = c.score < RR_ENG; return soon ? (low ? 'danger' : 'soon') : (low ? 'winback' : 'safe'); };
  const RR_RCOL = { high: 'var(--nl-r)', medium: 'var(--nl-a)', low: 'var(--nl-g)' };
  let RRV = null;
  function rrPlot(host, list, sig) {
    if (!host) return;
    if (HM.anon) hmRows();   // builds the Customer A, B, C… names
    const W = Math.max(420, Math.round(host.clientWidth || 900)), H = Math.max(300, Math.round(host.clientHeight || 380));
    const grad = RR_Z.map((z) => `<radialGradient id="rr3z-${z.k}" cx="${z.g[0]}" cy="${z.g[1]}" r="1.15"><stop offset="0" style="stop-color:${z.col};stop-opacity:.3"/><stop offset=".55" style="stop-color:${z.col};stop-opacity:.09"/><stop offset="1" style="stop-color:${z.col};stop-opacity:.02"/></radialGradient>`).join('')
      + Object.entries(RR_RCOL).map(([k, c]) => `<radialGradient id="rr3d-${k}" cx=".34" cy=".3" r=".8"><stop offset="0" style="stop-color:#fff;stop-opacity:.75"/><stop offset=".28" style="stop-color:${c}"/><stop offset="1" style="stop-color:${c};stop-opacity:.82"/></radialGradient>`).join('');
    const lane = 74, px0 = 54, px1 = W - 14 - lane - 10, lx0 = px1 + 10, lx1 = W - 14, py0 = 12, py1 = H - 44, ins = 20;
    const minE = Math.min(...list.map((c) => c.score)), yl = Math.max(0, Math.min(40, Math.floor((minE - 4) / 10) * 10)), yh = 100;
    const X = (d) => px0 + ins + Math.max(0, Math.min(365, d)) / 365 * (px1 - px0 - 2 * ins), Y = (v) => py1 - ins - (v - yl) / (yh - yl) * (py1 - py0 - 2 * ins);
    const gx = X(RR_DAYS), gy = Y(RR_ENG);
    const zr = { danger: [px0, gy, gx, py1], soon: [px0, py0, gx, gy], winback: [gx, gy, px1, py1], safe: [gx, py0, px1, gy] };
    let bg = '', caps = ''; const capBoxes = [];
    RR_Z.forEach((z) => {
      const [x0, y0, x1, y1] = zr[z.k], n = list.filter((c) => c.risk.days != null && rrZoneOf(c) === z.k).length, left = z.g[0] === 0, top = z.g[1] === 0;
      bg += `<rect x="${x0}" y="${y0}" width="${x1 - x0}" height="${y1 - y0}" fill="url(#rr3z-${z.k})"/>`;
      if (x1 - x0 > 130 && y1 - y0 > 50) {
        const w = (z.t.length + String(n).length + 2) * 7.6 + 22, h = 22, l = left ? x0 + 10 : x1 - 10 - w, tp = top ? y0 + 10 : y1 - 10 - h;
        caps += `<div class="hm3-zc" style="${left ? `left:${x0 + 10}px` : `right:${W - x1 + 10}px`};${top ? `top:${y0 + 10}px` : `bottom:${H - y1 + 10}px`};--c:${z.col}">${esc(z.t)}<b>${n}</b></div>`;
        capBoxes.push([l - 2, tp - 2, l + w + 2, tp + h + 2]);
      }
    });
    const nNo = list.filter((c) => c.risk.days == null).length;
    caps += `<div class="hm3-zc rr3-lanecap" style="left:${lx0}px;width:${lx1 - lx0}px;top:${py0 + 10}px;--c:var(--muted)">No date<b>${nNo}</b></div>`;
    capBoxes.push([lx0, py0 + 8, lx1, py0 + 34]);
    let gr = `<rect class="hm3-frame" x="${px0}" y="${py0}" width="${px1 - px0}" height="${py1 - py0}" rx="16"/><rect class="hm3-frame rr3-lane" x="${lx0}" y="${py0}" width="${lx1 - lx0}" height="${py1 - py0}" rx="16"/>`;
    [[0, 'now'], [182, '6 mo'], [274, '9 mo'], [365, '12 mo']].forEach(([d, l]) => { const p = X(d); gr += `<line class="hm3-gl" x1="${p}" x2="${p}" y1="${py0}" y2="${py1}"/><text class="hm3-tick" x="${p}" y="${py1 + 18}" text-anchor="middle">${l}</text>`; });
    gr += `<text class="hm3-tick rr3-split" x="${gx}" y="${py1 + 18}" text-anchor="middle">4 mo</text><text class="hm3-tick" x="${(lx0 + lx1) / 2}" y="${py1 + 18}" text-anchor="middle">no date</text>`;
    for (let v = Math.ceil(yl / 10) * 10; v <= yh; v += 10) { const p = Y(v); gr += `${v === RR_ENG ? '' : `<line class="hm3-gl" x1="${px0}" x2="${lx1}" y1="${p}" y2="${p}"/>`}<text class="hm3-tick${v === RR_ENG ? ' rr3-split' : ''}" x="${px0 - 10}" y="${p + 4}" text-anchor="end">${v}</text>`; }
    gr += `<line class="rr3-line" x1="${gx}" x2="${gx}" y1="${py0}" y2="${py1}"/><line class="rr3-line" x1="${px0}" x2="${px1}" y1="${gy}" y2="${gy}"/>
      <text class="hm3-axis" x="${(px0 + px1) / 2}" y="${H - 6}" text-anchor="middle">Next renewal  →</text>
      <text class="hm3-axis" x="14" y="${(py0 + py1) / 2}" text-anchor="middle" transform="rotate(-90 14 ${(py0 + py1) / 2})">Engagement  →</text>`;
    // Dots: true spot, then nudged apart (the no-date lane on its own)
    const rad = (c) => 5 + 11 * Math.sqrt(c.risk.risk / 100);
    const mk = (c) => { const tx = c.risk.days == null ? (lx0 + lx1) / 2 : X(c.risk.days), ty = Y(c.score); return { c, k: c.id, tx, ty, x: tx, y: ty, rr: rad(c) }; };
    const Pm = list.filter((c) => c.risk.days != null).map(mk), Pl = list.filter((c) => c.risk.days == null).map(mk);
    hmRelax(Pm, [px0, py0, px1, py1]); hmRelax(Pl, [lx0, py0, lx1, py1]);
    const P = Pm.concat(Pl);
    const dots = P.slice().sort((a, b) => b.rr - a.rr).map((p, i) => `<g class="hm3-dot enter" data-ep="${esc(p.k)}" data-rr="${esc(p.k)}" style="--c:${RR_RCOL[p.c.risk.level]};transform:translate(${p.x.toFixed(1)}px,${p.y.toFixed(1)}px);animation-delay:${Math.min(900, i * 12)}ms">
      <circle class="gl" r="${(p.rr + 6).toFixed(1)}" style="filter:url(#rr3blur)"/><circle class="co" r="${p.rr.toFixed(1)}" fill="url(#rr3d-${p.c.risk.level})"/></g>`).join('');
    // Names: the riskiest first, as pills beside the dot wherever nothing else is
    const cl = (v, a, b) => Math.max(a, Math.min(b, v));
    const want = P.filter((p) => p.c.risk.level !== 'low').sort((a, b) => b.c.risk.priority - a.c.risk.priority).slice(0, 12);
    const boxes = P.map((p) => [p.x - p.rr - 2, p.y - p.rr - 2, p.x + p.rr + 2, p.y + p.rr + 2]).concat(capBoxes);
    const clear = (b) => b[0] > px0 + 4 && b[2] < lx1 - 4 && b[1] > py0 + 4 && b[3] < py1 - 4 && !boxes.some((q) => b[0] < q[2] && b[2] > q[0] && b[1] < q[3] && b[3] > q[1]);
    let lb = '', ld = '';
    want.forEach((p, i) => {
      const name = dispName(p.c.name), w = name.length * 6.6 + 26, h = 22, d = p.rr, x = p.x, y = p.y;
      const spots = [[x + d + 6, y - h / 2], [x - d - 6 - w, y - h / 2], [x - w / 2, y - d - 6 - h], [x - w / 2, y + d + 6],
        [x + d + 14, y - d - 14 - h], [x - d - 14 - w, y - d - 14 - h], [x + d + 14, y + d + 14], [x - d - 14 - w, y + d + 14], [x + d + 30, y - h / 2], [x - d - 30 - w, y - h / 2]];
      const s = spots.find(([l, t]) => clear([l, t, l + w, t + h])); if (!s) return;
      const [l, t] = s; boxes.push([l - 3, t - 3, l + w + 3, t + h + 3]);
      const ex = cl(x, l, l + w), ey = cl(y, t, t + h), dist = Math.hypot(ex - x, ey - y), col = RR_RCOL[p.c.risk.level];
      if (dist > d + 9) { const ux = (ex - x) / dist, uy = (ey - y) / dist; ld += `<line x1="${(x + ux * (d + 2)).toFixed(1)}" y1="${(y + uy * (d + 2)).toFixed(1)}" x2="${ex.toFixed(1)}" y2="${ey.toFixed(1)}" style="stroke:${col}"/>`; }
      lb += `<div class="hm3-lb rr3-lb" data-ep="${esc(p.k)}" data-rr="${esc(p.k)}" style="left:${l.toFixed(1)}px;top:${t.toFixed(1)}px;--c:${col};animation-delay:${380 + i * 25}ms"><i></i>${esc(name)}</div>`;
    });
    host.innerHTML = `<div class="hm3"><svg class="hm3-svg" xmlns="${SVGNS}" width="${W}" height="${H}" viewBox="0 0 ${W} ${H}"><defs>${grad}<clipPath id="rr3clip"><rect x="${px0}" y="${py0}" width="${px1 - px0}" height="${py1 - py0}" rx="16"/></clipPath>
      <filter id="rr3blur" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="4"/></filter></defs>
      <g clip-path="url(#rr3clip)">${bg}</g><g>${gr}</g><g class="hm3-leads">${ld}</g><g>${dots}</g><g class="hm3-cross"></g></svg>
      <div class="hm3-labels">${caps}${lb}</div><div class="hm3-tip" hidden></div></div>`;
    RRV = { list, sig, pos: new Map(P.map((p) => [p.k, p])), W, H, px0, py1 };
    const wrap = host.querySelector('.hm3');
    wrap.addEventListener('pointerover', (e) => rrHover(wrap, e.target.closest('[data-rr]')?.dataset.rr || null));
    wrap.addEventListener('pointerleave', () => rrHover(wrap, null));
  }
  function rrHover(wrap, k) {
    wrap.classList.toggle('hovering', !!k);
    wrap.querySelectorAll('.hot').forEach((e) => e.classList.remove('hot'));
    const tip = wrap.querySelector('.hm3-tip'), cross = wrap.querySelector('.hm3-cross'), p = k && RRV?.pos.get(k);
    if (!p) { tip.hidden = true; cross.innerHTML = ''; return; }
    wrap.querySelectorAll(`[data-rr="${CSS.escape(k)}"]`).forEach((e) => e.classList.add('hot'));
    const c = p.c, r = c.risk, col = RR_RCOL[r.level];
    cross.innerHTML = `<line x1="${p.x}" y1="${p.y + p.rr + 3}" x2="${p.x}" y2="${RRV.py1}" style="stroke:${col}"/><line x1="${RRV.px0}" y1="${p.y}" x2="${p.x - p.rr - 3}" y2="${p.y}" style="stroke:${col}"/>`;
    tip.innerHTML = `<b>${esc(dispName(c.name))}</b><span><i style="background:${col}"></i>${esc(RISK_TXT[r.level])}</span>
      <div><span>Engagement <strong class="${scoreCls(c.score)}">${c.score}</strong></span><span>${r.days == null ? 'No renewal date' : `${esc(r.renewalKind)} renews in <strong>${r.days}</strong> days`}</span></div>
      ${r.reasons[0] ? `<span class="rr3-why">${esc(r.reasons.slice(0, 2).map((x) => x.t).join(' · '))}</span>` : ''}`;
    tip.hidden = false;
    const tw = tip.offsetWidth, th = tip.offsetHeight;
    let left = p.x + p.rr + 14, top = p.y - th - 8;
    if (left + tw > RRV.W - 6) left = p.x - p.rr - 14 - tw;
    if (top < 4) top = p.y + p.rr + 10;
    tip.style.left = `${Math.max(4, left)}px`; tip.style.top = `${top}px`;
  }
  let rrResize = 0;
  window.addEventListener('resize', () => { cancelAnimationFrame(rrResize); rrResize = requestAnimationFrame(() => { const h = $('rrMap'); if (RRV && h && h.offsetParent) rrPlot(h, RRV.list, RRV.sig); }); });
  // ---------- Value delivered: what the customer got from Snow Atlas and from you
  function valueFor(d) {
    const plan = d.plan || [], wins = plan.filter((p) => p.kind === 'win' && p.amount > 0);
    const com = comFor(d.name), ren = (com?.renewals || []).filter((r) => { const n = daysLeft(r.ends); return n >= 0 && n <= 365; });
    const c = d.counts || {}, reviewed = c.saasApps > 0 && c.saasNotApproved != null ? c.saasApps - c.saasNotApproved : null;
    // Wins by month, last 6 months (for the bar chart)
    const months = []; for (let i = 5; i >= 0; i--) { const m = new Date(); m.setDate(1); m.setMonth(m.getMonth() - i); months.push({ k: m.toISOString().slice(0, 7), l: m.toLocaleDateString('en-GB', { month: 'short' }), v: 0 }); }
    wins.forEach((w) => { const m = months.find((x) => x.k === String(w.date).slice(0, 7)); if (m) m.v += w.amount; });
    return { winTotal: wins.reduce((t, p) => t + p.amount, 0), wins: wins.length, renCount: ren.length, renValue: ren.reduce((t, r) => t + (r.cost || 0), 0),
      java: com?.java && !com.java.error ? com.java.oracle || 0 : null, reviewed, scanned: d.inventory?.recent ?? null, done: plan.filter((p) => p.kind === 'action' && p.done).length, months };
  }
  // ---------- Time to value: the setup a customer needs to get real value from Snow Atlas
  function checklistFor(d) {
    const c = d.counts || {}, s = d.score?.signals || {}, inv = d.inventory, own = new Set((d.licences || []).map((l) => l.sku));
    const ownsSaas = ['SAAS-H', 'SSMVE', 'SO-SAAS-H', 'AT-SAAS-H'].some((k) => own.has(k));
    const items = [
      { k: 'agents', t: 'Snow agents reporting', ok: inv && inv.total > 0 && inv.stale != null ? 100 * (inv.total - inv.stale) / inv.total >= reportLine(S.data?.snow) : null, todo: `Get Snow agents reporting from at least ${reportLine(S.data?.snow)}% of their computers`, sub: inv && inv.stale != null ? `${num(inv.total - inv.stale)} of ${num(inv.total)} reporting (${Math.floor(100 * (inv.total - inv.stale) / Math.max(1, inv.total))}%, line ${reportLine(S.data?.snow)}%)` : '' },
      { k: 'licences', t: 'Licences imported', ok: c.licences == null ? null : c.licences > 0, todo: 'Import their licences (biggest vendors first)', sub: c.licences != null ? `${num(c.licences)} licences` : '' },
      { k: 'agreements', t: 'Agreements and renewal dates recorded', ok: c.agreements == null ? null : c.agreements > 0, todo: 'Record their agreements and renewal dates', sub: c.agreements != null ? `${num(c.agreements)} agreements` : '' },
      ...(ownsSaas ? [{ k: 'saas', t: 'SaaS sources connected', ok: c.saasApps == null ? null : c.saasApps > 0, todo: 'Connect their SaaS sources (Microsoft 365, single sign-on, expenses)', sub: c.saasApps != null ? `${num(c.saasApps)} SaaS apps` : '' }] : []),
      { k: 'org', t: 'Organisation structure set up', ok: c.orgUnits == null ? null : c.orgUnits > 1, todo: 'Set up their organisation structure (business units or cost centres)', sub: '' },
      ...(d.kind === 'spe' ? [{ k: 'cf', t: 'Custom fields in use', ok: c.customFields == null ? null : c.customFields > 2, todo: 'Add a custom field they report on (cost centre, owner or location)', sub: c.customFields != null ? `${num(Math.max(0, c.customFields - 2))} added (plus 2 built in)` : '' }] : [
      { k: 'people', t: 'Two or more of their people using it', ok: s.people == null ? null : s.people >= 2, todo: 'Train a second person on their side', sub: s.people != null ? `${s.people} in 30 days` : '' },
      { k: 'reports', t: 'Running reports', ok: s.reportExports == null ? null : s.reportExports > 0, todo: 'Show them the licence position and compliance reports to run each month', sub: s.reportExports != null ? `${s.reportExports} exported in 30 days` : '' },
      { k: 'tenant', t: 'Tenant ID in ORBIT', ok: !!d.tenantIdSet, todo: 'Add their tenant ID in Connections (for licence renewal dates)', sub: '' }])];
    return { items, done: items.filter((i) => i.ok === true).length, known: items.filter((i) => i.ok != null).length };
  }
  // Count-up numbers and growing bars, once the cards are on screen
  function animateIn(root) {
    root.querySelectorAll('[data-count]').forEach((el) => {
      const to = Number(el.dataset.count) || 0, fmt = el.dataset.fmt, t0 = performance.now(), dur = 1100;
      const show = (v) => { el.textContent = fmt === 'money' ? moneyFmt(v, 'GBP') : num(Math.round(v)); };
      const step = (t) => { const k = Math.min(1, (t - t0) / dur), e = 1 - Math.pow(1 - k, 3); show(to * e); if (k < 1) requestAnimationFrame(step); };
      if (root.classList.contains('still')) show(to); else requestAnimationFrame(step);
    });
    requestAnimationFrame(() => requestAnimationFrame(() => root.querySelectorAll('[data-w]').forEach((el) => { el.style.width = el.dataset.w; })));
  }
  // Add to the plan, tick off, remove, and raise a case for an action
  async function planOp(body) {
    const r = await api('/api/engagement/plan', 'POST', Object.assign({ id: S.edData?.id }, body)).catch((e) => ({ error: /not found/i.test(e.message) ? 'Quit ORBIT from the tray and reopen it to use this.' : e.message }));
    if (r?.error) { caseNote("Couldn't update the plan", r.error); return null; }
    if (S.edData) { S.edData.plan = r.plan; drawEngDash(S.edData, true); }
    return r;
  }
  function raisePlanCase(entryId, btn) { raiseCase(`/api/engagement/plan-case?id=${encodeURIComponent(S.edData.id)}&entry=${encodeURIComponent(entryId)}`, btn); }
  // The monthly summary for the customer: a designed PDF and an email draft in Outlook (you check it and press Send)
  // For the customer: just the recommendation half of a step ("No licences are entered…: start a licence import" -> "Start a licence import")
  const custStep = (t) => { const i = String(t).indexOf(': '); const s = i > 0 ? String(t).slice(i + 2) : String(t); return s.charAt(0).toUpperCase() + s.slice(1); };
  function engagementDocument(d) {
    const s = d.score || {}, v = valueFor(d), band = s.score == null ? 'none' : s.band, col = { red: '#d64555', amber: '#c99a12', green: '#1f9e6e', none: '#8a84a0' }[band];
    const month = new Date().toLocaleDateString('en-GB', { month: 'long', year: 'numeric' }), plat = d.kind === 'spe' ? 'Snow License Manager' : 'Snow Atlas';
    const parts = (s.parts || []).filter((p) => p.got != null).map((p) => `<tr><td>${esc(p.name)}<div class="n">${esc(p.note || '')}</div></td><td class="b"><div class="bar"><i style="width:${Math.round(100 * p.got / p.max)}%"></i></div></td><td class="r">${Math.round(p.got)}/${p.max}</td></tr>`).join('');
    const steps = (s.next?.steps?.length ? s.next.steps : (s.actions || []).slice(0, 4)).map((x) => `<li>${esc(custStep(x.text))}</li>`).join('');
    const ren = (comFor(d.name)?.renewals || []).filter((r) => { const n = daysLeft(r.ends); return n >= 0 && n <= 90; }).slice(0, 10).map((r) => `<tr><td>${new Date(r.ends + 'T00:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })}</td><td>${esc(r.name)}</td><td class="r">${r.cost != null ? esc(moneyFmt(r.cost, r.currency)) : ''}</td></tr>`).join('');
    const done = (d.plan || []).filter((p) => daysSince(p.date + 'T12:00:00') <= 31).map((p) => `<li>${p.kind === 'win' ? '★' : '✓'} ${esc(p.text)}${p.amount ? ` <b>${esc(moneyFmt(p.amount, 'GBP'))}</b>` : ''}</li>`).join('');
    return `<!DOCTYPE html><html><head><meta charset="utf-8"><title>${esc(d.name)} · ${plat} engagement · ${esc(month)}</title><style>
      body{font:13px/1.5 'Segoe UI',Arial,sans-serif;color:#1e1832;margin:32px 40px} h1{font-size:24px;margin:0} h2{font-size:13px;text-transform:uppercase;letter-spacing:.08em;color:#8a84a0;margin:26px 0 8px}
      .top{display:flex;align-items:center;gap:24px;border-bottom:3px solid ${col};padding-bottom:16px} .score{width:110px;height:110px;border-radius:50%;border:10px solid ${col};display:grid;place-items:center;font-size:36px;font-weight:800;color:${col}}
      .band{display:inline-block;padding:3px 12px;border-radius:99px;background:${col};color:#fff;font-weight:700;text-transform:uppercase;font-size:11px;letter-spacing:.08em}
      table{width:100%;border-collapse:collapse} td{padding:7px 6px;border-bottom:1px solid #eee;vertical-align:top} .r{text-align:right;white-space:nowrap} .b{width:38%} .n{color:#8a84a0;font-size:11.5px}
      .bar{height:9px;border-radius:5px;background:#eeeaf4;overflow:hidden;margin-top:5px}.bar i{display:block;height:100%;background:linear-gradient(90deg,#6e8bff,#1f9e6e)}
      .kpis{display:flex;gap:12px}.kpi{flex:1;border:1px solid #eee;border-radius:12px;padding:12px}.kpi b{font-size:22px;display:block} li{margin:5px 0} .foot{margin-top:28px;color:#8a84a0;font-size:11px}
    </style></head><body>
      <div class="top"><div class="score">${s.score ?? '–'}</div><div><h1>${esc(d.name)}</h1><div style="color:#8a84a0">${plat} engagement · ${esc(month)}</div><p><span class="band">${band === 'none' ? 'Not scored' : band}</span>${s.trend != null ? ` &nbsp;${s.trend >= 0 ? 'Up' : 'Down'} ${Math.abs(s.trend)} on last month` : ''}</p></div></div>
      <h2>Value this year</h2><div class="kpis"><div class="kpi"><b>${esc(moneyFmt(v.winTotal, 'GBP'))}</b>found and saved</div><div class="kpi"><b>${v.renCount}</b>renewals tracked</div><div class="kpi"><b>${v.done}</b>actions completed</div>${v.scanned != null ? `<div class="kpi"><b>${num(v.scanned)}</b>computers kept up to date</div>` : ''}</div>
      ${parts ? `<h2>How the score is made up</h2><table>${parts}</table>` : ''}
      ${steps ? `<h2>${s.next ? `Next steps to ${esc(s.next.band)}` : 'Next steps'}</h2><ol>${steps}</ol>` : ''}
      ${done ? `<h2>What we did together this month</h2><ul style="list-style:none;padding:0">${done}</ul>` : ''}
      ${ren ? `<h2>Renewals in the next 90 days</h2><table>${ren}</table>` : ''}
      <p class="foot">Prepared by ${esc(greetName() || 'your Softcat team')} with ORBIT, from your ${plat} (counts only). ${d.kind === 'spe' ? 'For Snow License Manager the score covers inventory, licences, agreements and set-up. ' : ''}The engagement score is new and still being refined.</p></body></html>`;
  }
  async function engagementEmail(btn) {
    const d = S.edData; if (!d) return;
    const s = d.score || {}, v = valueFor(d), month = new Date().toLocaleDateString('en-GB', { month: 'long', year: 'numeric' });
    const steps = (s.next?.steps?.length ? s.next.steps : (s.actions || []).slice(0, 3)).map((x) => '- ' + custStep(x.text));
    const plat = d.kind === 'spe' ? 'Snow License Manager' : 'Snow Atlas';
    const body = [`Hello,`, '', `Here's your ${plat} engagement summary for ${month}.`, '',
      s.score != null ? `- Engagement score: ${s.score} (${s.band})${s.trend != null ? `, ${s.trend >= 0 ? 'up' : 'down'} ${Math.abs(s.trend)} on last month` : ''}` : '- Engagement score: not enough data yet',
      v.winTotal ? `- Found and saved this year: ${moneyFmt(v.winTotal, 'GBP')}` : '', v.renCount ? `- Renewals we're tracking for you in the next 12 months: ${v.renCount}` : '',
      '', steps.length ? 'Suggested next steps:' : '', ...steps, '', 'The full summary is attached. Happy to talk it through.', '', greetName() || ''].filter((x, i, a) => x !== '' || a[i - 1] !== '').join('\r\n');
    const was = btn.textContent; btn.disabled = true; btn.textContent = 'Preparing…';
    try {
      const res = await api('/api/qbr/email', 'POST', { key: d.kind === 'spe' ? d.id : 'atlas:' + d.id, stage: 'engagement', name: `engagement-${fileSafe(d.name)}-${new Date().toISOString().slice(0, 7)}`, html: engagementDocument(d), subject: `${plat} engagement summary: ${d.name}, ${month}`, body });
      if (res.error) caseNote("Couldn't prepare the summary", res.error === 'Not found' ? 'Quit ORBIT from the tray and reopen it to use this.' : res.error);
      else caseNote('Monthly summary ready in Outlook', `With the PDF attached. Change the To line to your contact at ${d.name}, check it, then press Send. (Also saved in Downloads: ${res.file})`);
    } catch (err) { caseNote("Couldn't prepare the summary", err.message); }
    finally { btn.disabled = false; btn.textContent = was; }
  }

  // Friendly names for Snow Atlas audit-log event types
  function eventName(t) {
    const m = [[/delegation\.signedin/i, 'Sign-ins from outside'], [/signedin|sign.?in/i, 'Sign-ins'], [/signedout|sign.?out/i, 'Sign-outs'], [/report.*export|export.*report/i, 'Report exports'],
      [/customfield/i, 'Custom field updates'], [/application(registration)?\.(updated|created|deleted)|applicationregistration/i, 'App registration changes'], [/agent\.packag/i, 'Agent packages built'],
      [/role/i, 'Role changes'], [/user\.(created|invited)/i, 'Users added'], [/user\.(deleted|disabled)/i, 'Users removed']];
    for (const [re, n] of m) if (re.test(t)) return n;
    const p = String(t).split('.').filter(Boolean).slice(-2).join(' ').replace(/([a-z])([A-Z])/g, '$1 $2');
    return p.charAt(0).toUpperCase() + p.slice(1);
  }
  function gauge(score, band) {
    const r = 86, cx = 105, c = 2 * Math.PI * r, L = 0.75 * c, v = score == null ? 0 : Math.max(0, Math.min(100, score));
    const pt = (p, rr) => { const a = (135 + 270 * p) * Math.PI / 180; return [cx + rr * Math.cos(a), cx + rr * Math.sin(a)]; };
    const tick = (p, lbl) => { const [x1, y1] = pt(p, r - 13), [x2, y2] = pt(p, r + 13), [tx, ty] = pt(p, r + 24); return `<line x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}" stroke="rgba(255,255,255,.35)" stroke-width="2"/><text x="${tx}" y="${ty}" text-anchor="middle" dominant-baseline="central" class="of">${lbl}</text>`; };
    return `<svg class="ed-gauge" viewBox="-12 -12 234 234">
      <g class="orbit"><circle cx="${cx}" cy="${cx}" r="${r + 22}" fill="none" stroke="rgba(255,255,255,.08)" stroke-width="1" stroke-dasharray="2 7"/><circle cx="${cx + r + 22}" cy="${cx}" r="4" fill="var(--band)" style="filter:drop-shadow(0 0 6px var(--band))"/></g>
      <circle cx="${cx}" cy="${cx}" r="${r}" fill="none" stroke="rgba(255,255,255,.07)" stroke-width="16" stroke-linecap="round" stroke-dasharray="${L} ${c}" transform="rotate(135 ${cx} ${cx})"/>
      <circle cx="${cx}" cy="${cx}" r="${r}" fill="none" stroke="#ff6b7f" stroke-opacity=".22" stroke-width="16" stroke-dasharray="${L * 0.5} ${c}" transform="rotate(135 ${cx} ${cx})"/>
      <circle class="arc" cx="${cx}" cy="${cx}" r="${r}" fill="none" stroke="var(--band)" stroke-width="16" stroke-linecap="round" stroke-dasharray="${L} ${c}" stroke-dashoffset="${L}" data-target="${L - L * v / 100}" transform="rotate(135 ${cx} ${cx})"/>
      ${tick(0.5, '50')}${tick(0.75, '75')}
      <text x="${cx}" y="${cx - 4}" text-anchor="middle" dominant-baseline="central" class="val">${score == null ? '–' : score}</text>
      <text x="${cx}" y="${cx + 34}" text-anchor="middle" class="of">out of 100</text></svg>`;
  }
  function spark(hist) {
    const pts = (hist || []).filter((h) => h.d && h.s != null).sort((a, b) => a.d.localeCompare(b.d));
    if (pts.length < 2) return '<p class="muted small">The trend fills in as ORBIT reads this customer each day.</p>';
    const W = 520, H = 150, pl = 26, pr = 14, pt = 10, pb = 22, t0 = Date.parse(pts[0].d), t1 = Date.parse(pts[pts.length - 1].d) || t0 + 1;
    const x = (d) => pl + (W - pl - pr) * (Date.parse(d) - t0) / Math.max(1, t1 - t0), y = (s) => pt + (H - pt - pb) * (1 - s / 100);
    const line = pts.map((p, i) => `${i ? 'L' : 'M'}${x(p.d).toFixed(1)},${y(p.s).toFixed(1)}`).join(' ');
    const last = pts[pts.length - 1], col = last.s >= 75 ? BAND_COL.green : last.s >= 50 ? BAND_COL.amber : BAND_COL.red;
    const fmt = (d) => new Date(d).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' });
    return `<svg class="ed-spark" viewBox="0 0 ${W} ${H}" preserveAspectRatio="none">
      <rect class="zone" x="${pl}" y="${y(100)}" width="${W - pl - pr}" height="${y(75) - y(100)}" fill="${BAND_COL.green}"/><rect class="zone" x="${pl}" y="${y(75)}" width="${W - pl - pr}" height="${y(50) - y(75)}" fill="${BAND_COL.amber}"/><rect class="zone" x="${pl}" y="${y(50)}" width="${W - pl - pr}" height="${y(0) - y(50)}" fill="${BAND_COL.red}"/>
      ${[0, 50, 75, 100].map((v) => `<text x="${pl - 6}" y="${y(v) + 3}" text-anchor="end">${v}</text>`).join('')}
      <path class="area" d="${line} L${x(last.d).toFixed(1)},${y(0)} L${x(pts[0].d).toFixed(1)},${y(0)} Z" fill="${col}"/>
      <path class="line" d="${line}" style="stroke:${col}"/>
      ${pts.map((p, i) => `<circle class="dot" cx="${x(p.d).toFixed(1)}" cy="${y(p.s).toFixed(1)}" r="${i === pts.length - 1 ? 5.5 : 3}" fill="${col}"><title>${fmt(p.d)}: ${p.s}</title></circle>`).join('')}
      <text x="${pl}" y="${H - 6}">${fmt(pts[0].d)}</text><text x="${W - pr}" y="${H - 6}" text-anchor="end">${fmt(last.d)}</text></svg>`;
  }
  function donut(theirs, outside) {
    const tot = theirs + outside, r = 54, c = 2 * Math.PI * r, f = tot ? theirs / tot : 0;
    return `<svg class="ed-donut" viewBox="0 0 150 150"><circle cx="75" cy="75" r="${r}" fill="none" stroke="${tot ? '#8f7bff' : 'rgba(255,255,255,.08)'}" stroke-width="18"/>
      <circle cx="75" cy="75" r="${r}" fill="none" stroke="#36d399" stroke-width="18" stroke-dasharray="${(c * f).toFixed(1)} ${c.toFixed(1)}" transform="rotate(-90 75 75)"/>
      <text x="75" y="72" text-anchor="middle">${tot ? Math.round(100 * f) + '%' : '–'}</text><text x="75" y="92" text-anchor="middle" class="lbl">their own</text></svg>`;
  }
  const daysLeft = (d) => d ? Math.round((new Date(d + 'T00:00:00') - new Date(new Date().toDateString())) / 864e5) : null;
  function expRow(name, sub, date) {
    const n = daysLeft(date); const cls = n == null ? 'ok' : n < 0 ? 'now' : n <= 60 ? 'soon' : 'ok';
    const txt = n == null ? 'No date' : n < 0 ? `Expired ${-n}d ago` : n === 0 ? 'Today' : n > 365 ? `${(n / 365).toFixed(1)} years` : `${n} days`;
    return `<div class="ed-exp"><span>${esc(name)}</span><span class="left ${cls}">${txt}</span><small>${esc(sub)}</small>${n != null ? `<div class="ed-exp-bar"><i style="width:${Math.max(2, Math.min(100, 100 * n / 365))}%"></i></div>` : ''}</div>`;
  }
  let edAsk = 0;
  async function openEngDash(id) {
    $('engDash').hidden = false; $('edTitle').textContent = 'Customer engagement'; $('edSub').textContent = ''; $('edHeadBtns').innerHTML = '';
    $('edBody').innerHTML = '<div class="skel"></div><div class="skel"></div><div class="skel"></div>';
    const ask = ++edAsk;
    let d; try { d = await api('/api/engagement/customer?id=' + encodeURIComponent(id)); } catch (e) { d = { error: /not found/i.test(e.message) ? 'Quit ORBIT from the tray and reopen it to use this.' : e.message }; }
    if (ask !== edAsk || $('engDash').hidden) return;
    if (d.error) { $('edBody').innerHTML = `<div class="empty"><h3>Couldn't open this customer</h3><p>${esc(d.error)}</p></div>`; return; }
    drawEngDash(d);
  }
  function drawEngDash(d, still) {
    const s = d.score || {}, band = s.score == null ? 'none' : s.band, a = d.audit, c = d.counts || {};
    $('edTitle').textContent = d.name;
    $('edTitle').insertAdjacentHTML('beforeend', ' <span class="preview-tag" title="The scoring is being tuned">Preview</span>');
    const spe = d.kind === 'spe';
    $('edSub').textContent = `Customer engagement · ${spe ? `${d.hosted ? 'Hosted by us' : 'SPE'} · ${d.siteName ? d.siteName + ', ' : ''}Snow License Manager · data health only` : `Snow Atlas ${regionName(d.region)}`}${s.checkedAt ? ' · read ' + new Date(s.checkedAt).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) : ''}`;
    $('edHeadBtns').innerHTML = `<button class="chip-btn glow" data-ed-email title="A designed PDF summary and an email draft in Outlook, for you to send to the customer">Monthly summary</button><button class="chip-btn" data-ed-tech>Technical health</button><button class="chip-btn" data-customer="${esc(d.name)}">Customer 360</button><button class="chip-btn" data-ed-conn>Connection</button>`;
    // Headline: where they are, which way they're heading, and the shortest way up
    const steps = s.next?.steps || [];
    const head = s.score == null ? `There isn't enough data to score ${esc(d.name)} yet.` :
      `${esc(d.name)} is <b style="color:${BAND_COL[band]}">${band}</b> at ${s.score}${s.trend != null ? `, ${s.trend > 0 ? 'up ' + s.trend : s.trend < 0 ? 'down ' + -s.trend : 'level'} on a month ago` : ''}. ` +
      (s.next ? (steps.length ? `${steps.length === 1 ? 'One step' : steps.length + ' steps'} would take them to <b style="color:${BAND_COL[s.next.band]}">${s.next.band}</b>${s.next.reachable ? '' : ' (with the parts that can\'t be read yet)'}.` : '') : 'They\'re in the top band: keep them there.') +
      (s.capped ? `<div class="cap-note">⚠ Held at ${s.capped.to} (would be ${s.capped.from}): ${esc(s.capped.why)}, so their licence position can't be trusted. Fixing that comes first.</div>` : '');
    const ownPeople = a ? a.customerPeople : null;
    const lastTheirs = typeof a?.lastCustomerSignIn === 'string' && a.lastCustomerSignIn ? Math.floor(daysSince(a.lastCustomerSignIn)) : null;
    const invS = d.inventory, invPctS = invS && invS.total > 0 && invS.stale != null ? Math.floor(100 * (invS.total - invS.stale) / invS.total) + '%' : '–';
    const kpis = spe ? [[c.licences != null ? num(c.licences) : '–', 'Licences entered'], [c.agreements != null ? num(c.agreements) : '–', 'Agreements'], [c.customFields != null ? num(Math.max(0, c.customFields - 2)) : '–', 'Custom fields added'], [invPctS, 'Computers reporting']]
      : [[ownPeople ?? '–', 'Their people active (30 days)'], [a ? a.signIns : '–', 'Sign-ins (30 days)'], [lastTheirs == null ? (a ? 'None' : '–') : lastTheirs === 0 ? 'Today' : lastTheirs + 'd ago', 'Their last sign-in'], [a ? a.reportExports ?? 0 : '–', 'Reports exported']];
    const hero = `<div class="ed-card w12 hero ed-hero ${band}" style="--band:${BAND_COL[band]}">${gauge(s.score, band)}
      <div class="ed-hero-text"><div style="display:flex;gap:10px;align-items:center;flex-wrap:wrap"><span class="band-chip ${band}">${band === 'none' ? 'Not scored' : band}</span>${s.partial ? '<span class="cp-tag info" title="Some parts couldn\'t be read, so the score is out of fewer points">Partial score</span>' : ''}${s.muted ? '<span class="cp-tag muted">Muted</span>' : ''}${trendHtml(s.trend)}</div>
        <div class="ed-headline">${head}</div>
        <div class="ed-kpis">${kpis.map(([v, l]) => `<div class="ed-kpi"><b>${esc(String(v))}</b><span>${l}</span></div>`).join('')}</div></div></div>`;
    // Road to the next band: today's score, what the steps add, and the band lines
    const gain = steps.reduce((t, x) => t + x.points, 0);
    const road = s.score == null ? '' : `<div class="ed-card w7"><h3>${s.next ? `Road to ${s.next.band}` : 'Keep improving'}<span class="sub">${s.next ? `${s.next.gap} points to go` : 'Green'}</span></h3><div class="ed-road">
      <div class="ed-road-bar" style="--band:${BAND_COL[band]}"><i class="now" style="width:${s.score}%"></i><i class="gain" style="width:${Math.min(100 - s.score, gain)}%"></i></div>
      <div class="ed-road-marks"><span style="left:0;transform:none">0</span><span style="left:50%">50 amber</span><span style="left:75%">75 green</span><span style="left:100%;transform:translateX(-100%)">100</span></div>
      <ol class="ed-steps">${(steps.length ? steps : (s.actions || []).slice(0, 4)).map((x) => `<li><span>${esc(x.text)}</span><span class="pts">+${x.points}</span></li>`).join('')}
      ${(s.actions || []).filter((x) => !steps.some((y) => y.text === x.text)).slice(0, steps.length ? 3 : 0).map((x) => `<li class="more"><span>${esc(x.text)}</span><span class="pts">+${x.points}</span></li>`).join('')}</ol>
      ${!steps.length && !(s.actions || []).length ? '<p class="muted small">Nothing to improve: every part that can be read is full marks.</p>' : ''}</div></div>`;
    // What's affecting the score: each part, points got and lost
    const parts = `<div class="ed-card w5"><h3>What's affecting the score</h3><div class="ed-parts">${(s.parts || []).map((p) => `<div class="ed-part${p.got == null ? ' na' : ''}"><span class="nm">${esc(p.name)}</span>
      <span class="sc">${p.got == null ? 'n/a' : `${Math.round(p.got)}/${p.max}`}${p.got != null && p.got < p.max ? `<em>−${Math.round(p.max - p.got)}</em>` : ''}</span>
      <div class="bar"><i style="width:${p.got == null ? 0 : Math.round(100 * p.got / p.max)}%"></i></div><span class="note">${esc(p.note || '')}</span></div>`).join('')}</div></div>`;
    const trend = `<div class="ed-card w7"><h3>Score over time<span class="sub">red under 50 · amber 50–74 · green 75+</span></h3>${spark(d.history)}</div>`;
    // Activity: sign-ins theirs vs outside, and what happened in their Snow Atlas
    const types = (a?.types || []).filter((t) => t.count > 0).slice(0, 8), tmax = Math.max(1, ...types.map((t) => t.count));
    const activity = spe ? `<div class="ed-card w5"><h3>Activity</h3><p class="muted small">Snow License Manager doesn't log who signs in or runs reports, so SPE customers are scored on data health only: inventory, licences, agreements and set-up. Sign-ins, people and reports aren't counted for or against them.</p></div>`
      : a ? `<div class="ed-card w5"><h3>Activity<span class="sub">last 30 days</span></h3><div class="ed-donut-wrap">${donut(a.customerSignIns || 0, (a.signIns || 0) - (a.customerSignIns || 0))}
      <div class="ed-legend"><div><i style="background:#36d399"></i>Their sign-ins<b>${num(a.customerSignIns || 0)}</b></div><div><i style="background:#8f7bff"></i>From outside (e.g. Softcat)<b>${num((a.signIns || 0) - (a.customerSignIns || 0))}</b></div>
        <div><i style="background:transparent;border:1px solid var(--border)"></i>People: ${num(a.customerPeople || 0)} theirs, ${num(a.outsidePeople || 0)} outside${a.apps ? `, ${num(a.apps)} app${a.apps === 1 ? '' : 's'}` : ''}</div>
        <div><i style="background:#f06bc8"></i>Reports exported: ${num(a.reportExports || 0)} by them${a.outsideReportExports ? `, <b style="margin:0;color:#ffb36b">${num(a.outsideReportExports)} by Softcat</b>` : ''}</div></div></div>
      ${types.length ? `<div class="ed-events">${types.map((t) => `<div class="ed-event" title="${esc(t.type)}"><span>${esc(eventName(t.type))}</span><div class="bar"><i style="width:${Math.round(100 * t.count / tmax)}%"></i></div><b>${num(t.count)}</b></div>`).join('')}</div>` : ''}</div>`
      : `<div class="ed-card w5"><h3>Activity</h3><p class="muted small">${esc(d.auditError || 'The audit log hasn\'t been read yet.')} Sign-ins, people and reports need "View audit logs for system" on this customer's ORBIT app registration.</p></div>`;
    // What they own and use
    const own = new Set((d.licences || []).map((l) => l.sku));
    const tile = (v, label, sub, state) => `<div class="ed-tile ${v == null ? 'na' : state || ''}"><b>${v == null ? '–' : esc(typeof v === 'number' ? num(v) : v)}</b><span>${label}</span>${sub ? `<em>${sub}</em>` : ''}</div>`;
    const reviewed = c.saasApps > 0 && c.saasNotApproved != null ? Math.round(100 * (1 - c.saasNotApproved / c.saasApps)) : null;
    const usage = spe ? `<div class="ed-card w12"><h3>What they've set up<span class="sub">counts from their Snow License Manager</span></h3><div class="ed-tiles">
      ${tile(c.licences, 'Licences entered', c.licences > 0 ? (c.licences >= 50 ? 'Well stocked' : 'Some entered') : c.licences === 0 ? 'None yet' : '', c.licences > 0 ? 'ok' : 'gap')}
      ${tile(c.agreements, 'Agreements', c.agreements > 0 ? 'Renewals tracked' : c.agreements === 0 ? 'None recorded' : '', c.agreements > 0 ? 'ok' : 'gap')}
      ${tile(c.customFields == null ? null : Math.max(0, c.customFields - 2), 'Custom fields added', c.customFields > 2 ? 'In use' : c.customFields != null ? 'Only the 2 built in' : '', c.customFields > 2 ? 'ok' : 'gap')}
      ${tile(c.orgUnits == null ? null : c.orgUnits > 1 ? '2+' : String(c.orgUnits), 'Organisations', c.orgUnits > 1 ? 'Structure set up' : c.orgUnits != null ? 'All in one' : '', c.orgUnits > 1 ? 'ok' : 'gap')}
      ${tile(invS?.quarantined, 'Quarantined computers', 'not counted in reporting', '')}</div></div>`
      : `<div class="ed-card w12"><h3>What they use<span class="sub">counts from their Snow Atlas</span></h3><div class="ed-tiles">
      ${tile(c.licences, 'Licences entered', c.licences > 0 ? (c.licences >= 50 ? 'Well stocked' : 'Some entered') : c.licences === 0 ? 'None yet' : '', c.licences > 0 ? 'ok' : 'gap')}
      ${tile(c.agreements, 'Agreements', c.agreements > 0 ? 'Renewals tracked' : c.agreements === 0 ? 'None recorded' : '', c.agreements > 0 ? 'ok' : 'gap')}
      ${tile(c.saasApps, 'SaaS apps discovered', reviewed != null ? `${reviewed}% reviewed` : '', reviewed == null ? '' : reviewed >= 75 ? 'ok' : 'gap')}
      ${tile(c.customMetrics, 'Custom metrics', c.customMetrics > 0 ? 'In use' : c.customMetrics === 0 ? 'None' : '', c.customMetrics > 0 ? 'ok' : 'gap')}
      ${tile(c.orgUnits, 'Organisation units', c.orgUnits > 1 ? 'Structure set up' : c.orgUnits != null ? 'Not set up' : '', c.orgUnits > 1 ? 'ok' : 'gap')}
      ${tile(c.cloudResources, 'Cloud resources', own.has('SO-CLD-H') || own.has('SO-CLD-CL-H') ? (c.cloudResources > 0 ? 'Connected' : 'Owned, not connected') : 'Not licensed', (own.has('SO-CLD-H') || own.has('SO-CLD-CL-H')) ? (c.cloudResources > 0 ? 'ok' : 'gap') : '')}
      ${tile(c.oracle, 'Oracle installs', c.oracleOrders != null ? `${num(c.oracleOrders)} Oracle orders` : '', '')}
      ${tile(c.datacenters, 'Datacenters and clusters', '', '')}
      ${c.saasUsers ? tile(`${Math.round(100 * (c.saasActive || 0) / c.saasUsers)}%`, 'SaaS users active (30 days)', `${num(c.saasActive || 0)} of ${num(c.saasUsers)}`, (c.saasActive || 0) / c.saasUsers >= 0.5 ? 'ok' : 'gap') : ''}</div></div>`;
    // Licences and expiries, plus the connection's own expiry
    const lic = (d.licences || []).slice().sort((x, y) => (x.expires || '').localeCompare(y.expires || ''));
    const expiries = `<div class="ed-card w7"><h3>${spe ? 'Renewals' : 'Snow Atlas licences and expiries'}</h3><div class="ed-timeline">
      ${spe ? '' : lic.length ? lic.map((l) => expRow(l.name, `${l.sku}${l.quantity ? ' · ' + num(l.quantity) : ''} · ends ${l.expires ? new Date(l.expires).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }) : '?'}`, l.expires)).join('') : `<p class="muted small">${esc(d.licenceError || 'No licence details yet.')}</p>`}
      ${(comFor(d.name)?.renewals || []).filter((r) => daysLeft(r.ends) >= 0).sort((x, y) => x.ends.localeCompare(y.ends)).slice(0, 4).map((r) => expRow(r.name, r.kind === 'Softcat' ? 'Softcat service renewal' : 'Flexera / Snow licence', r.ends)).join('')}
      ${notesFor(d.name)?.softcatRenewal ? expRow('Softcat service (managed service and support)', `Softcat contract · ends ${new Date(notesFor(d.name).softcatRenewal + 'T00:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })}`, notesFor(d.name).softcatRenewal)
        : expRow('Softcat service (managed service and support)', 'Add its renewal date in Customer 360 › Contacts and notes', null)}
      ${spe ? '' : expRow('ORBIT client secret', d.secretExpires ? `Their app registration secret · ends ${new Date(d.secretExpires).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })}` : 'Add the secret\'s expiry date in Connections to be reminded', d.secretExpires)}</div></div>`;
    // Connection and settings
    const inv = d.inventory;
    const sec = d.secretDays == null ? '<span class="warn">Not set</span>' : d.secretDays < 0 ? '<span class="bad">Expired</span>' : d.secretDays <= 30 ? `<span class="warn">${d.secretDays} days</span>` : `<span class="ok">${d.secretDays} days</span>`;
    const settings = spe ? `<div class="ed-card w5"><h3>Connection and settings</h3><dl class="ed-kv">
      <dt>Dedicated site</dt><dd>${esc(d.siteName || '–')}</dd>
      ${inv ? `<dt>Active computers</dt><dd>${num(inv.total ?? 0)}</dd><dt>Not inventoried ${d.staleDays}+ days</dt><dd>${(inv.stale ?? 0) > 0 ? `<span class="warn">${num(inv.stale)}</span>` : '<span class="ok">0</span>'}</dd>${inv.quarantined != null ? `<dt>Quarantined</dt><dd>${num(inv.quarantined)}</dd>` : ''}` : ''}
      <dt>Engagement read</dt><dd>Once a day, with the Dedicated check${s.checkedAt ? ' · last ' + esc(ago(s.checkedAt)) : ''}</dd></dl>
      <p class="ed-foot">Counts only: licences, agreements, custom fields and how many organisations their computers sit in.</p></div>`
      : `<div class="ed-card w5"><h3>Connection and settings</h3><dl class="ed-kv">
      <dt>Region</dt><dd>${esc(regionName(d.region))}</dd><dt>App registration</dt><dd>${esc(d.clientId || '–')}</dd><dt>Secret expires in</dt><dd>${sec}</dd>
      <dt>Tenant ID (for licences)</dt><dd>${d.tenantIdSet ? '<span class="ok">Set</span>' : '<span class="warn">Not set</span>'}</dd>
      <dt>Audit log</dt><dd>${a ? `<span class="ok">Read</span> · ${num(a.entries || 0)} events` : `<span class="warn">${esc(d.auditError ? 'Not readable' : 'Not read yet')}</span>`}</dd>
      ${inv ? `<dt>Computers</dt><dd>${num(inv.total ?? 0)}</dd><dt>Scanned in ${d.freshHours} h</dt><dd>${num(inv.recent ?? 0)}</dd><dt>Not scanned ${d.staleDays}+ days</dt><dd>${(inv.stale ?? 0) > 0 ? `<span class="warn">${num(inv.stale)}</span>` : '<span class="ok">0</span>'}</dd>` : ''}
      <dt>Engagement read</dt><dd>Once a day${s.checkedAt ? ' · last ' + esc(ago(s.checkedAt)) : ''}</dd></dl>
      <p class="ed-foot">Counts only: ORBIT never stores names, email or IP addresses from their audit log.</p></div>`;
    // Renewal risk
    const listEntry = (ENG.data?.customers || []).find((x) => x.id === d.id) || Object.assign({ name: d.name }, s);
    const rk = riskFor(Object.assign({}, listEntry, { name: d.name, signals: s.signals, score: s.score, band: s.band, trend: s.trend }));
    const riskCard = rk ? `<div class="ed-card w5 risk-card ${rk.level}"><h3>Risk of not renewing<span class="sub">${rk.days == null ? 'No renewal date: add Softcat\'s in Contacts and notes' : `${rk.renewalKind} renews in ${rk.days} days`}</span></h3>
      <div class="risk-top"><div class="risk-orb" style="--rc:${RISK_COL[rk.level]}"><b>${RISK_SHORT[rk.level]}</b><span>risk</span></div><div><div class="risk-level" style="color:${RISK_COL[rk.level]}">${RISK_TXT[rk.level]}</div>
        <div class="risk-meter"><i data-w="${rk.risk}%" style="width:0;background:linear-gradient(90deg,#36d399,#f5cf4a 50%,#ff6b7f)"></i></div>
        ${rk.days != null && rk.days >= 0 ? `<div class="risk-count"><b>${rk.days}</b> days to the ${esc(rk.renewalKind)} renewal${rk.days <= 120 ? ' · <span style="color:#ff9aa5">act now</span>' : ''}</div>` : ''}</div></div>
      ${rk.reasons.length ? `<ul class="risk-reasons">${rk.reasons.map((r) => `<li><span>${esc(r.t)}</span></li>`).join('')}</ul>` : '<p class="muted small">Nothing points to them leaving. Keep showing them value.</p>'}</div>` : '';
    // Value delivered
    const v = valueFor(d), mmax = Math.max(1, ...v.months.map((m) => m.v));
    const vrow = (icon, label, val, sub, pct) => `<div class="val-row"><span class="val-ico">${icon}</span><span class="val-l">${label}<small>${sub || ''}</small></span><b>${val}</b><div class="val-bar"><i data-w="${pct}%" style="width:0"></i></div></div>`;
    const valueCard = `<div class="ed-card w7 value-card"><h3>Value delivered<span class="sub">this year, from the plan below and their Snow Atlas</span></h3>
      <div class="val-hero"><div><div class="val-big" data-count="${Math.round(v.winTotal)}" data-fmt="money">£0</div><div class="muted small">found and saved for ${esc(d.name)} · ${v.wins} win${v.wins === 1 ? '' : 's'} logged</div></div>
        <div class="val-chart">${v.months.map((m, i) => `<div class="vc-col"><div class="vc-bar"><i data-w="${Math.round(100 * m.v / mmax)}%" style="height:0;--i:${i}"></i></div><span>${m.l}</span></div>`).join('')}</div></div>
      <div class="val-rows">
        ${vrow('↻', 'Renewals tracked', num(v.renCount), v.renValue ? moneyFmt(v.renValue, 'GBP') + ' recorded' : 'next 12 months', Math.min(100, v.renCount * 4))}
        ${vrow('✓', 'Actions completed', num(v.done), 'from the plan', Math.min(100, v.done * 12))}
        ${v.reviewed != null ? vrow('◎', 'SaaS apps reviewed', num(v.reviewed), 'approved or classified', c.saasApps ? Math.round(100 * v.reviewed / c.saasApps) : 0) : ''}
        ${v.scanned != null ? vrow('▣', 'Computers kept up to date', num(v.scanned), 'scanned recently', d.inventory?.total ? Math.round(100 * v.scanned / d.inventory.total) : 0) : ''}
        ${v.java ? vrow('☕', 'Oracle Java installs found', num(v.java), 'a saving to talk about', 100) : ''}
        ${c.saasInactive ? vrow('◌', 'Inactive SaaS users', num(c.saasInactive), 'seats that could be reclaimed or right-sized', c.saasUsers ? Math.round(100 * c.saasInactive / c.saasUsers) : 0) : ''}
      </div></div>`;
    // Engagement plan and value log
    const pc = S.data?.planCases || {}, nowScore = s.score;
    const plan = (d.plan || []).slice().sort((x, y) => (y.date || '').localeCompare(x.date || ''));
    const planCard = `<div class="ed-card w7 plan-card"><h3>Engagement plan<span class="sub">what you did, what it was worth, and what changed</span></h3>
      <form class="plan-form" data-plan-form><div class="seg"><button type="button" class="on" data-kind="action">Action</button><button type="button" data-kind="win">Win (£)</button></div>
        <input name="text" maxlength="300" placeholder="e.g. Ran a reports session for their finance team" autocomplete="off"><input name="amount" type="number" min="0" step="1" placeholder="£" class="amt" hidden><button class="chip-btn glow" type="submit">Add</button></form>
      <div class="plan-list">${plan.length ? plan.map((p) => { const cs = pc[p.id]; const delta = p.score != null && nowScore != null ? nowScore - p.score : null;
        return `<div class="plan-item ${p.kind}${p.done ? ' done' : ''}"><span class="pi-dot">${p.kind === 'win' ? '★' : p.done ? '✓' : '•'}</span>
          <div class="pi-main"><div class="pi-text">${esc(p.text)}</div><div class="pi-meta">${esc(new Date(p.date + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short' }))}${p.score != null ? ` · score then ${p.score}` : ''}${delta ? ` <span class="${delta > 0 ? 'trend-up' : 'trend-down'}">${delta > 0 ? '▲ +' : '▼ '}${delta} since</span>` : ''}${p.done ? ` · done ${esc(new Date(p.done + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short' }))}` : ''}
            ${cs ? ` · ${cs.link ? `<a href="${esc(safeUrl(cs.link))}" target="_blank" rel="noopener" class="case-mini ${cs.closed ? 'closed' : ''}">${esc(cs.number)} · ${esc(cs.state)}</a>` : `<span class="case-mini ${cs.closed ? 'closed' : ''}">${esc(cs.number)} · ${esc(cs.state)}</span>`}` : ''}</div></div>
          ${p.amount ? `<b class="pi-amt">${esc(moneyFmt(p.amount, 'GBP'))}</b>` : ''}
          <span class="pi-btns">${p.kind === 'action' && !p.done && !cs && snLiveNow() ? `<button class="chip-btn" data-plan-case="${esc(p.id)}" title="Open ServiceNow's New Case form for this action. ORBIT ticks it off when the case closes.">Raise case</button>` : ''}
            ${p.kind === 'action' ? `<button class="icon-mini" data-plan-done="${esc(p.id)}" data-on="${p.done ? 1 : 0}" title="${p.done ? 'Mark as not done' : 'Mark as done'}">${p.done ? '↺' : '✓'}</button>` : ''}<button class="icon-mini" data-plan-remove="${esc(p.id)}" title="Remove">✕</button></span></div>`; }).join('')
      : '<p class="muted small">Nothing yet. Add what you do for this customer (or press "+ Plan" on a step) and ORBIT shows what it did for their score.</p>'}</div></div>`;
    // Time-to-value checklist
    const ck = checklistFor(d), ckPct = ck.known ? Math.round(100 * ck.done / ck.known) : 0, cr = 34, cc = 2 * Math.PI * cr;
    const checkCard = `<div class="ed-card w5 check-card"><h3>Time to value<span class="sub">${ck.done} of ${ck.known} done</span></h3>
      <div class="ck-top"><svg viewBox="0 0 84 84" class="ck-ring"><circle cx="42" cy="42" r="${cr}" fill="none" stroke="rgba(255,255,255,.08)" stroke-width="8"/><circle class="ck-arc" cx="42" cy="42" r="${cr}" fill="none" stroke="url(#ckGrad)" stroke-width="8" stroke-linecap="round" stroke-dasharray="${cc}" stroke-dashoffset="${cc}" data-target="${cc - cc * ckPct / 100}" transform="rotate(-90 42 42)"/><defs><linearGradient id="ckGrad"><stop offset="0" stop-color="#6e8bff"/><stop offset="1" stop-color="#36d399"/></linearGradient></defs><text x="42" y="47" text-anchor="middle">${ckPct}%</text></svg>
        <p class="muted small">The setup that gets a customer real value from Snow Atlas. Customers who get here quickly stay longer.</p></div>
      <ul class="ck-list">${ck.items.map((i) => `<li class="${i.ok === true ? 'ok' : i.ok === false ? 'todo' : 'na'}"><span class="ck-box">${i.ok === true ? '✓' : i.ok === false ? '' : '?'}</span><span class="ck-t">${esc(i.t)}<small>${esc(i.sub || (i.ok == null ? 'Can\'t be read yet' : ''))}</small></span>
        ${i.ok === false ? `<span class="ck-btns"><button class="chip-btn" data-step-plan="${esc(i.todo)}" title="Add to the engagement plan">+ Plan</button>${snLiveNow() ? `<button class="chip-btn" data-step-case="${esc(i.todo)}" title="Add to the plan and open ServiceNow's New Case form for it">Raise case</button>` : ''}</span>` : ''}</li>`).join('')}</ul></div>`;
    // "+ Plan" and "Raise case" on the road-to-next-band steps
    const roadHtml = road.replace(/<li( class="more")?><span>([\s\S]*?)<\/span><span class="pts">(\+\d+)<\/span><\/li>/g, (m, more, text, pts) => `<li${more || ''}><span>${text}<span class="step-btns"><button class="chip-btn" data-step-plan="${text}">+ Plan</button>${snLiveNow() ? `<button class="chip-btn" data-step-case="${text}">Raise case</button>` : ''}</span></span><span class="pts">${pts}</span></li>`);
    // Cases they've raised (ServiceNow, 12 months): for the conversation, not the score. Filled in once the report answers.
    const ticketsCard = `<div class="ed-card w12 tickets-card" id="edTickets"><h3>Cases they've raised<span class="sub">SAM Technical cases in ServiceNow, last 12 months · doesn't affect the score</span></h3><div class="skel"></div></div>`;
    const cards = [hero, riskCard, valueCard, roadHtml, parts, trend, activity, planCard, checkCard, usage, expiries, settings, outcomesCard(d), ticketsCard].filter(Boolean);
    $('edBody').innerHTML = `<div class="ed-grid${still ? ' still' : ''}">${cards.map((h, i) => h.replace('class="ed-card', `style="--i:${i}" class="ed-card`)).join('')}</div>`;
    const grid = $('edBody').querySelector('.ed-grid');
    requestAnimationFrame(() => requestAnimationFrame(() => $('edBody').querySelectorAll('.ed-gauge .arc, .ck-arc').forEach((el) => { el.style.strokeDashoffset = el.dataset.target; })));
    $('edBody').querySelectorAll('.vc-bar i').forEach((el) => { el.dataset.h = el.dataset.w; el.removeAttribute('data-w'); });
    requestAnimationFrame(() => requestAnimationFrame(() => $('edBody').querySelectorAll('.vc-bar i').forEach((el) => { el.style.height = el.dataset.h; })));
    animateIn(grid);
    S.edData = d;
    loadEngTickets(d, band);
  }
  // ---------- Engagement tools: setup status, scoring settings, the summary
  function openTool(title, sub, html) { $('etTitle').innerHTML = title; $('etSub').textContent = sub; $('etBody').innerHTML = html; $('engTool').hidden = false; }
  $('etClose').addEventListener('click', () => { $('engTool').hidden = true; });
  $('engTool').addEventListener('click', (e) => { if (e.target === $('engTool')) $('engTool').hidden = true; });
  // Setup status: what ORBIT could read for each customer (from the last engagement read), and what to ask them for
  const SU_COLS = [['computers', 'Computers', 'View computer data'], ['audit', 'Audit log', 'View audit logs for system (System tab)'], ['licences', 'Licences', 'View license data'], ['agreements', 'Agreements', 'View agreement'],
    ['entitlements', 'Atlas licence', 'View license entitlements (System tab), and the tenant ID in ORBIT'], ['saas', 'SaaS', 'View SaaS applications, subscriptions, and users'], ['saasUsers', 'SaaS users', 'Read access to user consolidation data'],
    ['cloud', 'Cloud', 'View cloud inventory connector resources'], ['org', 'Org', 'View organization structure'], ['metrics', 'Metrics', 'Custom Metrics (System tab)'], ['oracle', 'Java', 'View Oracle data']];
  async function openSetup() {
    openTool('Setup status <span class="preview-tag">Preview</span>', 'What ORBIT could read for each Snow Atlas customer at its last engagement read', '<div class="skel"></div><div class="skel"></div>');
    let r; try { r = await api('/api/engagement/setup'); } catch (e) { r = { error: /not found/i.test(e.message) ? 'Quit ORBIT from the tray and reopen it to use this.' : e.message }; }
    if (r.error) { $('etBody').innerHTML = `<p class="err small">${esc(r.error)}</p>`; return; }
    const mark = (v) => v === 'yes' ? '<span class="su-yes" title="Readable">✓</span>' : v === 'no' ? '<span class="su-no" title="Not allowed">✗</span>' : v === 'nl' ? '<span class="su-nl" title="Not in their Snow Atlas licences: nothing to ask for">n/l</span>' : '<span class="su-unread" title="Not read yet">–</span>';
    const rows = (r.rows || []).slice().sort((a, b) => (b.read ? 0 : 1) - (a.read ? 0 : 1) || a.name.localeCompare(b.name));
    const full = rows.filter((x) => SU_COLS.every(([k]) => x[k] === 'yes' || x[k] === 'nl') && x.tenantId && !x.expired).length;
    const ask = (x) => { const miss = SU_COLS.filter(([k]) => x[k] === 'no').map(([, , p]) => p); const bits = [];
      if (x.expired) bits.push(`<span class="su-no">All their Snow Atlas licences have run out${x.lastExpiry ? ' (' + esc(new Date(x.lastExpiry).toLocaleDateString('en-GB')) + ')' : ''}: still a customer?</span>`);
      if (!x.ready && !S.data?.demo) bits.push('Add the client ID and secret in Connections');
      else if (!x.read) bits.push('Not read yet: press ↻ on the Engagement panel');
      if (miss.length) bits.push(`Ask them to tick: <b>${miss.map(esc).join('</b>, <b>')}</b>`);
      if (!x.tenantId) bits.push('Add their tenant ID in Connections'); if (!x.softcatRenewal) bits.push('Add the Softcat renewal date in Contacts and notes');
      return bits.length ? bits.join(' · ') : '<span class="su-yes">All set</span>'; };
    const askText = rows.map((x) => { const miss = SU_COLS.filter(([k]) => x[k] === 'no').map(([, , p]) => p); return miss.length ? `${x.name}: ${miss.join('; ')}` : null; }).filter(Boolean).join('\n');
    $('etBody').innerHTML = `<div class="ep-summary" style="padding:0 0 12px"><div class="ep-stat green"><b>${full}</b><span>Fully set up</span></div><div class="ep-stat amber"><b>${rows.length - full}</b><span>Need something</span></div><div class="ep-stat"><b>${rows.filter((x) => !x.read).length}</b><span>Not read yet</span></div></div>
      <div class="su-legend"><span><span class="su-yes">✓</span> readable</span><span><span class="su-no">✗</span> not allowed: a permission to tick</span><span><span class="su-nl">n/l</span> not in their licences: nothing to ask</span><span><span class="su-unread">–</span> not read yet</span><button class="chip-btn" id="suCopy" style="margin-left:auto">Copy what to ask for</button></div>
      <div class="su-wrap"><table class="su-grid"><thead><tr><th>Customer</th>${SU_COLS.map(([, l]) => `<th>${l}</th>`).join('')}<th>Tenant ID</th><th>Softcat date</th><th>What to do</th></tr></thead><tbody>
      ${rows.map((x) => `<tr><td>${esc(x.name)}<div class="muted small">${esc(regionName(x.region))}</div></td>${SU_COLS.map(([k]) => `<td>${mark(x[k])}</td>`).join('')}<td>${mark(x.tenantId ? 'yes' : 'no')}</td><td>${x.softcatRenewal ? `<span class="su-yes" title="${esc(x.softcatRenewal)}">✓</span>` : mark('no')}</td><td class="su-ask">${ask(x)}</td></tr>`).join('')}</tbody></table></div>
      <p class="ed-foot">Read-only permissions only: never tick anything marked Write, Update, Create or Delete. See docs/atlas-engagement-setup.md for the steps.</p>`;
    $('suCopy').onclick = () => { navigator.clipboard?.writeText(askText || 'Everyone is set up.'); caseNote('Copied', 'The permissions each customer still needs to tick, one line per customer.'); };
  }
  // Scoring settings (preview): weights, the band lines and the red hold, with a live preview of who moves
  const SC_PARTS = [['people', 'Active people', 'Their own people signing in'], ['self', 'Self-sufficiency', 'Their sign-ins vs Softcat\'s'], ['reports', 'Reports', 'Reports their people export'], ['owns', 'Using what they own', 'Licensed modules with data'],
    ['licensing', 'Licence management', 'Licences, agreements, SaaS reviewed'], ['setup', 'Set-up depth', 'Organisation structure, custom metrics'], ['inventory', 'Inventory reporting', 'Computers reporting (full marks at the 70% line)']];
  async function openScoring() {
    let r; try { r = await api('/api/engagement/config'); } catch (e) { r = { error: e.message }; }
    if (r.error || !r.config) { openTool('Scoring', '', `<p class="err small">${esc(r.error || 'Quit ORBIT from the tray and reopen it to use this.')}</p>`); return; }
    const c = r.config, outs = (ENG.data?.customers || []).map((x) => x.lastOutcome).filter(Boolean);
    const avg = (o) => { const l = outs.filter((x) => x.outcome === o && x.score != null); return l.length ? `${l.length} · average score ${Math.round(l.reduce((t, x) => t + x.score, 0) / l.length)}` : 'none yet'; };
    openTool('Engagement scoring <span class="preview-tag">Preview</span>', c.standard ? 'Standard weights. Change them to try a different balance: everyone is re-scored straight away.' : 'Your weights are in use. Reset puts the standard ones back.', `
      <div class="sc-grid">${SC_PARTS.map(([k, l, s]) => `<div class="sc-row"><label for="sc_${k}">${l}</label><input id="sc_${k}" type="number" min="0" max="60" step="1" value="${c.weights[k]}"><input type="range" min="0" max="60" step="1" value="${c.weights[k]}" data-sync="sc_${k}"><small>${s}. 0 leaves it out.</small></div>`).join('')}
        <div class="sc-row"><label for="sc_amber">Amber from</label><input id="sc_amber" type="number" min="10" max="85" value="${c.amber}"><small>Below this is red.</small></div>
        <div class="sc-row"><label for="sc_green">Green from</label><input id="sc_green" type="number" min="15" max="95" value="${c.green}"><small>Must be at least 5 above amber.</small></div>
        <div class="sc-row"><label for="sc_red">Held at red under (% reporting)</label><input id="sc_red" type="number" min="0" max="69" value="${c.redHoldPct}"><small>Under the 70% line they can't be green; under this they can't be better than red.</small></div></div>
      <div class="actions" style="margin-top:12px"><button class="btn" id="scSave">Save and re-score</button><button class="btn ghost" id="scReset">Reset to standard</button></div>
      <h4>Does the score predict renewals?</h4><p class="small">Renewed: ${avg('renewed')} · Downgraded: ${avg('downgraded')} · Lost: ${avg('lost')}</p>
      <p class="ed-foot">Record what happens at each renewal on the customer's dashboard. Once lost customers average clearly lower than renewed ones, the weights are working.</p>
      <div class="sc-preview" id="scPreview"></div>`);
    const drawPreview = () => { $('scPreview').innerHTML = (ENG.data?.customers || []).filter((x) => x.score != null).sort((a, b) => a.score - b.score).map((x) => `<span class="band-chip ${x.band}" title="${esc(x.name)}">${esc(x.name.split(' ')[0])} ${x.score}</span>`).join(''); };
    drawPreview();
    $('etBody').oninput = (e) => { const s = e.target.dataset?.sync; if (s) $(s).value = e.target.value; else if (e.target.id?.startsWith('sc_')) { const rg = $('etBody').querySelector(`[data-sync="${e.target.id}"]`); if (rg) rg.value = e.target.value; } };
    const save = async (body) => { const x = await api('/api/engagement/config', 'POST', body).catch((e) => ({ error: e.message })); if (x.error) { caseNote("Couldn't save", x.error); return; } await loadEngagement(); drawPreview(); caseNote(body.op === 'reset' ? 'Standard scoring back' : 'Scoring saved', 'Everyone has been re-scored.'); };
    $('scSave').onclick = () => save({ weights: Object.fromEntries(SC_PARTS.map(([k]) => [k, Number($('sc_' + k).value)])), amber: Number($('sc_amber').value), green: Number($('sc_green').value), redHoldPct: Number($('sc_red').value) });
    $('scReset').onclick = () => { if (confirm('Put the standard scoring back?')) save({ op: 'reset' }); };
  }
  // The summary: one page with every customer's engagement, risk, value and renewals (a PDF in Downloads)
  // Designed like the OrbPack (26 Nov 2026): the same header band, banner, rings, cards, pills and footer. Engagement and Technical
  // health side by side; "renewal risk" is the same rule as Campaigns › Renewal risk (renewing in 90 days).
  async function bossSummary(btn) {
    const all = ENG.data?.customers || []; if (!all.length) return;
    const was = btn.textContent; btn.disabled = true; btn.textContent = 'Preparing…';
    if (!S.tech) await loadTech();
    const techOf = (c) => S.tech?.scores?.[c.kind === 'spe' ? c.id : 'atlas:' + c.id] || null;
    const scored = all.filter((c) => c.score != null), n = (b) => scored.filter((c) => c.band === b).length;
    const avg = scored.length ? Math.round(scored.reduce((t, c) => t + c.score, 0) / scored.length) : null;
    const tScored = all.map(techOf).filter((t) => t && t.score != null), tn = (b) => tScored.filter((t) => t.band === b).length;
    const tAvg = tScored.length ? Math.round(tScored.reduce((s, t) => s + t.score, 0) / tScored.length) : null;
    const risk = riskRows(), high = risk.filter((x) => x.level === 'high'), med = risk.filter((x) => x.level === 'medium');
    const value = all.reduce((t, c) => t + (c.value?.total || 0), 0), wins = all.reduce((t, c) => t + (c.value?.wins || 0), 0), done = all.reduce((t, c) => t + (c.value?.done || 0), 0);
    const outs = all.map((c) => c.lastOutcome).filter(Boolean), oc = (o) => outs.filter((x) => x.outcome === o).length;
    const day = new Date().toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric' });
    const cls = (b) => (b === 'green' ? 'good' : b === 'amber' ? 'warn' : b === 'red' ? 'bad' : 'na');
    const pill = (score, band) => (score == null ? '<span class="pill na">–</span>' : `<span class="pill ${cls(band)}">${score}</span>`);
    // A score ring (0-100, shows the number rather than a %)
    const ring = (v, c) => { const r = 34, k = 2 * Math.PI * r, x = Math.max(0, Math.min(100, v || 0)); return `<svg class="ring ${c}" viewBox="0 0 90 90" width="92" height="92"><circle cx="45" cy="45" r="${r}" class="ring-bg"/><circle cx="45" cy="45" r="${r}" class="ring-fg" stroke-dasharray="${(k * x / 100).toFixed(1)} ${k.toFixed(1)}" transform="rotate(-90 45 45)"/><text x="45" y="51" text-anchor="middle">${v == null ? '–' : v}</text></svg>`; };
    const bandCls = (v) => (v == null ? 'na' : v >= 75 ? 'good' : v >= 50 ? 'warn' : 'bad');
    const rag = (r, a, g) => { const t = r + a + g || 1; return `<div class="rag"><i class="bad" style="width:${100 * r / t}%"></i><i class="warn" style="width:${100 * a / t}%"></i><i class="good" style="width:${100 * g / t}%"></i></div><div class="rag-k"><span><b class="score-bad">${r}</b> red</span><span><b class="score-warn">${a}</b> amber</span><span><b class="score-good">${g}</b> green</span></div>`; };
    const st = high.length ? { c: 'bad', i: '!', w: `${high.length} customer${high.length === 1 ? ' is' : 's are'} at high risk at renewal` } : n('red') ? { c: 'warn', i: '~', w: `${n('red')} customer${n('red') === 1 ? '' : 's'} with red engagement` } : { c: 'good', i: '✓', w: 'No customers at high risk' };
    const ct = Object.values(S.data?.muted || {}).filter((m) => m?.reason === 'contacted' && new Date(m.until) > new Date()).sort((a, b) => String(a.contactedOn).localeCompare(String(b.contactedOn)));
    const rdate = (d) => new Date(d + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
    const html = `<!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src data:">
      <title>Customer engagement summary · ${esc(day)}</title><style>${PDF_CSS}
        .rag { display: flex; height: 12px; border-radius: 6px; overflow: hidden; background: #EEE9F5; margin: 10px 0 6px; } .rag i { display: block; height: 100%; }
        .rag i.bad { background: #C62F45; } .rag i.warn { background: #D98200; } .rag i.good { background: #13795B; }
        .rag-k { display: flex; gap: 14px; font-size: 8.5pt; color: #6B6680; } .rag-k b { font-size: 11pt; }
        .two { grid-template-columns: 1fr 1fr; } .panel h3 { margin: 0; font-size: 10pt; } .panel .big { display: flex; align-items: center; gap: 12px; }
        .why { font-size: 8.3pt; color: #5B566E; } .pv { display: inline-block; padding: 1px 8px; border-radius: 99px; background: rgba(255,255,255,.2); font-size: 8pt; font-weight: 700; letter-spacing: .08em; vertical-align: middle; }
      </style></head><body>
      <header class="hero"><div class="brand">${PDF_LOGO}ORBIT</div><div class="kicker">Customer engagement summary <span class="pv">PREVIEW</span></div><h1>Snow Atlas and SPE customers</h1>
        <div class="meta"><span class="chip">${esc(day)}</span><span class="chip">${all.length} customers</span><span class="chip">${scored.length} with an engagement score</span>${greetName() ? `<span class="chip">Prepared by ${esc(greetName())}</span>` : ''}</div></header>
      <main>
        <div class="banner ${st.c}"><div class="ic">${st.i}</div><div><b>${esc(st.w)}</b><br><span>${risk.length} renewing in the next 90 days · ${med.length} at medium risk · average engagement ${avg ?? '–'}, average Technical health ${tAvg ?? '–'}.</span></div></div>
        <div class="cards">
          <div class="card hl">${ring(avg, bandCls(avg))}<div><div class="l">Average engagement</div></div></div>
          <div class="card hl">${ring(tAvg, bandCls(tAvg))}<div><div class="l">Average Technical health</div></div></div>
          <div class="card"><div class="v" style="color:#C62F45">${high.length}</div><div class="l">High risk at renewal (next 90 days)</div><span class="d">${med.length} medium</span></div>
          <div class="card"><div class="v">${esc(moneyFmt(value, 'GBP'))}</div><div class="l">Value logged</div><span class="d">${wins} win${wins === 1 ? '' : 's'} · ${done} action${done === 1 ? '' : 's'} done</span></div>
        </div>
        <div class="two" style="margin-top:12px">
          <div class="panel"><h3>Engagement</h3><span class="small muted">How much each customer gets out of Snow (SPE: data health only)</span>${rag(n('red'), n('amber'), n('green'))}</div>
          <div class="panel"><h3>Technical health</h3><span class="small muted">Is the platform working: inventory, data, agents, Extenders</span>${rag(tn('red'), tn('amber'), tn('green'))}</div>
        </div>
        <h2>Renewing in the next 90 days</h2>
        ${risk.length ? `<table><thead><tr><th>Customer</th><th>Renews</th><th class="n">Technical</th><th class="n">Engagement</th><th>Risk</th><th>Why</th></tr></thead><tbody>${risk.map((x) => `<tr><td><b>${esc(x.c.name)}</b></td>
          <td style="white-space:nowrap">${esc(rdate(x.r.ends))}<div class="small muted">in ${daysLeft(x.r.ends)} days · ${esc(x.r.kind)}</div></td>
          <td class="n">${pill(x.c.tech?.score, x.c.tech?.band)}</td><td class="n">${pill(x.e?.score, x.e?.band)}</td>
          <td><span class="pill ${x.level === 'high' ? 'bad' : x.level === 'medium' ? 'warn' : 'good'}">${esc(x.level)}</span></td><td class="why">${esc(x.why.join(' · ') || 'Nothing worrying')}</td></tr>`).join('')}</tbody></table>` : '<p class="muted">Nobody renews in the next 90 days.</p>'}
        <h2>Every customer</h2>
        <table><thead><tr><th>Customer</th><th class="n">Engagement</th><th class="n">Trend</th><th class="n">Technical</th><th class="n">Value logged</th><th>Last renewal</th></tr></thead><tbody>
        ${all.slice().sort((a, b) => (a.score ?? 999) - (b.score ?? 999) || a.name.localeCompare(b.name)).map((c) => { const t = techOf(c); return `<tr><td><b>${esc(c.name)}</b>${c.kind === 'spe' ? ` <span class="pill na">${c.hosted ? 'Hosted' : 'SPE'}</span>` : ''}${c.muted ? ' <span class="pill na">muted</span>' : ''}</td>
          <td class="n">${pill(c.score, c.band)}</td><td class="n">${c.trend == null ? '–' : `<span class="${c.trend > 0 ? 'score-good' : c.trend < 0 ? 'score-bad' : 'muted'}">${c.trend > 0 ? '▲ +' : c.trend < 0 ? '▼ ' : ''}${c.trend}</span>`}</td>
          <td class="n">${pill(t?.score, t?.band)}</td><td class="n">${c.value?.total ? esc(moneyFmt(c.value.total, 'GBP')) : '–'}</td><td>${c.lastOutcome ? `<span class="pill ${c.lastOutcome.outcome === 'renewed' ? 'good' : c.lastOutcome.outcome === 'lost' ? 'bad' : 'warn'}">${esc(c.lastOutcome.outcome)}</span> <span class="small muted">${/^\d{4}-\d{2}-\d{2}$/.test(c.lastOutcome.date || '') ? esc(rdate(c.lastOutcome.date)) : esc(c.lastOutcome.date || '')}</span>` : '–'}</td></tr>`; }).join('')}</tbody></table>
        ${outs.length ? `<h2>Renewal outcomes recorded</h2><div class="cards three"><div class="card"><div class="v score-good">${oc('renewed')}</div><div class="l">Renewed</div></div><div class="card"><div class="v score-warn">${oc('downgraded')}</div><div class="l">Downgraded</div></div><div class="card"><div class="v score-bad">${oc('lost')}</div><div class="l">Lost</div></div></div>` : ''}
        ${ct.length ? `<h2>Contacted, no response</h2><table><thead><tr><th>Customer</th><th>Contacted</th><th>Case</th><th>By</th><th>Note</th></tr></thead><tbody>${ct.map((m) => `<tr><td><b>${esc(m.name)}</b></td><td>${esc(rdate(m.contactedOn))}</td><td>${esc(m.caseNumber || '–')}</td><td>${esc(m.by || '–')}</td><td>${esc(m.note || '')}</td></tr>`).join('')}</tbody></table>
          <p class="small muted">We reached out about inventory and had no reply. Their scores are unchanged; they're kept out of the daily feed until they're back at ${reportLine(S.data?.snow)}% reporting.</p>` : ''}
        <div class="note">Engagement is a preview: the weights are still being tuned. Technical health is out of 100 (inventory 40, data processing 25, agents 20, Extenders and connectors 15); 75+ green, 50–74 amber. Renewal risk uses Softcat and Flexera renewal dates in the next 90 days, scored on Technical health, Engagement and its trend, customer sign-ins, red problems and licence use. SPE (Dedicated) customers are scored only on inventory, licences, agreements and set-up, as Snow License Manager has no sign-in log. Counts come from each customer's Snow Atlas or Snow License Manager (no names); value and actions as logged by the team.</div>
      </main>
      <footer><span>ORBIT · Customer engagement summary</span><span>Generated ${esc(new Date().toLocaleString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }))}</span></footer></body></html>`;
    try { const res = await api('/api/report/pdf', 'POST', { html, name: `engagement-summary-${new Date().toISOString().slice(0, 10)}` }); if (res.error) caseNote("Couldn't make the PDF", res.error); else caseNote('Summary saved', `In your Downloads folder${res.file ? ': ' + res.file : ''}. It opens now.`); }
    catch (e) { caseNote("Couldn't make the PDF", e.message); }
    finally { btn.disabled = false; btn.textContent = was; }
  }
  $('epSetupBtn').addEventListener('click', openSetup);
  $('epScoringBtn').addEventListener('click', openScoring);
  $('epBossBtn').addEventListener('click', (e) => bossSummary(e.currentTarget));
  // Renewal outcomes on the dashboard: record what happened at a renewal, with the score at the time
  function outcomesCard(d) {
    const outs = d.outcomes || [], today = new Date().toISOString().slice(0, 10);
    // A renewal that passed in the last 90 days with nothing recorded: ask
    const passed = [[notesFor(d.name)?.softcatRenewal, 'Softcat service'], ...((d.licences || []).map((l) => [l.expires, 'Snow Atlas']))]
      .filter(([dt]) => dt && dt < today && daysSince(dt + 'T12:00:00') <= 90).filter(([dt, k]) => !outs.some((o) => o.date === dt && o.kind === k)).sort((a, b) => b[0].localeCompare(a[0]))[0];
    return `<div class="ed-card w12 out-card"><h3>Renewal outcomes<span class="sub">what happened at each renewal · used to check the score</span></h3>
      ${passed ? `<div class="out-prompt">💬 Their ${esc(passed[1])} renewal was on ${esc(ymdText(passed[0]))}. Did they renew? <button class="chip-btn" data-out-quick="renewed" data-out-date="${passed[0]}" data-out-kind="${esc(passed[1])}">Renewed</button><button class="chip-btn" data-out-quick="downgraded" data-out-date="${passed[0]}" data-out-kind="${esc(passed[1])}">Downgraded</button><button class="chip-btn" data-out-quick="lost" data-out-date="${passed[0]}" data-out-kind="${esc(passed[1])}">Lost</button></div>` : ''}
      <form class="out-form" data-out-form><input name="date" type="date" value="${today}" required><select name="kind"><option>Softcat service</option><option>Snow Atlas</option></select><select name="outcome"><option value="renewed">Renewed</option><option value="downgraded">Downgraded</option><option value="lost">Lost</option></select><input name="reason" maxlength="300" placeholder="Why (in their words, if they said)"><button class="chip-btn glow" type="submit">Record</button></form>
      ${outs.length ? outs.map((o) => `<div class="out-item"><span>${esc(ymdText(o.date))}</span><span>${esc(o.kind)}</span><span>${esc(o.reason || '')}</span><span class="out-tag ${o.outcome}">${esc(o.outcome)}</span><span class="small muted">score then ${o.score ?? '–'} <button class="icon-mini" data-out-remove="${esc(o.id)}" title="Remove">✕</button></span></div>`).join('') : '<p class="muted small">Nothing recorded yet. After a few renewals, ORBIT can show whether the score predicts who stays.</p>'}</div>`;
  }
  async function outcomeOp(body) {
    const r = await api('/api/engagement/outcome', 'POST', Object.assign({ id: S.edData?.id }, body)).catch((e) => ({ error: /not found/i.test(e.message) ? 'Quit ORBIT from the tray and reopen it to use this.' : e.message }));
    if (r.error) { caseNote("Couldn't record it", r.error); return; }
    if (S.edData) { S.edData.outcomes = (r.outcomes || []).slice().sort((a, b) => (b.date || '').localeCompare(a.date || '')); drawEngDash(S.edData, true); }
    loadEngagement();
  }
  $('engDash').addEventListener('click', (e) => {
    const q = e.target.closest('[data-out-quick]'); if (q) { const reason = q.dataset.outQuick === 'renewed' ? '' : (prompt('Why? (optional)') || ''); outcomeOp({ date: q.dataset.outDate, kind: q.dataset.outKind, outcome: q.dataset.outQuick, reason }); return; }
    const rm = e.target.closest('[data-out-remove]'); if (rm && confirm('Remove this outcome?')) outcomeOp({ op: 'remove', outcomeId: rm.dataset.outRemove });
  });
  $('engDash').addEventListener('submit', (e) => {
    const f = e.target.closest('[data-out-form]'); if (!f) return; e.preventDefault();
    outcomeOp({ date: f.date.value, kind: f.kind.value, outcome: f.outcome.value, reason: f.reason.value }).then(() => caseNote('Outcome recorded', 'Thanks: it helps check the score against real renewals.'));
  });

  // The tickets section: the same ServiceNow search as the Technical health report (12 months), so the numbers match it
  const ticketCache = {};
  async function loadEngTickets(d, band) {
    const key = 'atlas:' + d.id, box = () => $('edTickets');
    let r = ticketCache[key] && Date.now() - ticketCache[key].at < 600e3 ? ticketCache[key].r : null;
    if (!r) { try { r = await api(`/api/report?customer=${encodeURIComponent(key)}&period=year`); ticketCache[key] = { r, at: Date.now() }; } catch (e) { r = { error: e.message }; } }
    if (!box() || S.edData?.id !== d.id) return;
    const t = r?.tickets;
    const head = '<h3>Cases they\'ve raised<span class="sub">SAM Technical cases in ServiceNow, last 12 months · doesn\'t affect the score</span></h3>';
    if (!t || t.error) { box().innerHTML = head + `<p class="muted small">${esc(t?.error || r?.error || 'No ServiceNow figures for this customer yet.')}</p>`; return; }
    const list = (t.list || []).slice().sort((a, b) => (b.opened || '').localeCompare(a.opened || ''));
    const last = list[0]?.opened || null, quiet = last ? Math.floor(daysSince(last + 'T12:00:00')) : null;
    // Cases by month, last 12 months (from the newest 100)
    const months = []; for (let i = 11; i >= 0; i--) { const m = new Date(); m.setDate(1); m.setMonth(m.getMonth() - i); months.push({ k: m.toISOString().slice(0, 7), l: m.toLocaleDateString('en-GB', { month: 'short' }), v: 0 }); }
    list.forEach((c) => { const m = months.find((x) => x.k === String(c.opened).slice(0, 7)); if (m) m.v++; });
    const mmax = Math.max(1, ...months.map((m) => m.v)), themes = (t.themes || []).filter((x) => x.count > 0).slice(0, 6), tmax = Math.max(1, ...themes.map((x) => x.count));
    // The gentle prompt: silence is worth a conversation, especially when engagement is low
    const prompts = [];
    if (!t.raised) prompts.push(['quiet', `<b>No cases raised in the last 12 months.</b> Customers who go quiet aren't always happy. It's worth a check-in on how Snow Atlas and the service are working for them${band === 'red' || band === 'amber' ? `, especially with engagement ${band}` : ''}.`]);
    else if (quiet != null && quiet >= 180) prompts.push(['quiet', `<b>No cases raised in ${Math.floor(quiet / 30)} months.</b> Customers who go quiet aren't always happy. A check-in could surface problems they haven't told us about${band === 'red' || band === 'amber' ? `, especially with engagement ${band}` : ''}.`]);
    else if (quiet != null && quiet >= 90 && (band === 'red' || band === 'amber')) prompts.push(['quiet', `<b>No cases in ${Math.floor(quiet / 30)} months, and engagement is ${band}.</b> Worth asking whether anything's getting in their way.`]);
    if (t.high >= 3) prompts.push(['hot', `<b>${t.high} high-priority cases in 12 months.</b> Check they were resolved to the customer's satisfaction: it'll come up at renewal.`]);
    if (t.open >= 5) prompts.push(['hot', `<b>${t.open} cases open now.</b> A long open list can feel like slow service from their side.`]);
    if (!prompts.length && t.raised) prompts.push(['ok', `${t.raised} case${t.raised === 1 ? '' : 's'} in 12 months, the latest ${quiet === 0 ? 'today' : quiet + ' days ago'}. They're talking to us: good.`]);
    const kpi = (v, l, cls) => `<div class="ed-kpi ${cls || ''}"><b>${v}</b><span>${l}</span></div>`;
    box().innerHTML = head + `${prompts.map(([c, h]) => `<div class="tk-prompt ${c}">${c === 'ok' ? '✓' : c === 'hot' ? '!' : '💬'} <span>${h}</span></div>`).join('')}
      <div class="tk-grid"><div class="ed-kpis tk-kpis">${kpi(num(t.raised || 0), 'Raised in 12 months')}${kpi(num(t.open || 0), 'Open now', t.open ? 'warm' : '')}${kpi(num(t.high || 0), 'P1–P2 in 12 months', t.high ? 'warm' : '')}${kpi(last ? (quiet === 0 ? 'Today' : quiet + 'd ago') : 'None', 'Last case')}</div>
        <div class="tk-chart">${months.map((m, i) => `<div class="vc-col"><div class="vc-bar"><i style="height:0;--i:${i}" data-h="${Math.round(100 * m.v / mmax)}%" title="${m.l}: ${m.v}"></i></div><span>${m.l}</span></div>`).join('')}</div></div>
      ${themes.length ? `<div class="ed-events">${themes.map((x) => `<div class="ed-event"><span>${esc(x.name || 'No category')}</span><div class="bar"><i data-w="${Math.round(100 * x.count / tmax)}%" style="width:0"></i></div><b>${num(x.count)}</b></div>`).join('')}</div>` : ''}
      ${list.length ? `<div class="tk-list">${list.slice(0, 5).map((c) => `<a class="tk-row" ${c.link ? `href="${esc(safeUrl(c.link))}" target="_blank" rel="noopener"` : ''}><span class="num">${esc(c.number)}</span><span class="tk-t">${esc(c.title)}</span><span class="muted small">${esc(c.state || '')} · ${esc(dayText(c.opened))}</span></a>`).join('')}</div>` : ''}
      <p class="ed-foot">${t.raised > list.length ? `The chart shows the latest ${list.length} of ${num(t.raised)}. ` : ''}Counted with the same ServiceNow search as their Technical health report: account or company name, and assigned to Asset Intelligence: SAM Technical.${t.listUrl ? ` <a href="${esc(safeUrl(t.listUrl))}" target="_blank" rel="noopener">Open this list in ServiceNow</a>` : ''}</p>`;
    animateIn(box());
    requestAnimationFrame(() => requestAnimationFrame(() => box()?.querySelectorAll('.tk-chart i').forEach((el) => { el.style.height = el.dataset.h; })));
  }
  $('edClose').addEventListener('click', () => { $('engDash').hidden = true; });
  $('engDash').addEventListener('submit', (e) => {
    const f = e.target.closest('[data-plan-form]'); if (!f) return; e.preventDefault();
    const text = f.text.value.trim(); if (!text) { f.text.focus(); return; }
    planOp({ kind: f.dataset.kind || 'action', text, amount: f.amount.value }).then((r) => { if (r) caseNote(f.dataset.kind === 'win' ? 'Win logged' : 'Added to the plan', text); });
  });
  $('engDash').addEventListener('click', (e) => {
    if (e.target === $('engDash')) { $('engDash').hidden = true; return; }
    const em = e.target.closest('[data-ed-email]'); if (em) { engagementEmail(em); return; }
    const kd = e.target.closest('.plan-form [data-kind]');
    if (kd) { const f = kd.closest('form'); f.querySelectorAll('[data-kind]').forEach((b) => b.classList.toggle('on', b === kd)); f.dataset.kind = kd.dataset.kind; f.querySelector('.amt').hidden = kd.dataset.kind !== 'win'; f.text.placeholder = kd.dataset.kind === 'win' ? 'e.g. Reclaimed 40 unused Visio licences at renewal' : 'e.g. Ran a reports session for their finance team'; return; }
    const pd = e.target.closest('[data-plan-done]'); if (pd) { planOp({ op: pd.dataset.on === '1' ? 'undone' : 'done', entryId: pd.dataset.planDone }); return; }
    const pr = e.target.closest('[data-plan-remove]'); if (pr) { if (confirm('Remove this from the plan?')) planOp({ op: 'remove', entryId: pr.dataset.planRemove }); return; }
    const pcb = e.target.closest('[data-plan-case]'); if (pcb) { raisePlanCase(pcb.dataset.planCase, pcb); return; }
    const sp = e.target.closest('[data-step-plan]'); if (sp) { sp.disabled = true; planOp({ kind: 'action', text: sp.dataset.stepPlan }).then((r) => { if (r) caseNote('Added to the plan', sp.dataset.stepPlan); }); return; }
    const sc = e.target.closest('[data-step-case]');
    if (sc) { sc.disabled = true; planOp({ kind: 'action', text: sc.dataset.stepCase }).then((r) => { if (r?.added) { const b = $('edBody').querySelector(`[data-plan-case="${r.added.id}"]`); raisePlanCase(r.added.id, b || sc); } }); return; }
    if (e.target.closest('[data-ed-tech]')) { $('engDash').hidden = true; openReport(null, S.edData?.name); }
    if (e.target.closest('[data-ed-conn]')) { $('engDash').hidden = true; openSettings('connections'); }
    if (e.target.closest('[data-customer]')) $('engDash').hidden = true;
  });
  document.addEventListener('keydown', (e) => { if (e.key !== 'Escape') return; if (!$('engDash').hidden) { $('engDash').hidden = true; e.stopPropagation(); } else if (!$('engPage').hidden) { $('engPage').hidden = true; e.stopPropagation(); } }, true);
  // ↻: read everyone now. The button spins and the panel checks back every 10 seconds until the read has finished.
  let engWatch = null;
  function watchEngagement() {
    clearInterval(engWatch);
    engWatch = setInterval(async () => { await loadEngagement(); if (!ENG.data?.checking) { clearInterval(engWatch); engWatch = null; caseNote('Engagement read finished', 'Every Snow Atlas customer has been read again.'); } }, 10e3);
  }
  $('engCheckBtn').addEventListener('click', async () => {
    const r = await api('/api/engagement/check', 'POST', {}).catch(() => null);
    if (!r) { caseNote("Couldn't start the read", 'Quit ORBIT from the tray and reopen it, then try again.'); return; }
    if (S.data?.demo) { caseNote('Sample data', 'Engagement is read from real Snow Atlas customers only.'); return; }
    r.checking = true; ENG.data = r; drawEngagement();
    caseNote('Reading engagement now', `${(r.customers || []).length} Snow Atlas customers, one after another (Snow limits how fast). This takes a few minutes: the button spins until it's done.`);
    watchEngagement();
  });
  loadEngagement(); setInterval(loadEngagement, 60e3);

  // ------------------------------------------------------------ what's new: shown once after each update.
  // When rolling out an update, add it to the TOP of this list with a new id.
  const WHATS_NEW = [
    { id: '2026-12-10-worknotes', date: '10 December 2026', items: [
      ['Cases show your work notes', 'Each ServiceNow case now says what last happened on it and when, such as "Your work note · 2h", "Customer comment · 1d" or "Work note by Sam · 20m". Hover for the first line of the note. "Quiet" now means no work note or comment for your chosen number of days, so a status change or automatic update no longer hides a neglected case.'],
      ['Customer replied is back', 'ORBIT couldn\'t see case comments before, so the ↩ Customer replied tag, its alert and "Waiting on customer" never showed. They now work from each case\'s own comments.'],
    ] },
    { id: '2026-12-10-tidy', date: '10 December 2026', items: [
      ['Read engagement now, on the Engagement page', 'The ↻ that reads every customer\'s engagement again is now the "Read now" button at the top of the Engagement page. It spins until the read has finished.'],
      ['Lighter ORBIT', 'The old dashboard\'s hidden leftovers (its number tiles, morning banner, engagement list and the whole old top bar) have been removed. Nothing you use has changed, and the morning summary still arrives as a Windows notification.'],
    ] },
    { id: '2026-12-10-riskmap', date: '10 December 2026', items: [
      ['A clearer Risk of not renewing map', 'The map on the Engagement page is redrawn in the health map\'s style: soft zones (Danger zone, Renewing soon, Time to win back, Safe for now), dots that never sit on top of each other, readable names for the riskiest customers, and a "No date" lane for customers without a renewal date. Point at a dot for its renewal and reasons; click it to open the customer. ORBIT also opens faster.'],
    ] },
    { id: '2026-12-10-next', date: '10 December 2026', items: [
      ['Do this next on Home', 'Home has one Do this next list for the whole book: the fixes worth the most Technical health and Engagement points, most points first, with at most two per customer. A customer with something that got worse this week moves up. Use the chips to see only Technical health or only Engagement, and click a fix to open the customer.'],
      ['Do this next on Intelligence', 'The Intelligence tab has its own list: report readiness blockers first, then this week\'s licence changes, then £ that could come off a renewal in the next 120 days. You can now set an Intelligence consultant / analyst for each customer (open a customer\'s row; it\'s optional), and filter the list to your own customers.'],
    ] },
    { id: '2026-12-10-changes', date: '10 December 2026', items: [
      ['What changed this week', 'Home has a new What changed this week panel. It compares every customer with the same day last week, so Monday\'s usual dip doesn\'t count: devices reporting dropping by 5 points or more, big jumps or falls in device count, and Snow Atlas Extenders and connectors that stopped or started working. Click a customer to open it.'],
      ['Licence changes and the weekly read', 'The Intelligence tab shows licence changes week on week: new shortfalls, bigger shortfalls, software newly past end of support, and shortfalls now covered. ORBIT reads every Snow Atlas customer\'s licence position once a week, overnight (20:00 to 06:00), one at a time, while it\'s open. Read all now starts it straight away. You also get an alert when a customer newly goes short on a high-risk publisher (Oracle, Microsoft, IBM, SAP, Adobe and others).'],
    ] },
    { id: '2026-12-10-spare', date: '10 December 2026', items: [
      ['£ on spare licences', 'Licence positions now put money on spare licences, in two figures. Reduce at renewal: spare subscriptions, plus the maintenance on spare perpetual licences, so money that can come off. Available to reuse: spare perpetual licences, already paid for, so you can reuse them instead of buying new. Each one uses the cost per licence entered in Snow. Licences where Snow counts nothing installed are kept apart as "check first", because they\'re usually an old version or a licence linked to the wrong application, not a real saving.'],
      ['Across the book', 'The Intelligence tab adds up the £ from every licence position read so far, shows each customer\'s figure on its row, and picks out what could come off renewals in the next 120 days. The Licence position PDF has the figures on its cover, a £ column by publisher, and a Biggest savings list.'],
    ] },
    { id: '2026-12-09-elp', date: '9 December 2026', items: [
      ['Licence position (preview)', 'On the Intelligence tab, open a Snow Atlas customer and press Licence position. ORBIT reads every licence entered in their Snow Atlas, plus Snow\'s own compliance figures for each application: what\'s needed, what\'s covered, and where they\'re short or have spare. You can filter by publisher, shortfalls, surplus, end of support and licence issues. It reads in the background (large customers take a few minutes) and keeps the result until you read it again.'],
      ['Licence position PDF', 'A space-style PDF for the customer: the headline position, a summary by publisher, the biggest shortfalls, what\'s past end of support, licences that need attention, and the full list. It only covers applications with a licence entered; software installed with no licence isn\'t in Snow\'s API yet, and the report says so.'],
    ] },
    { id: '2026-12-09-intel', date: '9 December 2026', items: [
      ['Intelligence tab', 'A new tab for the SAM Intelligence team. Every customer gets a Report readiness score: can we produce a licence position, savings report or renewal pack we can trust this month? It\'s worked out from devices reporting, fresh data, licences and contracts entered in Snow, old computers cleaned up, connectors and Extenders, and current agents. Ready is 80 or more. Click a customer to see the parts of the score, what\'s stopping a report, what\'s renewing, and the Technical health pack.'],
    ] },
    { id: '2026-12-09-suggest', date: '9 December 2026', items: [
      ['Suggestions & changes', 'Your name menu (top right) has a new Suggestions & changes form: say whether it\'s a suggestion, a change or a bug, pick where it belongs (reports, screens, data from the APIs, scores, alerts), describe it and press Send. It goes to the ORBIT team, with the screen you were on. For now it\'s saved in ORBIT; emailing turns on with the Azure version.'],
      ['Health map card', 'The card that opens when you click a customer now has the Technical health pack as its main button. Health summary is still on each customer\'s page.'],
    ] },
    { id: '2026-12-09-techpack', date: '9 December 2026', items: [
      ['Technical health pack', 'A new button on the Health map\'s customer card and on a customer\'s Technical health card makes a 5-page PDF for the customer, in ORBIT\'s space look: their score as a planet, where it could be, what\'s working and what\'s holding it back, devices and agent versions, Extenders and connectors (or data processing for Dedicated), and 3 months of SAM Technical cases. It says what\'s wrong, never how to fix it.'],
    ] },
    { id: '2026-12-08-cases', date: '8 December 2026', items: [
      ['Calendar months and weeks', 'In Present, "this month" now means since the 1st and "this week" since Monday, compared with the same point last month or week. The totals and the daily chart cover the same days.'],
      ['Fixed means resolved', 'Cases count as fixed when they\'re resolved (or closed without a resolve date). Cancelled cases never count.'],
      ['ORBIT\'s cases are labelled', 'Every case raised from ORBIT now ends "This has been raised on your behalf from the SAM Technical app Orbit", and that line is how Present counts the cases ORBIT raised.'],
    ] },
    { id: '2026-12-08-space', date: '8 December 2026', items: [
      ['Space, everywhere', 'The Present look now sits behind every page: slow pink and purple glows and twinkling stars. Cards stay solid so everything is easy to read. Light mode gets a soft pastel version.'],
      ['Your choice', 'Settings › You › Appearance: Background Full, Subtle or Off, and Moving or Still. It always stops moving when ORBIT is hidden or Windows is set to reduce motion.'],
    ] },
    { id: '2026-12-08-present', date: '8 December 2026', items: [
      ['A new Present', 'Six slides you click through for stand-ups: Today, Health map, Most improved, ServiceNow cases, One fix and Renewals. Use the arrow keys, A to hide names, Esc to close.'],
      ['Most improved', 'Who gained most in Technical health and Engagement, this month and then this week.'],
      ['ServiceNow cases', 'Cases raised, and fixed and closed, plus the ones raised and fixed from ORBIT and the customers they helped.'],
    ] },
    { id: '2026-12-08-healthmap2', date: '8 December 2026', items: [
      ['A brand-new Health map', 'Tiles across the top show each zone: how many, what share and who joined or left this week. Click a tile to zoom the map into that zone.'],
      ['Easier to read', 'Names only where they help (the biggest in each zone, movers, search and the one you click), and dots never sit on top of each other. Hover a dot for its scores.'],
      ['Replay the week', 'Watch every customer travel from where they were a week ago to now.'],
    ] },
    { id: '2026-12-08-healthmap', date: '8 December 2026', items: [
      ['A clearer Health map', 'The map now has four coloured zones with counts, named dots, and a list of customers by zone beside it. Click a dot for a quick card with Customer view and Health summary.'],
      ['Filters on the map', 'Find a customer, pick a platform, turn zones on and off, or switch on Moved this week to see each customer\'s trail from last week.'],
      ['Present has moved', 'Present is no longer on the top bar. Start it from Home Quick actions or the Present button on the Health map.'],
    ] },
    { id: '2026-12-08-agents', date: '8 December 2026', items: [
      ['Fewer agent items to raise', 'Things you could raise only lists older Snow agents when they\'re red (under half on a current agent, or any on 6.x). Amber ones are still in Technical health and Recurring issues.'],
    ] },
    { id: '2026-12-08-work', date: '8 December 2026', items: [
      ['Work is your queues', 'Work now shows your ServiceNow queues, with Inbox and Teams in a column on the right.'],
      ['Things you could raise', 'Problems ORBIT has found that don\'t have a case yet, biggest first. Preview shows the case, and Raise opens ServiceNow\'s form filled in, including the customer\'s primary contact. You press Submit.'],
      ['Platform health on Home', 'Snow Atlas and Dedicated (inventorying, scans, DUJ) moved off Work into a Platform health block on Home. See all opens the full view.'],
    ] },
    { id: '2026-12-07-tidy', date: '7 December 2026', items: [
      ['Small fixes', 'The Customers table rows line up again, and pop-up windows (the report, Settings, What\'s new, menus) are Softcat purple instead of navy blue.'],
    ] },
    { id: '2026-12-07-report', date: '7 December 2026', items: [
      ['A customer report to send', 'In a customer\'s report, "Customer report (PDF)" makes a PDF for the customer: where Technical health and Engagement are now and where they could be ("you\'re at 35, resolving these could take you to 100"), what\'s holding each back, the score breakdown, inventory and agent versions, cases and licences. It says what\'s broken, never how to fix it.'],
      ['Report window, new look', 'The report window now matches the customer page: Top 3 actions as cards (marked as just for you), and a "Now / Could be" bar for each score.'],
    ] },
    { id: '2026-12-07-customer', date: '7 December 2026', items: [
      ['A tidier customer page', 'Technical health and Engagement are now two matching cards side by side, with bars coloured red, amber or green and one short line each. Engagement is shown as four themes: Using it, Licence coverage, Set-up depth and Inventory reporting. Click a card to see every part.'],
      ['Path to green, full width', 'The top four actions show as cards under the scores, biggest gain first, and "See all" lists the rest. Tick them off as before.'],
    ] },
    { id: '2026-12-07-homev2', date: '7 December 2026', items: [
      ['Home at a glance', 'Your whole book on one screen: Technical health and Engagement with this week\'s change, a simple Health map, the top recurring issues and who moved this week. Each block\'s "See all" opens the full page, and "‹ Home" or Esc comes back.'],
      ['Quick actions', 'Present, Find a customer, Raise a case (opens a new ServiceNow case) and Weekly update, which copies a ready-made email of this week\'s numbers for you to paste into Outlook.'],
    ] },
    { id: '2026-12-07-settings', date: '7 December 2026', items: [
      ['Tidier Settings', 'The side menu is down to six: You, Alerts & summary, Connections, Share with your team, Backup & restore and Help. Dark/light now sits on You, and the morning summary sits with Alerts. Calm background and Launch sequence have gone.'],
      ['One Connections list', 'Every connection is on one page, with a line saying what it is and how it\'s doing. "You\'re 5 of 7 connected" shows what to set up next. Click a line to open it, and "‹ All connections" to go back.'],
      ['Advanced folded away', 'ServiceNow\'s "Raise case" defaults are under Advanced, like the Atlas and SLM timings.'],
    ] },
    { id: '2026-12-07-hometabs', date: '7 December 2026', items: [
      ['Home is now four tabs', 'Home shows Recurring issues, Health map, Technical health and Engagement as tabs, and remembers the one you used last. Red counts sit on the tabs.'],
      ['Cases and inbox moved to Work', 'P1/P2 cases, replies waiting, unread email and chats are on the Work tab. "What changed" and "Coming up" have gone from Home.'],
      ['Present', 'The Present tab plays from Home\'s Health map. "Other views" has left your name menu.'],
    ] },
    { id: '2026-12-07-newonly', date: '7 December 2026', items: [
      ['One layout for good', 'The Home, Customers, Work and Present layout is now the only one. "Switch back to the current layout" and the Settings › Appearance switch have gone.'],
      ['Other views in your name menu', 'Recurring issues, Health map, Technical health and Engagement now open from your name menu, under "Other views". They\'ll move onto Home in a coming update.'],
    ] },
    { id: '2026-12-07-connections', date: '7 December 2026', items: [
      ['Simpler Snow Atlas and SLM settings', 'Settings › Snow Atlas and Dedicated (SLM) are now a neat list: each customer or site on one line with its status, and for Atlas the licence end date from their Org ID. Click a line (or + Add) for a pop-up with just the essentials. For Atlas: name, API URL, Org ID, client ID and secret. For SLM: name, site address, username and password. Save & test does both in one go.'],
      ['Extras in the ⋯ menu', 'Test, Check permissions, Export users, the secret expiry reminder, the ServiceNow account name, Archive and Remove (Atlas), and Discover API, Needs VPN and Hosted by us (SLM), are on each line\'s ⋯ menu. Check timings, partner domains, the all-customer user export and the set-up guides are under Advanced.'],
      ['No more Connections button top right', 'The red/green Connections button in the top bar has gone. Each connection\'s status dot is in Settings › Connections, which you can open from your name menu.'],
    ] },
    { id: '2026-12-07-light-clean', date: '7 December 2026', items: [
      ['Light mode', 'ORBIT now has one look, Softcat, in dark or light. Use the sun/moon in the top bar to switch, or Settings › Appearance, where "Match Windows" follows your Windows setting. The other six colour themes have gone. Present always stays dark.'],
      ['A cleaner Customers table', 'Each score now shows its weekly change beside it, renewals say clearly whether they\'re renewing or have expired and name the licence (hover for the full list), the cases column is headed "ServiceNow cases", and the next best action shows the points it would gain.'],
      ['Technical health, easier to read', 'A customer\'s Technical page now opens with a slim header (score, band, change this week and how far to the next band) and four tiles, one per area. Below them is one card per area, worst first: problems are open and healthy areas are folded. Working Extenders and connectors are hidden behind "Show more", and each card lists its fixes with a tick box to preview the score.'],
    ] },
    { id: '2026-12-03-newlayout', date: '3 December 2026', items: [
      ['A simpler layout', 'ORBIT now opens on four tabs: Home (what needs you now, what changed, what\'s coming up), Customers (one table with both scores, renewals, open cases and each customer\'s next action, plus Map and Cards views), Work (your inbox, Teams and tickets) and Present.'],
      ['One page per customer', 'Click a customer for their Technical health and Engagement scores, a Path to green list of fixes ranked by the points they\'d gain (tick them off as you go), and tabs for Cases & issues, Licences & renewals, Contacts & notes, and Emails & chats. "Email the plan" drafts an email of the open actions.'],
      ['Technical health and Engagement in detail', 'Click either score on a customer\'s page. Technical health shows their Snow Extenders and connectors, agent versions, inventory and devices, and data processing, each with its points and fixes. Engagement shows who at the customer is logging in and when they last did (last week, month, 3 months, 3 to 6 months, or 6+ months), their licence coverage and their set-up. Both have a band ladder: tick actions to see where they\'d take the score (nothing is saved).'],
      ['Last sign-in remembered', 'ORBIT now keeps each customer\'s last sign-in after the 30-day audit window, and looks back up to 180 days once for customers nobody has signed in to lately.'],
      ['Present: new slides 2 and 3', 'The health map slide is now a scoreboard: green, amber and red counts for both scores, the 10-week average and who moved up a band. The movers slide now shows the top 5 for Technical improved and for Engagement improved.'],
    ] },
    { id: '2026-12-03-mask', date: '3 December 2026', items: [
      ['Hide customer names on every screen', 'A new switch in the top bar (the crossed-out eye) shows every customer as Customer A, B, C… across the whole of ORBIT, for screen shares and screenshots. It also hides ServiceNow ACCT numbers, hosted site addresses, tenant IDs and the people in Contacts and notes, and blurs typed-in fields. A "Names hidden" badge shows while it\'s on, and it stays on until you switch it off. Only the screen changes: your data, notes and exports are untouched.'],
    ] },    { id: '2026-12-02-ded-licence', date: '2 December 2026', items: [
      ['Snow licence for Dedicated customers', 'A Dedicated customer\'s view now has a Snow licence section: the renewal date, days left, licensed devices and how much is used. Snow License Manager doesn\'t hold its own licence, so it comes from Contacts and notes; when nothing\'s there, an Add Snow licence button opens the form at the right field.'],
    ] },
    { id: '2026-12-01-ded-customers', date: '1 December 2026 (evening)', items: [
      ['Customers, not sites, in Present', 'The Dedicated and hosted slide now shows one card per customer (with their site beside the badge) instead of SPE2–SPE5: their own devices and % reporting, plus the site\'s processing status and certificate.'],
    ] },
    { id: '2026-12-01-cleanup', date: '1 December 2026 (evening)', items: [
      ['Clean-up opportunity', 'A new slide in Present (after the movers) and a panel on the Health map: how many old computers should already have been quarantined, deleted or archived, the customers with the most, and how many over their device licence would come back under 100% once stale devices are retired.'],
    ] },
    { id: '2026-12-01-sam-cases', date: '1 December 2026 (evening)', items: [
      ['Only SAM Technical cases', 'A customer\'s case figures (Cases they\'ve raised, reports, the QBR pack and the Health summary) now count only cases assigned to Asset Intelligence: SAM Technical, so firewall changes and Microsoft outages no longer inflate them.'],
    ] },
    { id: '2026-12-01-quarantine', date: '1 December 2026 (evening)', items: [
      ['Quarantine management', 'Engagement\'s Set-up depth now checks Quarantine management for Atlas, SPE and Dedicated customers (5 of its 15 points; organisation structure and custom fields or metrics are now 5 each). Judged from the data: computers unscanned for 60+ days should be quarantined, then deleted or archived 30 days later. A new recurring issue lists who hasn\'t set it up.'],
      ['Quieter Mondays allowed for', 'Saturdays, Sundays and Mondays inventory far less, so "Scans down" now compares them with earlier weekends and Mondays only, and a quiet Sunday or Monday no longer counts as "No new inventory" if the last scan was within 3 days.'],
    ] },
    { id: '2026-12-01-licence-after', date: '1 December 2026 (evening)', items: [
      ['Licence use after retiring stale devices', 'When a Snow Atlas customer is over 100% of their device licences, ORBIT now says roughly where they\'d land once their stale devices are retired, e.g. "112% used … to about 49%". Stale devices count against the licence but not as inventoried, which is why low inventory and over-use often go together.'],
    ] },
    { id: '2026-12-01-faster', date: '1 December 2026 (late afternoon)', items: [
      ['Faster Read now', 'Reporting by organisation is now counted by Snow rather than downloaded device by device, so it covers every device with no cap (all 19,299 at Sheffield) and takes seconds per site instead of minutes. Read now also runs the Dedicated check first (DUJ, certificates and scores update within a minute or two), then the Snow Atlas reads.'],
      ['Shorter organisation names', 'Organisations show without the customer\'s own name in front: "Computer Environment / CSUK" rather than "Balfour Beatty/Computer Environment/CSUK".'],
    ] },
    { id: '2026-12-01-health-map', date: '1 December 2026 (afternoon)', items: [
      ['Health map', 'A new Health map button at the top: every customer as a dot, Technical health across and Engagement up, coloured Atlas, SPE or Hosted and sized by devices. Four boxes: Thriving, Fix first, Healthy but quiet and At risk. Each dot glides from where it was about a week ago to today. Point at one for its scores and next step; click to open its Customer view. Hide names shows them as Customer A, B, C.'],
      ['Present', 'Health map › Present goes full screen with six slides: the overview, the health map, this week\'s movers, the fixes that cover many customers, renewals in the next 90 days and the Dedicated and hosted platforms. Arrow keys to move, A hides names, P pauses, Esc to leave. Pop-up alerts are hidden while presenting.'],
      ['This week\'s movement', 'Technical health and Engagement now show ▲ or ▼ against about a week ago, on the Technical health tiles and on each customer\'s report. Technical health history before today is filled in from ORBIT\'s daily inventory readings.'],
      ['Health summary (1 page)', 'In Customer view and on the Health map: a designed one-page PDF with both scores as dials, where the customer sits on the map, the week\'s movement, 30 days of inventory, the top three actions, renewals, open cases and, for Dedicated, agent versions, reporting by organisation and the SSL certificate.'],
      ['Dedicated: certificates and organisations', 'Each Dedicated site\'s SSL certificate is read with every check (no sign-in needed), shown on its card and alerted at 30, 14, 7 and 1 days. Once a day ORBIT also reads how many devices in each of a customer\'s organisations aren\'t reporting, shown in their report\'s technical details. Hosted customers\' agent versions, read before they were renamed from DEMO, now show again.'],
    ] },
    { id: '2026-12-01-retry-failed', date: '1 December 2026', items: [
      ['Check now retries what failed', 'On the Dedicated tab, Check now only retries the sites that couldn\'t be checked, so sites that are fine keep their results. With nothing failed, it checks everything as before.'],
      ['No red for a blip', 'A Dedicated site that checked fine in the last 24 hours keeps its last result and colour when it can\'t be reached (for example Newcastle once you\'re back on the VPN), with a "can\'t reach it now" note. It goes red after 24 hours without a good check.'],
      ['Customer view shows all open cases', 'A customer\'s view now reads all their open ServiceNow cases, not just those in your queues. Their ServiceNow account in Contacts and notes can be an account number (ACCT…) for an exact match.'],
    ] },
    { id: '2026-11-30-dedicated-parity', date: '30 November 2026', items: [
      ['Dedicated customers, same as Atlas', 'Customer 360 › Contacts and notes now has a ServiceNow account (when it\'s named differently from the customer: their tickets and cases then match everywhere), a Snow licence renewal date and licensed devices for Dedicated customers (they show in renewals, Renewal risk and the licence-use issues), and "No longer a customer" to archive a Dedicated customer. Hosted sites show under their own name rather than DEMO.'],
      ['Dedicated list order', 'The Dedicated tab now always lists hosted customers first, A to Z, then SPE2 to SPE5 at the bottom, whatever their status.'],
      ['Hosted customers', 'A Dedicated site can now be marked "Hosted by us" in Connections (a customer\'s own Snow License Manager that we host, rather than the shared SPE). They get the same checks, Technical health and Engagement score as SPE, tagged Hosted, with a Hosted filter on the Engagement page.'],
      ['SPE customers in Engagement', 'Dedicated (SPE) customers now get an Engagement score, tagged SPE, with Atlas and SPE filters on the Engagement page. Snow License Manager has no sign-in log, so they\'re scored on data health only: inventory reporting, licences and agreements entered, organisation structure and custom fields (beyond the 2 built in). Read once a day with the Dedicated check. The Engagement page filters are now split: platform (All, Atlas, SPE) on the left, score on the right.'],
      ['Discover API: Engagement check', 'Discover API on a Dedicated site now also checks whether licences, agreements, compliance and custom fields can be read, and how many computers sit in an organisation (counts and field names only). This is the first step to giving SPE customers an Engagement score.'],
    ] },
    { id: '2026-11-26-campaigns', date: '26 November 2026 (evening)', items: [
      ['Recurring issues (preview)', 'A new Recurring issues button at the top groups the same problem across every customer: devices not reporting, Extenders down or out of date, failing connectors, old agents, over or under their licence, renewing soon, nobody signing in, licences ended. Each customer has a ready email to copy and, for technical problems, Raise case. The Renewal risk tab ranks everyone renewing in 90 days. The separate Renewals page has gone: renewal dates are on each customer\'s report and in Renewal risk.'],
      ['Top 3 actions', 'Each customer report now opens with the three most important things to do, across Technical health, licences, renewals and Engagement, with Raise case for technical problems.'],
      ['Alerts when Technical health drops', 'A feed item and desktop alert when a customer goes from green to amber or amber to red, and when they\'re back to green. Muted and "Contacted, no response" customers stay quiet.'],
      ['Licences ended: still a customer?', 'When all of a customer\'s Snow Atlas licences have run out, ORBIT asks. Archive stops checking them and hides them everywhere but Settings › Snow Atlas › Archived (history kept, Restore any time).'],
      ['Licence use from Snow Atlas', '"% of licences used" now uses Snow Atlas\'s own device figure, counts a renewed licence once, and says how many stale devices to retire when it\'s over 100%.'],
      ['Settings tidied', 'One window with a side menu; setup help hides once a connection works. If Snow Atlas changes one of the APIs ORBIT relies on, you\'ll get an alert and it shows in Help & diagnostics.']] },
    { id: '2026-11-26-agents-mission', date: '26 November 2026', items: [
      ['Agent versions: a fairer bar', 'A brand-new Snow agent release on a few early adopters no longer makes everyone else "old". The newest two versions in wide use (on at least 5% of devices across customers) set the bar: today that\'s 7.5 or newer (Snow renumbered after 7.5, so 26.x is newer). Agents on 6.x or older are flagged in red as likely out of support.'],
      ['Contacted, no response', 'In a customer\'s view (Contacts and notes) choose "Contacted, no response…": record when you reached out, the case number and a note. They drop out of the daily feed (alerts, morning summary, Needs attention) but keep their score, and the record shows on their report, OrbPack and the Summary. It clears itself when they\'re back at 70% reporting, or after 90 days.'],
      ['Export platform users (Snow Atlas)', 'Connections › Snow Atlas › Export platform users (CSV): everyone who can sign in to each customer\'s Snow Atlas (name, username, email, status, roles, created, last sign-in, and whether they\'re Softcat), one CSV per customer in a zip in your Downloads, with a summary. Needs each customer\'s tenant ID and the "View users" permission.'],
      ['Mission Control removed', 'The orbit button and its separate window have gone. Everything it showed is on the dashboard and the Technical health page.'],
    ] },
    { id: '2026-11-25-technical-health', date: '25 November 2026', items: [
      ['New Technical health score', 'Out of 100: inventory health (40), data processing (25), agent versions (20), and Snow Extenders and connectors (15, Snow Atlas). 75+ green, 50–74 amber, under 50 red; under 70% reporting can\'t be green. A customer\'s report shows each part, and "coverage" when ORBIT can\'t read everything (nobody loses points for a permission they haven\'t given).'],
      ['Dedicated: real DUJ status and active computers', 'For Dedicated sites ORBIT now reads the DUJ\'s own status, and counts only active computers in the % reporting (quarantined ones are shown separately). Agent versions are read once a week.'],
      ['Alerts for Extenders and connectors', 'One alert when a customer\'s Snow Extender or connectors stop working (naming them), and one when they\'re all working again.'],
      ['A clearer customer report', 'Technical health now opens the report: the score, one tile per part in the Engagement colours, and a "Fix these" list saying what\'s wrong and what to do. Then Technical details, Renewals, inventory history, tickets and engagement.'],
      ['Renewals: Softcat and Flexera only', 'Renewals now show only the Asset Intelligence (Softcat) renewal from Contacts and notes and the customer\'s Flexera / Snow licences. Customers\' own software agreements and Oracle Java are no longer read or shown. The Renewals page lists every customer\'s Softcat and Flexera renewals, soonest first.'],
      ['Technical details and Needs attention', 'A customer\'s report now has Technical details: each Snow Extender (status, version against Flexera\'s latest, last heartbeat), each connector (settings, last run, Atlas\'s reason), agent versions as bars, and for Dedicated the DUJ and active / quarantined devices. The Technical health page lists every customer with a technical problem at the top.'],
    ] },
    { id: '2026-11-25-reporting-rounding', date: '25 November 2026', items: [
      ['Snow Extenders and connectors in Check permissions', 'Atlas Check permissions now also lists each customer\'s Snow Extenders (version, status, last heartbeat and their modules, against Flexera\'s latest release) and their SaaS, cloud and container connectors with their status. Needs the customer\'s tenant ID. Hostnames, IP addresses and connector settings are never shown or kept.'],
      ['Discover API for Dedicated sites', 'Connections › Snow License Manager: each site now has a read-only Discover API button. It lists what that site\'s Snow API offers (resource and field names only, no values), to look for extender, connector and Inventory Server data. Press Copy and share the result.'],
      ['70% reporting means 70%', 'Reporting percentages are now rounded down everywhere, so a customer at 69.6% shows as 69% (and is flagged), and anything showing 70% or more is healthy. Before, a customer just under the line could show as "70%" while being flagged.'],
    ] },
    { id: '2026-11-24-aternity-access', date: '24 November 2026', items: [
      ['Riverbed Aternity (preview)', 'Connections now has a Riverbed Aternity section. Add an Aternity login (the OData URL, username and password from User icon → REST API Access), then press Check access to see which Aternity data it can read, the accounts it sees, their licences, and console sign-ins (theirs vs Softcat). Technical health, Renewals and Engagement for Aternity come next.'],
      ['Clearer message when ORBIT has stopped', 'Buttons and pop-ups now say ORBIT has stopped, instead of "Failed to fetch".'],
    ] },
    { id: '2026-11-24-engagement-tools', date: '24 November 2026', items: [
      ['Engagement tools (preview)', 'On the Engagement page: Setup status (what each customer still needs to allow), Scoring (tune the weights and lines), and Summary (a one-page PDF of every customer).'],
      ['Renewal outcomes', 'Record whether each customer renewed, downgraded or left, and why. Over time this shows whether the score predicts renewals.'],
      ['SaaS adoption and Monday digest', 'Dashboards show how many SaaS users are active and how many seats could be reclaimed. On Mondays the morning summary adds an engagement line.'],
    ] },
    { id: '2026-11-24-renewals-tickets', date: '24 November 2026', items: [
      ['Unread and high-risk tiles', 'Unread emails and chats share one tile. The freed tile shows customers at high risk of not renewing: click it for the list.'],
      ['Softcat service renewal', 'Add the date Softcat\'s managed service and support renews in Customer 360 › Contacts and notes. Risk of not renewing and its alerts use whichever renewal comes first: Snow Atlas or Softcat.'],
      ['Cases they\'ve raised', 'Each engagement dashboard shows the customer\'s ServiceNow cases for the last 12 months (not part of the score), with a gentle prompt when they\'ve gone quiet.'],
    ] },
    { id: '2026-11-23-line70', date: '23 November 2026', items: [
      ['70% reporting is the line', 'A customer now shows red and alerts you when under 70% of their devices are reporting (it used to wait until 70% weren\'t). Change it in Connections › Snow License Manager.'],
      ['Engagement counts inventory too', 'A new "Inventory reporting" part. A customer under 70% reporting can\'t be green, and under 25% is held at red, because their licence position can\'t be trusted.'],
    ] },
    { id: '2026-11-23-retention', date: '23 November 2026', items: [
      ['Risk of not renewing', 'Engagement now ranks customers by how likely they are not to renew and how soon their Snow Atlas renews, on a radar, with the reasons for each.'],
      ['Value delivered', 'Each customer\'s dashboard adds up what they\'ve gained: the wins you log (£), renewals tracked, actions completed and more.'],
      ['Engagement plan and cases', 'Log what you do for a customer and what it was worth. Raise case opens ServiceNow\'s form for an action, and ORBIT ticks it off when the case closes.'],
      ['Time to value, alerts and the monthly summary', 'A setup checklist per customer; alerts when a score drops, their team goes quiet, users are removed or a renewal is near; and a monthly summary PDF and email draft for the customer.'],
    ] },
    { id: '2026-11-23-renewals', date: '23 November 2026', items: [
      ['Renewals pipeline', 'Renewals (top bar) lists every Snow Atlas customer\'s licence maintenance, support and agreement renewals by month, with costs, for the next 30 days, 90 days or 12 months. Each customer\'s report shows theirs, and their tile shows a renewal within 90 days.'],
      ['Oracle Java exposure', 'The same page ranks customers by Oracle Java installs, with the computers and Java versions. Oracle prices Java SE by employee count, so it\'s worth a conversation.'],
    ] },
    { id: '2026-11-23-engagement', date: '23 November 2026', items: [
      ['Customer engagement', 'A new panel scores each Snow Atlas customer out of 100 (red, amber, green) on active people, self-sufficiency, reports, using what they own, licence management and set-up. It shows the lowest 10 first.'],
      ['Engagement dashboards', 'Engagement (top bar) shows every customer; click one for its dashboard: score, what\'s affecting it, the steps to the next band, activity, what they use, licences and expiries. Customers is now Technical health, and its report shows the engagement score too.'],
      ['Inbox and Teams together', 'Inbox and Teams now share one column as two tabs, with unread counts on each tab.'],
    ] },
    { id: '2026-11-23-permissions', date: '23 November 2026', items: [
      ['Check permissions (Snow Atlas)', 'In Connections, open a Snow Atlas customer and press Check permissions. It shows which read-only Snow Atlas APIs answer for them, with counts only, as the groundwork for a Customer engagement score.'],
    ] },
    { id: '2026-11-23-picks', date: '23 November 2026', items: [
      ['Outdated Snow agents', 'In a customer\'s report: Check agent versions counts their devices by Snow agent version and flags anything older than the two newest. It\'s in the OrbPack, its email and the devices CSV too.'],
      ['Contacts and notes', 'Each customer\'s Customer 360 has a card for their contact, account manager, renewal owner and notes. They show in the report and the OrbPack.'],
      ['Mute a customer', 'Mute a customer for 1, 7 or 30 days (from Customer 360) during a known migration: no alerts, no red, and they\'re not counted as needing attention until the date passes.'],
      ['Diagnostics', 'Settings, Diagnostics: is everything running, when each site and tenant was last checked, and recent errors, with Copy for support.'],
    ] },
    { id: '2026-11-23-setup', date: '23 November 2026', items: [
      ['New setup', 'A new five-step setup for colleagues: their name, import a team file, accounts, Dedicated sites (with Needs VPN), preferences and a quick tour. Run it again any time from Settings, Run setup again.'],
    ] },
    { id: '2026-11-23-qbr-email', date: '23 November 2026', items: [
      ['QBR email to the SAM team', 'When you set a customer\'s Next QBR date, an Outlook email to Samtechnical@softcat.com opens with their OrbPack attached and a short summary. Check it and press Send. Two weeks before the QBR, ORBIT prepares it again with up-to-date figures.'],
    ] },
    { id: '2026-11-23-qbr', date: '23 November 2026', items: [
      ['Customers page', 'The Customers button at the top shows every customer as a tile with a health score, inventory, cases, licences and QBR dates. Filter, search and click one for its report.'],
      ['OrbPack', 'In a customer\'s report: OrbPack (PDF) makes a quarterly business review with a written summary, health score, licence use, case themes and your agreed actions. Set their next QBR date and ORBIT reminds you two weeks before.'],
      ['Devices not reporting', 'Download the list of a customer\'s devices that aren\'t inventorying as a CSV, and Copy email for a ready-written note to send with it. Devices not seen for 90+ days are marked as probably retired.'],
      ['Licences vs devices', 'Atlas customers show how many of their computer licences they use, and get flagged when they have more devices than licences.'],
    ] },
    { id: '2026-11-23-vpn-signin', date: '23 November 2026', items: [
      ['Case raised', 'Once a case about a customer\'s inventory is open in ServiceNow (from Raise case, or one a colleague raised), their red warning turns into a blue "Case raised" tag with the case number. They stop counting as needing attention until the case is closed.'],
      ['Stays signed in', 'A network blip, sleep or the VPN dropping no longer signs you out of ServiceNow or Microsoft. ORBIT keeps trying in the background. You only sign in again if ServiceNow or Microsoft actually ends your sign-in.'],
      ['VPN-aware', 'Sites that need the work VPN (SPE5, or any you tick in Connections) show "Needs VPN" and pause while you\'re off it, with no false alerts. A "VPN off" marker shows at the top, and they\'re checked as soon as you connect.'],
    ] },
    { id: '2026-11-18-customer-report', date: '18 November 2026', items: [
      ['Customer report', 'Click the bar-chart button in the Snow panel, or Customer report in a customer view. See inventory health and tickets raised for one customer or everyone, over a week, month, quarter or year. Export it as CSV, or as a full-colour PDF that saves to your Downloads and opens.'],
      ['70% not inventoried', 'A Dedicated or Atlas customer with 70% or more of its devices not inventoried for 7+ days shows in red and sends you an alert, once when it happens and once when it recovers.'],
      ['Raise case for Dedicated', 'Those Dedicated customers get a Raise case button too. ServiceNow\'s New Case form opens filled in with the numbers. Check it and press Submit.'],
      ['Waiting on customer', 'In the ticket filter, Waiting on customer lists cases where you wrote last (or that are awaiting info) and the customer hasn\'t replied for 3+ days. Change the days in the This week window.'],
    ] },
    { id: '2026-11-11-raise-case', date: '11 November 2026', items: [
      ['Raise case', 'When an Atlas customer has no new inventory, open their row and click Raise case. ServiceNow\'s New Case form opens already filled in (customer, title, what happened and your defaults). Check it and press Submit.'],
      ['Tidier Connections', 'Atlas regions are dropdowns, healthy customers show a green dot, and check timings and setup help are tucked away.'],
      ['Move everything in one file', 'In Settings, Backup & restore, tick "Include secrets" to save your Atlas, Dedicated and ServiceNow app secrets too, locked with a password you choose. Restore it on another PC or server to skip typing them all again.'],
      ['Team file', 'With "Include secrets" ticked, Save a team file sets up a colleague: all the customers and secrets, without your name or personal settings. They connect their own Microsoft account and sign in to ServiceNow as themselves.'],
    ] },
    { id: '2026-11-10-atlas-licence', date: '10 November 2026', items: [
      ['Atlas licence renewals', 'For customers who allow "View license entitlements", ORBIT reads their Snow Atlas licence expiry dates, shows them in the Atlas row and reminds you at 90, 60, 30, 14 and 7 days.'],
      ['Atlas audit log', 'For customers who allow "View audit logs for system", open their Atlas row to see what changed in their Snow Atlas this week.'],
    ] },
    { id: '2026-11-10-my-stats', date: '10 November 2026', items: [
      ['My Tickets numbers', 'Click the My Tickets tab while it\'s selected to see the tickets you\'ve had, closed and how long they took, by week, month, 3 months, quarter or year.'],
      ['Unassigned overview', 'Now also shows closed, P1s raised and average close time, with a new 3 months option.'],
    ] },
    { id: '2026-11-09-queue-stats', date: '9 November 2026', items: [
      ['Unassigned overview', 'Click the Unassigned tab while it\'s selected to see customer cases opened, the top 5 customers and everything waiting, by week, month, quarter or year.'],
      ['Atlas secret reminders', 'Add each customer\'s secret expiry date in Connections and ORBIT will remind you at 30, 14, 7 and 1 days.'],
    ] },
    { id: '2026-11-09-secret-expiry', date: '9 November 2026', items: [
      ['Atlas secret reminders', 'Add each customer\'s secret expiry date in Connections and ORBIT will remind you at 30, 14, 7 and 1 days.'],
      ['One Atlas tab', 'West Europe and UK South are now dropdowns inside a single Atlas tab.'],
    ] },
    { id: '2026-11-09-atlas-tab', date: '9 November 2026', items: [
      ['One Atlas tab', 'West Europe and UK South are now dropdowns inside a single Atlas tab, each with its own customers and health line.'],
      ['Softcat look', 'ORBIT now wears Softcat colours by default. You can change theme in Settings.'],
      ['Dedicated', 'The SPE tab is now called Dedicated.'],
      ['Faster and smoother', 'Your Snow and Atlas results show straight away after a restart, and rows glide into place.'],
    ] },
    { id: '2026-11-09-softcat', date: '9 November 2026', items: [
      ['Softcat look', 'ORBIT now wears Softcat colours by default. You can change theme in Settings.'],
      ['Faster and lighter', 'Your Snow and Atlas results show straight away after a restart, and ORBIT only redraws when something has changed.'],
      ['Dedicated', 'The SPE tab is now called Dedicated.'],
      ['Mission Control', 'The planet is now the new ORBIT logo.'],
      ['Smoother', 'Rows glide into their new place instead of jumping.'],
    ] },
    { id: '2026-11-09-logo', date: '9 November 2026', items: [
      ['A new look for ORBIT', 'A new logo in Softcat magenta, with a satellite orbiting through the O.'],
      ['A bigger launch', 'The launch sequence is longer and built around the new logo. You can still click to skip it.'],
      ['Scan trends', 'Open a customer row to see their last 30 days. Your dashboard only changes if scans really drop.'],
    ] },
    { id: '2026-11-09-trends', date: '9 November 2026', items: [
      ['Scan trends', 'ORBIT now saves one reading a day for each customer. Open a customer row to see the trend. Your dashboard only changes if scans really drop.'],
      ['Customer 360', 'Click a customer name on a ticket, or find them with Ctrl+K, to see their cases, Flexera, Snow health and mentions in one place.'],
      ['Mission Control', 'The orbit button in the top bar opens a live view in its own window, made for a second screen.'],
      ['Launch sequence and backups', 'ORBIT powers up when you open it, and you can save your setup to a file from Settings. Passwords and secrets are never included.'],
    ] },
    { id: '2026-11-09', date: '9 November 2026', items: [
      ['Customer 360', 'Click a customer name on a ticket, or find them with Ctrl+K, to see their cases, Flexera, Snow health and mentions in one place.'],
      ['Mission Control', 'The orbit button in the top bar opens a live view in its own window, made for a second screen. Problems move inward and pulse.'],
      ['Launch sequence', 'ORBIT now powers up when you open it. You can click to skip it, or turn it off in Settings.'],
      ['Backup & restore', 'Save your setup to a file from Settings. Passwords and secrets are never included.'],
      ['A tidier dashboard', 'One-line headers, calmer ticket cards, a health line on each Snow tab, and one Alerts menu.'],
    ] },
  ];
  function showWhatsNew() {
    const w = WHATS_NEW[0];
    $('wnDate').textContent = w.date;
    $('wnBody').innerHTML = w.items.map(([t, d]) => `<div class="wn-item"><i></i><div><strong>${esc(t)}</strong><p>${esc(d)}</p></div></div>`).join('');
    $('whatsNew').hidden = false;
    localStorage.setItem('orbit.whatsNewSeen', w.id);
  }
  function maybeWhatsNew(d) {
    if (S.wnChecked || launching || !$('launch').hidden) return;
    S.wnChecked = true;
    if (!d.setupComplete && !d.demo) { localStorage.setItem('orbit.whatsNewSeen', WHATS_NEW[0].id); return; }   // brand new: nothing is "new" to them
    if (localStorage.getItem('orbit.whatsNewSeen') !== WHATS_NEW[0].id) showWhatsNew();
  }
  $('btnWhatsNew').addEventListener('click', showWhatsNew);
  $('wnClose').addEventListener('click', () => { $('whatsNew').hidden = true; });
  $('whatsNew').addEventListener('mousedown', (e) => { if (e.target === $('whatsNew')) $('whatsNew').hidden = true; });
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape') $('whatsNew').hidden = true; });

  // ------------------------------------------------------------ backup & restore. Secrets are only in the file if you
  // tick "Include customer secrets", and then locked with your password (ORBIT writes that file itself).
  // Restoring goes through the normal settings checks, and only ever adds or updates: nothing already here is removed.
  const BACKUP_LOCAL = ['orbit.mode','orbit.calm', 'orbit.space', 'orbit.motion','orbit.sound', 'orbit.staleDays', 'orbit.groupTickets', 'orbit.snowTab', 'orbit.tab', 'orbit.connOpen', 'orbit.launch'];
  const showBackupErr = (m) => { $('backupErr').textContent = m || ''; $('backupErr').hidden = !m; };
  // team = a file for a colleague: the shared setup only (no name, theme, alerts or ServiceNow user name)
  async function makeBackup(team) {
    showBackupErr('');
    try {
      const s = await api('/api/settings');
      const local = {}; if (!team) BACKUP_LOCAL.forEach((k) => { const v = localStorage.getItem(k); if (v !== null) local[k] = v; });
      const settings = {
        displayName: s.displayName, appName: s.appName, morningSummary: s.morningSummary, localNotifications: s.localNotifications, flexeraEnabled: s.flexera?.enabled,
        serviceNow: { instance: s.serviceNow.instance, authType: s.serviceNow.authType, username: s.serviceNow.username, oauthClientId: s.serviceNow.oauthClientId, queues: s.serviceNow.queues },
        snow: { staleDays: s.snow.staleDays, dujHours: s.snow.dujHours, sites: s.snow.sites.map(({ id, name, host, username, vpn, hosted }) => ({ id, name, host, username, vpn, hosted })) },
        atlas: { staleDays: s.atlas.staleDays, freshHours: s.atlas.freshHours, checkHours: s.atlas.checkHours, tenants: s.atlas.tenants.map(({ id, name, host, clientId, secretExpires, tenantId, snAccount }) => ({ id, name, host, clientId, secretExpires, tenantId, snAccount })) }, caseDefaults: s.caseDefaults,
        // Each customer's next QBR date and agreed actions
        qbr: Object.fromEntries(Object.entries(Object.assign({}, Object.fromEntries(Object.entries(localActions()).map(([k, a]) => [k, { actions: a }])), S.data?.qbr || {}))
          .map(([k, v]) => [k, { name: v.name || '', date: v.date || '', actions: v.actions || '' }])),
        // Each customer's contacts and notes
        customerNotes: S.data?.customerNotes || {},
      };
      if (team) { ['displayName', 'appName', 'morningSummary', 'localNotifications'].forEach((k) => delete settings[k]); settings.serviceNow.username = ''; }
      const file = { orbitBackup: 1, createdAt: new Date().toISOString(), settings, local };
      if (team) file.team = true;
      if ($('bkSecrets').checked) {
        // With secrets: ORBIT locks them with your password and saves the file straight into your Downloads folder
        const p = $('bkPass').value;
        if (p.length < 12) { showBackupErr('Use a password of at least 12 characters.'); return; }
        if (p !== $('bkPass2').value) { showBackupErr("The two passwords don't match."); return; }
        const r = await api('/api/backup/secrets-export', 'POST', { passphrase: p, backup: file });
        if (r?.error) { showBackupErr(r.error); return; }
        $('bkPass').value = $('bkPass2').value = '';
        toast({ source: 'summary', title: team ? 'Team file saved' : 'Backup with secrets saved', detail: `${r.file} in your Downloads folder: ${r.atlas} Atlas secrets, ${r.snow} Dedicated passwords${r.servicenow ? ' and the ServiceNow app secret' : ''}, locked with your password. Send the file and the password separately.` });
        return;
      }
      const a = document.createElement('a');
      a.href = URL.createObjectURL(new Blob([JSON.stringify(file, null, 2)], { type: 'application/json' }));
      a.download = `orbit-backup-${new Date().toISOString().slice(0, 10)}.json`;
      a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 5000);
      toast({ source: 'summary', title: 'Backup saved', detail: 'Check your Downloads folder. It contains no passwords or secrets.' });
    } catch (e) { showBackupErr(e.message === 'HTTP 404' ? 'ORBIT needs restarting to save secrets.' : 'Could not create the backup: ' + e.message); }
  }
  $('btnBackup').addEventListener('click', () => makeBackup(false));
  $('btnTeamFile').addEventListener('click', () => makeBackup(true));
  $('bkSecrets').addEventListener('change', () => { $('bkPassBox').hidden = $('btnTeamFile').hidden = !$('bkSecrets').checked; });
  // Restoring a backup with secrets: settings first, then the password to add the secrets
  let pendingSecrets = null;
  const finishRestore = () => { $('bkUnlock').hidden = true; pendingSecrets = null; toast({ source: 'summary', title: 'Backup restored', detail: 'Reloading ORBIT…' }); setTimeout(() => location.reload(), 1200); };
  $('bkUnlockSkip').addEventListener('click', finishRestore);
  const unlockSecrets = async () => {
    showBackupErr('');
    const r = await api('/api/backup/secrets-import', 'POST', { passphrase: $('bkUnlockPass').value, secrets: pendingSecrets }).catch(() => ({ error: 'ORBIT needs restarting to add secrets.' }));
    if (r?.error) { showBackupErr(r.error); return; }
    $('bkUnlockPass').value = '';
    toast({ source: 'summary', title: 'Secrets added', detail: `${r.atlas} Atlas secrets, ${r.snow} Dedicated passwords${r.servicenow ? ' and the ServiceNow app secret: sign in to ServiceNow in Connections' : ''}.${r.skipped ? ` ${r.skipped} skipped (address or client ID different here).` : ''}` });
    setTimeout(finishRestore, 1500);
  };
  $('bkUnlockGo').addEventListener('click', unlockSecrets);
  $('bkUnlockPass').addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); unlockSecrets(); } });
  $('btnRestore').addEventListener('click', () => { showBackupErr(''); $('restoreFile').value = ''; $('restoreFile').click(); });
  // Reading and applying a backup or team file: shared by Settings → Restore and the setup's "Import team file"
  async function readBackupFile(f) {
    if (f.size > 200 * 1024) throw new Error("That file is too big to be an ORBIT backup.");
    let b; try { b = JSON.parse(await f.text()); } catch { throw new Error("That isn't an ORBIT backup file."); }
    if (b?.orbitBackup !== 1 || !b.settings) throw new Error("That isn't an ORBIT backup file.");
    return b;
  }
  // Settings go in (anything already here stays); secrets are added separately with the file's password
  async function applyBackup(b) {
      const s = b.settings, cur = await api('/api/settings');
      const merge = (now, add) => { const m = new Map(now.map((x) => [x.id, x])); (Array.isArray(add) ? add : []).forEach((x) => { if (x && x.id) m.set(String(x.id), x); }); return [...m.values()]; };
      const sites = merge(cur.snow.sites.map(({ id, name, host, username, vpn, hosted }) => ({ id, name, host, username, vpn, hosted })), s.snow?.sites);
      const tenants = merge(cur.atlas.tenants.map(({ id, name, host, clientId, secretExpires, tenantId, snAccount }) => ({ id, name, host, clientId, secretExpires, tenantId, snAccount })), s.atlas?.tenants);
      const patch = { snow: { sites }, atlas: { tenants } };
      if (s.caseDefaults && typeof s.caseDefaults === 'object') patch.caseDefaults = s.caseDefaults;
      if (typeof s.displayName === 'string') patch.displayName = s.displayName;
      if (typeof s.appName === 'string') patch.appName = s.appName;
      if (s.morningSummary && typeof s.morningSummary === 'object') patch.morningSummary = s.morningSummary;
      if (typeof s.localNotifications === 'boolean') patch.localNotifications = s.localNotifications;
      if (typeof s.flexeraEnabled === 'boolean') patch.flexera = { enabled: s.flexeraEnabled };
      // A backup can't point an existing ServiceNow connection somewhere else; the address only fills in if none is set
      const sn = {};
      if (Array.isArray(s.serviceNow?.queues) && s.serviceNow.queues.length) sn.queues = s.serviceNow.queues;
      if (!cur.serviceNow.instance && s.serviceNow?.instance) { sn.instance = s.serviceNow.instance; sn.authType = s.serviceNow.authType; sn.username = s.serviceNow.username; sn.oauthClientId = s.serviceNow.oauthClientId; }
      if (Object.keys(sn).length) patch.serviceNow = sn;
      if (s.snow?.staleDays && s.snow.staleDays !== cur.snow.staleDays) patch.snow.staleDays = s.snow.staleDays;
      if (s.snow?.dujHours && s.snow.dujHours !== cur.snow.dujHours) patch.snow.dujHours = s.snow.dujHours;
      ['staleDays', 'freshHours', 'checkHours'].forEach((k) => { if (s.atlas?.[k] && s.atlas[k] !== cur.atlas[k]) patch.atlas[k] = s.atlas[k]; });
      await api('/api/settings', 'POST', patch);
      // QBR dates and agreed actions: the backup fills in customers that don't have their own yet
      const haveQbr = S.data?.qbr || {};
      for (const [k, v] of Object.entries(s.qbr && typeof s.qbr === 'object' ? s.qbr : {})) {
        if (!v || typeof v !== 'object' || haveQbr[k]) continue;
        try { await api('/api/qbr', 'POST', { key: k, name: String(v.name || ''), date: String(v.date || ''), actions: String(v.actions || '').slice(0, 2000) }); } catch { /* an older ORBIT: skip */ }
      }
      // Contacts and notes: the backup fills in customers that don't have their own yet
      const haveNotes = S.data?.customerNotes || {};
      for (const [k, v] of Object.entries(s.customerNotes && typeof s.customerNotes === 'object' ? s.customerNotes : {})) {
        if (!v || typeof v !== 'object' || haveNotes[k] || !v.name) continue;
        try { await api('/api/customer-notes', 'POST', { name: String(v.name), contact: String(v.contact || ''), accountManager: String(v.accountManager || ''), renewalOwner: String(v.renewalOwner || ''), softcatRenewal: String(v.softcatRenewal || ''), notes: String(v.notes || '').slice(0, 2000) }); } catch { /* an older ORBIT: skip */ }
      }
      Object.entries(b.local || {}).forEach(([k, v]) => {
        if (!BACKUP_LOCAL.includes(k) || typeof v !== 'string' || v.length > 5000) return;
        if (k === 'orbit.connOpen') { try { if (!Array.isArray(JSON.parse(v))) return; } catch { return; } }
        localStorage.setItem(k, v);
      });
  }
  $('restoreFile').addEventListener('change', async () => {
    const f = $('restoreFile').files[0]; if (!f) return;
    try {
      const b = await readBackupFile(f), s = b.settings;
      if (!confirm(`${b.team ? 'Set up ORBIT from this team file' : 'Restore this backup'} from ${new Date(b.createdAt).toLocaleDateString()}?\n\nIt has ${(s.snow?.sites || []).length} Dedicated sites and ${(s.atlas?.tenants || []).length} Atlas customers. Anything already here stays. If a site or customer's address or ID differs from the backup, its saved password or secret is cleared and you'll need to enter it again.`)) return;
      await applyBackup(b);
      if (b.secrets && typeof b.secrets === 'object') {   // settings are in; now ask for the password to add the secrets
        pendingSecrets = b.secrets; $('bkUnlock').hidden = false; $('bkUnlockPass').focus(); return;
      }
      finishRestore();
    } catch (e) { showBackupErr(e.message); }
  });

  // ------------------------------------------------------------ polling loop
  let offline = false;
  async function tick() {
    try {
      // Tell ORBIT which version we already have: if nothing changed, the reply is tiny and nothing is redrawn
      const raw = await api('/api/state?since=' + S.since + (S.full ? '&have=' + S.full.hash : ''));
      if (raw.unchanged && !S.full) return;
      if (!raw.unchanged) S.full = raw;
      const d = raw.unchanged ? { ...S.full, seq: raw.seq, lastPoll: raw.lastPoll, events: raw.events } : raw;
      const redraw = !raw.unchanged || raw.events.length > 0 || Date.now() - (S.drawnAt || 0) > 30e3;   // "5m ago" still needs refreshing
      if (d.seq < S.since) { S.since = 0; S.events = []; }   // server restarted
      if (S.epoch !== undefined && d.epoch !== S.epoch) {     // switched between demo and live data
        S.events = []; S.known.clear(); S.first = true; S.prev = {};
      }
      S.epoch = d.epoch;
      if (d.alerts && !(S.alertState && S.alertState.quiet) && d.alerts.quiet) S.alertState = d.alerts;   // going quiet: apply before alerting
      if (!S.first) d.events.forEach(notify);
      renderQuiet(d.alerts);
      S.events = S.events.concat(d.events).slice(-100);
      S.since = d.seq;
      S.data = d;
      if (redraw) { S.drawnAt = Date.now(); render(); renderSettingsStatus(); }
      launchReady(d);
      maybeWhatsNew(d);
      if (!d.setupComplete && !d.demo && !wShown) showWelcome();
      renderWelcome();
      checkVersion(d);
      S.first = false;
      if (offline) { offline = false; }
    } catch (e) {
      // Only say ORBIT has stopped when it really can't be reached. A mistake in drawing the page is reported as what it is
      // (in the browser console), and the rest of the page keeps going.
      const unreachable = e && (e.orbitDown || (e instanceof TypeError && /fetch|network|load failed/i.test(e.message || '')));
      if (!unreachable && !locked) {
        reportPageError('refresh', e);
        if (!S.drawErrorShown) { S.drawErrorShown = true; toast({ source: 'ticket', title: 'Part of the dashboard couldn\'t be shown', detail: 'ORBIT is still running. This has been noted; the page keeps trying.' }); }
        return;
      }
      if (!offline && !locked) { offline = true; toast({ source: 'ticket', title: 'ORBIT has stopped', detail: 'Start ORBIT again from its icon - this window reconnects automatically.' }); }
    }
  }

  // ------------------------------------------------------------ Health map, movement and presentation mode (1 Dec 2026)
  // Every customer as a dot: Technical health across, Engagement up, coloured by platform, sized by devices. Each dot glides from
  // where it was about a week ago to now. Built only from what ORBIT already has (/api/tech and /api/engagement).
  const HM = { src: 'all', hl: null, anon: false, focus: null };
  const PLAT_COL = { atlas: '#a78bfa', spe: '#4fd1e8', hosted: '#ff8ad8' };
  const PLAT_TXT = { atlas: 'Snow Atlas', spe: 'SPE', hosted: 'Hosted' };
  const QLINE = 75;   // the green line on both scores
  const QUADS = [
    { k: 'thrive', t: 'Thriving', s: 'Healthy and engaged', col: '#36d399', test: (r) => r.t >= QLINE && r.e >= QLINE },
    { k: 'fix', t: 'Fix first', s: 'Engaged, but the tech needs work', col: '#f5cf4a', test: (r) => r.t < QLINE && r.e >= QLINE },
    { k: 'quiet', t: 'Healthy but quiet', s: 'Working, but not used enough', col: '#6ea0ff', test: (r) => r.t >= QLINE && r.e < QLINE },
    { k: 'risk', t: 'At risk', s: 'Both need help: renewal risk', col: '#ff6b7f', test: (r) => r.t < QLINE && r.e < QLINE }];
  const quadOf = (r) => (r.t == null || r.e == null ? null : QUADS.find((q) => q.test(r)));
  let anonMap = new Map();
  const letters = (i) => (i < 26 ? String.fromCharCode(65 + i) : String.fromCharCode(64 + Math.floor(i / 26)) + String.fromCharCode(65 + (i % 26)));
  const dispName = (name) => (HM.anon ? anonMap.get(custKey(name)) || 'Customer' : name);
  function hmRows() {
    const sc = S.tech?.scores || {}, out = [];
    const engBy = new Map((ENG.data?.customers || []).map((c) => [c.kind === 'spe' ? c.id : 'atlas:' + c.id, c]));
    (S.data?.atlas?.tenants || []).forEach((t) => { if (!t.archived) out.push({ key: 'atlas:' + t.id, name: t.name, plat: 'atlas', devices: typeof t.total === 'number' ? t.total : null, where: regionName(atlasRegion(t.host)), tenant: t }); });
    (S.data?.snow?.sites || []).forEach((s) => (s.customers || []).forEach((c) => { if (!notesFor(c.name)?.archived) out.push({ key: `spe:${s.id}:${c.name}`, name: c.name, plat: s.hosted ? 'hosted' : 'spe', devices: typeof c.total === 'number' ? c.total : null, where: s.name, site: s }); }));
    out.forEach((r) => {
      r.tech = sc[r.key] || null; r.eng = engBy.get(r.key) || null;
      r.t = r.tech?.score ?? null; r.e = r.eng?.score ?? null;
      r.tw = r.tech?.week?.change ?? null; r.ew = r.eng?.week?.change ?? null;
      r.move = r.tw == null && r.ew == null ? null : (r.tw || 0) + (r.ew || 0);
      r.q = quadOf(r);
    });
    const names = [...new Set(out.map((r) => custKey(r.name)))].sort();
    anonMap = new Map(names.map((k, i) => [k, 'Customer ' + letters(i)]));
    return out;
  }
  const mvHtml = (v, unit = '') => (v == null ? '' : `<span class="mv ${v > 0 ? 'up' : v < 0 ? 'down' : 'flat'}">${v > 0 ? '▲ +' : v < 0 ? '▼ ' : '● '}${Math.abs(v)}${unit}</span>`);
  const weekArrow = (w) => (w ? `<span class="mv ${w.change > 0 ? 'up' : w.change < 0 ? 'down' : 'flat'}" title="Change since ${w.days} days ago">${w.change > 0 ? '▲ +' : w.change < 0 ? '▼ ' : '● '}${Math.abs(w.change)}<small> wk</small></span>` : '');
  // The chart itself: also used, bigger, in presentation mode and, light and without names, in the one-page pack
  function hmChart(rows, o = {}) {
    const W = o.w || 900, H = o.h || 560, pl = 52, pr = 24, pt = o.small ? 14 : 34, pb = 46, cw = W - pl - pr, ch = H - pt - pb;
    const placed = rows.filter((r) => r.t != null && r.e != null);
    const lo = Math.max(0, Math.min(40, Math.floor((Math.min(100, ...placed.flatMap((r) => [r.t, r.e, r.tw != null ? r.t - r.tw : 100, r.ew != null ? r.e - r.ew : 100])) - 6) / 10) * 10));
    const x = (v) => pl + cw * (Math.max(lo, Math.min(100, v)) - lo) / (100 - lo), y = (v) => pt + ch * (1 - (Math.max(lo, Math.min(100, v)) - lo) / (100 - lo));
    const maxDev = Math.max(1, ...placed.map((r) => r.devices || 0));
    const rad = (r) => (o.light ? 5 : 6) + (o.light ? 6 : 12) * Math.sqrt((r.devices || 0) / maxDev);
    const light = !!o.light, txt = light ? '#6B6680' : 'var(--muted)';
    const quad = (q, x0, y0, x1, y1, ax, ay, anchor) => `<rect x="${x0}" y="${y0}" width="${x1 - x0}" height="${y1 - y0}" fill="${q.col}" fill-opacity="${light ? 0.07 : 0.06}" rx="10"/>
      <text x="${ax}" y="${ay}" text-anchor="${anchor}" class="hm-q" fill="${q.col}">${esc(q.t)}</text>${o.small ? '' : `<text x="${ax}" y="${ay + 15}" text-anchor="${anchor}" class="hm-qs">${esc(q.s)}</text>`}`;
    const [qt, qf, qq, qr] = ['thrive', 'fix', 'quiet', 'risk'].map((k) => QUADS.find((q) => q.k === k));
    const gx = x(QLINE), gy = y(QLINE);
    // Names only where they don't land on another name
    const taken = [], wantLabel = new Set(o.labels || []);
    placed.filter((r) => wantLabel.has(r.key)).forEach((r) => { const lx = x(r.t), ly = y(r.e) - rad(r) - 6, wd = 7 * dispName(r.name).length; if (taken.some((b) => Math.abs(b.x - lx) < (b.w + wd) / 2 + 6 && Math.abs(b.y - ly) < 16)) wantLabel.delete(r.key); else taken.push({ x: lx, y: ly, w: wd }); });
    const dots = placed.slice().sort((a, b) => (b.devices || 0) - (a.devices || 0)).map((r, i) => {
      const px = r.tw != null ? r.t - r.tw : r.t, py = r.ew != null ? r.e - r.ew : r.e, moved = px !== r.t || py !== r.e;
      const mine = o.mark && r.key === o.mark, faded = (o.mark && !mine) || (HM.hl && r.q?.k !== HM.hl);
      const col = o.mark ? (mine ? '#C2188B' : '#C9C3D6') : PLAT_COL[r.plat];
      const label = o.mark ? '' : wantLabel.has(r.key) ? `<text class="hm-lbl" y="${-rad(r) - 6}" text-anchor="middle">${esc(dispName(r.name))}</text>` : '';
      return `${moved && !o.mark ? `<line class="hm-trail" x1="${x(px).toFixed(1)}" y1="${y(py).toFixed(1)}" x2="${x(r.t).toFixed(1)}" y2="${y(r.e).toFixed(1)}" stroke="${col}"${faded ? ' opacity=".12"' : ''}/><circle class="hm-was" cx="${x(px).toFixed(1)}" cy="${y(py).toFixed(1)}" r="3" stroke="${col}"${faded ? ' opacity=".15"' : ''}/>` : ''}
        <g class="hm-dot${mine ? ' mine' : ''}${faded ? ' faded' : ''}" data-hm="${esc(r.key)}" style="--fx:${x(r.t).toFixed(1)}px;--fy:${y(r.e).toFixed(1)}px;--sx:${x(px).toFixed(1)}px;--sy:${y(py).toFixed(1)}px;--d:${Math.min(1200, i * 18)}ms">
          ${mine ? `<circle r="${rad(r) + 9}" fill="none" stroke="${col}" stroke-width="2" stroke-dasharray="3 3"/>` : ''}<circle class="halo" r="${rad(r) + 5}" fill="${col}"/><circle class="core" r="${rad(r)}" fill="${col}"/>${label}</g>`;
    }).join('');
    const ticks = [lo, Math.round((lo + 100) / 2 / 5) * 5, QLINE, 100].filter((v, i, a) => a.indexOf(v) === i);
    return `<svg class="hm-svg${light ? ' light' : ''}" viewBox="0 0 ${W} ${H}" role="img" aria-label="Health map: Technical health against Engagement">
      ${quad(qq, gx, gy, W - pr, pt + ch, gx + 12, pt + ch - (o.small ? 10 : 24), 'start')}${quad(qr, pl, gy, gx, pt + ch, pl + 12, pt + ch - (o.small ? 10 : 24), 'start')}
      ${quad(qt, gx, pt, W - pr, gy, gx + 12, pt + 22, 'start')}${quad(qf, pl, pt, gx, gy, pl + 12, pt + 22, 'start')}
      ${ticks.map((v) => `<line class="hm-grid" x1="${x(v)}" x2="${x(v)}" y1="${pt}" y2="${pt + ch}"/><text x="${x(v)}" y="${pt + ch + 16}" text-anchor="middle" fill="${txt}" class="hm-tick">${v}</text>
        <line class="hm-grid" y1="${y(v)}" y2="${y(v)}" x1="${pl}" x2="${pl + cw}"/><text x="${pl - 8}" y="${y(v) + 4}" text-anchor="end" fill="${txt}" class="hm-tick">${v}</text>`).join('')}
      <line class="hm-line" x1="${gx}" x2="${gx}" y1="${pt}" y2="${pt + ch}"/><line class="hm-line" y1="${gy}" y2="${gy}" x1="${pl}" x2="${pl + cw}"/>
      <text x="${pl + cw / 2}" y="${H - 6}" text-anchor="middle" class="hm-axis" fill="${txt}">Technical health →</text>
      <text x="14" y="${pt + ch / 2}" text-anchor="middle" class="hm-axis" fill="${txt}" transform="rotate(-90 14 ${pt + ch / 2})">Engagement →</text>
      ${dots}</svg>`;
  }
  function hmAnimate(root) {
    // Start each dot where it was a week ago, then glide to now
    const dots = root.querySelectorAll('.hm-dot');
    dots.forEach((g) => { g.style.transition = 'none'; g.style.transform = 'translate(var(--sx), var(--sy))'; });
    requestAnimationFrame(() => requestAnimationFrame(() => dots.forEach((g) => { g.style.transition = ''; g.style.transform = 'translate(var(--fx), var(--fy))'; g.classList.add('in'); })));
  }
  function hmFocusHtml(r) {
    if (!r) return `<div class="hm-focus-empty"><b>Point at a customer</b><span>Their scores, how they've moved this week and what to do next. Click to open their Customer view.</span></div>`;
    const issue = (r.tech?.issues || []).slice().sort((a, b) => (a.level === 'red' ? 0 : 1) - (b.level === 'red' ? 0 : 1))[0];
    const step = r.eng?.next?.steps?.[0];
    return `<div class="hm-focus-top"><span class="hm-plat" style="--pc:${PLAT_COL[r.plat]}">${PLAT_TXT[r.plat]}</span>${r.q ? `<span class="hm-quad" style="--qc:${r.q.col}">${esc(r.q.t)}</span>` : ''}</div>
      <h4>${esc(dispName(r.name))}</h4><p class="muted small">${HM.anon ? '' : esc(r.where || '')}${r.devices != null ? `${HM.anon ? '' : ' · '}${num(r.devices)} devices` : ''}</p>
      <div class="hm-focus-scores"><div><span>Technical health</span><b class="${scoreCls(r.t)}">${r.t ?? '–'}</b>${weekArrow(r.tech?.week)}</div><div><span>Engagement</span><b class="${scoreCls(r.e)}">${r.e ?? '–'}</b>${weekArrow(r.eng?.week)}</div></div>
      ${issue ? `<p class="hm-do"><i style="background:${BAND_COL[issue.level] || BAND_COL.amber}"></i>${esc(issue.text)}</p>` : ''}
      ${step ? `<p class="hm-do"><i style="background:${BAND_COL.green}"></i>To ${esc(r.eng.next.band)}: ${esc(step.text)} <b>+${step.points}</b></p>` : ''}
      <div class="hm-focus-btns hm-fbs"><button type="button" class="hm-fb" data-customer="${esc(r.name)}">Customer view</button>${r.t != null ? `<button type="button" class="hm-fb hm-fb-pack" data-techpack="${esc(r.key)}" title="A 5-page PDF for the customer: score, devices and agents, ${r.plat === 'atlas' ? 'Extenders and connectors' : 'data processing'} and 3 months of cases"><span class="hm-fb-t">Technical health pack (PDF)</span><span class="hm-fb-new">NEW</span><span class="hm-fb-s">Full detail for the customer, 5 pages</span></button>` : ''}</div>`;
  }
  function moversHtml(rows, n = 5) {
    const m = rows.filter((r) => r.move != null && r.move !== 0);
    const up = m.filter((r) => r.move > 0).sort((a, b) => b.move - a.move).slice(0, n), dn = m.filter((r) => r.move < 0).sort((a, b) => a.move - b.move).slice(0, n);
    const li = (r) => `<button class="hm-mover" data-hm-key="${esc(r.key)}"><span class="hm-dotc" style="background:${PLAT_COL[r.plat]}"></span><b>${esc(dispName(r.name))}</b><span class="hm-mv-parts">${r.tw ? `Tech ${mvHtml(r.tw)}` : ''}${r.tw && r.ew ? ' · ' : ''}${r.ew ? `Engagement ${mvHtml(r.ew)}` : ''}</span></button>`;
    return { up, dn, html: `<div class="hm-movers"><div><h5>Most improved this week</h5>${up.map(li).join('') || '<p class="muted small">No one up yet: trails fill in as ORBIT reads each day.</p>'}</div>
      <div><h5>Slipping this week</h5>${dn.map(li).join('') || '<p class="muted small">No one slipping. Nice.</p>'}</div></div>` };
  }
  // ---- Health map page (rebuilt 8 Dec 2026, Rob: "modern and 10x better"). hmChart above stays for the slides and the pack.
  // Zone tiles on top: click one to zoom the map into that zone. The map is drawn at the screen's own pixel size, with soft zone
  // glows, hairline grid, dashed green lines at 75 and dots that ease into place and never sit on top of each other. Names are
  // crisp pills only where they help (the biggest in each zone, the week's movers, search matches, the one you clicked); hover
  // any dot for a crosshair and its scores. "Replay the week" sends every customer from where they were a week ago to now.
  Object.assign(HM, { q: '', moved: false, pin: null, hot: null, zoom: null });
  const ZCOL = { thrive: 'var(--nl-g)', fix: 'var(--nl-a)', quiet: 'var(--nl-b)', risk: 'var(--nl-r)' };
  const ZORDER = ['risk', 'fix', 'quiet', 'thrive'];
  const hmMatch = (r) => !HM.q || r.name.toLowerCase().includes(HM.q) || dispName(r.name).toLowerCase().includes(HM.q);
  const hmShown = (r) => !!r.q && (HM.src === 'all' || r.plat === HM.src) && (!HM.moved || !!r.tw || !!r.ew);
  const hmPrevQ = (r) => (r.tw == null && r.ew == null ? r.q : quadOf({ t: r.t - (r.tw || 0), e: r.e - (r.ew || 0) }));
  const SVGNS = 'http://www.w3.org/2000/svg';
  let HMV = null;   // the map as last drawn: pixel positions, scales and rows
  function hmSkeleton(host) {
    const grad = ZORDER.map((k) => `<radialGradient id="hm3z-${k}" cx="${k === 'risk' || k === 'fix' ? 0 : 1}" cy="${k === 'fix' || k === 'thrive' ? 0 : 1}" r="1.15">
        <stop offset="0" style="stop-color:${ZCOL[k]};stop-opacity:.32"/><stop offset=".55" style="stop-color:${ZCOL[k]};stop-opacity:.1"/><stop offset="1" style="stop-color:${ZCOL[k]};stop-opacity:.02"/></radialGradient>
      <radialGradient id="hm3d-${k}" cx=".34" cy=".3" r=".8"><stop offset="0" style="stop-color:#fff;stop-opacity:.75"/><stop offset=".28" style="stop-color:${ZCOL[k]}"/><stop offset="1" style="stop-color:${ZCOL[k]};stop-opacity:.82"/></radialGradient>`).join('');
    host.innerHTML = `<div class="hm3"><svg class="hm3-svg" xmlns="${SVGNS}"><defs>${grad}<clipPath id="hm3clip"><rect rx="16"/></clipPath>
      <filter id="hm3blur" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="4"/></filter></defs>
      <g clip-path="url(#hm3clip)"><g class="hm3-bg"></g></g><g class="hm3-grid"></g>
      <g clip-path="url(#hm3clip)"><g class="hm3-trails"></g><g class="hm3-leads"></g><g class="hm3-dots"></g></g><g class="hm3-cross"></g></svg>
      <div class="hm3-labels"></div><div class="hm3-ax hm3-xb" hidden></div><div class="hm3-ax hm3-yb" hidden></div><div class="hm3-tip" hidden></div>
      <button type="button" class="hm3-out" hidden>‹ All zones</button><p class="hm3-empty" hidden>No customers match these filters.</p></div>`;
    return host.querySelector('.hm3');
  }
  // Pushes overlapping dots apart a little (and keeps pulling each back towards its true spot), so none hides another
  function hmRelax(P, b) {
    for (let it = 0; it < 90; it++) {
      let hit = false;
      for (let i = 0; i < P.length; i++) for (let j = i + 1; j < P.length; j++) {
        const a = P[i], c = P[j]; let dx = c.x - a.x, dy = c.y - a.y, d = Math.hypot(dx, dy); const m = a.rr + c.rr + 2;
        if (d >= m) continue;
        if (d < 0.01) { dx = Math.cos(i * 7 + j); dy = Math.sin(i * 7 + j); d = 1; }
        const k = (m - d) / 2 / d; a.x -= dx * k; a.y -= dy * k; c.x += dx * k; c.y += dy * k; hit = true;
      }
      P.forEach((p) => { p.x += (p.tx - p.x) * 0.03; p.y += (p.ty - p.y) * 0.03; p.x = Math.max(b[0] + p.rr + 3, Math.min(b[2] - p.rr - 3, p.x)); p.y = Math.max(b[1] + p.rr + 3, Math.min(b[3] - p.rr - 3, p.y)); });
      if (!hit) break;
    }
  }
  function hmPlot(vis, base, o = {}) {
    const host = $('hmChart');
    let wrap = host.querySelector('.hm3');
    if (!wrap || o.fresh) { wrap = hmSkeleton(host); o.enter = true; }
    const svg = wrap.querySelector('svg'), W = Math.max(360, Math.round(host.clientWidth)), H = Math.max(320, Math.round(host.clientHeight));
    svg.setAttribute('width', W); svg.setAttribute('height', H); svg.setAttribute('viewBox', `0 0 ${W} ${H}`);
    const px0 = 54, px1 = W - 14, py0 = 12, py1 = H - 44, z = HM.zoom;
    const clip = svg.querySelector('#hm3clip rect'); clip.setAttribute('x', px0); clip.setAttribute('y', py0); clip.setAttribute('width', px1 - px0); clip.setAttribute('height', py1 - py0);
    const inZ = vis.filter((r) => !z || r.q.k === z);
    const maxDev = Math.max(1, ...base.map((r) => r.devices || 0)), big = z ? 1.35 : 1;
    const rad = (r) => (5 + 11 * Math.sqrt((r.devices || 0) / maxDev)) * big, ins = 16 * big + 6;
    // What each axis shows: everyone's range, or (zoomed) that zone's side of the green line, fitted to its customers
    const span = (vals, side) => {
      const v = vals.filter((n) => n != null), m = v.length ? Math.min(...v) : 50;
      if (side === 'hi') return [QLINE, 100];
      if (side === 'lo') return [Math.max(0, Math.min(65, Math.floor((m - 3) / 5) * 5)), QLINE];
      return [Math.max(0, Math.min(60, Math.floor((m - 4) / 10) * 10)), 100];
    };
    const was = (r, a) => (HM.moved && r[a + 'w'] ? r[a] - r[a + 'w'] : null);
    const [xl, xh] = span(inZ.flatMap((r) => [r.t, was(r, 't')]), !z ? null : z === 'risk' || z === 'fix' ? 'lo' : 'hi');
    const [yl, yh] = span(inZ.flatMap((r) => [r.e, was(r, 'e')]), !z ? null : z === 'risk' || z === 'quiet' ? 'lo' : 'hi');
    const X = (v) => px0 + ins + (v - xl) / (xh - xl) * (px1 - px0 - 2 * ins), Y = (v) => py1 - ins - (v - yl) / (yh - yl) * (py1 - py0 - 2 * ins);
    const cl = (v, a, b) => Math.max(a, Math.min(b, v)), gx = cl(X(QLINE), px0, px1), gy = cl(Y(QLINE), py0, py1);
    // Zones: a soft glow from each outer corner, and a small caption in the corner
    const zr = { risk: [px0, gy, gx, py1], fix: [px0, py0, gx, gy], quiet: [gx, gy, px1, py1], thrive: [gx, py0, px1, gy] }, capBoxes = [];
    let bg = '', caps = '';
    QUADS.forEach((q) => {
      const [x0, y0, x1, y1] = zr[q.k]; if (x1 - x0 < 2 || y1 - y0 < 2) return;
      const left = q.k === 'risk' || q.k === 'fix', top = q.k === 'fix' || q.k === 'thrive', n = base.filter((r) => r.q.k === q.k).length;
      bg += `<rect x="${x0}" y="${y0}" width="${x1 - x0}" height="${y1 - y0}" fill="url(#hm3z-${q.k})"/>`;
      if (x1 - x0 > 140 && y1 - y0 > 60) {   // a small caption pill in the zone's outer corner, above the dots
        const w = (q.t.length + String(n).length + 2) * 7.6 + 22, h = 22, l = left ? x0 + 10 : x1 - 10 - w, t = top ? y0 + 10 : y1 - 10 - h;
        caps += `<div class="hm3-zc" style="${left ? `left:${x0 + 10}px` : `right:${W - x1 + 10}px`};${top ? `top:${y0 + 10}px` : `bottom:${H - y1 + 10}px`};--c:${ZCOL[q.k]}">${esc(q.t)}<b>${n}</b></div>`;
        capBoxes.push([l - 2, t - 2, l + w + 2, t + h + 2]);
      }
    });
    svg.querySelector('.hm3-bg').innerHTML = bg;
    // Grid: hairlines every 10 (every 5 when zoomed in), the green lines dashed and labelled, the axis names
    const ticks = (l, h) => { const s = h - l <= 35 ? 5 : 10, out = []; for (let v = Math.ceil(l / s) * s; v <= h; v += s) out.push(v); return out; };
    let gr = `<rect class="hm3-frame" x="${px0}" y="${py0}" width="${px1 - px0}" height="${py1 - py0}" rx="16"/>`;
    ticks(xl, xh).forEach((v) => { const p = X(v); if (p < px0 || p > px1) return; gr += `${v === QLINE ? '' : `<line class="hm3-gl" x1="${p}" x2="${p}" y1="${py0}" y2="${py1}"/>`}<text class="hm3-tick${v === QLINE ? ' g' : ''}" x="${p}" y="${py1 + 18}" text-anchor="middle">${v}</text>`; });
    ticks(yl, yh).forEach((v) => { const p = Y(v); if (p < py0 || p > py1) return; gr += `${v === QLINE ? '' : `<line class="hm3-gl" x1="${px0}" x2="${px1}" y1="${p}" y2="${p}"/>`}<text class="hm3-tick${v === QLINE ? ' g' : ''}" x="${px0 - 10}" y="${p + 4}" text-anchor="end">${v}</text>`; });
    if (gx > px0 + 1 && gx < px1 - 1) gr += `<line class="hm3-green" x1="${gx}" x2="${gx}" y1="${py0}" y2="${py1}"/>`;
    if (gy > py0 + 1 && gy < py1 - 1) gr += `<line class="hm3-green" x1="${px0}" x2="${px1}" y1="${gy}" y2="${gy}"/>`;
    gr += `<text class="hm3-axis" x="${(px0 + px1) / 2}" y="${H - 6}" text-anchor="middle">Technical health  →</text>
      <text class="hm3-axis" x="14" y="${(py0 + py1) / 2}" text-anchor="middle" transform="rotate(-90 14 ${(py0 + py1) / 2})">Engagement  →</text>`;
    svg.querySelector('.hm3-grid').innerHTML = gr;
    // Dots: true spot from the scores, then nudged so none overlap
    const P = inZ.map((r) => { const tx = X(r.t), ty = Y(r.e); return { r, k: r.key, tx, ty, x: tx, y: ty, rr: rad(r) }; });
    hmRelax(P, [px0, py0, px1, py1]);
    HMV = { pos: new Map(P.map((p) => [p.k, [p.x, p.y, p.rr]])), rows: new Map(vis.map((r) => [r.key, r])), X, Y, px0, px1, py0, py1, W, H };
    const layer = svg.querySelector('.hm3-dots'), have = new Map([...layer.children].map((g) => [g.dataset.hm, g])), fade = (r) => !!HM.q && !hmMatch(r);
    const outside = vis.filter((r) => z && r.q.k !== z).map((r) => ({ r, k: r.key, x: X(r.t), y: Y(r.e), rr: rad(r), out: true }));
    [...P].sort((a, b) => b.rr - a.rr).concat(outside).forEach((p, i) => {
      let g = have.get(p.k); const fresh = !g;
      if (fresh) {
        g = document.createElementNS(SVGNS, 'g'); g.dataset.hm = p.k; g.innerHTML = '<circle class="gl"/><circle class="co"/>';
        g.style.transition = 'none'; g.style.transform = `translate(${p.x.toFixed(1)}px,${p.y.toFixed(1)}px)`; layer.appendChild(g);
      }
      have.delete(p.k);
      const k = p.r.q.k;
      g.setAttribute('class', `hm3-dot${p.out ? ' out' : ''}${fade(p.r) ? ' fade' : ''}${HM.q && hmMatch(p.r) ? ' match' : ''}${HM.pin === p.k ? ' pin' : ''}${o.enter ? ' enter' : fresh ? ' born' : ''}`);
      g.style.setProperty('--c', ZCOL[k]); g.style.animationDelay = o.enter ? `${Math.min(900, i * 12)}ms` : '';
      g.children[0].style.r = `${(p.rr + 6).toFixed(1)}px`; g.children[1].style.r = `${p.rr.toFixed(1)}px`; g.children[1].setAttribute('fill', `url(#hm3d-${k})`);
      const tf = `translate(${p.x.toFixed(1)}px,${p.y.toFixed(1)}px)`;
      if (fresh) requestAnimationFrame(() => { g.style.transition = ''; }); else g.style.transform = tf;
    });
    have.forEach((g) => { g.classList.add('gone'); setTimeout(() => { if (g.classList.contains('gone')) g.remove(); }, 450); });
    // Trails: where each customer was about a week ago
    const trailOf = (p) => { const sx = X(p.r.t - (p.r.tw || 0)), sy = Y(p.r.e - (p.r.ew || 0)), len = Math.hypot(p.x - sx, p.y - sy).toFixed(1);
      return `<g class="hm3-trail${fade(p.r) ? ' fade' : ''}" style="--c:${ZCOL[p.r.q.k]}"><path d="M${sx.toFixed(1)},${sy.toFixed(1)}L${p.x.toFixed(1)},${p.y.toFixed(1)}" style="stroke-dasharray:${len};stroke-dashoffset:${len}"/><circle cx="${sx.toFixed(1)}" cy="${sy.toFixed(1)}" r="3.5"/></g>`; };
    svg.querySelector('.hm3-trails').innerHTML = HM.moved ? P.filter((p) => p.r.tw || p.r.ew).map(trailOf).join('') : '';
    // Names: only where they help, as pills placed beside the dot wherever nothing else is
    const byDev = (a, b) => (b.r.devices || 0) - (a.r.devices || 0);
    const must = P.filter((p) => p.k === HM.pin || (!!HM.q && hmMatch(p.r))).slice(0, 16);
    const movers = HM.moved ? P.filter((p) => p.r.move).sort((a, b) => Math.abs(b.r.move) - Math.abs(a.r.move)).slice(0, 6) : [];
    const lead = HM.q ? [] : z ? P.slice().sort(byDev) : ZORDER.flatMap((k) => P.filter((p) => p.r.q.k === k).sort(byDev).slice(0, 3));
    const want = [...new Set([...must, ...movers, ...lead])].slice(0, must.length + (z ? 34 : 14));
    const boxes = P.map((p) => [p.x - p.rr - 2, p.y - p.rr - 2, p.x + p.rr + 2, p.y + p.rr + 2]).concat(capBoxes);
    if (z) boxes.push([px0, py0, px0 + 120, py0 + 40]);
    const clear = (b) => b[0] > px0 + 4 && b[2] < px1 - 4 && b[1] > py0 + 4 && b[3] < py1 - 4 && !boxes.some((q) => b[0] < q[2] && b[2] > q[0] && b[1] < q[3] && b[3] > q[1]);
    let lb = '', ld = '';
    want.forEach((p, i) => {
      const name = dispName(p.r.name), w = name.length * 6.6 + 26, h = 22, d = p.rr, x = p.x, y = p.y;
      const spots = [[x + d + 6, y - h / 2], [x - d - 6 - w, y - h / 2], [x - w / 2, y - d - 6 - h], [x - w / 2, y + d + 6],
        [x + d + 14, y - d - 14 - h], [x - d - 14 - w, y - d - 14 - h], [x + d + 14, y + d + 14], [x - d - 14 - w, y + d + 14], [x + d + 30, y - h / 2], [x - d - 30 - w, y - h / 2]];
      const pinned = must.includes(p), s = spots.find(([l, t]) => clear([l, t, l + w, t + h])) || (pinned ? spots[0] : null);
      if (!s) return;
      const [l, t] = s; boxes.push([l - 3, t - 3, l + w + 3, t + h + 3]);
      const ex = cl(x, l, l + w), ey = cl(y, t, t + h), dist = Math.hypot(ex - x, ey - y);
      if (dist > d + 9) { const ux = (ex - x) / dist, uy = (ey - y) / dist; ld += `<line x1="${(x + ux * (d + 2)).toFixed(1)}" y1="${(y + uy * (d + 2)).toFixed(1)}" x2="${ex.toFixed(1)}" y2="${ey.toFixed(1)}" style="stroke:${ZCOL[p.r.q.k]}"/>`; }
      lb += `<div class="hm3-lb${HM.pin === p.k ? ' pin' : ''}${HM.q && hmMatch(p.r) ? ' match' : ''}" data-hm="${esc(p.k)}" style="left:${l.toFixed(1)}px;top:${t.toFixed(1)}px;--c:${ZCOL[p.r.q.k]};animation-delay:${o.move || o.enter ? 380 + i * 25 : 0}ms"><i></i>${esc(name)}${HM.moved && p.r.move ? `<em class="${p.r.move > 0 ? 'up' : 'down'}">${p.r.move > 0 ? '▲' : '▼'}${Math.abs(p.r.move)}</em>` : ''}</div>`;
    });
    svg.querySelector('.hm3-leads').innerHTML = ld; wrap.querySelector('.hm3-labels').innerHTML = caps + lb;
    wrap.querySelector('.hm3-out').hidden = !z;
    if (z) wrap.querySelector('.hm3-out').textContent = `‹ All zones  ·  ${QUADS.find((q) => q.k === z).t}`;
    wrap.querySelector('.hm3-empty').hidden = !!P.length;
    HM.hot = null; hmHover(null);
  }
  // Hover: a crosshair to both axes, the scores on the axes, a small card by the dot, the row lit in the list
  function hmHover(k, fromList) {
    const wrap = $('hmChart').querySelector('.hm3'); if (!wrap) return;
    HM.hot = k;
    wrap.classList.toggle('hovering', !!k);
    wrap.querySelectorAll('.hm3-dot.hot, .hm3-lb.hot').forEach((e) => e.classList.remove('hot'));
    $('hmList').querySelectorAll('.hm2-row.hot').forEach((e) => { if (e.dataset.hm !== HM.pin) e.classList.remove('hot'); });
    const tip = wrap.querySelector('.hm3-tip'), xb = wrap.querySelector('.hm3-xb'), yb = wrap.querySelector('.hm3-yb'), cross = wrap.querySelector('.hm3-cross');
    const at = k && HMV?.pos.get(k), r = k && HMV?.rows.get(k);
    if (!at || !r) { tip.hidden = xb.hidden = yb.hidden = true; cross.innerHTML = ''; return; }
    const [x, y, d] = at, sel = (s) => `[data-hm="${CSS.escape(k)}"]`;
    wrap.querySelectorAll(`.hm3-dot${sel()}, .hm3-lb${sel()}`).forEach((e) => e.classList.add('hot'));
    const row = $('hmList').querySelector(`.hm2-row${sel()}`); if (row) { row.classList.add('hot'); if (!fromList) row.scrollIntoView({ block: 'nearest', behavior: 'smooth' }); }
    cross.innerHTML = `<line x1="${x}" y1="${y + d + 3}" x2="${x}" y2="${HMV.py1}" style="stroke:${ZCOL[r.q.k]}"/><line x1="${HMV.px0}" y1="${y}" x2="${x - d - 3}" y2="${y}" style="stroke:${ZCOL[r.q.k]}"/>`;
    xb.textContent = r.t; xb.style.left = `${x}px`; xb.style.top = `${HMV.py1 + 9}px`; xb.style.setProperty('--c', ZCOL[r.q.k]); xb.hidden = false;
    yb.textContent = r.e; yb.style.left = `${HMV.px0 - 9}px`; yb.style.top = `${y}px`; yb.style.setProperty('--c', ZCOL[r.q.k]); yb.hidden = false;
    const wk = (v) => (v ? `<em class="${v > 0 ? 'up' : 'down'}">${v > 0 ? '▲' : '▼'}${Math.abs(v)}</em>` : '');
    tip.innerHTML = `<b>${esc(dispName(r.name))}</b><span><i style="background:${ZCOL[r.q.k]}"></i>${esc(r.q.t)} · ${PLAT_TXT[r.plat] === 'SPE' ? 'Dedicated' : PLAT_TXT[r.plat]}</span>
      <div><span>Tech <strong class="${scoreCls(r.t)}">${r.t}</strong>${wk(r.tw)}</span><span>Eng <strong class="${scoreCls(r.e)}">${r.e}</strong>${wk(r.ew)}</span></div>`;
    tip.hidden = false;
    const tw = tip.offsetWidth, th = tip.offsetHeight;
    let left = x + d + 14, top = y - th - 8;
    if (left + tw > HMV.W - 6) left = x - d - 14 - tw;
    if (top < 4) top = y + d + 10;
    tip.style.left = `${Math.max(4, left)}px`; tip.style.top = `${top}px`;
  }
  function hmReplay() {
    if (!HM.moved) { HM.moved = true; drawMapPage({ move: true }); }
    const wrap = $('hmChart').querySelector('.hm3'); if (!wrap || !HMV) return;
    const gs = [...wrap.querySelectorAll('.hm3-dot:not(.out)')].filter((g) => { const r = HMV.rows.get(g.dataset.hm); return r && (r.tw || r.ew); });
    gs.forEach((g) => { const r = HMV.rows.get(g.dataset.hm); g.style.transition = 'none'; g.style.transform = `translate(${HMV.X(r.t - (r.tw || 0)).toFixed(1)}px,${HMV.Y(r.e - (r.ew || 0)).toFixed(1)}px)`; });
    const tl = wrap.querySelector('.hm3-trails'), keep = tl.innerHTML; tl.innerHTML = ''; wrap.querySelector('.hm3-labels').classList.add('hide');
    wrap.getBoundingClientRect();
    requestAnimationFrame(() => {
      tl.innerHTML = keep;
      gs.forEach((g, i) => { const [x, y] = HMV.pos.get(g.dataset.hm) || []; if (x == null) return;
        g.style.transition = `transform 1.7s cubic-bezier(.65,0,.35,1) ${Math.min(1200, i * 35)}ms`; g.style.transform = `translate(${x.toFixed(1)}px,${y.toFixed(1)}px)`; });
      setTimeout(() => { gs.forEach((g) => { g.style.transition = ''; }); wrap.querySelector('.hm3-labels').classList.remove('hide'); }, 1800 + Math.min(1200, gs.length * 35));
    });
  }
  async function openMapPage() {
    $('mapPage').hidden = false; document.body.classList.add('hm-open'); $('hmChart').innerHTML = '<div class="skel" style="height:100%"></div>';
    await Promise.all([loadTech(), ENG.data ? null : loadEngagement()]);
    drawMapPage({ fresh: true });
  }
  function drawMapPage(o = {}) {
    if (typeof o !== 'object' || !o) o = {};
    const all = hmRows(), inPlat = all.filter((r) => HM.src === 'all' || r.plat === HM.src), base = inPlat.filter((r) => r.q), vis = base.filter(hmShown);
    if (HM.zoom && !base.some((r) => r.q.k === HM.zoom)) HM.zoom = null;
    $('hmSrc').querySelectorAll('[data-src]').forEach((b) => b.classList.toggle('on', b.dataset.src === HM.src));
    $('hmAnon').classList.toggle('on', HM.anon); $('hmAnon').textContent = HM.anon ? 'Names hidden' : 'Hide names';
    $('hmMoved').classList.toggle('on', HM.moved);
    $('hmReplay').hidden = !base.some((r) => r.tw || r.ew);
    // Zone tiles: how many, what share, who joined or left this week. Click to zoom the map into that zone.
    $('hmZones').innerHTML = ZORDER.map((k) => {
      const q = QUADS.find((z) => z.k === k), n = base.filter((r) => r.q.k === k).length, pct = base.length ? Math.round(n * 100 / base.length) : 0;
      const inn = base.filter((r) => r.q.k === k && hmPrevQ(r)?.k !== k).length, out = base.filter((r) => r.q.k !== k && hmPrevQ(r)?.k === k).length, good = k === 'thrive';
      return `<button type="button" class="hm3-tile${HM.zoom === k ? ' on' : HM.zoom ? ' dim' : ''}" data-zone="${k}" style="--c:${ZCOL[k]}" title="${HM.zoom === k ? 'Back to all zones' : `Zoom the map into ${esc(q.t)}`}">
        <span class="t"><i></i>${esc(q.t)}</span><span class="n"><b>${n}</b><small>${pct}%</small></span><span class="s">${esc(q.s)}</span>
        <span class="bar"><i style="width:${pct}%"></i></span>
        <span class="wk">${inn || out ? `${inn ? `<em class="${good ? 'up' : 'down'}">+${inn} joined</em>` : ''}${out ? `<em class="${good ? 'down' : 'up'}">−${out} left</em>` : ''} this week` : 'No change this week'}</span></button>`;
    }).join('');
    const missing = inPlat.length - base.length, zq = HM.zoom && QUADS.find((q) => q.k === HM.zoom);
    $('hmSub').textContent = `${num(vis.length)} of ${num(base.length)} customers${zq ? ` · zoomed into ${zq.t}` : ''} · Technical health across, Engagement up${missing ? ` · ${missing} not placed yet (missing a score)` : ''}`;
    $('hmLegend').innerHTML = `<span><i class="lg-dot"></i>Dot size = devices</span><span><i class="lg-green"></i>Dashed line = green (${QLINE})</span>${HM.moved ? '<span><i class="lg-trail"></i>Line = where they were a week ago</span>' : ''}<span>Hover for scores · click for details · click a tile to zoom</span>`;
    const wk = (v) => (v ? `<span class="mv ${v > 0 ? 'up' : 'down'}">${v > 0 ? '▲' : '▼'}${Math.abs(v)}</span>` : '<span class="mv flat">–</span>');
    const listed = vis.filter((r) => !HM.zoom || r.q.k === HM.zoom);
    $('hmList').innerHTML = ZORDER.filter((k) => listed.some((r) => r.q.k === k)).map((k) => { const q = QUADS.find((z) => z.k === k), rs = listed.filter((r) => r.q.k === k).sort((a, b) => (a.t + a.e) - (b.t + b.e));
      return `<div class="hm2-grp"><h4><i style="background:${ZCOL[k]}"></i>${esc(q.t)} <small>${rs.length}</small></h4><div class="hm2-rh"><span>Customer</span><span>Tech</span><span>Eng</span><span>Week</span></div>
        ${rs.map((r) => `<div class="hm2-row${HM.pin === r.key ? ' hot' : ''}${HM.q && !hmMatch(r) ? ' fade' : ''}" data-hm="${esc(r.key)}"><b>${esc(dispName(r.name))}</b><span class="${scoreCls(r.t)}">${r.t}</span><span class="${scoreCls(r.e)}">${r.e}</span>${wk(r.move)}</div>`).join('')}</div>`; }).join('')
      || '<p class="muted small hm2-none">No customers match these filters.</p>';
    hmPlot(vis, base, o);
    hmPopDraw();
  }
  // The click card: next to the customer's dot
  function hmPopDraw() {
    const p = $('hmPop'), r = HM.pin && HMV ? HMV.rows.get(HM.pin) : null, at = r && HMV.pos.get(r.key);
    if (!r || !at) { p.hidden = true; return; }
    p.innerHTML = `<button type="button" class="hm2-x" data-hmclose aria-label="Close">×</button>${hmFocusHtml(r)}`; p.hidden = false;
    const hb = $('hmChart').getBoundingClientRect(), mb = p.parentElement.getBoundingClientRect(), [x, y, d] = at, pw = p.offsetWidth, ph = p.offsetHeight;
    let left = hb.left - mb.left + x + d + 18, top = hb.top - mb.top + y - 40;
    if (left + pw > mb.width - 8) left = hb.left - mb.left + x - d - 18 - pw;
    p.style.left = Math.max(8, left) + 'px'; p.style.top = Math.max(8, Math.min(top, mb.height - ph - 8)) + 'px';
  }
  const closeMap = () => { $('mapPage').hidden = true; document.body.classList.remove('hm-open'); };
  $('hmClose').addEventListener('click', closeMap);
  $('hmSrc').addEventListener('click', (e) => { const b = e.target.closest('[data-src]'); if (b) { HM.src = b.dataset.src; HM.pin = null; drawMapPage({ move: true }); } });
  $('hmZones').addEventListener('click', (e) => { const b = e.target.closest('[data-zone]'); if (b) { HM.zoom = HM.zoom === b.dataset.zone ? null : b.dataset.zone; HM.pin = null; drawMapPage({ move: true }); } });
  $('hmMoved').addEventListener('click', () => { HM.moved = !HM.moved; drawMapPage({ move: true }); });
  $('hmReplay').addEventListener('click', hmReplay);
  $('hmQ').addEventListener('input', (e) => { HM.q = e.target.value.trim().toLowerCase(); drawMapPage(); });
  $('hmQ').addEventListener('keydown', (e) => { if (e.key !== 'Enter' || !HM.q || !HMV) return; const r = [...HMV.rows.values()].find((x) => hmMatch(x) && HMV.pos.has(x.key)); if (r) { HM.pin = r.key; drawMapPage(); } });
  $('hmAnon').addEventListener('click', () => { HM.anon = !HM.anon; drawMapPage(); });
  $('mapPage').addEventListener('mouseover', (e) => {
    if (e.target.closest('#hmPop')) return;
    const g = e.target.closest('#hmChart [data-hm], #hmList [data-hm]'), k = g ? g.dataset.hm : null;
    if (k !== HM.hot) hmHover(k, !!g?.closest('#hmList'));
  });
  $('mapPage').addEventListener('click', (e) => {
    if (e.target.closest('[data-hmclose]')) { HM.pin = null; drawMapPage(); return; }
    if (e.target.closest('#hmPop')) return;   // its own buttons (Customer view, Health summary) are handled by ORBIT as usual
    if (e.target.closest('.hm3-out')) { HM.zoom = null; HM.pin = null; drawMapPage({ move: true }); return; }
    const g = e.target.closest('#hmChart [data-hm], #hmList [data-hm]');
    if (g) {
      const k = g.dataset.hm, r = HMV?.rows.get(k);
      if (HM.zoom && r && r.q.k !== HM.zoom) HM.zoom = null;   // a customer in another zone, picked from the list
      HM.pin = HM.pin === k ? null : k; drawMapPage();
    } else if (HM.pin && e.target.closest('#hmChart')) { HM.pin = null; drawMapPage(); }
  });
  $('hmPresent').addEventListener('click', () => startPresent());
  let hmRsz = null;
  new ResizeObserver(() => { if ($('mapPage').hidden || !$('hmChart').querySelector('.hm3')) return; clearTimeout(hmRsz); hmRsz = setTimeout(() => drawMapPage(), 120); }).observe($('hmChart'));
  // Esc closes the card, then zooms back out, then closes the map. Runs first (capture), before Home's own Esc briefly hides the page.
  window.addEventListener('keydown', (e) => {
    if (e.key !== 'Escape' || (!HM.pin && !HM.zoom) || $('mapPage').hidden || !$('present').hidden || !$('drawer').hidden) return;
    e.stopImmediatePropagation();
    if (HM.pin) { HM.pin = null; drawMapPage(); } else { HM.zoom = null; drawMapPage({ move: true }); }
  }, true);
  document.addEventListener('keydown', (e) => {
    if (e.key !== 'Escape' || $('mapPage').hidden || !$('present').hidden || !$('drawer').hidden) return;
    closeMap();
  });

  // ---- Presentation mode: full screen, one story per slide, arrow keys to move, A hides names, P pauses
  const PR = { i: 0, slides: [], timer: null, play: true, secs: 15 };
  // Clean-up opportunity (1 Dec 2026): computers that should already have been quarantined, deleted or archived, from the
  // Quarantine management check, for the customers it flags; plus who'd come back under their device licence once stale ones go
  function cleanupData() {
    const rows = (ENG.data?.customers || []).filter((c) => c.cleanup?.flagged && c.cleanup.n > 0)
      .map((c) => ({ name: c.name, plat: c.kind === 'spe' ? (c.hosted ? 'hosted' : 'spe') : 'atlas', n: c.cleanup.n })).sort((a, b) => b.n - a.n);
    const sum = (l) => l.reduce((s, r) => s + r.n, 0);
    const seen = new Set(), cs = (typeof campCustomers === 'function' ? campCustomers() : []).filter((c) => { const k = custKey(c.name); if (seen.has(k)) return false; seen.add(k); return true; });
    const over = cs.map((c) => useFor(c)).filter((u) => u?.state === 'over'), back = over.filter((u) => u.after != null && u.after <= 100);
    return { rows, total: sum(rows), atlas: sum(rows.filter((r) => r.plat === 'atlas')), slm: sum(rows.filter((r) => r.plat !== 'atlas')), over: over.length, back: back.length };
  }
  const CLEAN_FIX = 'Quarantine after 60 days without a scan, then delete or archive 30 days later';
  function cleanupSlideHtml(d) {
    const top = d.rows.slice(0, 8), max = Math.max(1, ...top.map((r) => r.n));
    return `<div class="pr-head"><h2>Clean-up opportunity</h2><p>Old computers that should already have been quarantined, deleted or archived · ${esc(CLEAN_FIX.toLowerCase())}</p></div>
      <div class="pr-clean"><div class="pr-clean-side">
        <div class="pr-clean-big"><b data-count="${d.total}">0</b><span>old computers still being counted<small>across ${d.rows.length} customer${d.rows.length === 1 ? '' : 's'} · ${num(d.atlas)} in Snow Atlas · ${num(d.slm)} in Snow License Manager</small></span></div>
        ${d.over ? `<div class="pr-clean-pay"><div><b>${d.over}</b><span>customer${d.over === 1 ? ' is' : 's are'} over their device licence today</span></div><i>↓</i><div><b class="good">${d.back}</b><span>would be back under 100% once their stale devices are retired</span></div></div>` : ''}
        <div class="pr-clean-fix"><b>One campaign covers them all</b><span>Recurring issues › Quarantine management not set up</span></div></div>
        <div class="pr-bars pr-clean-bars">${top.map((r, i) => `<div class="pr-bar" style="--i:${i}"><span class="pr-bar-t"><i style="background:${PLAT_COL[r.plat]}"></i>${esc(dispName(r.name))}</span><span class="pr-bar-b"><b style="--w:${Math.max(2, Math.round(100 * r.n / max))}%;background:${PLAT_COL[r.plat]}"></b></span><em>${num(r.n)}</em></div>`).join('') || '<p class="muted">Every customer is keeping on top of old computers.</p>'}
          <div class="pr-legend">${['atlas', 'spe', 'hosted'].map((p) => `<span><i style="background:${PLAT_COL[p]}"></i>${PLAT_TXT[p]}</span>`).join('')}</div></div></div>`;
  }
  // ---- Band scoreboard (slide 2): for each score, a ring split green / amber / red, the average with its 10-week trend, and who
  // moved up a band this week
  const PR_BAND = [['green', '#36d399', 75], ['amber', '#f5cf4a', 50], ['red', '#ff6b7f', 0]];
  const prBandOf = (s) => (s >= 75 ? 2 : s >= 50 ? 1 : 0);
  function prWeekly(rows, histOf, nowOf) {   // average score at the end of each of the last 10 weeks (each customer's latest score by then)
    const out = [];
    for (let w = 9; w >= 0; w--) {
      const cut = new Date(Date.now() - w * 7 * 864e5).toISOString().slice(0, 10);
      const vals = rows.map((r) => { if (!w) return nowOf(r); const h = (histOf(r) || []).filter((x) => x && x.d && x.d <= cut).sort((a, b) => a.d.localeCompare(b.d)); return h.length ? Number(h[h.length - 1].s) : null; }).filter((v) => v != null && !isNaN(v));
      out.push(vals.length ? Math.round(vals.reduce((a, b) => a + b, 0) / vals.length) : null);
    }
    return out;
  }
  function prSpark(vals) {
    const pts = vals.map((v, i) => (v == null ? null : [10 + i * (280 / 9), 66 - v * 0.6])).filter(Boolean);
    if (pts.length < 2) return '<p class="muted small">The trend fills in as ORBIT reads each week.</p>';
    const line = pts.map((p) => p.map((n) => n.toFixed(1)).join(',')).join(' ');
    return `<svg class="pr-spark" viewBox="0 0 300 72" preserveAspectRatio="none"><line x1="0" x2="300" y1="${66 - 75 * .6}" y2="${66 - 75 * .6}" class="g"/><line x1="0" x2="300" y1="${66 - 50 * .6}" y2="${66 - 50 * .6}" class="a"/>
      <polygon points="${pts[0][0]},68 ${line} ${pts[pts.length - 1][0]},68"/><polyline points="${line}"/><circle cx="${pts[pts.length - 1][0]}" cy="${pts[pts.length - 1][1]}" r="4"/></svg>`;
  }
  function scoreboardSlideHtml(all) {
    const card = (title, k, wk, histOf) => {
      const l = all.filter((r) => r[k] != null), n = l.length;
      const cnt = [2, 1, 0].map((b) => l.filter((r) => prBandOf(r[k]) === b).length);
      // the week's change is the average of each customer's own change (the same numbers as slide 3), not the trend line's last step
      const series = prWeekly(l, histOf, (r) => r[k]), avg = series[9], wl = l.filter((r) => r[wk] != null), ch = wl.length ? Math.round(wl.reduce((s, r) => s + r[wk], 0) / n) : null;
      const up = (to) => l.filter((r) => r[wk] > 0 && prBandOf(r[k]) === to && prBandOf(r[k] - r[wk]) < to).length;
      const intoG = up(2), intoA = up(1);
      const R = 84, C = 2 * Math.PI * R; let off = 0;
      const segs = cnt.map((c, i) => { const len = n ? C * c / n : 0, s = `<circle r="${R}" cx="100" cy="100" style="stroke:${PR_BAND[i][1]};stroke-dasharray:${Math.max(0, len - (c && c < n ? 3 : 0)).toFixed(1)} ${C.toFixed(1)};stroke-dashoffset:${(-off).toFixed(1)};--d:${i * .25}s"/>`; off += len; return s; }).join('');
      return `<div class="pr-sb">
        <div class="pr-sb-ring"><svg viewBox="0 0 200 200"><circle r="${R}" cx="100" cy="100" class="bg"/>${segs}</svg><div><b class="${scoreCls(avg)}" data-count="${avg ?? 0}">0</b><span>average</span></div></div>
        <div class="pr-sb-main"><h3>${title}</h3>
          <div class="pr-sb-bands">${PR_BAND.map(([nm, col], i) => `<div><i style="background:${col}"></i><b data-count="${cnt[i]}">0</b><span>${nm}</span><em><u style="--w:${n ? Math.round(100 * cnt[i] / n) : 0}%;background:${col}"></u></em></div>`).join('')}</div>
          <div class="pr-sb-trend"><span>Average over 10 weeks ${ch == null ? '' : ch > 0 ? `<b class="up">▲ ${ch} this week</b>` : ch < 0 ? `<b class="dn">▼ ${-ch} this week</b>` : '<b>no change this week</b>'}</span>${prSpark(series)}</div>
          <div class="pr-sb-pills">${intoG ? `<span class="g">+${intoG} into green this week</span>` : ''}${intoA ? `<span class="a">+${intoA} up from red to amber</span>` : ''}${!intoG && !intoA ? '<span>Nobody changed band this week</span>' : ''}</div></div></div>`;
    };
    const both = all.filter((r) => r.t >= 75 && r.e >= 75).length, scored = all.filter((r) => r.t != null && r.e != null).length;
    return `<div class="pr-head"><h2>Where everyone stands</h2><p>Every customer's technical health and engagement, by band · green 75 and up, amber 50 to 74, red under 50 · <b>${both} of ${scored}</b> green on both</p></div>
      <div class="pr-board">${card('Technical health', 't', 'tw', (r) => r.tech?.hist)}${card('Engagement', 'e', 'ew', (r) => r.eng?.hist)}</div>`;
  }
  // ---- Most improved (slide 3): top 5 up this week for each score, from -> to, with a badge when they moved up a band
  function improvedSlideHtml(all) {
    const col = (title, k, wk, none) => {
      const l = all.filter((r) => r[k] != null && r[wk] > 0).sort((a, b) => b[wk] - a[wk] || b[k] - a[k]).slice(0, 5);
      const row = (r, i) => {
        const to = r[k], from = Math.max(0, to - r[wk]), bt = prBandOf(to), bf = prBandOf(from);
        return `<div class="pr-imp-row" style="--i:${i}"><span class="pr-imp-name"><i style="background:${PLAT_COL[r.plat]}"></i>${esc(dispName(r.name))}</span>
          <span class="pr-imp-ft"><s>${from}</s><span>→</span><b class="${scoreCls(to)}">${to}</b></span><em>+${r[wk]}</em>
          <span class="pr-imp-bar"><i class="old" style="width:${from}%"></i><i class="gain" style="left:${from}%;--w:${to - from}%;background:${PR_BAND[2 - bt][1]}"></i><u style="left:50%"></u><u style="left:75%"></u></span>
          ${bt > bf ? `<span class="pr-imp-badge ${bt === 2 ? 'g' : 'a'}">Into ${bt === 2 ? 'green' : 'amber'}</span>` : '<span></span>'}</div>`;
      };
      return `<div class="pr-imp"><h3>${title}<small>${l.length ? `top ${l.length}` : ''}</small></h3>${l.map(row).join('') || `<p class="muted">${none}</p>`}</div>`;
    };
    return `<div class="pr-head"><h2>Most improved this week</h2><p>Biggest gains over about seven days · the bar shows last week's score and what they added</p></div>
      <div class="pr-imps">${col('Technical improved', 't', 'tw', 'No technical health scores went up this week.')}${col('Engagement improved', 'e', 'ew', 'No engagement scores went up this week.')}</div>
      <div class="pr-legend">${['atlas', 'spe', 'hosted'].map((p) => `<span><i style="background:${PLAT_COL[p]}"></i>${PLAT_TXT[p]}</span>`).join('')}</div>`;
  }
  // ---- Present, rebuilt (8 Dec 2026, Rob; mock-up previews\clean-table\slides.html). Six slides, click-through only (no timer):
  // Today, Health map (a week ago -> today -> zoom into a zone), Most improved (this month, then this week), ServiceNow cases (this
  // month, then this week), One fix many customers, Renewals in 90 days. → and ← move through a slide's steps, then on; A hides names.
  Object.assign(PR, { step: 0, cases: {}, rows: [] });
  const psPlat = (p) => (p === 'spe' ? 'Dedicated' : PLAT_TXT[p] || p);
  const psZ = (k) => QUADS.find((q) => q.k === k);
  // Calendar periods (8 Dec 2026, Rob): "this month" = since the 1st, "this week" = since Monday, both up to today.
  const psIso = (d) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  const psPeriod = (month) => { const n = new Date(), s = month ? new Date(n.getFullYear(), n.getMonth(), 1) : new Date(n.getFullYear(), n.getMonth(), n.getDate() - ((n.getDay() + 6) % 7));
    return { iso: psIso(s), label: s.toLocaleDateString('en-GB', month ? { day: 'numeric', month: 'long' } : { weekday: 'long', day: 'numeric', month: 'long' }) }; };
  // A score's change since a period began: today's score minus the last saved score from before that day (nothing if history starts later)
  const psSince = (hist, now, iso) => {
    if (now == null) return null;
    let p = null; (hist || []).filter((h) => h && h.d && h.s != null && h.d < iso).sort((a, b) => a.d.localeCompare(b.d)).forEach((h) => { p = h; });
    return p ? now - p.s : null;
  };
  function psRows() {
    const rows = hmRows().filter((r) => r.q), m = psPeriod(true).iso, w = psPeriod(false).iso;
    // tm/em = since the 1st, cw/ce = since Monday. tw/ew (last 7 days) stay as they are for the map's trails.
    rows.forEach((r) => { r.tm = psSince(r.tech?.hist, r.t, m); r.em = psSince(r.eng?.hist, r.e, m); r.cw = psSince(r.tech?.hist, r.t, w); r.ce = psSince(r.eng?.hist, r.e, w); r.pq = hmPrevQ(r); });
    return rows;
  }
  function psCount(root) {
    root.querySelectorAll('[data-ps-count]').forEach((el) => {
      const to = Number(el.dataset.psCount) || 0, suf = el.dataset.suf || '', t0 = performance.now();
      const f = (now) => { const k = Math.min(1, (now - t0) / 1400), e = 1 - Math.pow(1 - k, 4); el.textContent = Math.round(to * e).toLocaleString('en-GB') + suf; if (k < 1) requestAnimationFrame(f); };
      requestAnimationFrame(f);
      setTimeout(() => { el.textContent = to.toLocaleString('en-GB') + suf; }, 1600);   // lands on the number even if the window was in the background
    });
  }
  const psZc = (k) => PR.rows.filter((r) => r.q.k === k).length;

  // 1. Today
  function psCoverHtml() {
    const all = hmRows(), R = PR.rows, nP = (p) => all.filter((r) => r.plat === p).length, dev = all.reduce((n, r) => n + (r.devices || 0), 0);
    const avg = (k) => { const l = R.filter((r) => r[k] != null); return l.length ? Math.round(l.reduce((s, r) => s + r[k], 0) / l.length) : null; };
    const mch = (k) => { const v = avg(k); return v == null ? 'Average across everyone' : v > 0 ? `▲ ${v} this month` : v < 0 ? `▼ ${-v} this month` : 'No change this month'; };
    const thr = R.length ? Math.round(100 * psZc('thrive') / R.length) : 0;
    const today = new Date().toLocaleDateString('en-GB', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
    const stats = [[all.length, 'Customers', `${nP('atlas')} Snow Atlas · ${nP('spe')} Dedicated · ${nP('hosted')} Hosted`, ''], [dev, 'Devices watched', 'across every platform', ''],
      [avg('t'), 'Average technical health', mch('tm'), scoreCls(avg('t'))], [avg('e'), 'Average engagement', mch('em'), scoreCls(avg('e'))], [thr, 'Thriving', 'green on both scores', 'good', '%']];
    return `<div class="ps-slide ps-cover"><div class="ps-kicker ps-rise">ORBIT · Customer health</div><h1 class="ps-rise" style="--i:1">Where our customers<br>are today</h1><div class="ps-date ps-rise" style="--i:2">${esc(today)}</div>
      <div class="ps-stats">${stats.map((x, i) => `<div class="ps-stat ps-glass ps-rise" style="--i:${3 + i}"><b class="${x[3]}" data-ps-count="${x[0] ?? 0}" data-suf="${x[4] || ''}">0</b><span>${x[1]}</span><small>${esc(x[2])}</small></div>`).join('')}</div>
      <div class="ps-zonebar ps-rise" style="--i:9"><div class="ps-track">${ZORDER.map((k) => `<i data-w="${R.length ? 100 * psZc(k) / R.length : 0}" style="background:${ZCOL[k]};color:${ZCOL[k]}"></i>`).join('')}</div>
        <div class="ps-zkeys">${ZORDER.map((k) => `<span><i style="background:${ZCOL[k]}"></i>${esc(psZ(k).t)} <b>${psZc(k)}</b></span>`).join('')}</div></div></div>`;
  }

  // 2. Health map: a week ago, then today with trails and the big movers named, then zoomed into the first zone with customers
  function psMapHtml() {
    const R = PR.rows;
    return `<div class="ps-slide"><div class="ps-kicker ps-rise">The map</div><h2 class="ps-rise" style="--i:1">Every customer, technical health against engagement</h2><p class="ps-sub ps-rise" style="--i:2" id="psMapSub"></p>
      <div class="ps-mapwrap"><div class="ps-mapbox ps-glass ps-rise" style="--i:3" id="psMap"></div><div class="ps-ztiles" id="psZt">${ZORDER.map((k, i) => {
        const q = psZ(k), n = psZc(k), inn = R.filter((r) => r.q.k === k && r.pq?.k !== k).length, out = R.filter((r) => r.q.k !== k && r.pq?.k === k).length, good = k === 'thrive';
        return `<div class="ps-zt ps-glass ps-rise" data-z="${k}" style="--c:${ZCOL[k]};--i:${4 + i}"><div class="t">${esc(q.t)}</div><div class="n"><b data-ps-count="${n}">0</b><small>${R.length ? Math.round(100 * n / R.length) : 0}%</small></div><div class="s">${esc(q.s)}</div>
          <div class="w">${inn ? `<em class="${good ? 'up' : 'down'}">+${inn} joined</em>` : ''}${out ? `<em class="${good ? 'down' : 'up'}">−${out} left</em>` : ''}${inn || out ? 'this week' : 'No change this week'}</div></div>`; }).join('')}</div></div>
      <div class="ps-stagebar ps-rise" style="--i:8" id="psStage"></div></div>`;
  }
  function psMapDraw(step) {
    const box = $('psMap'); if (!box) return;
    const R = PR.rows, zoomK = ZORDER.find((k) => psZc(k)) || 'risk', zoom = step >= 2 ? zoomK : null;
    const Wd = box.clientWidth, Ht = box.clientHeight, p0 = 46, p1 = Wd - 14, q0 = 14, q1 = Ht - 36, ins = 22;
    const tw = (r) => r.tw || 0, ew = (r) => r.ew || 0, inZ = R.filter((r) => !zoom || r.q.k === zoom);
    const span = (vals, side) => { const m = vals.length ? Math.min(...vals) : 50;
      return side === 'hi' ? [QLINE, 100] : side === 'lo' ? [Math.max(0, Math.min(65, Math.floor((m - 3) / 5) * 5)), QLINE] : [Math.max(0, Math.min(60, Math.floor((m - 4) / 10) * 10)), 100]; };
    const [xl, xh] = span(inZ.flatMap((r) => [r.t, r.t - tw(r)]), !zoom ? null : zoom === 'risk' || zoom === 'fix' ? 'lo' : 'hi');
    const [yl, yh] = span(inZ.flatMap((r) => [r.e, r.e - ew(r)]), !zoom ? null : zoom === 'risk' || zoom === 'quiet' ? 'lo' : 'hi');
    const X = (v) => p0 + ins + (v - xl) / (xh - xl) * (p1 - p0 - 2 * ins), Y = (v) => q1 - ins - (v - yl) / (yh - yl) * (q1 - q0 - 2 * ins);
    const mx = Math.max(1, ...R.map((r) => r.devices || 0)), rad = (r) => (5 + 12 * Math.sqrt((r.devices || 0) / mx)) * (zoom ? 1.35 : 1);
    if (!box.querySelector('svg')) {
      box.innerHTML = `<svg><defs><filter id="psBlur" x="-1" y="-1" width="3" height="3"><feGaussianBlur stdDeviation="5"/></filter>
        ${ZORDER.map((k) => `<radialGradient id="psz-${k}" cx="${k === 'risk' || k === 'fix' ? 0 : 1}" cy="${k === 'fix' || k === 'thrive' ? 0 : 1}" r="1.1"><stop offset="0" style="stop-color:${ZCOL[k]};stop-opacity:.35"/><stop offset="1" style="stop-color:${ZCOL[k]};stop-opacity:.02"/></radialGradient>
        <radialGradient id="psd-${k}" cx=".34" cy=".3" r=".8"><stop offset="0" style="stop-color:#fff;stop-opacity:.8"/><stop offset=".3" style="stop-color:${ZCOL[k]}"/><stop offset="1" style="stop-color:${ZCOL[k]};stop-opacity:.8"/></radialGradient>`).join('')}
        <clipPath id="psClip"><rect x="${p0}" y="${q0}" width="${p1 - p0}" height="${q1 - q0}" rx="16"/></clipPath></defs>
        <g class="bg" clip-path="url(#psClip)"></g><g class="grid"></g><g clip-path="url(#psClip)"><g class="trails"></g><g class="dots"></g></g></svg>`;
      R.slice().sort((a, b) => (b.devices || 0) - (a.devices || 0)).forEach((r) => { const g = document.createElementNS('http://www.w3.org/2000/svg', 'g'); g.setAttribute('class', 'ps-dot'); g.dataset.k = r.key;
        g.innerHTML = `<circle class="gw" style="fill:${ZCOL[r.q.k]}"/><circle class="co" fill="url(#psd-${r.q.k})" style="stroke:${ZCOL[r.q.k]}"/>`; box.querySelector('.dots').appendChild(g); });
    }
    const svg = box.querySelector('svg'), cl = (v, a, b) => Math.max(a, Math.min(b, v)), gx = cl(X(QLINE), p0, p1), gy = cl(Y(QLINE), q0, q1);
    const zr = { risk: [p0, gy, gx, q1], fix: [p0, q0, gx, gy], quiet: [gx, gy, p1, q1], thrive: [gx, q0, p1, gy] };
    svg.querySelector('.bg').innerHTML = ZORDER.map((k) => { const [a, b, c, d] = zr[k]; return c - a > 1 && d - b > 1 ? `<rect x="${a}" y="${b}" width="${c - a}" height="${d - b}" fill="url(#psz-${k})"/>` : ''; }).join('');
    const st = (l, h) => (h - l <= 35 ? 5 : 10);
    let gr = '';
    for (let v = Math.ceil(xl / st(xl, xh)) * st(xl, xh); v <= xh; v += st(xl, xh)) gr += `<line class="gl" x1="${X(v)}" x2="${X(v)}" y1="${q0}" y2="${q1}"/><text class="tick" x="${X(v)}" y="${q1 + 18}" text-anchor="middle">${v}</text>`;
    for (let v = Math.ceil(yl / st(yl, yh)) * st(yl, yh); v <= yh; v += st(yl, yh)) gr += `<line class="gl" x1="${p0}" x2="${p1}" y1="${Y(v)}" y2="${Y(v)}"/><text class="tick" x="${p0 - 10}" y="${Y(v) + 4}" text-anchor="end">${v}</text>`;
    gr += `<line class="green" x1="${gx}" x2="${gx}" y1="${q0}" y2="${q1}"/><line class="green" x1="${p0}" x2="${p1}" y1="${gy}" y2="${gy}"/>
      <text class="ax" x="${(p0 + p1) / 2}" y="${Ht - 4}" text-anchor="middle">TECHNICAL HEALTH →</text><text class="ax" x="12" y="${(q0 + q1) / 2}" text-anchor="middle" transform="rotate(-90 12 ${(q0 + q1) / 2})">ENGAGEMENT →</text>`;
    svg.querySelector('.grid').innerHTML = gr;
    // Step 0 = where they were a week ago; 1 and 2 = today. Dots that would overlap are nudged apart.
    const P = new Map(R.map((r) => { const tt = step === 0 ? r.t - tw(r) : r.t, ee = step === 0 ? r.e - ew(r) : r.e; return [r.key, { r, x: X(tt), y: Y(ee), rr: rad(r), tx: X(tt), ty: Y(ee) }]; }));
    const live = [...P.values()].filter((p) => !zoom || p.r.q.k === zoom);
    for (let it = 0; it < 80; it++) { let hit = false;
      for (let i = 0; i < live.length; i++) for (let j = i + 1; j < live.length; j++) { const a = live[i], b = live[j]; let dx = b.x - a.x, dy = b.y - a.y, d = Math.hypot(dx, dy); const m = a.rr + b.rr + 2; if (d >= m) continue; if (d < .01) { dx = 1; dy = 0; d = 1; } const k = (m - d) / 2 / d; a.x -= dx * k; a.y -= dy * k; b.x += dx * k; b.y += dy * k; hit = true; }
      live.forEach((p) => { p.x += (p.tx - p.x) * .03; p.y += (p.ty - p.y) * .03; p.x = cl(p.x, p0 + p.rr + 2, p1 - p.rr - 2); p.y = cl(p.y, q0 + p.rr + 2, q1 - p.rr - 2); }); if (!hit) break; }
    svg.querySelectorAll('.ps-dot').forEach((g, n) => { const p = P.get(g.dataset.k); if (!p) return;
      g.style.transitionDelay = step === 1 ? `${(n % 20) * 40}ms` : '0ms'; g.style.transform = `translate(${p.x.toFixed(1)}px,${p.y.toFixed(1)}px)`;
      g.children[0].setAttribute('r', (p.rr + 7).toFixed(1)); g.children[1].setAttribute('r', p.rr.toFixed(1)); g.classList.toggle('dim', !!zoom && p.r.q.k !== zoom); });
    svg.querySelector('.trails').innerHTML = step === 1 ? [...P.values()].filter((p) => tw(p.r) || ew(p.r)).map((p) => { const sx = X(p.r.t - tw(p.r)), sy = Y(p.r.e - ew(p.r)), L = Math.hypot(p.x - sx, p.y - sy).toFixed(1);
      return `<path class="trail" style="stroke:${ZCOL[p.r.q.k]};stroke-dasharray:${L};stroke-dashoffset:${L}" d="M${sx.toFixed(1)},${sy.toFixed(1)}L${p.x.toFixed(1)},${p.y.toFixed(1)}"/>`; }).join('') : '';
    requestAnimationFrame(() => requestAnimationFrame(() => svg.querySelectorAll('.trail').forEach((t) => { t.style.strokeDashoffset = 0; })));
    // Zone captions (overview) and names: the week's big movers once they've arrived, everyone in the zone when zoomed
    box.querySelectorAll('.ps-mlb, .ps-zc').forEach((e) => e.remove());
    const taken = live.map((p) => [p.x - p.rr, p.y - p.rr, p.x + p.rr, p.y + p.rr]);
    if (!zoom) ZORDER.forEach((k) => { const l = k === 'risk' || k === 'fix', t = k === 'fix' || k === 'thrive', el = document.createElement('div'), txt = `${psZ(k).t.toUpperCase()}  ${psZc(k)}`, w = txt.length * 8 + 24;
      el.className = 'ps-zc'; el.style.setProperty('--c', ZCOL[k]); el.textContent = txt;
      el.style[l ? 'left' : 'right'] = (l ? p0 + 12 : Wd - p1 + 12) + 'px'; el.style[t ? 'top' : 'bottom'] = (t ? q0 + 12 : Ht - q1 + 12) + 'px'; box.appendChild(el);
      const lx = l ? p0 + 12 : p1 - 12 - w, ty = t ? q0 + 12 : q1 - 12 - 26; taken.push([lx, ty, lx + w, ty + 26]); });
    const want = step === 1 ? live.filter((p) => tw(p.r) + ew(p.r)).sort((a, b) => Math.abs(tw(b.r) + ew(b.r)) - Math.abs(tw(a.r) + ew(a.r))).slice(0, 8) : step === 2 ? live.slice().sort((a, b) => (b.r.devices || 0) - (a.r.devices || 0)) : [];
    want.forEach((p, i) => {
      const name = dispName(p.r.name), w = name.length * 7.4 + 44, h = 26, mv = tw(p.r) + ew(p.r);
      const spots = [[p.x + p.rr + 8, p.y - h / 2], [p.x - p.rr - 8 - w, p.y - h / 2], [p.x - w / 2, p.y - p.rr - 8 - h], [p.x - w / 2, p.y + p.rr + 8]];
      const sp = spots.find(([l, t]) => l > p0 + 4 && l + w < p1 - 4 && t > q0 + 4 && t + h < q1 - 4 && !taken.some((b) => l < b[2] && l + w > b[0] && t < b[3] && t + h > b[1])); if (!sp) return;
      taken.push([sp[0] - 3, sp[1] - 3, sp[0] + w + 3, sp[1] + h + 3]);
      const el = document.createElement('div'); el.className = 'ps-mlb'; el.style.cssText = `left:${sp[0].toFixed(1)}px;top:${sp[1].toFixed(1)}px;--c:${ZCOL[p.r.q.k]}`;
      el.innerHTML = `<i></i>${esc(name)}${step === 1 && mv ? ` <span class="${mv > 0 ? 'up' : 'down'}">${mv > 0 ? '▲' : '▼'}${Math.abs(mv)}</span>` : ''}`; box.appendChild(el);
      setTimeout(() => el.classList.add('show'), (step === 1 ? 1700 : 900) + i * 70);
    });
    $('psZt').classList.toggle('zoomed', !!zoom); $('psZt').querySelectorAll('.ps-zt').forEach((t) => t.classList.toggle('focus', zoom === t.dataset.z));
    const zq = psZ(zoomK);
    $('psMapSub').innerHTML = step === 0 ? 'Where everyone was <b>a week ago</b>…' : step === 1 ? '…and where they are <b>today</b>. Each line is the week\'s journey.'
      : `Zoomed into <b style="color:${ZCOL[zoomK]}">${esc(zq.t)}</b>: ${psZc(zoomK)} customer${psZc(zoomK) === 1 ? '' : 's'} · ${esc(zq.s.toLowerCase())}.`;
    $('psStage').innerHTML = ['A week ago', 'Today', `Zoom: ${zq.t}`].map((x, i) => (i === step ? `<b>● ${esc(x)}</b>` : `<span>○ ${esc(x)}</span>`)).join('') + '<span class="ps-hint">→ to move on</span>';
  }

  // 3. Most improved: this month first (from each score's history), then this week
  function psImpHtml() {
    return `<div class="ps-slide"><div class="ps-kicker ps-rise">Most improved</div>
      <h2 class="ps-rise" style="--i:1">Biggest gains <span id="psImpWhen">this month</span><span class="ps-seg"><span id="psImpM" class="on">This month</span><span id="psImpW">This week</span></span></h2>
      <p class="ps-sub ps-rise" style="--i:2">Grey is where they started, colour is what they added · lines at 50 and 75</p><div class="ps-imps" id="psImps"></div></div>`;
  }
  function psImpDraw(step) {
    const el = $('psImps'); if (!el) return;
    const month = step === 0, R = PR.rows;
    $('psImpWhen').textContent = month ? 'this month' : 'this week'; $('psImpM').classList.toggle('on', month); $('psImpW').classList.toggle('on', !month);
    const col = (title, k, w) => {
      const up = R.filter((r) => r[w] > 0), l = up.slice().sort((a, b) => b[w] - a[w] || b[k] - a[k]).slice(0, 5), into = up.filter((r) => r[k] >= 75 && r[k] - r[w] < 75).length;
      const avgGain = l.length ? Math.round(l.reduce((n, r) => n + r[w], 0) / l.length) : 0, band = (v) => (v >= 75 ? 2 : v >= 50 ? 1 : 0), bc = (v) => (v >= 75 ? 'var(--nl-g)' : v >= 50 ? 'var(--nl-a)' : 'var(--nl-r)');
      return `<div class="ps-imp ps-glass"><h3>${title}<small>top 5 since ${esc(psPeriod(month).label)}</small></h3>
        <div class="ps-hero"><span><b class="good">+${up.length}</b>customers went up</span><span><b class="good">${into}</b>moved into green</span><span><b>+${avgGain}</b>average gain, top 5</span></div>
        ${l.map((r, i) => { const to = r[k], fr = Math.max(0, to - r[w]);
          return `<div class="ps-row" style="--i:${i}"><span class="rk">${i + 1}</span><span class="nm">${esc(dispName(r.name))}${band(to) > band(fr) ? `<span class="ps-badge ${band(to) === 2 ? 'g' : 'a'}">Into ${band(to) === 2 ? 'green' : 'amber'}</span>` : ''}<small>${esc(psPlat(r.plat))}</small></span>
            <span class="ft"><s>${fr}</s> → <b class="${scoreCls(to)}">${to}</b></span><span class="gain">+${r[w]}</span>
            <span class="bar"><i class="old" style="width:${fr}%"></i><i class="new" data-gw="${to - fr}" style="left:${fr}%;background:${bc(to)};color:${bc(to)}"></i><u style="left:50%"></u><u style="left:75%"></u></span></div>`; }).join('')
          || `<p class="ps-none">${month ? 'Nobody\'s score has gone up since the 1st yet.' : 'Nobody\'s score has gone up since Monday yet.'}</p>`}</div>`;
    };
    el.innerHTML = col('Technical health', 't', month ? 'tm' : 'cw') + col('Engagement', 'e', month ? 'em' : 'ce');
    requestAnimationFrame(() => requestAnimationFrame(() => { el.querySelectorAll('.ps-row').forEach((r) => r.classList.add('in')); el.querySelectorAll('[data-gw]').forEach((b) => { b.style.width = b.dataset.gw + '%'; }); }));
    psCount(el);
  }

  // 4. ServiceNow cases: the team's cases (raised, fixed and closed, per day) and the ones ORBIT raised; customers improved
  function psCasesHtml() {
    return `<div class="ps-slide"><div class="ps-kicker ps-rise">ServiceNow cases</div>
      <h2 class="ps-rise" style="--i:1">Cases <span id="psCsWhen">this month</span><span class="ps-seg"><span id="psCsM" class="on">This month</span><span id="psCsW">This week</span></span></h2>
      <p class="ps-sub ps-rise" style="--i:2">Every case for our team <span id="psCsSince"></span>, and the ones ORBIT found and raised for us</p><div class="ps-cs" id="psCs"></div></div>`;
  }
  function psCasesDraw(step) {
    const el = $('psCs'); if (!el) return;
    const days = step === 0 ? 30 : 7, d = PR.cases[days] || { error: 'Couldn\'t read ServiceNow.' }, word = days === 30 ? 'month' : 'week';
    const per = psPeriod(days === 30);
    $('psCsWhen').textContent = `this ${word}`; $('psCsM').classList.toggle('on', days === 30); $('psCsW').classList.toggle('on', days === 7);
    $('psCsSince').textContent = `since ${per.label}`;
    const R = PR.rows, tk = days === 30 ? 'tm' : 'cw', ek = days === 30 ? 'em' : 'ce', improved = R.filter((r) => r[tk] > 0 || r[ek] > 0);
    const fixedKeys = new Set((d.orbitFixedCustomers || []).map((n) => custKey(n))), viaOrbit = improved.filter((r) => fixedKeys.has(custKey(r.name))).length;
    // Compared with the same point last month / week (e.g. 1–8 Nov against 1–8 Dec)
    const vs = (now, before, goodUp) => { if (now == null || before == null) return ''; const c = now - before; return c ? `<em class="${(c > 0) === goodUp ? 'up' : 'down'}">${c > 0 ? '▲' : '▼'} ${Math.abs(c)} on this point last ${word}</em>` : `<em>same as this point last ${word}</em>`; };
    const err = (t) => `<div class="ps-cs-err">${esc(t)}</div>`;
    const raised = d.raisedByDay || [], closed = d.closedByDay || [], mx = Math.max(1, ...raised, ...closed);
    const pct = d.orbitRaised ? Math.round(100 * (d.orbitFixed || 0) / d.orbitRaised) : 0;
    el.innerHTML = `<div class="ps-cs-grp ps-glass"><h4>All cases</h4>${d.error ? err(d.error) : `
        <div class="ps-cs-kpis"><div class="ps-cs-k"><span>New cases raised</span><b data-ps-count="${d.raised ?? 0}">0</b>${vs(d.raised, d.prevRaised, false)}</div>
          <div class="ps-cs-k"><span>Fixed (resolved)</span><b class="good" data-ps-count="${d.closed ?? 0}">0</b>${vs(d.closed, d.prevClosed, true)}</div></div>
        ${d.raised != null && d.closed != null ? `<div class="ps-cs-net ${d.closed >= d.raised ? 'up' : 'down'}">${d.closed > d.raised ? `Queue down by ${d.closed - d.raised}: closing faster than they come in` : d.closed === d.raised ? 'Closing as fast as they come in' : `Queue up by ${d.raised - d.closed}`}</div>` : ''}
        <div class="ps-cs-chart">${raised.map((v, i) => `<span><i class="r" data-h="${100 * v / mx}" style="--i:${i}"></i><i class="c" data-h="${100 * (closed[i] || 0) / mx}" style="--i:${i}"></i></span>`).join('')}</div>
        <div class="ps-cs-leg"><span><i class="r"></i>Raised</span><span><i class="c"></i>Fixed</span><span>per day</span></div>`}</div>
      <div class="ps-cs-grp ps-glass orbit"><h4><span class="ps-logo-i"></span>Found by ORBIT</h4>${d.error ? err('Needs ServiceNow connected.') : `
        <div class="ps-cs-kpis"><div class="ps-cs-k"><span>Cases raised from ORBIT</span><b class="pink" data-ps-count="${d.orbitRaised ?? 0}">0</b><em>${d.raised ? `${Math.round(100 * (d.orbitRaised || 0) / d.raised)}% of all new cases` : ''}</em></div>
          <div class="ps-cs-k"><span>Cases fixed from ORBIT</span><b class="good" data-ps-count="${d.orbitFixed ?? 0}">0</b><em>${(d.orbitRaised || 0) - (d.orbitFixed || 0)} still open</em></div></div>
        <div class="ps-cs-ring"><svg viewBox="0 0 120 120"><circle cx="60" cy="60" r="50" class="bg"/><circle cx="60" cy="60" r="50" class="fg" style="--p:${pct}"/></svg><div><b data-ps-count="${pct}" data-suf="%">0</b><span>of ORBIT's cases fixed</span></div></div>`}</div>
      <div class="ps-cs-grp ps-glass hero"><h4>Customers improved</h4><b class="big good" data-ps-count="${improved.length}">0</b><span class="lead">customers' scores went up</span>
        <div class="ps-cs-split"><div><b data-ps-count="${viaOrbit}">0</b><span>had an ORBIT case fixed first</span></div><div><b data-ps-count="${improved.length - viaOrbit}">0</b><span>improved another way</span></div></div>
        <p class="ps-cs-note">Improved = Technical health or Engagement higher than before ${esc(per.label)} · fixed = resolved, never cancelled</p></div>`;
    requestAnimationFrame(() => requestAnimationFrame(() => { el.querySelectorAll('[data-h]').forEach((b) => { b.style.height = b.dataset.h + '%'; }); el.querySelector('.ps-cs-ring .fg')?.classList.add('go'); }));
    psCount(el);
  }

  // 5. One fix, many customers
  function psFixHtml() {
    const camps = typeof campaignRows === 'function' ? campaignRows().filter((x) => x.rows.length).sort((a, b) => (a.g.level === 'red' ? 0 : 1) - (b.g.level === 'red' ? 0 : 1) || b.rows.length - a.rows.length).slice(0, 6) : [];
    const mx = Math.max(1, ...camps.map((x) => x.rows.length)), who = new Set(camps.flatMap((x) => x.rows.map((y) => custKey(y.c.name)))).size;
    const col = (l) => (l === 'red' ? 'var(--nl-r)' : l === 'amber' ? 'var(--nl-a)' : 'var(--nl-b)');
    return `<div class="ps-slide"><div class="ps-kicker ps-rise">One fix, many customers</div>
      <h2 class="ps-rise" style="--i:1">${camps.length ? `<span data-ps-count="${camps.length}">0</span> pieces of work would help <span class="good" data-ps-count="${who}">0</span> customers` : 'Nothing recurring right now'}</h2>
      <p class="ps-sub ps-rise" style="--i:2">The problems that come up most: each is one campaign for everyone who has it</p>
      <div class="ps-fixes">${camps.map((x, i) => `<div class="ps-fix ps-glass ps-rise" style="--i:${3 + i}"><span class="ft"><i style="background:${col(x.g.level)};box-shadow:0 0 10px ${col(x.g.level)}"></i>${esc(x.g.title)}</span>
        <span class="tr"><b data-w="${100 * x.rows.length / mx}" style="background:linear-gradient(90deg, ${col(x.g.level)}, color-mix(in srgb, ${col(x.g.level)} 50%, #fff))"></b></span><span class="ct" data-ps-count="${x.rows.length}">0</span><span class="how">${esc(x.g.how || '')}</span></div>`).join('')}</div></div>`;
  }

  // 6. Renewals in the next 90 days, on a timeline
  function psRenHtml() {
    const rr = typeof riskRows === 'function' ? riskRows().slice(0, 8) : [], n = (l) => rr.filter((x) => x.level === l).length;
    PR.ren = rr.slice().sort((a, b) => daysLeft(a.r.ends) - daysLeft(b.r.ends));
    return `<div class="ps-slide"><div class="ps-kicker ps-rise">Coming up</div><h2 class="ps-rise" style="--i:1">Renewing in the next 90 days</h2>
      <p class="ps-sub ps-rise" style="--i:2">${rr.length ? `<b class="bad">${n('high')} high risk</b> · ${n('medium')} some risk · ${n('low')} low risk · ranked by technical health, engagement, sign-ins and licence use` : 'No renewals recorded in the next 90 days.'}</p>
      <div class="ps-tl" id="psTl"><div class="axis"></div>${[0, 30, 60, 90].map((d) => `<span class="mk" style="left:${d / 90 * 100}%">${d ? d + ' days' : 'Today'}</span>`).join('')}</div></div>`;
  }
  function psRenDraw() {
    const tl = $('psTl'); if (!tl) return;
    tl.querySelectorAll('.ps-ren').forEach((e) => e.remove());
    const W = tl.clientWidth, col = { high: 'var(--nl-r)', medium: 'var(--nl-a)', low: 'var(--nl-g)' }, txt = { high: 'High risk', medium: 'Some risk', low: 'Low risk' };
    const lanes = [['above', 30], ['below', 46], ['above', 160], ['below', 176]], last = lanes.map(() => -1e9);
    PR.ren.forEach((x, i) => {
      const dl = daysLeft(x.r.ends), px = Math.min(W - 110, Math.max(110, (Math.max(0, dl) / 90) * W));
      let li = lanes.findIndex((_, j) => px - last[j] > 226); if (li < 0) li = last.indexOf(Math.min(...last)); last[li] = px;
      const [side, gap] = lanes[li], el = document.createElement('div');
      el.className = `ps-ren ps-glass ${side}`; el.style.cssText = `left:${px}px;${side === 'above' ? 'bottom' : 'top'}:calc(50% + ${gap}px);--c:${col[x.level]};--gap:${gap}px`;
      el.innerHTML = `<span class="pin"></span><b>${esc(dispName(x.c.name))}</b><span class="d">${dl}<small>days</small></span><div class="why">${esc(x.why.slice(0, 2).join(' · ') || 'Looks healthy')}</div><span class="rk">${txt[x.level]}</span>`;
      tl.appendChild(el); setTimeout(() => el.classList.add('show'), 600 + i * 140);
    });
  }

  function presentSlides() {
    PR.rows = psRows();
    return [
      { t: 'Today', steps: 1, html: psCoverHtml },
      { t: 'Health map', steps: PR.rows.length ? 3 : 1, html: psMapHtml, draw: psMapDraw },
      { t: 'Most improved', steps: 2, html: psImpHtml, draw: psImpDraw },
      { t: 'ServiceNow cases', steps: 2, html: psCasesHtml, draw: psCasesDraw },
      { t: 'One fix', steps: 1, html: psFixHtml },
      { t: 'Renewals', steps: 1, html: psRenHtml, draw: psRenDraw }];
  }
  function drawPresent() {
    $('prSlide').innerHTML = PR.slides.map((s, i) => s.html().replace('<div class="ps-slide', `<div data-n="${i}" class="ps-slide`)).join('');
    psShow();
  }
  function psShow() {
    $('prSlide').querySelectorAll('.ps-slide').forEach((el, i) => { el.classList.toggle('on', i === PR.i); el.classList.toggle('past', i < PR.i); });
    $('prDots').innerHTML = PR.slides.map((x, i) => `<button type="button" class="${i === PR.i ? 'on' : i < PR.i ? 'done' : ''}" data-pr="${i}">${i + 1} · ${esc(x.t)}</button>`).join('');
    $('prAnon').classList.toggle('on', HM.anon); $('prAnon').textContent = HM.anon ? 'Names hidden' : 'Hide names';
    const cur = $('prSlide').querySelector(`.ps-slide[data-n="${PR.i}"]`), s = PR.slides[PR.i];
    clearTimeout(PR.timer);
    PR.timer = setTimeout(() => { if (!cur) return; cur.querySelectorAll('[data-w]').forEach((b) => { b.style.width = b.dataset.w + '%'; }); psCount(cur); s.draw?.(PR.step); }, 350);
  }
  function prGo(d) {
    const s = PR.slides[PR.i]; if (!s) return;
    if (d > 0 && PR.step < s.steps - 1) { PR.step++; s.draw?.(PR.step); return; }
    if (d < 0 && PR.step > 0) { PR.step--; s.draw?.(PR.step); return; }
    const n = PR.i + d; if (n < 0 || n >= PR.slides.length) return;
    $('prSlide').querySelectorAll('[data-w]').forEach((b) => { b.style.width = 0; });
    const mb = $('psMap'); if (mb) mb.innerHTML = '';
    PR.i = n; PR.step = d < 0 ? PR.slides[n].steps - 1 : 0; psShow();
  }
  function prJump(n) { const mb = $('psMap'); if (mb) mb.innerHTML = ''; PR.i = n; PR.step = 0; psShow(); }
  // The space behind the slides: twinkling stars (only while Present is open)
  let psStarsOn = false;
  function psStars() {
    const cv = $('prStars'); if (!cv || psStarsOn) return; psStarsOn = true;
    const cx = cv.getContext('2d'), dpr = devicePixelRatio || 1;
    cv.width = innerWidth * dpr; cv.height = innerHeight * dpr;
    const st = Array.from({ length: 170 }, () => ({ x: Math.random() * cv.width, y: Math.random() * cv.height, r: Math.random() * 1.3 * dpr, p: Math.random() * 6.28, v: .1 + Math.random() * .25 }));
    const tick = (t) => { if ($('present').hidden) { psStarsOn = false; return; }
      cx.clearRect(0, 0, cv.width, cv.height); cx.fillStyle = '#fff';
      st.forEach((s) => { s.x -= s.v; if (s.x < 0) s.x = cv.width; cx.globalAlpha = .25 + .55 * (.5 + .5 * Math.sin(t / 900 + s.p)); cx.beginPath(); cx.arc(s.x, s.y, s.r, 0, 6.28); cx.fill(); });
      requestAnimationFrame(tick); };
    requestAnimationFrame(tick);
  }
  async function startPresent() {
    const cs = (n) => api(`/api/case-stats?days=${n}`).catch((e) => ({ error: e.message || 'Couldn\'t read ServiceNow.' }));
    const [, , c7, c30] = await Promise.all([loadTech(), ENG.data ? null : loadEngagement(), cs(7), cs(30)]);
    PR.cases = { 7: c7, 30: c30 };
    PR.slides = presentSlides(); PR.i = 0; PR.step = 0;
    $('present').hidden = false; document.body.classList.add('pr-open'); spaceBg.update();
    try { await document.documentElement.requestFullscreen?.(); } catch { }
    drawPresent(); psStars();
  }
  function stopPresent() { clearTimeout(PR.timer); $('present').hidden = true; document.body.classList.remove('pr-open'); spaceBg.update(); if (document.fullscreenElement) document.exitFullscreen?.().catch(() => { }); if (!$('mapPage').hidden) drawMapPage(); }
  const psAnon = () => { HM.anon = !HM.anon; const i = PR.i, st = PR.step; PR.slides = presentSlides(); PR.i = i; PR.step = st; drawPresent(); };
  $('prPrev').addEventListener('click', () => prGo(-1));
  $('prNext').addEventListener('click', () => prGo(1));
  $('prExit').addEventListener('click', stopPresent);
  $('prAnon').addEventListener('click', psAnon);
  $('prDots').addEventListener('click', (e) => { const b = e.target.closest('[data-pr]'); if (b) prJump(Number(b.dataset.pr)); });
  window.addEventListener('resize', () => { if ($('present').hidden) return; const mb = $('psMap'); if (mb && PR.i === 1) { mb.innerHTML = ''; psMapDraw(PR.step); } if (PR.i === 5) psRenDraw(); });
  document.addEventListener('keydown', (e) => {
    if ($('present').hidden) return;
    if (['ArrowRight', 'PageDown', ' '].includes(e.key)) { e.preventDefault(); prGo(1); }
    else if (['ArrowLeft', 'PageUp'].includes(e.key)) { e.preventDefault(); prGo(-1); }
    else if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); stopPresent(); }
    else if (e.key.toLowerCase() === 'a') psAnon();
  }, true);
  document.addEventListener('fullscreenchange', () => { if (!document.fullscreenElement && !$('present').hidden) stopPresent(); });

  // ---- The one-page customer health summary (1 Dec 2026): both scores, where they sit on the map, the week's movement, inventory,
  // the top three actions, renewals, open cases and (Dedicated) the platform. A designed A4 PDF, made by ORBIT with Edge.
  function packGauge(score, label, sub) {
    const v = score == null ? 0 : Math.max(0, Math.min(100, score)), col = score == null ? '#8A84A0' : score >= 75 ? '#13795B' : score >= 50 ? '#D98200' : '#C62F45';
    const r = 58, cx = 70, cy = 70, a0 = Math.PI, a = Math.PI * (1 - v / 100);
    const p = (ang) => `${(cx + r * Math.cos(ang)).toFixed(1)},${(cy - r * Math.sin(ang)).toFixed(1)}`;
    return `<div class="g"><svg viewBox="0 0 140 84" width="150" height="90"><path d="M${p(a0)} A${r} ${r} 0 0 1 ${p(0)}" class="g-bg"/>${score == null ? '' : `<path d="M${p(a0)} A${r} ${r} 0 0 1 ${p(a)}" stroke="${col}" class="g-fg"/>`}
      <text x="70" y="66" text-anchor="middle" class="g-v" fill="${col}">${score ?? '–'}</text><text x="70" y="82" text-anchor="middle" class="g-of">out of 100</text></svg>
      <div class="g-l">${esc(label)}</div><div class="g-s">${sub}</div></div>`;
  }
  const packMv = (w, what) => (w ? `<span class="${w.change > 0 ? 'up' : w.change < 0 ? 'down' : 'flat'}">${w.change > 0 ? '▲ +' : w.change < 0 ? '▼ ' : '● '}${Math.abs(w.change)}</span> in ${w.days} days` : `No ${what} trend yet`);
  function packSpark(points) {
    const pts = (points || []).filter((p) => p.p != null); if (pts.length < 2) return '<p class="muted small">The chart fills in as ORBIT takes daily readings.</p>';
    const W = 330, H = 86, lo = Math.max(0, Math.floor((Math.min(...pts.map((p) => p.p)) - 5) / 10) * 10), x = (i) => 4 + i * (W - 8) / (pts.length - 1), y = (v) => 6 + (H - 22) * (1 - (v - lo) / (100 - lo));
    const line = pts.map((p, i) => `${x(i).toFixed(1)},${y(p.p).toFixed(1)}`).join(' '), last = pts[pts.length - 1];
    return `<svg viewBox="0 0 ${W} ${H}" class="sp"><defs><linearGradient id="spA" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#B8218E" stop-opacity=".25"/><stop offset="1" stop-color="#7A3FF1" stop-opacity="0"/></linearGradient></defs>
      <polygon points="${x(0)},${H - 16} ${line} ${x(pts.length - 1)},${H - 16}" fill="url(#spA)"/><polyline points="${line}" fill="none" stroke="#9B2BB0" stroke-width="2.2" stroke-linejoin="round"/>
      <circle cx="${x(pts.length - 1)}" cy="${y(last.p)}" r="3.5" fill="#C2188B"/><text x="4" y="${H - 3}" class="ax">${esc(dayText(pts[0].d))}</text><text x="${W - 4}" y="${H - 3}" text-anchor="end" class="ax">${esc(dayText(last.d))}</text></svg>`;
  }
  async function healthPack(key, btn) {
    const was = btn?.textContent; if (btn) { btn.disabled = true; btn.textContent = 'Making the summary…'; }
    try {
      await Promise.all([loadTech(), ENG.data ? null : loadEngagement()]);
      const all = hmRows(), r = all.find((x) => x.key === key); if (!r) { caseNote("Couldn't make the summary", 'ORBIT has no scores for this customer yet.'); return; }
      const name = r.name, isSpe = r.plat !== 'atlas';
      const [rep, det, cases] = await Promise.all([api(`/api/report?customer=${encodeURIComponent(key)}&period=month`).catch(() => null), api('/api/tech/detail?key=' + encodeURIComponent(key)).catch(() => null),
        snLiveNow() && (S.data?.version?.level || 0) >= 12 ? api('/api/customer-cases?name=' + encodeURIComponent(name)).catch(() => null) : null]);
      const h = rep?.health || {}, tk = rep?.tickets || {}, t = r.tech || {}, e = r.eng || {};
      const made = new Date().toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric' });
      // Top three actions: red technical problems first, then the engagement step worth the most, then amber problems
      const iss = (t.issues || []).slice().sort((a, b) => (a.level === 'red' ? 0 : 1) - (b.level === 'red' ? 0 : 1));
      // (an engagement step about devices reporting is the same job as the technical "devices not reporting" problem: shown once)
      const invIssue = iss.some((i) => /not reporting|inventor/i.test(i.text));
      const acts = [...iss.filter((i) => i.level === 'red').map((i) => ({ c: 'bad', t: i.text, d: i.do })), ...((e.next?.steps || []).filter((s) => !(invIssue && /reporting|inventor/i.test(s.text))).slice(0, 2).map((s) => ({ c: 'eng', t: s.text, d: `Worth +${s.points} engagement points` }))), ...iss.filter((i) => i.level !== 'red').map((i) => ({ c: 'warn', t: i.text, d: i.do }))].slice(0, 3);
      const ren = renewalsFor(name, r.tenant || null).filter((x) => daysLeft(x.ends) >= 0).slice(0, 3);
      const open = (cases?.cases || []).slice(0, 3), openN = cases?.cases ? cases.cases.length : tk.open;
      const nowPct = h.nowPct, line = reportLine(S.data?.snow);
      const others = all.filter((x) => x.q && x.key !== key).map((x) => Object.assign({}, x, { tw: null, ew: null }));
      const mapSvg = r.q ? hmChart([...others, Object.assign({}, r, { tw: null, ew: null })], { w: 360, h: 250, light: true, small: true, mark: key }) : '<p class="muted small">Placed on the map once both scores are in.</p>';
      // Dedicated: agents, organisations not reporting, certificate
      const ag = (det?.agents || []).filter((v) => v.version !== 'Unknown'), agN = ag.reduce((n, v) => n + v.count, 0), agCur = ag.reduce((n, v) => n + v.count * (v.credit || 0), 0);
      const orgs = (det?.orgs?.items || []).filter((o) => o.total >= 5).map((o) => Object.assign({}, o, { pct: Math.floor(100 * (o.total - o.stale) / o.total) })).sort((a, b) => a.pct - b.pct).slice(0, 4);
      const cd = det?.cert?.expires ? Math.floor((new Date(det.cert.expires) - Date.now()) / 864e5) : null;
      const plat = isSpe ? `<h2>Platform</h2><div class="plat">
          <div class="pc"><div class="pv">${agN ? Math.floor(100 * agCur / agN) + '%' : '–'}</div><div class="pl">On a current Snow agent${agN ? ` (${num(agN)} checked)` : ''}</div>${agN ? `<div class="stack">${ag.slice(0, 6).map((v) => `<i style="flex:${v.count};background:${v.credit >= 1 ? '#13795B' : v.credit > 0 ? '#D98200' : '#C62F45'}" title="${esc(v.version)}"></i>`).join('')}</div>` : ''}</div>
          <div class="pc wide"><div class="pl" style="margin:0 0 4px">Reporting by organisation (lowest first)</div>${orgs.length ? orgs.map((o) => `<div class="org"><span>${esc(orgLabel(o.name))}</span><i><b style="width:${o.pct}%;background:${o.pct >= line ? '#13795B' : '#C62F45'}"></b></i><em>${o.pct}%</em></div>`).join('') : '<p class="muted small" style="margin:0">Read with the daily check: not read yet.</p>'}</div>
          <div class="pc"><div class="pv ${cd != null && cd <= 30 ? 'bad-t' : ''}">${cd == null ? '–' : cd < 0 ? 'Expired' : cd}</div><div class="pl">${cd == null ? 'SSL certificate: not read yet' : cd < 0 ? 'SSL certificate expired' : 'Days left on the site\'s SSL certificate'}</div></div></div>` : '';
      const quadTxt = r.q ? `<b style="color:${r.q.col === '#f5cf4a' ? '#B26A00' : r.q.col}">${esc(r.q.t)}</b><span>${esc(r.q.s)}</span>` : '<b>Not placed yet</b><span>Needs both scores</span>';
      const css = `@page { size: A4; margin: 0; } * { box-sizing: border-box; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
        body { margin: 0; width: 210mm; height: 296mm; overflow: hidden; font: 9.6pt/1.4 "Segoe UI", Arial, sans-serif; color: #1E1832; background: #fff; }
        .hero { background: linear-gradient(120deg, #2A0E4A 0%, #7A1D7E 45%, #C2188B 82%, #F06BC8 100%); color: #fff; padding: 18px 28px 20px; position: relative; overflow: hidden; }
        .hero::after { content: ""; position: absolute; right: -50px; top: -80px; width: 240px; height: 240px; border-radius: 50%; border: 2px solid rgba(255,255,255,.18); }
        .hero::before { content: ""; position: absolute; right: 60px; bottom: -130px; width: 280px; height: 280px; border-radius: 50%; background: radial-gradient(circle, rgba(255,255,255,.15), transparent 70%); }
        .brand { display: flex; align-items: center; gap: 8px; font-weight: 700; letter-spacing: .3em; font-size: 9pt; } .brand svg { width: 34px; height: 34px; }
        .kicker { margin: 10px 0 0; font-size: 8.5pt; text-transform: uppercase; letter-spacing: .14em; opacity: .85; } h1 { margin: 2px 0 6px; font-size: 22pt; line-height: 1.1; }
        .chip { display: inline-block; background: rgba(255,255,255,.16); border: 1px solid rgba(255,255,255,.3); border-radius: 999px; padding: 2px 10px; font-size: 8pt; margin: 0 4px 0 0; }
        main { padding: 14px 28px 0; } h2 { font-size: 9pt; text-transform: uppercase; letter-spacing: .1em; color: #7A1D7E; margin: 12px 0 7px; display: flex; align-items: center; gap: 7px; }
        h2::before { content: ""; width: 4px; height: 12px; border-radius: 2px; background: linear-gradient(#F06BC8, #7A3FF1); }
        .top { display: grid; grid-template-columns: 1fr 1fr 1.35fr; gap: 10px; }
        .card { border: 1px solid #E8E3F1; border-radius: 14px; padding: 10px 12px; background: linear-gradient(180deg, #FFFFFF, #FAF8FD); }
        .g { text-align: center; } .g-bg { fill: none; stroke: #EEE9F5; stroke-width: 13; stroke-linecap: round; } .g-fg { fill: none; stroke-width: 13; stroke-linecap: round; }
        .g-v { font-size: 30px; font-weight: 800; } .g-of { font-size: 8px; fill: #8A84A0; } .g-l { font-weight: 700; font-size: 10.5pt; margin-top: 2px; } .g-s { font-size: 8.3pt; color: #6B6680; }
        .up { color: #13795B; font-weight: 700; } .down { color: #C62F45; font-weight: 700; } .flat { color: #8A84A0; font-weight: 700; }
        .map { display: flex; flex-direction: column; } .map svg { width: 100%; height: auto; } .quad { display: flex; gap: 8px; align-items: baseline; font-size: 8.5pt; margin-top: 2px; } .quad b { font-size: 10.5pt; } .quad span { color: #6B6680; }
        .hm-svg .hm-q { font-size: 11px; font-weight: 800; letter-spacing: .04em; text-transform: uppercase; } .hm-svg .hm-tick, .hm-svg .hm-axis { font-size: 9.5px; } .hm-svg .hm-axis { font-weight: 600; }
        .hm-svg .hm-grid { stroke: #EEEAF4; } .hm-svg .hm-line { stroke: #C9C3D6; stroke-dasharray: 4 4; } .hm-svg .hm-dot { transform: translate(var(--fx), var(--fy)); } .hm-svg .halo { opacity: .14; } .hm-svg .hm-dot.faded .core { opacity: .55; } .hm-svg .hm-dot.faded .halo { opacity: 0; }
        .inv { display: grid; grid-template-columns: 1.25fr 1fr; gap: 10px; } .kv { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; }
        .k { border: 1px solid #E8E3F1; border-radius: 12px; padding: 7px 10px; } .k b { display: block; font-size: 15pt; line-height: 1.15; } .k span { font-size: 8pt; color: #6B6680; }
        .sp { width: 100%; height: auto; display: block; } .sp .ax { font-size: 8px; fill: #8A84A0; }
        .two { display: grid; grid-template-columns: 1.3fr 1fr; gap: 10px; }
        .act { display: flex; gap: 9px; padding: 7px 0; border-bottom: 1px solid #EFEBF5; } .act:last-child { border-bottom: 0; }
        .act .n { flex: none; width: 22px; height: 22px; border-radius: 50%; display: grid; place-items: center; color: #fff; font-weight: 800; font-size: 9pt; }
        .act.bad .n { background: #C62F45; } .act.warn .n { background: #D98200; } .act.eng .n { background: linear-gradient(135deg, #7A3FF1, #C2188B); }
        .act b { display: block; } .act span { color: #6B6680; font-size: 8.5pt; }
        .ren { display: flex; justify-content: space-between; align-items: center; gap: 8px; padding: 5px 0; border-bottom: 1px solid #EFEBF5; } .ren:last-child { border-bottom: 0; }
        .ren .d { flex: none; text-align: center; min-width: 46px; border-radius: 10px; padding: 3px 6px; font-weight: 800; font-size: 11pt; line-height: 1.05; } .ren .d small { display: block; font-size: 7pt; font-weight: 600; }
        .d.now { background: #FDE3E8; color: #A6253A; } .d.soon { background: #FFF0D9; color: #8F5600; } .d.later { background: #E3F6EE; color: #0E6B4F; }
        .ren .w { flex: 1; min-width: 0; } .ren .w b { display: block; font-size: 9pt; } .ren .w span { color: #6B6680; font-size: 8pt; }
        .case { display: flex; gap: 8px; padding: 4px 0; font-size: 8.5pt; border-bottom: 1px solid #EFEBF5; } .case:last-child { border-bottom: 0; } .case b { flex: none; color: #5B3BA8; }
        .case span { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; } .pill { flex: none; margin-left: auto; padding: 0 7px; border-radius: 999px; font-size: 7.5pt; font-weight: 700; background: #F0EEF5; color: #6B6680; } .pill.hi { background: #FDE3E8; color: #A6253A; }
        .plat { display: grid; grid-template-columns: 1fr 1.6fr 1fr; gap: 10px; } .pc { border: 1px solid #E8E3F1; border-radius: 12px; padding: 8px 11px; }
        .pv { font-size: 17pt; font-weight: 800; line-height: 1.1; } .pl { font-size: 8pt; color: #6B6680; } .bad-t { color: #C62F45; }
        .stack { display: flex; height: 7px; border-radius: 4px; overflow: hidden; margin-top: 6px; gap: 1px; } .stack i { display: block; }
        .org { display: grid; grid-template-columns: 1fr 70px 32px; gap: 7px; align-items: center; font-size: 8.3pt; padding: 1px 0; } .org span { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .org i { display: block; height: 6px; border-radius: 3px; background: #EEE9F5; overflow: hidden; } .org i b { display: block; height: 100%; } .org em { font-style: normal; text-align: right; font-weight: 700; }
        .muted { color: #6B6680; } .small { font-size: 8pt; }
        footer { position: absolute; left: 28px; right: 28px; bottom: 9mm; padding-top: 7px; display: flex; justify-content: space-between; font-size: 7.5pt; color: #8A84A0; border-top: 3px solid; border-image: linear-gradient(90deg, #7A3FF1, #C2188B, #F06BC8) 1; }`;
      const html = `<!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src data:"><title>${esc(name)} – health summary</title><style>${css}</style></head><body>
        <header class="hero"><div class="brand">${PDF_LOGO}ORBIT</div><div class="kicker">Customer health summary</div><h1>${esc(name)}</h1>
          <span class="chip">${esc(PLAT_TXT[r.plat])}${isSpe ? ' · Snow License Manager' : ''}</span>${r.where ? `<span class="chip">${esc(r.where)}</span>` : ''}${r.devices != null ? `<span class="chip">${num(r.devices)} devices</span>` : ''}<span class="chip">${esc(made)}</span></header>
        <main>
          <div class="top">
            <div class="card">${packGauge(r.t, 'Technical health', packMv(t.week, 'weekly'))}</div>
            <div class="card">${packGauge(r.e, 'Engagement', e.week ? packMv(e.week, 'weekly') : e.trend != null ? `<span class="${e.trend > 0 ? 'up' : e.trend < 0 ? 'down' : 'flat'}">${e.trend > 0 ? '▲ +' : e.trend < 0 ? '▼ ' : '● '}${Math.abs(e.trend)}</span> in a month` : 'No trend yet')}</div>
            <div class="card map">${mapSvg}<div class="quad">${quadTxt}</div></div>
          </div>
          <h2>Inventory, last 30 days</h2>
          <div class="inv"><div class="card">${packSpark(h.points)}</div>
            <div class="kv"><div class="k"><b class="${nowPct == null ? '' : nowPct >= 90 ? 'up' : nowPct >= line ? '' : 'down'}">${pctText(nowPct)}</b><span>Devices reporting now (line ${line}%)</span></div>
              <div class="k"><b>${typeof h.stale === 'number' ? num(h.stale) : '–'}</b><span>Not reporting for ${num(rep?.staleDays || 7)}+ days</span></div>
              <div class="k"><b>${pctText(h.avgPct)}</b><span>Average over the month</span></div>
              <div class="k"><b>${openN == null ? '–' : num(openN)}</b><span>Open SAM cases</span></div></div></div>
          <div class="two">
            <div><h2>Top three actions</h2><div class="card">${acts.length ? acts.map((a, i) => `<div class="act ${a.c}"><span class="n">${i + 1}</span><div><b>${esc(a.t)}</b><span>${esc(a.d || '')}</span></div></div>`).join('') : '<div class="act"><span class="n" style="background:#13795B">✓</span><div><b>Nothing to fix</b><span>Everything ORBIT can see is working.</span></div></div>'}</div></div>
            <div><h2>Renewals</h2><div class="card">${ren.length ? ren.map((x) => { const n = daysLeft(x.ends); return `<div class="ren"><span class="d ${n <= 30 ? 'now' : n <= 90 ? 'soon' : 'later'}">${n}<small>days</small></span><span class="w"><b>${esc(x.name)}</b><span>${esc(ymdText(x.ends))}${x.detail ? ' · ' + esc(x.detail) : ''}</span></span></div>`; }).join('') : '<p class="muted small" style="margin:2px 0">No renewal dates recorded. Add them in Contacts and notes.</p>'}</div>
              ${open.length ? `<h2>Open cases</h2><div class="card">${open.map((c) => `<div class="case"><b>${esc(c.number)}</b><span>${esc(c.title)}</span><em class="pill${/[12]/.test(String(c.priority).slice(0, 2)) ? ' hi' : ''}">${esc(String(c.priority || '').replace(/\s*-.*$/, ''))}</em></div>`).join('')}</div>` : ''}</div>
          </div>
          ${plat}
        </main>
        <footer><span>ORBIT · ${esc(name)} · health summary</span><span>Technical health and engagement are ORBIT's own scores (75+ green, 50–74 amber). Counts only.</span></footer></body></html>`;
      const res = await api('/api/report/pdf', 'POST', { html, name: `health-summary-${fileSafe(name)}-${new Date().toISOString().slice(0, 10)}` });
      if (res?.error) caseNote("Couldn't make the summary", res.error === 'Not found' ? 'Quit ORBIT from the tray and reopen it to use this.' : res.error);
      else caseNote('Health summary saved', `${res.file} is in your Downloads folder and has opened.`);
      return html;
    } catch (err) { caseNote("Couldn't make the summary", /not found/i.test(err.message) ? 'Quit ORBIT from the tray and reopen it to use this.' : err.message); }
    finally { if (btn) { btn.disabled = false; btn.textContent = was; } }
  }
  document.addEventListener('click', (e) => { const b = e.target.closest('[data-pack]'); if (b) { e.preventDefault(); e.stopPropagation(); healthPack(b.dataset.pack, b); } }, true);
  S.healthPack = healthPack;

  // ---- Technical health pack (Rob, 9 Dec 2026): a 5-page PDF for the customer, from the Health map's card and the customer page.
  // Usually made by the Customer Journey and Intel teams. ORBIT's space look: a dark cover with the score as a planet and its parts
  // as satellites, then the score, devices and agents, Extenders and connectors (Dedicated: data processing and organisations) and
  // 3 months of SAM Technical cases. Customer-facing: says what's wrong, never how to fix it. ORBIT's own logo throughout.
  // The PDF can't run scripts, so the stars are drawn here, from a fixed seed (every pack looks the same).
  const TP_BAND = (s) => (s == null ? 'n' : s >= 75 ? 'g' : s >= 50 ? 'a' : 'r');
  const TP_COL = { r: '#d6345a', a: '#c98a10', g: '#13a06a', n: '#8A84A0' }, TP_GLOW = { r: '#ff6b8a', a: '#f5b94a', g: '#3ddc97', n: '#b9b2cc' };
  const TP_WORD = { r: 'RED', a: 'AMBER', g: 'GREEN', n: 'NO SCORE' };
  const TP_PLANET = { r: ['#ff9db0', '#d6345a', '#5a0c20'], a: ['#ffd27a', '#e0a020', '#7a3d06'], g: ['#9cf0c8', '#13a06a', '#05402a'], n: ['#d9d3e6', '#8A84A0', '#3a3550'] };
  const TP_PART = { inventory: 'Inventory & devices', data: 'Data processing', agents: 'Agent versions', connectors: 'Extenders & connectors' };
  function tpStars(n, w, h, seed) {
    let s = seed; const rnd = () => (s = (s * 16807) % 2147483647) / 2147483647; let out = '';
    for (let i = 0; i < n; i++) { const r = rnd() < 0.9 ? 0.5 + rnd() * 0.8 : 1.3 + rnd(); out += `<circle cx="${(rnd() * w).toFixed(1)}" cy="${(rnd() * h).toFixed(1)}" r="${r.toFixed(2)}" fill="#fff" opacity="${(0.25 + rnd() * 0.6).toFixed(2)}"/>`; }
    return `<svg class="stars" viewBox="0 0 ${w} ${h}" preserveAspectRatio="none">${out}</svg>`;
  }
  const tpAgo = (s) => { const t = s ? new Date(s) : null; if (!t || isNaN(t)) return 'never'; const m = (Date.now() - t) / 6e4; return m < 60 ? `${Math.max(1, Math.round(m))} minute${Math.round(m) === 1 ? '' : 's'} ago` : m < 2880 ? `${Math.round(m / 60)} hour${Math.round(m / 60) === 1 ? '' : 's'} ago` : `${Math.round(m / 1440)} days ago`; };
  const TP_MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
  const tpDate = (s) => { const t = s ? new Date(String(s).length === 10 ? s + 'T12:00:00' : s) : null; return !t || isNaN(t) ? '' : `${t.getDate()} ${TP_MON[t.getMonth()]} ${t.getFullYear()}`; };
  const tpWhen = (s) => { const t = s ? new Date(s) : null; if (!t || isNaN(t)) return '–'; const d = new Date(); const same = t.toDateString() === d.toDateString(); const y = new Date(d - 864e5).toDateString() === t.toDateString();
    return `${same ? 'Today' : y ? 'Yesterday' : tpDate(t)} ${t.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`; };
  const TP_CSS = `@page { size: A4; margin: 0; } * { box-sizing: border-box; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
    body { margin: 0; font: 12px/1.45 "Segoe UI", Arial, sans-serif; color: #1f1430; background: #fff; }
    .paper { position: relative; width: 210mm; height: 297mm; overflow: hidden; background: #fff; display: flex; flex-direction: column; page-break-after: always; break-after: page; }
    .paper:last-child { page-break-after: auto; break-after: auto; }
    .stars { position: absolute; inset: 0; width: 100%; height: 100%; }
    .logo { display: inline-flex; align-items: center; gap: 10px; font-weight: 800; letter-spacing: .2em; font-size: 13px; color: #fff; } .logo svg { width: 34px; height: 34px; overflow: visible; }
    .cover { color: #fff; background: radial-gradient(520px 420px at 82% 8%, rgba(240,107,200,.38), transparent 70%), radial-gradient(560px 480px at 6% 62%, rgba(110,63,216,.45), transparent 70%), radial-gradient(420px 360px at 92% 92%, rgba(163,40,127,.40), transparent 70%), #07040f; }
    .cv-top { position: relative; padding: 34px 48px 0; display: flex; align-items: center; } .cv-top > span:last-child { margin-left: auto; font-size: 11.5px; font-weight: 600; opacity: .8; }
    .cv-title { position: relative; padding: 36px 48px 0; } .kick { font-size: 11px; letter-spacing: .32em; text-transform: uppercase; color: #f7a8dc; font-weight: 700; }
    .cv-title h1 { margin: 8px 0 12px; font-size: 44px; line-height: 1.05; }
    .chips span { display: inline-block; border: 1px solid rgba(255,255,255,.25); background: rgba(255,255,255,.06); border-radius: 99px; padding: 3px 12px; font-size: 11px; margin: 0 6px 6px 0; }
    .system { position: relative; height: 500px; } .system > svg { position: absolute; inset: 0; width: 100%; height: 100%; }
    .planet { position: absolute; left: 50%; top: 50%; transform: translate(-50%, -50%); text-align: center; text-shadow: 0 2px 12px rgba(40,10,0,.45); }
    .planet b { display: block; font-size: 84px; line-height: .9; font-weight: 800; letter-spacing: -.03em; } .planet small { display: block; font-size: 10px; letter-spacing: .24em; text-transform: uppercase; margin-top: 6px; font-weight: 700; }
    .planet em { display: inline-block; font-style: normal; margin-top: 8px; padding: 2px 12px; border-radius: 99px; background: rgba(20,5,0,.35); font-size: 10.5px; font-weight: 800; letter-spacing: .14em; text-shadow: none; }
    .sat { position: absolute; font-size: 10.5px; line-height: 1.25; } .sat b { display: block; font-size: 16px; } .sat b span { opacity: .65; font-size: 11px; font-weight: 500; }
    .cv-move { position: relative; display: flex; justify-content: center; gap: 12px; }
    .cv-move div { border: 1px solid rgba(255,255,255,.18); background: rgba(255,255,255,.06); border-radius: 14px; padding: 8px 18px; text-align: center; min-width: 96px; }
    .cv-move b { font-size: 20px; display: block; line-height: 1.1; } .cv-move small { font-size: 9.5px; letter-spacing: .14em; text-transform: uppercase; opacity: .75; }
    .cv-stats { position: relative; margin: auto 48px 0; display: grid; grid-template-columns: repeat(4, 1fr); gap: 12px; }
    .cv-stats div { border-radius: 16px; padding: 14px 16px; background: linear-gradient(160deg, rgba(255,255,255,.11), rgba(255,255,255,.03)); border: 1px solid rgba(255,255,255,.16); }
    .cv-stats b { font-size: 23px; display: block; line-height: 1.1; } .cv-stats small { font-size: 10.5px; opacity: .78; }
    .cv-foot { position: relative; padding: 20px 48px 28px; display: flex; font-size: 10.5px; opacity: .7; } .cv-foot span:last-child { margin-left: auto; }
    .band { position: relative; height: 104px; flex: none; color: #fff; padding: 22px 40px 0; display: flex; align-items: flex-start; overflow: hidden;
      background: radial-gradient(300px 160px at 88% 0%, rgba(240,107,200,.45), transparent 70%), radial-gradient(360px 200px at 12% 120%, rgba(110,63,216,.55), transparent 70%), #0c0618; }
    .band::after { content: ""; position: absolute; left: 0; right: 0; bottom: 0; height: 3px; background: linear-gradient(90deg, #F06BC8, #A06BFF, #6e3fd8); }
    .band .who { position: relative; } .band .who small { display: block; font-size: 10.5px; opacity: .75; margin-top: 6px; }
    .band .sec { position: relative; margin-left: auto; text-align: right; }
    .band .sec b { font-size: 40px; line-height: .9; font-weight: 800; color: #F06BC8; } .band .sec span { display: block; font-size: 15px; font-weight: 700; margin-top: 2px; }
    .band .arc { position: absolute; right: 250px; top: -36px; width: 170px; height: 170px; opacity: .22; color: #fff; overflow: visible; }
    .pg { padding: 18px 40px 0; flex: 1; }
    h2 { font-size: 15px; margin: 18px 0 10px; display: flex; align-items: center; gap: 10px; } .pg > h2:first-child { margin-top: 4px; }
    h2 .ic { width: 24px; height: 24px; flex: none; color: #2a1150; overflow: visible; } h2 small { margin-left: auto; font-weight: 500; color: #75688a; font-size: 11px; }
    .foot { flex: none; padding: 12px 40px 18px; display: flex; align-items: center; gap: 10px; font-size: 10px; color: #75688a; position: relative; }
    .foot::before { content: ""; position: absolute; left: 40px; right: 40px; top: 0; height: 1px; background: #e4dcee; }
    .foot .mini { display: inline-flex; align-items: center; gap: 6px; font-weight: 800; letter-spacing: .18em; color: #2a1150; } .foot .mini svg { width: 18px; height: 18px; color: #2a1150; overflow: visible; }
    .dots { margin-left: auto; display: flex; gap: 5px; align-items: center; } .dots i { width: 7px; height: 7px; border-radius: 50%; background: #e4dcee; } .dots i.on { width: 20px; border-radius: 99px; background: linear-gradient(90deg, #F06BC8, #A06BFF); } .dots span { margin-left: 6px; }
    .card { border: 1px solid #ece6f2; border-radius: 16px; padding: 14px 16px; background: #fff; position: relative; } .card.glow { box-shadow: 0 6px 24px rgba(110,63,216,.10); }
    .chip { display: inline-block; font-size: 9.5px; font-weight: 800; letter-spacing: .07em; padding: 2px 9px; border-radius: 99px; white-space: nowrap; }
    .chip.r { color: #d6345a; background: #fdebf0; } .chip.a { color: #a46f05; background: #fdf3de; } .chip.g { color: #0e8457; background: #e2f6ed; } .chip.n { color: #6B6680; background: #F0EEF5; }
    .jhead { display: flex; align-items: center; gap: 18px; } .jhead b { font-size: 34px; line-height: 1; font-weight: 800; display: block; }
    .jhead small { font-size: 9.5px; letter-spacing: .14em; text-transform: uppercase; color: #75688a; font-weight: 700; } .jhead .mid { flex: 1; }
    .jtrack { position: relative; height: 18px; border-radius: 99px; background: linear-gradient(90deg, #fdebf0 0 50%, #fdf3de 50% 75%, #e2f6ed 75%); }
    .jtrack .fill { position: absolute; left: 0; top: 0; bottom: 0; border-radius: 99px; background: linear-gradient(90deg, #6e3fd8, #e0479e); }
    .jtrack .gain { position: absolute; top: 4px; bottom: 4px; border-right: 2px solid #fff; background: repeating-linear-gradient(135deg, #13a06a 0 4px, #8fd9b9 4px 8px); }
    .jtrack .me { position: absolute; top: 50%; width: 26px; height: 26px; transform: translate(-50%, -50%); border-radius: 50%; background: #fff; border: 4px solid #e0479e; box-shadow: 0 0 0 5px rgba(224,71,158,.18); }
    .jticks { position: relative; height: 14px; font-size: 10px; color: #75688a; margin-top: 6px; } .jticks span { position: absolute; transform: translateX(-50%); }
    .held { margin-top: 10px; background: #f8f5fc; border-radius: 10px; padding: 6px 12px; font-size: 11px; color: #4a3d5c; }
    .trend svg { width: 100%; height: 150px; display: block; }
    .areas { display: grid; grid-template-columns: repeat(4, 1fr); gap: 10px; } .areas.n3 { grid-template-columns: repeat(3, 1fr); }
    .area { border-radius: 16px; padding: 12px 14px; background: #f8f5fc; border: 1px solid #ece6f2; } .area .rg { display: flex; align-items: center; gap: 10px; }
    .area svg { width: 46px; height: 46px; flex: none; transform: rotate(-90deg); } .area b { font-size: 18px; display: block; line-height: 1.1; } .area b span { font-size: 11px; color: #75688a; font-weight: 500; }
    .area small { color: #4a3d5c; font-size: 10.5px; display: block; margin-top: 6px; font-weight: 600; }
    .two { display: grid; grid-template-columns: 1fr 1fr; gap: 14px; }
    .li { display: flex; gap: 10px; padding: 8px 0; border-top: 1px dashed #ddd3e8; align-items: flex-start; } .card h3 + .li { border-top: 0; }
    .li .ico { width: 24px; height: 24px; border-radius: 50%; flex: none; display: flex; align-items: center; justify-content: center; font-size: 12px; font-weight: 800; color: #fff; }
    .ico.g { background: linear-gradient(135deg, #13a06a, #3ddc97); } .ico.r { background: linear-gradient(135deg, #d6345a, #ff6b8a); } .ico.a { background: linear-gradient(135deg, #c98a10, #f5b94a); }
    .li b { font-weight: 600; display: block; } .li small { color: #75688a; } .li .pts { margin-left: auto; font-weight: 800; color: #0e8457; white-space: nowrap; background: #e2f6ed; border-radius: 99px; padding: 1px 8px; font-size: 11px; }
    .card h3 { margin: 0 0 6px; font-size: 13px; display: flex; align-items: center; gap: 8px; }
    .stats { display: grid; grid-template-columns: repeat(4, 1fr); gap: 10px; }
    .st { border-radius: 14px; padding: 12px 14px 12px 18px; background: #f8f5fc; border: 1px solid #ece6f2; position: relative; overflow: hidden; }
    .st::before { content: ""; position: absolute; left: 0; top: 0; bottom: 0; width: 4px; background: var(--c, linear-gradient(#F06BC8, #6e3fd8)); }
    .st b { font-size: 21px; display: block; line-height: 1.15; } .st small { color: #75688a; font-size: 10.5px; }
    .stack { display: flex; height: 14px; border-radius: 99px; overflow: hidden; margin: 12px 0 7px; gap: 3px; } .stack i { display: block; }
    .key { display: flex; gap: 14px; flex-wrap: wrap; font-size: 11px; color: #4a3d5c; } .key i { display: inline-block; width: 9px; height: 9px; border-radius: 50%; margin-right: 5px; vertical-align: -1px; }
    table { width: 100%; border-collapse: separate; border-spacing: 0; font-size: 11.5px; }
    th { text-align: left; font-weight: 700; color: #75688a; font-size: 9.5px; letter-spacing: .08em; text-transform: uppercase; padding: 7px 10px; background: #f8f5fc; }
    th:first-child { border-radius: 10px 0 0 10px; } th:last-child { border-radius: 0 10px 10px 0; }
    td { padding: 6px 10px; border-bottom: 1px solid #ece6f2; vertical-align: middle; } td.n, th.n { text-align: right; }
    .barc { width: 130px; } .pb { height: 7px; border-radius: 99px; background: #f0eaf6; overflow: hidden; } .pb i { display: block; height: 100%; border-radius: 99px; }
    .note { color: #75688a; font-size: 10.5px; margin-top: 7px; } .empty { color: #75688a; font-size: 11.5px; margin: 4px 0; }
    .ext { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; } .ext .card { display: flex; gap: 14px; align-items: center; padding: 12px 14px; }
    .pulse { width: 40px; height: 40px; border-radius: 50%; flex: none; display: flex; align-items: center; justify-content: center; } .pulse i { width: 14px; height: 14px; border-radius: 50%; }
    .ext b { font-size: 13.5px; display: block; } .ext small { color: #75688a; display: block; } .ext .chip { margin-left: auto; }
    .closing { margin-top: 22px; border-radius: 18px; padding: 20px 22px; color: #fff; position: relative; overflow: hidden;
      background: radial-gradient(240px 160px at 90% 10%, rgba(240,107,200,.5), transparent 70%), radial-gradient(300px 200px at 0% 100%, rgba(110,63,216,.6), transparent 70%), #0c0618; }
    .closing h3 { position: relative; margin: 0 0 4px; font-size: 16px; } .closing p { position: relative; margin: 0; opacity: .85; font-size: 12px; max-width: 470px; }
    .closing .pl2 { position: absolute; right: 22px; top: 50%; transform: translateY(-50%); width: 96px; height: 96px; color: #fff; overflow: visible; }`;
  // ORBIT's own logo (the same drawing as the top bar's): front ring and satellite in currentColor (white on dark, deep purple on white)
  const TP_DEFS = `<svg width="0" height="0" style="position:absolute"><defs>
    <linearGradient id="omO" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#F06BC8"/><stop offset=".5" stop-color="#B8218E"/><stop offset="1" stop-color="#7A3FF1"/></linearGradient>
    <linearGradient id="gPink" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#F06BC8"/><stop offset="1" stop-color="#A06BFF"/></linearGradient>
    <linearGradient id="gArea" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#e0479e" stop-opacity=".35"/><stop offset="1" stop-color="#6e3fd8" stop-opacity="0"/></linearGradient>
    <linearGradient id="gLine" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="#6e3fd8"/><stop offset="1" stop-color="#e0479e"/></linearGradient>
    <linearGradient id="gRaised" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#A06BFF"/><stop offset="1" stop-color="#5a1f7a"/></linearGradient>
    <linearGradient id="gClosed" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#3ddc97"/><stop offset="1" stop-color="#0e8457"/></linearGradient>
    <mask id="omCut" maskUnits="userSpaceOnUse" x="0" y="0" width="200" height="200"><rect width="200" height="200" fill="#fff"/><path d="M190 100A90 24 0 0 1 10 100" transform="rotate(-24 100 100)" fill="none" stroke="#000" stroke-width="13"/></mask>
    <symbol id="orbitLogo" viewBox="0 0 200 200" overflow="visible">
      <g transform="rotate(-24 100 100)"><path d="M10 100A90 24 0 0 1 190 100" fill="none" stroke="#F06BC8" stroke-width="2" opacity=".55"/></g>
      <circle cx="100" cy="100" r="54" fill="none" stroke="url(#omO)" stroke-width="23" mask="url(#omCut)"/>
      <g transform="rotate(-24 100 100)"><path d="M190 100A90 24 0 0 1 10 100" fill="none" stroke="currentColor" stroke-width="4.5" stroke-linecap="round"/>
        <circle cx="42.15" cy="118.38" r="14" fill="#F06BC8" opacity=".35"/><circle cx="42.15" cy="118.38" r="8" fill="currentColor"/></g></symbol></defs></svg>`;
  const tpLogo = (cls = '') => `<svg${cls ? ` class="${cls}"` : ''} viewBox="0 0 200 200"><use href="#orbitLogo"/></svg>`;
  function tpRing(got, max) {
    const f = got == null ? 0 : Math.max(0, Math.min(1, got / max)), c = got == null ? '#cfc8dc' : f >= 0.75 ? '#13a06a' : f >= 0.5 ? '#c98a10' : '#d6345a';
    return `<svg viewBox="0 0 46 46"><circle cx="23" cy="23" r="18" fill="none" stroke="#f0eaf6" stroke-width="6"/>${got == null ? '' : `<circle cx="23" cy="23" r="18" fill="none" stroke="${c}" stroke-width="6" stroke-linecap="round" stroke-dasharray="${(113.1 * f).toFixed(1)} 113.1"/>`}</svg>`;
  }
  function tpTrend(hist) {
    const pts = (hist || []).filter((p) => p && p.s != null); if (pts.length < 2) return '<p class="empty">The trend fills in as ORBIT takes daily readings.</p>';
    const y = (v) => (130 - 1.3 * Math.max(0, Math.min(100, v))).toFixed(1), x = (i) => (40 + i * 630 / (pts.length - 1)).toFixed(1);
    const line = pts.map((p, i) => `${x(i)},${y(p.s)}`).join(' '), mid = Math.floor((pts.length - 1) / 2), lab = (i, a) => `<text x="${x(i)}" y="146" text-anchor="${a}">${esc(tpDate(pts[i].d).replace(/ \d{4}$/, ''))}</text>`;
    return `<svg viewBox="0 0 680 150" preserveAspectRatio="none"><rect x="30" y="0" width="650" height="32.5" fill="#e2f6ed"/><rect x="30" y="32.5" width="650" height="32.5" fill="#fdf3de"/><rect x="30" y="65" width="650" height="65" fill="#fdebf0" opacity=".6"/>
      <g font-size="10" fill="#75688a" font-family="Segoe UI, Arial, sans-serif"><text x="4" y="36">75</text><text x="4" y="69">50</text><text x="4" y="128">0</text>${lab(0, 'start')}${pts.length > 2 ? lab(mid, 'middle') : ''}${lab(pts.length - 1, 'end')}</g>
      <polygon points="${x(0)},130 ${line} ${x(pts.length - 1)},130" fill="url(#gArea)"/><polyline points="${line}" fill="none" stroke="url(#gLine)" stroke-width="3.5" stroke-linejoin="round"/>
      <circle cx="${x(pts.length - 1)}" cy="${y(pts[pts.length - 1].s)}" r="6" fill="#fff" stroke="#e0479e" stroke-width="2.5"/></svg>`;
  }
  function tpReporting(points, line) {
    const pts = (points || []).filter((p) => p.p != null); if (pts.length < 2) return '<p class="empty">The chart fills in as ORBIT takes daily readings.</p>';
    const lo = Math.max(0, Math.floor((Math.min(line, ...pts.map((p) => p.p)) - 5) / 10) * 10), y = (v) => (8 + 102 * (1 - (v - lo) / (100 - lo))).toFixed(1), x = (i) => (40 + i * 630 / (pts.length - 1)).toFixed(1);
    const l = pts.map((p, i) => `${x(i)},${y(p.p)}`).join(' ');
    return `<svg viewBox="0 0 680 130" style="width:100%;height:130px;display:block"><g font-size="10" fill="#75688a" font-family="Segoe UI, Arial, sans-serif"><text x="4" y="12">100%</text><text x="4" y="114">${lo}%</text>
      <line x1="36" x2="680" y1="${y(line)}" y2="${y(line)}" stroke="#13a06a" stroke-dasharray="5 4"/><text x="676" y="${(+y(line) - 4).toFixed(1)}" text-anchor="end" fill="#0e8457">target ${line}%</text>
      <text x="${x(0)}" y="127">${esc(tpDate(pts[0].d).replace(/ \d{4}$/, ''))}</text><text x="${x(pts.length - 1)}" y="127" text-anchor="end">${esc(tpDate(pts[pts.length - 1].d).replace(/ \d{4}$/, ''))}</text></g>
      <polygon points="${x(0)},110 ${l} ${x(pts.length - 1)},110" fill="url(#gArea)"/><polyline points="${l}" fill="none" stroke="url(#gLine)" stroke-width="3" stroke-linejoin="round"/></svg>`;
  }
  // Does every page fit? Lays the document out off screen at A4 width (it has no scripts, so this is safe) and checks nothing
  // runs into a page's footer, or on the cover into the stat tiles
  async function tpFits(html) {
    const f = document.createElement('iframe'); f.setAttribute('sandbox', 'allow-same-origin'); f.setAttribute('aria-hidden', 'true');
    f.style.cssText = 'position:fixed;left:-4000px;top:0;width:820px;height:1200px;border:0;visibility:hidden';
    document.body.appendChild(f);
    try {
      await new Promise((res) => { f.onload = res; f.srcdoc = html; setTimeout(res, 3000); });
      const d = f.contentDocument; if (!d) return true;
      return [...d.querySelectorAll('.paper')].every((p) => {
        const pg = p.querySelector('.pg');
        if (!pg) { const mv = p.querySelector('.cv-move'), st = p.querySelector('.cv-stats'); return !mv || !st || mv.getBoundingClientRect().bottom <= st.getBoundingClientRect().top; }
        const kids = [...pg.children], last = kids[kids.length - 1], ft = p.querySelector('.foot');
        return !last || !ft || (last.getBoundingClientRect().bottom <= ft.getBoundingClientRect().top + 0.5 && ft.getBoundingClientRect().bottom <= p.getBoundingClientRect().bottom + 0.5);
      });
    } catch { return true; } finally { f.remove(); }
  }
  async function techPack(key, btn) {
    // btn: the button pressed, or 'html' to only build the document (for checking it)
    const was = btn?.innerHTML; if (btn && btn !== 'html') { btn.disabled = true; btn.textContent = 'Making the pack…'; }
    const fail = (m) => caseNote("Couldn't make the Technical health pack", /not found/i.test(m) ? 'Quit ORBIT from the tray and reopen it to use this.' : m);
    try {
      await loadTech();
      const r = hmRows().find((x) => x.key === key), t = r?.tech;
      if (!r || !t || t.score == null) { fail('ORBIT has no Technical health score for this customer yet.'); return; }
      const name = r.name, atlas = r.plat === 'atlas', parts = t.parts || [];
      const [rep, det, cm] = await Promise.all([api(`/api/report?customer=${encodeURIComponent(key)}&period=month`).catch(() => null), api('/api/tech/detail?key=' + encodeURIComponent(key)).catch(() => null),
        snLiveNow() ? api('/api/customer-cases/months?name=' + encodeURIComponent(name)).catch((e) => ({ error: e.message })) : Promise.resolve({ error: 'ServiceNow isn\'t connected.' })]);
      const h = rep?.health || {}, j = journeyFor(name, key).tech || { now: t.score, could: t.score, items: [] }, b = TP_BAND(t.score), line = reportLine(S.data?.snow);
      const madeLong = new Date().toLocaleDateString('en-GB', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }), made = new Date().toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric' });
      const platTxt = atlas ? 'Snow Atlas' : r.plat === 'hosted' ? 'Snow License Manager (hosted)' : 'Snow License Manager';
      const total = typeof h.total === 'number' ? h.total : r.devices, stale = typeof h.stale === 'number' ? h.stale : null, ent = entityFor(key, name, h.nowPct, h.avgPct);
      const hist = t.hist || [], first = hist.length > 1 ? hist[0] : null, since = first ? t.score - first.s : null;
      // The parts that count for this platform, in a fixed order (a part ORBIT can't read shows as "not read yet")
      const pOrder = ['inventory', 'agents', 'connectors', 'data'].map((k) => parts.find((p) => p.key === k)).filter(Boolean);
      const ag = (det?.agents || []).filter((v) => v.version !== 'Unknown'), agN = ag.reduce((n, v) => n + v.count, 0), agCur = ag.reduce((n, v) => n + v.count * (v.credit >= 1 ? 1 : 0), 0);
      const exts = (det?.extenders?.items || []).filter((x) => !x.disabled), cons = det?.connectors?.items || [];
      const conOk = cons.filter((c) => c.credit >= 1), conBad = cons.filter((c) => c.credit < 1);
      const pages = 5, foot = (n) => `<div class="foot"><span class="mini">${tpLogo()}ORBIT</span><span>Softcat SAM Technical</span><span class="dots">${Array.from({ length: pages }, (_, i) => `<i${i === n - 1 ? ' class="on"' : ''}></i>`).join('')}<span>${n} of ${pages}</span></span></div>`;
      const band = (n, title, seed) => `<div class="band">${tpStars(40, 794, 104, seed)}${tpLogo('arc')}<div class="who"><span class="logo">${tpLogo()}ORBIT</span><small>${esc(name)} · Technical health pack</small></div><div class="sec"><b>0${n}</b><span>${title}</span></div></div>`;
      const h2 = (txt, small) => `<h2>${tpLogo('ic')}${txt}${small ? `<small>${small}</small>` : ''}</h2>`;
      // Long lists are trimmed until every page fits (L = 0 full, 1 shorter, 2 shortest): checked below before the PDF is made
      const cut = (s, n) => { s = String(s || ''); return s.length > n ? s.slice(0, n - 1).replace(/\s+\S*$/, '') + '…' : s; };
      const build = (L) => {
      const CAP = { list: [5, 4, 3][L], ext: [6, 4, 2][L], bad: [8, 5, 3][L], ok: [14, 8, 4][L], ver: [6, 5, 4][L], orgs: [14, 10, 6][L], open: [8, 5, 3][L], txt: [140, 90, 60][L] };

      // ---------- 1 · Cover
      const pc = TP_PLANET[b], ringLen = (766.5 * Math.max(0, Math.min(100, t.score)) / 100).toFixed(1);
      const SAT = { inventory: [108, 292, 56, 316, 'left'], agents: [664, 150, 628, 90, 'left'], connectors: [214, 112, 150, 50, 'left'], data: [606, 368, 632, 388, 'left'] };
      const sats = pOrder.map((p) => { const s = SAT[p.key]; if (!s) return ['', '']; const f = p.got == null ? null : p.got / p.max, c = f == null ? TP_GLOW.n : f >= 0.75 ? TP_GLOW.g : f >= 0.5 ? TP_GLOW.a : TP_GLOW.r;
        return [`<circle cx="${s[0]}" cy="${s[1]}" r="9" fill="${c}"/><circle cx="${s[0]}" cy="${s[1]}" r="17" fill="none" stroke="${c}" stroke-opacity=".45"/>`,
          `<div class="sat" style="left:${s[2]}px;top:${s[3]}px"><b>${p.got == null ? '–' : Math.round(p.got)}<span> / ${p.max}</span></b>${esc(TP_PART[p.key] || p.name)}</div>`]; });
      const wk = t.week?.change;
      const cover = `<div class="paper cover">${tpStars(150, 794, 1123, 7)}
        <div class="cv-top"><span class="logo">${tpLogo()}ORBIT</span><span>Softcat · SAM Technical</span></div>
        <div class="cv-title"><div class="kick">Technical health pack</div><h1>${esc(name)}</h1>
          <div class="chips"><span>${esc(platTxt)}${atlas && r.where ? ' · ' + esc(r.where) : ''}</span>${total != null ? `<span>${num(total)} devices</span>` : ''}<span>Data as of ${esc(madeLong)}</span></div></div>
        <div class="system"><svg viewBox="0 0 794 500"><defs><radialGradient id="gPlanet" cx=".35" cy=".3" r=".8"><stop offset="0" stop-color="${pc[0]}"/><stop offset=".45" stop-color="${pc[1]}"/><stop offset="1" stop-color="${pc[2]}"/></radialGradient>
            <radialGradient id="gHalo" cx=".5" cy=".5" r=".5"><stop offset=".55" stop-color="${TP_GLOW[b]}" stop-opacity=".35"/><stop offset="1" stop-color="${TP_GLOW[b]}" stop-opacity="0"/></radialGradient></defs>
          <g fill="none"><ellipse cx="397" cy="250" rx="350" ry="118" stroke="#fff" stroke-opacity=".14" stroke-width="1.2" transform="rotate(-12 397 250)"/>
            <ellipse cx="397" cy="250" rx="262" ry="88" stroke="#F06BC8" stroke-opacity=".32" stroke-width="1.4" stroke-dasharray="2 6" transform="rotate(-12 397 250)"/><circle cx="397" cy="250" r="190" stroke="#A06BFF" stroke-opacity=".2"/></g>
          <circle cx="397" cy="250" r="160" fill="url(#gHalo)"/>
          <circle cx="397" cy="250" r="122" fill="none" stroke="#fff" stroke-opacity=".10" stroke-width="10"/>
          <circle cx="397" cy="250" r="122" fill="none" stroke="url(#gPink)" stroke-width="10" stroke-linecap="round" stroke-dasharray="${ringLen} 766.5" transform="rotate(-90 397 250)"/>
          <line x1="275" y1="250" x2="259" y2="250" stroke="#3ddc97" stroke-width="3" stroke-linecap="round"/><text x="236" y="254" fill="#9cf0c8" font-size="10" font-weight="700" text-anchor="middle" font-family="Segoe UI, Arial, sans-serif">75</text>
          <circle cx="397" cy="250" r="100" fill="url(#gPlanet)"/>${sats.map((s) => s[0]).join('')}</svg>
          <div class="planet"><b>${t.score}</b><small>Technical health</small><em>${TP_WORD[b]}</em></div>${sats.map((s) => s[1]).join('')}</div>
        <div class="cv-move"><div><b style="color:${TP_GLOW[b]}">${t.score}</b><small>Now</small></div>
          ${wk != null ? `<div><b style="color:${wk > 0 ? '#9cf0c8' : wk < 0 ? '#ff8aa2' : '#d9d3e6'}">${wk > 0 ? '▲ ' : wk < 0 ? '▼ ' : '● '}${Math.abs(wk)}</b><small>This week</small></div>` : ''}
          ${since != null && hist.length > 2 ? `<div><b style="color:${since > 0 ? '#9cf0c8' : since < 0 ? '#ff8aa2' : '#d9d3e6'}">${since > 0 ? '▲ ' : since < 0 ? '▼ ' : '● '}${Math.abs(since)}</b><small>Since ${esc(tpDate(first.d).replace(/ \d{4}$/, ''))}</small></div>` : ''}
          ${j.could > t.score ? `<div><b style="color:${TP_GLOW[TP_BAND(j.could)]}">${j.could}</b><small>Could be</small></div>` : ''}</div>
        <div class="cv-stats"><div><b>${total != null ? num(total) : '–'}</b><small>Devices in ${esc(platTxt)}</small></div>
          <div><b>${h.nowPct != null ? Math.floor(h.nowPct) + '%' : '–'}</b><small>Reporting in the last ${num(rep?.staleDays || 7)} days</small></div>
          ${atlas ? `<div><b>${cons.length ? `${conOk.length} of ${cons.length}` : '–'}</b><small>Connectors working</small></div>` : `<div><b>${det?.dujOk === true ? 'OK' : det?.dujOk === false ? 'Not OK' : '–'}</b><small>Data processing (DUJ)</small></div>`}
          <div><b>${cm && !cm.error ? num(cm.raised) : '–'}</b><small>SAM cases in the last 3 months</small></div></div>
        <div class="cv-foot"><span>Prepared by the Softcat SAM Technical team from ORBIT</span><span>${esc(made)}</span></div></div>`;

      // ---------- 2 · Your score
      let at = j.now; const segs = j.items.filter((x) => x.gain).map((x) => { const w = Math.max(0, Math.min(x.gain, 100 - at)), o = w ? `<div class="gain" style="left:${at}%;width:${w}%"></div>` : ''; at += w; return o; }).join('');
      const works = pOrder.filter((p) => p.got != null && p.got >= p.max - 0.05).map((p) => [TP_PART[p.key] || p.name, p.note || '']);
      if (atlas && exts.length && exts.every((x) => x.credit >= 1)) works.push([`${exts.length === 1 ? 'The Extender is' : `All ${exts.length} Extenders are`} online`, `Last heartbeat ${tpAgo(exts.map((x) => x.lastHeartbeat).sort().pop())}`]);
      if (atlas && conOk.length) works.push([`${conOk.length} of ${cons.length} connector${cons.length === 1 ? '' : 's'} working`, conOk.slice(0, 3).map((c) => c.name).join(', ') + (conOk.length > 3 ? ` and ${conOk.length - 3} more` : '')]);
      const p2 = `<div class="paper">${band(1, 'Your score', 11)}<div class="pg">
        ${h2('Where you are, and where you could be')}
        <div class="card glow"><div class="jhead"><div><b style="color:${TP_COL[b]}">${t.score}</b><small>Now · ${TP_WORD[b].toLowerCase()}</small></div>
          <div class="mid"><div class="jtrack"><div class="fill" style="width:${t.score}%"></div>${segs}<div class="me" style="left:${t.score}%"></div></div>
            <div class="jticks"><span style="left:0;transform:none">0</span><span style="left:50%">50 · amber</span><span style="left:75%">75 · green</span><span style="left:100%;transform:translateX(-100%)">100</span></div></div>
          <div style="text-align:right"><b style="color:${TP_COL[TP_BAND(j.could)]}">${j.could}</b><small>Could be · ${TP_WORD[TP_BAND(j.could)].toLowerCase()}</small></div></div>
          ${t.held ? `<div class="held">${esc(t.held)}.</div>` : ''}</div>
        ${h2(`Your score over time`, since != null && hist.length > 2 ? `${since > 0 ? 'up' : since < 0 ? 'down' : 'no change'}${since ? ' ' + Math.abs(since) + ' point' + (Math.abs(since) === 1 ? '' : 's') : ''} since ${esc(tpDate(first.d))}` : '')}
        <div class="card trend">${tpTrend(hist)}</div>
        ${h2('The parts of your score')}
        <div class="areas${pOrder.length === 3 ? ' n3' : ''}">${pOrder.map((p) => `<div class="area"><div class="rg">${tpRing(p.got, p.max)}<b>${p.got == null ? '–' : Math.round(p.got)}<span> / ${p.max}</span></b></div><small>${esc(TP_PART[p.key] || p.name)}</small></div>`).join('')}</div>
        <div class="two" style="margin-top:16px">
          <div class="card"><h3><span class="chip g">WORKING</span>What's working</h3>${works.length ? works.slice(0, CAP.list).map(([a, d]) => `<div class="li"><span class="ico g">✓</span><div><b>${esc(a)}</b>${d ? `<small>${esc(d)}</small>` : ''}</div></div>`).join('') : '<p class="empty">Nothing is at full marks yet.</p>'}</div>
          <div class="card"><h3><span class="chip r">HOLDING BACK</span>What's holding your score back</h3>${j.items.length ? j.items.slice(0, CAP.list).map((x) => `<div class="li"><span class="ico ${x.gain >= 10 ? 'r' : 'a'}">!</span><div><b>${esc(cut(x.text, CAP.txt))}</b></div>${x.gain ? `<span class="pts">+${x.gain}</span>` : ''}</div>`).join('') : '<p class="empty">Nothing: everything ORBIT can see is working.</p>'}</div></div>
        ${j.items.some((x) => x.gain) ? '<div class="note">+ is the points each item would add once resolved. Several items in the same part count once.</div>' : ''}
      </div>${foot(2)}</div>`;

      // ---------- 3 · Devices & agents
      const vRow = (v) => { const maj = parseInt(String(v.version), 10), st = maj && maj <= 6 && maj < 20 ? ['r', 'OUT OF SUPPORT'] : v.credit >= 1 ? ['g', 'CURRENT'] : v.credit > 0 ? ['a', 'OLDER'] : ['r', 'OUT OF DATE']; return { v, st }; };
      const vr = ag.slice().sort((a, b2) => b2.count - a.count).map(vRow), vTop = vr.slice(0, CAP.ver), vRest = vr.slice(CAP.ver), restN = vRest.reduce((n, x) => n + x.v.count, 0);
      const donut = (() => { if (!agN) return ''; let off = 0; const C = 465; const seg = (n, col) => { const len = C * n / agN, o = `<circle cx="100" cy="100" r="74" stroke="${col}" stroke-dasharray="${len.toFixed(1)} ${C}" stroke-dashoffset="${(-off).toFixed(1)}"/>`; off += len; return o; };
        const by = { g: 0, a: 0, r: 0 }; vr.forEach((x) => { by[x.st[0]] += x.v.count; });
        return `<svg viewBox="0 0 200 200" style="width:180px;height:180px"><g transform="rotate(-90 100 100)" fill="none" stroke-width="26">${seg(by.g, '#13a06a')}${seg(by.a, '#f5b94a')}${seg(by.r, '#d6345a')}</g>
          <text x="100" y="100" text-anchor="middle" font-size="30" font-weight="800" fill="#13a06a" font-family="Segoe UI, Arial, sans-serif">${Math.floor(100 * agCur / agN)}%</text><text x="100" y="118" text-anchor="middle" font-size="10" fill="#75688a" font-family="Segoe UI, Arial, sans-serif">on a current version</text></svg>`; })();
      const rep90 = ent.retired;
      const p3 = `<div class="paper">${band(2, 'Devices &amp; agents', 23)}<div class="pg">
        ${h2('Inventory &amp; devices')}
        <div class="stats"><div class="st"><b>${total != null ? num(total) : '–'}</b><small>Devices in ${esc(platTxt)}</small></div>
          <div class="st" style="--c:#13a06a"><b style="color:#13a06a">${total != null && stale != null ? num(total - stale) : '–'}</b><small>Reported in the last ${num(rep?.staleDays || 7)} days${h.nowPct != null ? ` (${Math.floor(h.nowPct)}%)` : ''}</small></div>
          <div class="st" style="--c:#d6345a"><b style="color:#d6345a">${stale != null ? num(stale) : '–'}</b><small>Not reported for ${num(rep?.staleDays || 7)}+ days</small></div>
          <div class="st"><b>${rep90 != null ? num(rep90) : h.avgPct != null ? Math.floor(h.avgPct) + '%' : '–'}</b><small>${rep90 != null ? 'Not seen for over 90 days' : 'Average reporting this month'}</small></div></div>
        ${total && stale != null ? `<div class="stack"><i style="flex:${total - stale};background:linear-gradient(90deg,#13a06a,#3ddc97)"></i>${rep90 ? `<i style="flex:${Math.max(0, stale - rep90)};background:#f5b94a"></i><i style="flex:${rep90};background:#d6345a"></i>` : `<i style="flex:${stale};background:#d6345a"></i>`}</div>
          <div class="key"><span><i style="background:#13a06a"></i>Reporting · ${num(total - stale)}</span>${rep90 ? `<span><i style="background:#f5b94a"></i>Not reporting, seen in the last 90 days · ${num(Math.max(0, stale - rep90))}</span><span><i style="background:#d6345a"></i>Not seen for 90+ days · ${num(rep90)}</span>` : `<span><i style="background:#d6345a"></i>Not reporting · ${num(stale)}</span>`}</div>` : ''}
        ${h2('Devices reporting, last 30 days', h.avgPct != null ? `average ${Math.floor(h.avgPct)}%${h.lowDate ? ` · lowest ${Math.floor(h.lowPct)}% on ${esc(tpDate(h.lowDate))}` : ''}` : '')}
        <div class="card">${tpReporting(h.points, line)}</div>
        <div class="note">The list of devices not reporting is available from your Softcat SAM team on request.</div>
        ${h2('Agent versions', det?.newestAgents?.length ? `current: ${esc(det.newestAgents[det.newestAgents.length - 1])} or newer` : '')}
        ${agN ? `<div class="two" style="grid-template-columns:190px 1fr;align-items:center">${donut}
          <table><tr><th>Version</th><th>Status</th><th class="n">Devices</th><th class="n">Share</th></tr>
            ${vTop.map((x) => `<tr><td><b>${esc(x.v.version)}</b></td><td><span class="chip ${x.st[0]}">${x.st[1]}</span></td><td class="n">${num(x.v.count)}</td><td class="n">${Math.round(100 * x.v.count / agN)}%</td></tr>`).join('')}
            ${restN ? `<tr><td><b>Other (${vRest.length})</b></td><td></td><td class="n">${num(restN)}</td><td class="n">${Math.round(100 * restN / agN)}%</td></tr>` : ''}</table></div>
          <div class="note">${num(agN)} devices checked${det?.agentsAt ? ` on ${esc(tpDate(det.agentsAt))}` : ''}.</div>` : '<p class="empty">Agent versions are read once a week: not read yet.</p>'}
      </div>${foot(3)}</div>`;

      // ---------- 4 · Extenders & connectors (Atlas) / Data processing & organisations (Dedicated)
      let p4;
      if (atlas) {
        const latest = det?.extenders?.latest, conWrong = (c) => { const hrs = c.lastSync ? (Date.now() - new Date(c.lastSync)) / 36e5 : null;
          return c.message ? c.message : /fail/i.test(c.settings || '') ? 'Settings verification failed' : /fail/i.test(c.sync || '') ? `Last run: ${String(c.sync).toLowerCase()}` : hrs == null || hrs > 168 ? 'No run for 7 days or more' : 'Last good run was 2 to 7 days ago'; };
        const okRows = conOk.slice(0, CAP.ok), okMore = conOk.length - okRows.length, badRows = conBad.slice(0, CAP.bad), badMore = conBad.length - badRows.length;
        p4 = `<div class="paper">${band(3, 'Extenders &amp; connectors', 37)}<div class="pg">
          ${h2('Snow Extenders', latest ? `latest release: ${esc(latest)}` : '')}
          ${exts.length ? `<div class="ext">${exts.slice(0, CAP.ext).map((x) => { const st = x.credit <= 0 ? ['r', 'NOT RUNNING'] : x.releaseCredit != null && x.releaseCredit < 1 ? ['a', 'OUT OF DATE'] : x.credit < 1 ? ['a', 'WARNING'] : ['g', 'UP TO DATE'];
            const bg = { g: ['#e2f6ed', '#f1fbf6', '#13a06a'], a: ['#fdf3de', '#fef9ee', '#c98a10'], r: ['#fdebf0', '#fef5f7', '#d6345a'] }[st[0]];
            return `<div class="card"><div class="pulse" style="background:${bg[0]};box-shadow:0 0 0 6px ${bg[1]}"><i style="background:${bg[2]}"></i></div><div><b>${esc(x.name || 'Snow Extender')}</b><small>${x.release ? 'Release ' + esc(x.release) : x.version ? 'Version ' + esc(x.version) : ''} · heartbeat ${esc(tpAgo(x.lastHeartbeat))}</small></div><span class="chip ${st[0]}">${esc(st[1])}</span></div>`; }).join('')}</div>`
            : `<p class="empty">${det?.extenders?.status === 'ok' ? 'No Extenders are set up.' : 'Extenders are read once a day: not read yet.'}</p>`}
          ${h2('Connectors', cons.length ? `${conOk.length} of ${cons.length} working` : '')}
          ${cons.length ? `<div class="stack" style="height:12px;margin-top:0">${conOk.length ? `<i style="flex:${conOk.length};background:linear-gradient(90deg,#13a06a,#3ddc97)"></i>` : ''}${conBad.length ? `<i style="flex:${conBad.length};background:#d6345a"></i>` : ''}</div>
            <div class="key" style="margin-bottom:12px"><span><i style="background:#13a06a"></i>Working · ${conOk.length}</span><span><i style="background:#d6345a"></i>Not working · ${conBad.length}</span></div>
            ${badRows.length ? `<table><tr><th>Not working</th><th>Type</th><th>Last run</th><th>What's wrong</th></tr>${badRows.map((c) => `<tr><td><b>${esc(c.name)}</b></td><td>${esc(c.type || '')}</td><td>${esc(c.lastSync ? tpWhen(c.lastSync) : 'Never')}</td><td>${esc(cut(conWrong(c), CAP.txt))}</td></tr>`).join('')}</table>${badMore > 0 ? `<div class="note">And ${badMore} more not working.</div>` : ''}` : ''}
            ${okRows.length ? `<table style="margin-top:14px"><tr><th>Working</th><th>Type</th><th>Last successful run</th><th></th></tr>${okRows.map((c) => `<tr><td>${esc(c.name)}</td><td>${esc(c.type || '')}</td><td>${esc(tpWhen(c.lastSync))}</td><td><span class="chip g">OK</span></td></tr>`).join('')}</table>${okMore > 0 ? `<div class="note">And ${okMore} more working.</div>` : ''}` : ''}`
            : `<p class="empty">${det?.connectors?.status === 'ok' ? 'No connectors are set up.' : 'Connectors are read once a day: not read yet.'}</p>`}
        </div>${foot(4)}</div>`;
      } else {
        const orgs = (det?.orgs?.items || []).filter((o) => o.total >= 5).map((o) => Object.assign({}, o, { pct: Math.floor(100 * (o.total - o.stale) / o.total) })).sort((a, b2) => a.pct - b2.pct).slice(0, CAP.orgs);
        const cd = det?.cert?.expires ? Math.floor((new Date(det.cert.expires) - Date.now()) / 864e5) : null, duj = det?.duj;
        p4 = `<div class="paper">${band(3, 'Data processing &amp; organisations', 37)}<div class="pg">
          ${h2('Data processing')}
          <div class="stats"><div class="st" style="--c:${det?.dujOk ? '#13a06a' : det?.dujOk === false ? '#d6345a' : '#cfc8dc'}"><b style="color:${det?.dujOk ? '#13a06a' : det?.dujOk === false ? '#d6345a' : '#75688a'}">${det?.dujOk ? 'OK' : det?.dujOk === false ? 'Not OK' : '–'}</b><small>Data Update Job (DUJ), last ${num(det?.dujHours || 24)} hours</small></div>
            <div class="st"><b style="font-size:15px">${duj?.start ? esc(tpWhen(duj.start)) : '–'}</b><small>Last started</small></div>
            <div class="st"><b style="font-size:15px">${duj?.took ? esc(duj.took) : '–'}</b><small>How long it took</small></div>
            <div class="st" style="--c:${cd == null ? '#cfc8dc' : cd <= 30 ? '#d6345a' : '#13a06a'}"><b style="color:${cd == null ? '#75688a' : cd <= 30 ? '#d6345a' : '#13a06a'}">${cd == null ? '–' : cd < 0 ? 'Expired' : num(cd) + ' days'}</b><small>Left on the site's SSL certificate</small></div></div>
          ${h2('Reporting by organisation', 'lowest first')}
          ${orgs.length ? `<table><tr><th>Organisation</th><th class="n">Devices</th><th class="n">Reporting</th><th class="barc"></th></tr>${orgs.map((o) => `<tr><td>${esc(orgLabel(o.name))}</td><td class="n">${num(o.total)}</td><td class="n">${o.pct}%</td><td class="barc"><div class="pb"><i style="width:${o.pct}%;background:${o.pct >= line ? '#13a06a' : '#d6345a'}"></i></div></td></tr>`).join('')}</table>` : '<p class="empty">Read with the daily check: not read yet.</p>'}
        </div>${foot(4)}</div>`;
      }

      // ---------- 5 · ServiceNow cases (SAM Technical only, like every customer case figure in ORBIT)
      let p5body;
      if (!cm || cm.error) p5body = `<p class="empty">${esc(cm?.error || 'Cases couldn\'t be read.')}</p>`;
      else {
        const ms = cm.months || [], mx = Math.max(1, ...ms.map((m) => Math.max(m.raised, m.closed))), top = Math.max(2, Math.ceil(mx / 2) * 2), slot = 600 / Math.max(1, ms.length), bh = (v) => 150 * v / top;
        const mName = (m, i) => { const s = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][+m.month.slice(5) - 1]; const dd = +cm.from.slice(8), th = [11, 12, 13].includes(dd) || dd % 10 > 3 || dd % 10 === 0 ? 'th' : ['th', 'st', 'nd', 'rd'][dd % 10];
          return i === 0 && dd !== 1 ? `${s} (from ${dd}${th})` : i === ms.length - 1 ? `${s} (to date)` : s; };
        const bars = ms.map((m, i) => { const cx = 50 + slot * i + slot / 2; return `<rect x="${(cx - 42).toFixed(1)}" y="${(170 - bh(m.raised)).toFixed(1)}" width="38" height="${bh(m.raised).toFixed(1)}" rx="7" fill="url(#gRaised)"/><rect x="${(cx + 4).toFixed(1)}" y="${(170 - bh(m.closed)).toFixed(1)}" width="38" height="${bh(m.closed).toFixed(1)}" rx="7" fill="url(#gClosed)"/>
          <g font-weight="700" fill="#1f1430" text-anchor="middle"><text x="${(cx - 23).toFixed(1)}" y="${(164 - bh(m.raised)).toFixed(1)}">${m.raised}</text><text x="${(cx + 23).toFixed(1)}" y="${(164 - bh(m.closed)).toFixed(1)}">${m.closed}</text></g><text x="${cx.toFixed(1)}" y="190" text-anchor="middle">${esc(mName(m, i))}</text>`; }).join('');
        const open = cm.open || [];
        p5body = `${h2('The last 3 months', `${esc(tpDate(cm.from))} – ${esc(tpDate(cm.to))}`)}
          <div class="stats"><div class="st"><b>${num(cm.raised)}</b><small>Raised</small></div><div class="st" style="--c:#13a06a"><b style="color:#13a06a">${num(cm.closed)}</b><small>Fixed (resolved)</small></div>
            <div class="st" style="--c:#c98a10"><b style="color:#c98a10">${num(open.length)}</b><small>Open now</small></div><div class="st"><b>${cm.medianCloseDays != null ? `${cm.medianCloseDays} day${cm.medianCloseDays === 1 ? '' : 's'}` : '–'}</b><small>Typical time to fix</small></div></div>
          <div class="card" style="margin-top:14px"><svg viewBox="0 0 680 200" style="width:100%;height:200px;display:block"><g font-size="10.5" fill="#75688a" font-family="Segoe UI, Arial, sans-serif">
            <line x1="30" y1="170" x2="680" y2="170" stroke="#ddd3e8"/><text x="4" y="24">${top}</text><line x1="30" y1="20" x2="680" y2="20" stroke="#ece6f2" stroke-dasharray="3 4"/><text x="4" y="99">${top / 2}</text><line x1="30" y1="95" x2="680" y2="95" stroke="#ece6f2" stroke-dasharray="3 4"/>${bars}</g></svg>
            <div class="key" style="margin-top:6px"><span><i style="background:#7a4fe0"></i>Raised</span><span><i style="background:#13a06a"></i>Fixed (resolved, never cancelled)</span>${cm.orbitRaised ? `<span style="margin-left:auto;color:#75688a">${num(cm.orbitRaised)} of the ${num(cm.raised)} were raised by Softcat on your behalf</span>` : ''}</div></div>
          ${h2('Open now')}
          ${open.length ? `<table><tr><th>Case</th><th>Title</th><th>Status</th></tr>${open.slice(0, CAP.open).map((c) => `<tr><td><b>${esc(c.number)}</b></td><td>${esc(c.title)}</td><td><span class="chip a">${esc(String(c.state || 'Open').toUpperCase())}</span></td></tr>`).join('')}</table>${open.length > CAP.open ? `<div class="note">And ${open.length - CAP.open} more open.</div>` : ''}` : '<p class="empty">No open cases.</p>'}
          <div class="note">Cases with Softcat's SAM Technical team.</div>`;
      }
      const p5 = `<div class="paper">${band(4, 'ServiceNow cases', 53)}<div class="pg">${p5body}
        <div class="closing">${tpStars(30, 714, 100, 61)}${tpLogo('pl2')}<h3>Questions about this pack?</h3><p>Speak to your Softcat SAM team. We review your Technical health every week and can walk you through any part of this pack.</p></div>
      </div>${foot(5)}</div>`;

      return `<!DOCTYPE html><html lang="en-GB"><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src data:"><title>${esc(name)} – Technical health pack</title><style>${TP_CSS}</style></head><body>${TP_DEFS}${cover}${p2}${p3}${p4}${p5}</body></html>`;
      };
      let html = '';
      for (let L = 0; L < 3; L++) { html = build(L); if (await tpFits(html)) break; }
      if (btn === 'html') return html;
      const res = await api('/api/report/pdf', 'POST', { html, name: `technical-health-pack-${fileSafe(name)}-${new Date().toISOString().slice(0, 10)}` });
      if (res?.error) fail(res.error); else caseNote('Technical health pack saved', `${res.file} is in your Downloads folder and has opened.`);
      return html;
    } catch (err) { fail(err.message); }
    finally { if (btn && btn !== 'html') { btn.disabled = false; btn.innerHTML = was; } }
  }
  document.addEventListener('click', (e) => { const b = e.target.closest('[data-techpack]'); if (b) { e.preventDefault(); e.stopPropagation(); techPack(b.dataset.techpack, b); } }, true);
  S.techPack = techPack;

  // ---- Licence position PDF (9 Dec 2026): the space-style pack for the Intelligence tab's Licence position. Snow's own compliance
  // figures for every application with a licence entered (read by /api/elp); installed software with no licence isn't in Snow's API yet.
  async function elpPack(key, btn, force) {
    const was = btn?.innerHTML; if (btn && btn !== 'html') { btn.disabled = true; btn.textContent = 'Making the PDF…'; }
    const fail = (m) => caseNote("Couldn't make the Licence position", /not found/i.test(m) ? 'Quit ORBIT from the tray and reopen it to use this.' : m);
    try {
      const st = await api('/api/elp?key=' + encodeURIComponent(key)), d = st?.data;
      if (!d || !(d.apps || []).length) { fail(st?.error || 'Read the licence position first.'); return; }
      const r = hmRows().find((x) => x.key === key), name = r?.name || 'Customer', apps = d.apps;
      const curs = {}; apps.forEach((a) => { if (a.currency) curs[a.currency] = (curs[a.currency] || 0) + 1; });
      const cur = Object.keys(curs).sort((a, b) => curs[b] - curs[a])[0] || 'GBP', other = Object.keys(curs).filter((c) => c !== cur);
      const money = (v, c) => { if (v == null || isNaN(v)) return '–'; try { return new Intl.NumberFormat('en-GB', { style: 'currency', currency: c || cur, maximumFractionDigits: 0 }).format(v); } catch { return num(Math.round(v)); } };
      const sg = (n) => (n == null ? '–' : n > 0 ? '+' + num(n) : num(n));
      const ymd = (s) => { const t = s ? new Date(s + 'T00:00:00') : null; return t && !isNaN(t) ? Math.round((t - new Date(new Date().toDateString())) / 864e5) : null; };
      const scored = apps.filter((a) => a.position != null && !a.noLicenceNeeded), short = scored.filter((a) => a.position < 0).sort((a, b) => a.position - b.position), over = scored.filter((a) => a.position > 0).sort((a, b) => b.position - a.position);
      const okN = scored.filter((a) => a.position >= 0).length, pct = scored.length ? Math.round(100 * okN / scored.length) : null, b = pct == null ? 'n' : pct >= 90 ? 'g' : pct >= 70 ? 'a' : 'r';
      const spend = apps.filter((a) => !a.currency || a.currency === cur).reduce((n, a) => n + (a.cost || 0), 0);
      const inCur = apps.filter((a) => !a.currency || a.currency === cur), reduceT = inCur.reduce((n, a) => n + (a.reduceValue || 0), 0), reuseT = inCur.reduce((n, a) => n + (a.reuseValue || 0), 0);
      const saves = apps.filter((a) => (a.reduceValue || 0) + (a.reuseValue || 0) > 0).sort((a, b) => (b.reduceValue || 0) + (b.reuseValue || 0) - (a.reduceValue || 0) - (a.reuseValue || 0));
      const eos = apps.filter((a) => (a.endOfSupport || a.endOfLife) && (a.needed || 0) > 0).sort((a, b) => (b.needed || 0) - (a.needed || 0));
      const issues = apps.filter((a) => a.incomplete > 0 || a.subsExpired > 0 || (a.subsEnding && ymd(a.subsEnding) <= 90) || a.checkValue > 0).sort((a, b) => (b.checkValue || 0) - (a.checkValue || 0));
      const checkT = apps.filter((a) => !a.currency || a.currency === cur).reduce((n, a) => n + (a.checkValue || 0), 0);
      const pubs = Object.values(apps.reduce((m, a) => { const p = a.publisher || 'Unknown publisher'; const x = m[p] || (m[p] = { name: p, apps: 0, short: 0, uS: 0, uO: 0, cost: 0 }); x.apps++; if (a.position < 0) { x.short++; x.uS -= a.position; } if (a.position > 0) x.uO += a.position; if (!a.currency || a.currency === cur) { x.cost += a.cost || 0; x.red = (x.red || 0) + (a.reduceValue || 0); } return m; }, {})).sort((a, b) => b.uS - a.uS || b.cost - a.cost);
      const made = new Date().toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric' }), readOn = tpDate(d.builtAt);
      const cut = (s, n) => { s = String(s || ''); return s.length > n ? s.slice(0, n - 1).replace(/\s+\S*$/, '') + '…' : s; };
      const h2 = (txt, small) => `<h2>${tpLogo('ic')}${txt}${small ? `<small>${small}</small>` : ''}</h2>`;
      const pos = (a) => `<b style="color:${a.position == null ? '#75688a' : a.position < 0 ? '#d6345a' : a.position > 0 ? '#0e8457' : '#75688a'}">${sg(a.position)}</b>`;
      const flag = (a) => [(a.endOfSupport || a.endOfLife) ? '<span class="chip a">EOS</span>' : '', a.incomplete ? '<span class="chip a">INCOMPLETE</span>' : '', a.subsExpired ? '<span class="chip r">EXPIRED</span>' : '', a.subsEnding && ymd(a.subsEnding) <= 90 ? '<span class="chip a">ENDS SOON</span>' : ''].filter(Boolean).join(' ');
      const sorted = [...apps].sort((a, b) => (a.publisher || '~').localeCompare(b.publisher || '~') || (a.name || '').localeCompare(b.name || ''));
      const build = (L, M) => {
        const CAP = { pubs: [14, 11, 8][L], short: [10, 8, 6][L], list: [5, 4, 3][L], rows: [30, 27, 24][M], txt: [44, 38, 32][L] };
        // List pages are filled by space: a row with three or more flags can take two lines
        const PER = CAP.rows, MAXP = 30, chunks = [[]]; let room = PER;
        for (const a of sorted) { const w = flag(a).split('class="chip').length - 1 >= 3 ? 1.7 : 1; if (w > room && chunks[chunks.length - 1].length) { if (chunks.length >= MAXP) break; chunks.push([]); room = PER; } chunks[chunks.length - 1].push(a); room -= w; }
        const listPages = chunks.length, inList = chunks.reduce((n, c) => n + c.length, 0), pages = 2 + listPages + 1;
        const foot = (n) => `<div class="foot"><span class="mini">${tpLogo()}ORBIT</span><span>Softcat SAM · Licence position</span><span class="dots">${Array.from({ length: Math.min(pages, 12) }, (_, i) => `<i${i === Math.min(n, 12) - 1 ? ' class="on"' : ''}></i>`).join('')}<span>${n} of ${pages}</span></span></div>`;
        const band = (n, title, seed) => `<div class="band">${tpStars(40, 794, 104, seed)}${tpLogo('arc')}<div class="who"><span class="logo">${tpLogo()}ORBIT</span><small>${esc(name)} · Licence position</small></div><div class="sec"><b>${n < 10 ? '0' + n : n}</b><span>${title}</span></div></div>`;
        const pc = TP_PLANET[b], ringLen = (766.5 * (pct || 0) / 100).toFixed(1);
        const cover = `<div class="paper cover">${tpStars(150, 794, 1123, 19)}
          <div class="cv-top"><span class="logo">${tpLogo()}ORBIT</span><span>Softcat · SAM</span></div>
          <div class="cv-title"><div class="kick">Licence position</div><h1>${esc(name)}</h1>
            <div class="chips"><span>Snow Atlas${r?.where ? ' · ' + esc(r.where) : ''}</span><span>${num(apps.length)} licensed applications</span><span>Read ${esc(readOn)}</span>${d.demo ? '<span>Sample data</span>' : ''}</div></div>
          <div class="system"><svg viewBox="0 0 794 500"><defs><radialGradient id="gPlanet" cx=".35" cy=".3" r=".8"><stop offset="0" stop-color="${pc[0]}"/><stop offset=".45" stop-color="${pc[1]}"/><stop offset="1" stop-color="${pc[2]}"/></radialGradient>
              <radialGradient id="gHalo" cx=".5" cy=".5" r=".5"><stop offset=".55" stop-color="${TP_GLOW[b]}" stop-opacity=".35"/><stop offset="1" stop-color="${TP_GLOW[b]}" stop-opacity="0"/></radialGradient></defs>
            <g fill="none"><ellipse cx="397" cy="250" rx="350" ry="118" stroke="#fff" stroke-opacity=".14" stroke-width="1.2" transform="rotate(-12 397 250)"/>
              <ellipse cx="397" cy="250" rx="262" ry="88" stroke="#F06BC8" stroke-opacity=".32" stroke-width="1.4" stroke-dasharray="2 6" transform="rotate(-12 397 250)"/><circle cx="397" cy="250" r="190" stroke="#A06BFF" stroke-opacity=".2"/></g>
            <circle cx="397" cy="250" r="160" fill="url(#gHalo)"/><circle cx="397" cy="250" r="122" fill="none" stroke="#fff" stroke-opacity=".10" stroke-width="10"/>
            <circle cx="397" cy="250" r="122" fill="none" stroke="url(#gPink)" stroke-width="10" stroke-linecap="round" stroke-dasharray="${ringLen} 766.5" transform="rotate(-90 397 250)"/>
            <circle cx="397" cy="250" r="100" fill="url(#gPlanet)"/></svg>
            <div class="planet"><b>${pct ?? '–'}<span style="font-size:36px">${pct != null ? '%' : ''}</span></b><small>Fully licensed</small><em>${num(okN)} OF ${num(scored.length)} APPS</em></div></div>
          <div class="cv-move"><div><b style="color:#ff8aa2">${num(short.length)}</b><small>Short</small></div><div><b style="color:#9cf0c8">${num(over.length)}</b><small>Surplus</small></div><div><b style="color:#ffd27a">${num(eos.length)}</b><small>End of support</small></div><div><b style="color:#ffd27a">${num(issues.length)}</b><small>Licence issues</small></div></div>
          <div class="cv-stats"><div><b>${num(short.reduce((n, a) => n - a.position, 0))}</b><small>Licences short in total</small></div><div><b style="color:#9cf0c8">${money(reduceT)}</b><small>Could come off at renewal</small></div><div><b>${money(reuseT)}</b><small>Spare licences to reuse</small></div>
            <div><b>${money(spend)}</b><small>Licence spend entered${other.length ? ` (${esc(cur)})` : ''}</small></div></div>
          <div class="cv-foot"><span>Prepared by the Softcat SAM team from ORBIT</span><span>${esc(made)}</span></div></div>`;
        const p2 = `<div class="paper">${band(1, 'Summary', 29)}<div class="pg">
          ${h2('By publisher', `${num(pubs.length)} publishers`)}
          <table><thead><tr><th>Publisher</th><th class="n">Applications</th><th class="n">Short</th><th class="n">Licences short</th><th class="n">Licences spare</th><th class="n">£ to reduce</th><th class="n">Licence spend</th></tr></thead><tbody>
            ${pubs.slice(0, CAP.pubs).map((p) => `<tr><td><b>${esc(cut(p.name, CAP.txt))}</b></td><td class="n">${num(p.apps)}</td><td class="n">${p.short ? `<span class="chip r">${num(p.short)}</span>` : '–'}</td><td class="n">${p.uS ? `<b style="color:#d6345a">${num(p.uS)}</b>` : '–'}</td><td class="n">${p.uO ? `<b style="color:#0e8457">${num(p.uO)}</b>` : '–'}</td><td class="n">${p.red ? `<b style="color:#0e8457">${money(p.red)}</b>` : '–'}</td><td class="n">${p.cost ? money(p.cost) : '–'}</td></tr>`).join('')}
          </tbody></table>${pubs.length > CAP.pubs ? `<p class="note">And ${num(pubs.length - CAP.pubs)} more publishers, all in the full list.</p>` : ''}
          ${h2('Biggest shortfalls', short.length ? `${num(short.length)} application${short.length === 1 ? '' : 's'} short` : '')}
          ${short.length ? `<table><thead><tr><th>Application</th><th>Publisher</th><th class="n">Needed</th><th class="n">Covered</th><th class="n">Position</th></tr></thead><tbody>
            ${short.slice(0, CAP.short).map((a) => `<tr><td><b>${esc(cut(a.name, CAP.txt))}</b></td><td>${esc(cut(a.publisher, 24))}</td><td class="n">${num(a.needed)}</td><td class="n">${num(a.covered)}</td><td class="n">${pos(a)}</td></tr>`).join('')}</tbody></table>` : '<p class="empty">No application is short of licences. Every licensed application is covered.</p>'}
        </div>${foot(2)}</div>`;
        const li = (a, sub) => `<div class="li"><span class="ico a">!</span><div><b>${esc(cut(a.name, 52))}</b><small>${sub}</small></div></div>`;
        const p3 = `<div class="paper">${band(2, 'Worth a look', 41)}<div class="pg">
          ${h2('Still in use, past end of support', eos.length ? `${num(eos.length)}` : '')}
          <div class="card">${eos.length ? eos.slice(0, CAP.list).map((a) => li(a, `${esc(a.publisher || '')} · ${num(a.needed)} needed · ${a.endOfLife ? 'end of life' : 'end of support'}`)).join('') + (eos.length > CAP.list ? `<p class="note">And ${num(eos.length - CAP.list)} more, marked in the full list.</p>` : '') : '<p class="empty">Nothing licensed and in use is past end of support.</p>'}</div>
          ${h2('Licences that need attention', issues.length ? `${num(issues.length)}` : '')}
          <div class="card">${issues.length ? issues.slice(0, CAP.list + 1).map((a) => li(a, [a.checkValue > 0 ? `nothing installed: ${money(a.checkValue, a.currency)} of licences, check the version or what it's linked to` : '', a.incomplete ? `${a.incomplete} licence${a.incomplete === 1 ? '' : 's'} missing details Snow needs` : '', a.subsExpired ? `${a.subsExpired} subscription${a.subsExpired === 1 ? '' : 's'} expired` : '', a.subsEnding && ymd(a.subsEnding) <= 90 ? `subscription ends ${esc(tpDate(a.subsEnding))}` : ''].filter(Boolean).join(' · '))).join('') + (issues.length > CAP.list + 1 ? `<p class="note">And ${num(issues.length - CAP.list - 1)} more, marked in the full list.</p>` : '') : '<p class="empty">No incomplete, expired or soon-ending licences.</p>'}</div>
          ${h2('Biggest savings', saves.length ? `${money(reduceT)} to reduce · ${money(reuseT)} to reuse` : '')}
          ${saves.length ? `<table><thead><tr><th>Application</th><th>Publisher</th><th class="n">Spare</th><th class="n">Reduce at renewal</th><th class="n">Reuse</th></tr></thead><tbody>${saves.slice(0, CAP.list).map((a) => `<tr><td><b>${esc(cut(a.name, CAP.txt))}</b></td><td>${esc(cut(a.publisher, 24))}</td><td class="n">${pos(a)}</td><td class="n">${a.reduceValue > 0 ? `<b style="color:#0e8457">${money(a.reduceValue, a.currency)}</b>` : '–'}</td><td class="n">${a.reuseValue > 0 ? money(a.reuseValue, a.currency) : '–'}</td></tr>`).join('')}</tbody></table><p class="note">Reduce at renewal: spare subscriptions, plus maintenance on spare perpetual licences. Reuse: spare perpetual licences, already paid for. Valued at the cost per licence entered in Snow.${checkT > 0 ? ` Not counted: ${money(checkT)} on licences with nothing installed (see Licences that need attention).` : ''}</p>` : '<p class="empty">No spare licences with a cost entered.</p>'}
        </div>${foot(3)}</div>`;
        const lp = chunks.map((rows, i) => {
          return `<div class="paper">${band(3 + i, 'Full list', 53 + i)}<div class="pg">${i === 0 ? h2('Every licensed application', `${num(apps.length)} · by publisher · EOS: past end of support`) : ''}
            <table class="lp"><colgroup><col style="width:14%"><col style="width:29%"><col style="width:12%"><col style="width:8%"><col style="width:8%"><col style="width:8%"><col style="width:21%"></colgroup><thead><tr><th>Publisher</th><th>Application</th><th>Metric</th><th class="n">Needed</th><th class="n">Covered</th><th class="n">Position</th><th></th></tr></thead><tbody>
            ${rows.map((a) => `<tr><td>${esc(a.publisher || '–')}</td><td><b>${esc(a.name || 'Unknown application')}</b></td><td>${esc(a.metric || '–')}</td><td class="n">${a.needed == null ? '–' : num(a.needed)}</td><td class="n">${a.covered == null ? '–' : num(a.covered)}</td><td class="n">${pos(a)}</td><td>${flag(a)}</td></tr>`).join('')}</tbody></table>
            ${i === listPages - 1 && sorted.length > inList ? `<p class="note">The list stops at ${num(inList)} applications; the other ${num(sorted.length - inList)} are in ORBIT.</p>` : ''}</div>${foot(3 + i)}</div>`; }).join('');
        const last = `<div class="paper">${band(pages, 'About this report', 67)}<div class="pg">
          ${h2('What this covers')}
          <div class="card"><div class="li"><span class="ico g">✓</span><div><b>Every application with a licence entered in Snow Atlas</b><small>${num(apps.length)} applications from ${num(d.licences)} licence records, read ${esc(readOn)}.</small></div></div>
            <div class="li"><span class="ico g">✓</span><div><b>Snow's own compliance calculation</b><small>Needed is what Snow counts as needing a licence; covered is what the licences entered cover; position is the difference (minus is short, plus is spare).</small></div></div>
            <div class="li"><span class="ico a">!</span><div><b>Not included: software installed with no licence entered</b><small>Snow's API doesn't list it yet, so an unlicensed install won't show here. Ask your Softcat SAM consultant for a full baseline.</small></div></div>
            <div class="li"><span class="ico a">!</span><div><b>Only as good as the licences entered</b><small>Incomplete or expired licences are flagged; missing purchases will show as a shortfall.${other.length ? ` Spend is shown in ${esc(cur)} only.` : ''}${d.failed ? ` Snow didn't return figures for ${num(d.failed)} application${d.failed === 1 ? '' : 's'}.` : ''}</small></div></div></div>
          <div class="closing"><h3>Questions about this position?</h3><p>Your Softcat SAM team can talk you through any shortfall, what can be reused, and what's coming up for renewal.</p>${tpLogo('pl2')}</div>
        </div>${foot(pages)}</div>`;
        return `<!DOCTYPE html><html><head><meta charset="utf-8"><title>Licence position · ${esc(name)}</title><style>${TP_CSS} td .chip { margin: 1px 0; font-size: 8.5px; } table.lp { table-layout: fixed; } table.lp td { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; padding: 5px 8px; } table.lp td:last-child { white-space: normal; text-overflow: clip; }</style></head><body>${TP_DEFS}${cover}${p2}${p3}${lp}${last}</body></html>`;
      };
      let html = '';
      // The summary pages (L) and the list pages (M) are sized separately, so one long summary list doesn't shorten every list page
      let L = 0, M = 0;
      for (L = 0; L < 2; L++) if (await tpFits(build(L, 2))) break;
      for (M = 0; M < 2; M++) if (await tpFits(build(L, M))) break;
      if (force) { L = force.L; M = force.M; }   // for checking a given layout
      html = build(L, M);
      if (btn === 'html') return html;
      const res = await api('/api/report/pdf', 'POST', { html, name: `licence-position-${fileSafe(name)}-${new Date().toISOString().slice(0, 10)}` });
      if (res?.error) fail(res.error); else caseNote('Licence position saved', `${res.file} is in your Downloads folder and has opened.`);
      return html;
    } catch (err) { fail(err.message); }
    finally { if (btn && btn !== 'html') { btn.disabled = false; btn.innerHTML = was; } }
  }
  S.elpPack = elpPack;

  // ---- Demo mask (3 Dec 2026): one top-bar switch that shows customers as Customer A, B, C… on every screen, for screen shares
  // and screenshots. It only changes what's drawn: the data, saved notes and exports are untouched. Letters follow the same
  // order as the Health map's "Hide names", so a customer gets the same letter in both. Also hides ServiceNow ACCT numbers,
  // hosted site addresses, tenant IDs and the people in Contacts and notes, and blurs typed-in fields.
  const MASK = { on: localStorage.getItem('orbit.mask') === 'on', re: null, map: new Map(), key: '', busy: false, done: new Map() };
  const KEEP_NAMES = new Set(['softcat', 'demo']);
  function maskNames() {
    const cust = [], people = new Set();
    (S.data?.atlas?.tenants || []).forEach((t) => t?.name && cust.push({ n: t.name, live: !t.archived }));
    (S.data?.snow?.sites || []).forEach((s) => {
      if (s.hosted && s.name) cust.push({ n: s.name, live: false });
      (s.customers || []).forEach((c) => c?.name && cust.push({ n: c.name, live: !notesFor(c.name)?.archived }));
    });
    (ENG.data?.customers || []).forEach((c) => c?.name && cust.push({ n: c.name, live: false }));
    // Customer names on ServiceNow tickets (the account on the case) can differ from the platform name
    (S.data?.tickets || []).forEach((tk) => tk?.customer && cust.push({ n: tk.customer, live: false }));
    Object.values(S.data?.customerNotes || {}).forEach((v) => {
      if (v?.name) cust.push({ n: v.name, live: false });
      if (v?.snAccount) cust.push({ n: v.snAccount, live: false, alias: true });
      ['contact', 'accountManager', 'renewalOwner'].forEach((f) => { const p = (v?.[f] || '').trim(); if (p.length >= 3) people.add(p); });
    });
    return { cust, people };
  }
  function buildMask() {
    const { cust, people } = maskNames();
    const sig = cust.map((c) => c.n).join('|') + '#' + [...people].join('|');
    if (sig === MASK.key && MASK.re) return false;
    MASK.key = sig;
    // Same letters as the Health map: live customers sorted by key first, then the rest
    const keyOf = (n) => custKey(n), live = [...new Set(cust.filter((c) => c.live && !c.alias).map((c) => keyOf(c.n)))].sort();
    const rest = [...new Set(cust.map((c) => keyOf(c.n)))].filter((k) => !live.includes(k)).sort();
    const letterOf = new Map([...live, ...rest].map((k, i) => [k, 'Customer ' + letters(i)]));
    MASK.map = new Map();
    cust.forEach((c) => { const n = c.n.trim(); if (n.length < 3 || KEEP_NAMES.has(n.toLowerCase())) return; MASK.map.set(n.toLowerCase(), letterOf.get(keyOf(n)) || 'Customer'); });
    people.forEach((p) => { if (!MASK.map.has(p.toLowerCase())) MASK.map.set(p.toLowerCase(), 'Contact (hidden)'); });
    // Charts that label a customer by its first word only (the renewal-risk radar, the score preview chips)
    MASK.first = new Map();
    cust.forEach((c) => { const n = c.n.trim(), w = n.split(/\s+/)[0].toLowerCase(), a = letterOf.get(keyOf(n)); if (w.length < 3 || KEEP_NAMES.has(n.toLowerCase())) return; const had = MASK.first.get(w); MASK.first.set(w, had && had !== a ? 'Customer' : a || 'Customer'); });
    const rx = (s) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&').replace(/\s+/g, '\\s+');
    const parts = [...MASK.map.keys()].sort((a, b) => b.length - a.length).map(rx);
    parts.push('ACCT\\d{4,}', '[a-z0-9-]+\\.cloudsoftcat\\.com', '[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}');
    MASK.re = new RegExp('(?<![\\w])(?:' + parts.join('|') + ')(?![\\w])', 'gi');
    return true;
  }
  const maskText = (s) => s.replace(MASK.re, (m) => (/^acct\d/i.test(m) ? 'ACCT•••••' : /cloudsoftcat\.com$/i.test(m) ? 'hosted-site' : /^[0-9a-f]{8}-/i.test(m) ? '••••-tenant-id' : MASK.map.get(m.toLowerCase().replace(/\s+/g, ' ')) || 'Customer'));
  function maskNode(root) {
    if (!MASK.on || !MASK.re || !root) return;
    const walk = (el) => {
      if (el.nodeType === 3) {
        const v = el.nodeValue; if (!v || v.length < 3) return;
        const pe = el.parentElement, short = pe && (pe.namespaceURI === 'http://www.w3.org/2000/svg' || pe.closest('.band-chip'));
        const fw = short && /^(\s*)([^\s\d]+)(\s+\d+)?(\s*)$/.exec(v), fa = fw && MASK.first?.get(fw[2].toLowerCase());
        if (fa) { MASK.done.set(el, v); el.nodeValue = fw[1] + fa + (fw[3] || '') + fw[4]; return; }
        MASK.re.lastIndex = 0; if (!MASK.re.test(v)) return;
        const nv = maskText(v); if (nv !== v) { MASK.done.set(el, v); el.nodeValue = nv; }
        return;
      }
      if (el.nodeType !== 1 || /^(SCRIPT|STYLE|TEXTAREA|INPUT|SELECT|OPTION)$/.test(el.tagName)) return;
      ['title', 'aria-label'].forEach((a) => { const v = el.getAttribute(a); if (v) { MASK.re.lastIndex = 0; if (MASK.re.test(v)) { if (!el.hasAttribute('data-mask-' + a)) el.setAttribute('data-mask-' + a, v); el.setAttribute(a, maskText(v)); } } });
      for (const c of el.childNodes) walk(c);
    };
    walk(root);
  }
  const maskObs = new MutationObserver((muts) => {
    if (!MASK.on || MASK.busy) return;
    MASK.busy = true;
    try {
      if (MASK.done.size > 4000) MASK.done.forEach((o, n) => { if (!n.isConnected) MASK.done.delete(n); });
      if (buildMask()) { maskNode(document.body); return; }
      for (const m of muts) { if (m.type === 'characterData') maskNode(m.target); else m.addedNodes.forEach((n) => maskNode(n)); } } finally { MASK.busy = false; }
  });
  function applyMask() {
    document.body.classList.toggle('masked', MASK.on);
    $('btnMask')?.classList.toggle('on', MASK.on); $('btnMask')?.setAttribute('aria-pressed', MASK.on ? 'true' : 'false');
    if ($('btnMask')) $('btnMask').title = MASK.on ? 'Customer names are hidden. Click to show them' : 'Hide customer names (Customer A, B, C…) for screen shares and screenshots';
    if ($('maskPill')) $('maskPill').hidden = !MASK.on;
    if (MASK.on) {
      MASK.busy = true;
      try { buildMask(); maskNode(document.body); } finally { MASK.busy = false; }
      maskObs.observe(document.body, { childList: true, subtree: true, characterData: true });
    } else {
      maskObs.disconnect();
      MASK.done.forEach((orig, node) => { if (node.isConnected) node.nodeValue = orig; });
      MASK.done.clear();
      document.querySelectorAll('[data-mask-title],[data-mask-aria-label]').forEach((el) => ['title', 'aria-label'].forEach((a) => { const v = el.getAttribute('data-mask-' + a); if (v != null) { el.setAttribute(a, v); el.removeAttribute('data-mask-' + a); } }));
    }
  }
  $('btnMask')?.addEventListener('click', () => { MASK.on = !MASK.on; localStorage.setItem('orbit.mask', MASK.on ? 'on' : 'off'); applyMask(); });
  applyMask();
  S.mask = MASK;
  // Read-only handles for newlayout.js (the new layout, 3 Dec 2026): it reads ORBIT's state and calls its existing features
  // Home's "Raise a case" (7 Dec 2026): ServiceNow's blank New Case form on your instance, using the case table from Raise case defaults
  async function newCaseUrl() {
    const s = await api('/api/settings').catch(() => null);
    const inst = String(s?.serviceNow?.instance || '').replace(/^https?:\/\//, '').replace(/\/.*$/, '');
    if (!inst) return null;
    return `https://${inst}/${encodeURIComponent(s?.caseDefaults?.table || 'sn_customerservice_case')}.do?sys_id=-1&sysparm_view=case`;
  }
  // (10 Dec 2026) the openers and alert controls the old top bar's buttons used to carry
  window.ORBIT_PREVIEW = { openSearch, touchedAt, whenLine, openCustomersPage, openEngPage, openMapPage, openCampPage, muteFor, toggleFull, refreshNow, toggleAlerts, toggleSound, S, ENG, HM, hmRows, engThemes, shortLine, QUADS, campaignRows, WHATS_NEW, newCaseUrl, hmChart, loadTech, loadEngagement, renewalsFor, renewalCustomers, tenantFor, daysLeft, allTickets, visibleData, openCustomer, esc, num, custKey, scoreCls,
    notesFor, mutedFor, raiseCase, startPresent, saveNotesPatch, customerNotesCard, mentionRegex, licenceBlock, dedLicenceHtml, caseFor, ago, ageText, openSettings, caseNote, render, openPreview, isDedicated, api, reportLine, orgLabel, improvedSlideHtml, scoreboardSlideHtml };

  paintFull();
  tick();
  loadTrends();
  setInterval(loadTrends, 10 * 60e3);
  setInterval(tick, 4000);
})();
