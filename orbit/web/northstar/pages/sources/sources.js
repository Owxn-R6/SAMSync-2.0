// Sources (admins): the front page, customer connections and source health
/* ============================================================ SOURCES (admin): add customers and connect their platforms, or see each source's own health */
// [key, words]. The keys are the third thing connState gives back (connections.js). A filter with nobody in it is hidden
const SFILT = [['', 'All'], ['ok', 'Connected'], ['fix', 'Needs fixing'], ['todo', 'Needs details'], ['soon', 'Coming'], ['none', 'Nothing connected']];
function srcList() {
  const q = (S.sq || '').trim().toLowerCase(), hit = allCust().filter((c) => (!S.sf || connState(c)[2] === S.sf) && (!q || (c.n + ' ' + c.plats.join(' ')).toLowerCase().includes(q))).sort((a, b) => a.n.localeCompare(b.n));
  return hit.length ? hit.map((c) => { const s = connState(c); return `<button class="crow srow2" style="--av:${avCol(c.n)}" data-act="conn" data-c="${E(c.n)}"><span class="cname">${custBadge(c)}<b>${E(c.n)}</b>${fromSamSync(c) ? '<small class="fromss">SAMSync</small>' : ''}</span><span class="cplats">${platPills(c)}</span><span><span class="pill ${s[0]}">${s[1]}</span></span><span class="chev">›</span></button>`; }).join('') : '<p class="tnone">No customers match.</p>';
}
function redrawSrc() { document.getElementById('slist').innerHTML = srcList(); document.querySelectorAll('[data-sf]').forEach((b) => b.classList.toggle('on', b.dataset.sf === (S.sf || ''))); }
/* Sources opens calm: how adding a customer works, then three doors (S.srcv: null = this front page, 'cust' = customer connections, 'src' = source health,
   'data' = the Data check: what came across from SAMSync, in samsync.js) */
// The steps shown on the front page: [step, what to do]
const SRC_STEPS = [['Find the customer', 'Pick them from SAMSync. Their name and ServiceNow ID come too.'], ['Choose their platforms', 'Snow Atlas, SLM / SPE, Flexera, Xensam: whatever they have.'], ['Connect them', 'In the admin console, under Connections. ORBIT scores each reading it stores.']];
// Only admins reach this page. The service refuses everyone else, whatever the menu shows
function srcFront() {
  const todo = allCust().filter((c) => connState(c)[2] === 'todo').length, fix = allCust().filter((c) => connState(c)[2] === 'fix').length, tiles = srcTiles(), bad = (tiles || []).filter((s) => s.state === 'a').length, sam = OUTSIDE === 'samsync';
  const door = (k, ico, name, what, num, word, flag) => `<button class="door" style="--tc:var(--pink)" data-srcv="${k}"><span class="sico">${ic(ico)}</span><span class="dn"><b class="display">${name}</b><small>${what}</small></span><span class="dnum"><b class="display">${num}</b><small>${word}${flag ? ` · <em>${flag}</em>` : ''}</small></span><span class="chev">›</span></button>`;
  return `<div class="wpage cpage"><div class="ph reveal"><div><div class="eyebrow">Admin only</div><h1 class="display">Sources</h1><p>${sam ? 'Whether each system is sending its data, and what came across from SAMSync' : 'Where customers are added to ORBIT, and their platforms connected'}</p></div></div>
    ${sam ? '' : `<section class="card srchow reveal" style="--i:1"><h2 class="display">Adding a customer</h2><ol>${SRC_STEPS.map(([h, p], n) => `<li><i>${n + 1}</i><div><b>${h}</b><p>${p}</p></div></li>`).join('')}</ol>
      <div class="srcgo"><button class="btn" data-act="conn">＋ Add a customer</button><span class="muted">They show in Customers straight away, marked as being set up.</span></div></section>`}
    <div class="doors srcdoors reveal" style="--i:2">${sam ? '' : door('cust', 'users', 'Customer connections', 'See or change what each one has', allCust().length, 'customers', fix ? `${fix} to fix` : todo ? `${todo} need${todo === 1 ? 's' : ''} details` : '')}${door('src', 'plug', 'Source health', 'Is each system sending ORBIT its data?', tiles ? tiles.length : '', tiles ? 'sources' : 'from the admin console', bad ? `${bad} to check` : '')}${door('data', 'shield', 'Data check', 'What came across from SAMSync, and what is missing', SAMFEED ? samActive().length : '—', SAMFEED ? 'from SAMSync' : 'not next to SAMSync', SAMFEED && !SAMFEED.ok ? 'last read failed' : '')}</div></div>`;
}
function sources() {
  if (!S.srcv) return srcFront();
  if (S.srcv === 'data') return dataCheck();
  if (S.srcv !== 'src' && OUTSIDE === 'samsync') return srcFront();   // customers are added and connected in SAMSync and the admin console there
  const by = S.srcv === 'src', n = (k) => allCust().filter((c) => !k || connState(c)[2] === k).length;
  return `<div class="wpage cpage"><div class="crumb"><button data-srcv="">Sources</button> / ${by ? 'Source health' : 'Customer connections'}</div>
    <div class="ph reveal"><div><h1 class="display">${by ? 'Source health' : 'Customer connections'}</h1><p>${by ? 'Is each system sending ORBIT its data?' : 'Choose a customer to see or change what they have connected'}</p></div>${by ? '' : '<button class="btn q sp" data-act="conn">＋ Add a customer</button>'}</div>${by ? '' : `<p class="mline">Snow Atlas is connected in the admin console${ME.console ? ` (<a href="${E(ME.console)}" target="_blank" rel="noopener noreferrer">Connections</a>)` : ''}. ORBIT scores each reading it stores there.</p>`}
    ${by ? srcHealth()
    : `<div class="tbar reveal" style="--i:1;--tc:var(--pink)"><div class="chips">${SFILT.filter(([k]) => !k || n(k)).map(([k, l]) => `<button data-sf="${k}" class="${(S.sf || '') === k ? 'on' : ''}">${l}<small>${n(k)}</small></button>`).join('')}</div><input class="filter" id="sq" placeholder="Find a customer…" aria-label="Find a customer" value="${E(S.sq || '')}"></div>
      <div class="card wcard reveal" id="slist" style="--i:2">${srcList()}</div>`}</div>`;
}

/* Source health. Next to SAMSync it's what the admin console's connections say (SourceHealth.cs, op sources, admins only), read each time the page opens.
   On a PC it's the made-up SOURCES. A tile: n name, c colour, what, state (g working, a needs a look, off not connected), k the two small figures [number, words] */
let SRCLIVE = null, SRCASK = false;
const SRC_NAMES = { SnowAtlas: 'Snow Atlas', SnowSLM: 'Snow License Manager', FlexeraOne: 'Flexera One', MicrosoftGraph: 'Microsoft 365', FlexeraDocs: 'Flexera release notes', FlexeraCommunity: 'Flexera community cases', CustomRest: 'Other connections' };
function askSources() {
  SRCASK = true;
  api({ op: 'sources' }).then((r) => { SRCASK = false; SRCLIVE = r && r.ok ? r : { ok: false, error: (r && r.error) || "ORBIT couldn't read the admin console's connections." }; if (S.view === 'sources' && S.srcv === 'src') quietDraw(); });
}
// The tiles, or null while they're being read
function srcTiles() {
  if (OUTSIDE !== 'samsync') return SOURCES;
  if (!SRCLIVE || !SRCLIVE.ok || !SRCLIVE.read) return null;
  return SRCLIVE.sources.map((t) => { const n = SRC_NAMES[t.type] || t.type;
    // Not failing but never synced isn't "Healthy": nothing has come across yet (w: waiting)
    return { n, c: SC[n] || 'var(--pink)', state: !t.on ? 'off' : t.failing ? 'a' : t.last ? 'g' : 'w',
      what: !t.on ? 'Turned off in the admin console.' : t.failing ? `${t.failing} of ${plural(t.on, 'connection')} failing. Check it in the admin console.` : t.last ? `${plural(t.on, 'connection')} working.` : `Connected, not synced yet.`,
      k: [[String(t.on), t.on === 1 ? 'connection on' : 'connections on'], [t.last ? ago(t.last) : 'never', 'last sync']] }; });
}
const srcTile = (s, i) => `<section class="card tile reveal" style="--i:${i + 1}"><div class="h"><span class="dot" style="background:${s.c};width:10px;height:10px"></span><b>${E(s.n)}</b><span class="pill ${s.state === 'off' || s.state === 'w' ? '' : s.state}">${{ g: 'Healthy', a: 'Needs attention', w: 'Connected', off: 'Not connected' }[s.state]}</span></div><p>${s.what}</p><div class="k">${s.k.map((k) => `<div><b>${E(k[0])}</b>${k[1]}</div>`).join('')}</div></section>`;
function srcHealth() {
  if (OUTSIDE === 'samsync' && !SRCLIVE && !SRCASK) askSources();
  const t = srcTiles(), say = (m) => `<section class="card reveal" style="--i:1"><p class="hint">${m}</p></section>`;
  if (t) return t.length ? `<div class="tiles">${t.map(srcTile).join('')}</div>` : say('There are no connections in the admin console yet.');
  return say(!SRCLIVE ? "Reading the admin console's connections…" : !SRCLIVE.ok ? E(SRCLIVE.error) : "ORBIT isn't allowed to read the admin console's connections yet.");
}
