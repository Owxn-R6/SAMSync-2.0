// SAM Technical: the four parts of a customer's technical health, as pictures. Devices, Extender, Connectors and Agents, always in that order
/* The list of customers (team-page.js) and one customer's page (pages/customer/customer-page.js) both draw from here, so they can't disagree. On the list they show who needs help with what. On a customer, pressing one shows all of it.
   Nothing here works out a score, and nothing is guessed: x is a customer's reading (c.th), written by TechHealth.cs. When something wasn't read, it says so.
   k is the colour everywhere: r needs help, a needs a look, g fine, no there's nothing to show. Everything starts with hp-, styled in styles/health-parts.css */

const HP_ART = { dev: '<rect x="3" y="4" width="14" height="9.5" rx="1.8"/><path d="M1.5 16.500h17"/>', ext: '<rect x="3" y="3" width="14" height="6" rx="1.8"/><rect x="3" y="11" width="14" height="6" rx="1.8"/><path d="M6 6h.01M6 14h.01"/>', con: '<path d="M7 2.500v4M13 2.500v4M4.500 6.500h11v3a5.500 5.500 0 0 1-11 0zM10 15v3"/>', ag: '<path d="M10 2.200 16.500 5v4.700c0 4-2.700 6.800-6.500 8.100-3.800-1.300-6.500-4.100-6.500-8.100V5z"/><path d="m7.300 10 2 2 3.500-3.800"/>',
  sow: '<path d="M5 2.500h7l3.500 3.500v11.500H5z"/><path d="M12 2.500V6h3.500M7.500 10h5M7.500 13.300h3.500"/>',
  new: '<circle cx="10" cy="10" r="7.200"/><path d="M10 6v4.300l2.800 1.700"/>',
  g: '<path d="m4.500 10.500 3.700 3.700 7.300-8"/>', r: '<path d="m5.500 5.500 9 9M14.500 5.500l-9 9"/>', a: '<path d="M10 4.500v7M10 15.200v.2"/>', no: '<path d="M6 10h8"/>',
  Windows: '<rect x="3" y="3.500" width="6" height="6" rx="1"/><rect x="11" y="3.500" width="6" height="6" rx="1"/><rect x="3" y="11.500" width="6" height="6" rx="1"/><rect x="11" y="11.500" width="6" height="6" rx="1"/>', 'Windows Server': '<rect x="3" y="3" width="14" height="6" rx="1.500"/><rect x="3" y="11" width="14" height="6" rx="1.500"/><path d="M6 6h.01M6 14h.01M10 6h4M10 14h4"/>', Mac: '<rect x="4" y="4" width="12" height="8.500" rx="1.500"/><path d="M2 16h16"/>', Linux: '<rect x="2.500" y="4" width="15" height="12" rx="2"/><path d="m6 8 2.500 2L6 12M10.500 12.500H14"/>', Unix: '<rect x="4" y="2.500" width="12" height="15" rx="2"/><path d="M7 6.500h6M7 9.500h6M10 14h.01"/>', Other: '<rect x="3" y="4" width="14" height="12" rx="2"/><path d="M8.300 8.300a1.800 1.800 0 1 1 2.400 1.700c-.5.200-.7.500-.7 1M10 13.300v.1"/>' };
const hpIc = (k) => `<svg class="hp-i" viewBox="0 0 20 20" aria-hidden="true">${HP_ART[k]}</svg>`;
const HP_PARTS = [['dev', 'Devices'], ['ext', 'Extender'], ['con', 'Connectors'], ['ag', 'Agents']];
const hpNum = (v) => Number(v || 0).toLocaleString('en-GB'), hpMany = (v, w) => `${hpNum(v)} ${w}${+v === 1 ? '' : 's'}`;
const hpWorst = (l) => ['r', 'a', 'g'].find((k) => l.includes(k)) || 'no';
const hpNeeds = (p) => p.k === 'r' || p.k === 'a';
// Why a part has nothing in it: there's nothing set up, there are no devices, or Snow Atlas wouldn't let ORBIT read it. TechHealth.cs says which in the part's note
const hpNone = (x, key) => { const t = thPart(x, key).note || ''; return /not counted/i.test(t) ? ['None', 'Nothing set up'] : [/no devices/i.test(t) ? 'No devices' : 'Not read', t || 'Not read yet']; };
const hpSeg = (l) => `<span class="hp-seg" aria-hidden="true">${(l.length > 12 ? l.slice(0, 12) : l).map((k) => `<i class="${k}"></i>`).join('')}</span>`;
// A bar with its lit tip, and a mark where they should be
const hpBar = (v, k, at) => `<span class="hp-bar hbar"><i class="fill ${k}" style="width:${Math.max(0, Math.min(100, v))}%"></i>${at ? `<u style="left:${at}%"></u>` : ''}</span>`;

/* ---------- devices ---------- */
const hpDevK = (x) => { const p = thPart(x, 'coverage'), late = (x.fixes || []).find((f) => /^arriving\|/.test(f.key || '')); return hpWorst([p.got == null ? 'no' : x.reportingPct >= x.target ? 'g' : lvl((100 * p.got) / p.max), late ? (late.level === 'red' ? 'r' : 'a') : 'no']); };
const hpShort = (x) => Math.max(0, Math.ceil((x.devices * x.target) / 100) - x.reporting);

/* ---------- Extenders ---------- */
// behind comes from TechHealth.cs. Two releases or more is worth a job, the same as the score has it. One behind is still fine
function hpExt(e) {
  if (e.disabled) return { e, k: 'no', say: 'Switched off' };
  const s = String(e.status || ''), state = e.state || (/error|stopped/i.test(s) ? 'red' : /warning|started/i.test(s) ? 'amber' : 'green');
  if (state === 'red') return { e, k: 'r', say: /error|stopped/i.test(s) ? 'Stopped' : 'Gone quiet' };
  if (state === 'amber') return { e, k: 'a', say: 'Warning' };
  return e.behind > 1 ? { e, k: 'a', say: `${e.behind} behind`, old: true } : { e, k: 'g', say: 'Running' };
}
const hpExts = (x) => (x.extenders || []).map(hpExt).sort((a, b) => 'ragno'.indexOf(a.k) - 'ragno'.indexOf(b.k));

/* ---------- connectors ---------- */
// TechHealth.cs has already decided which ones aren't working, and raised a problem for each, so this only looks for it
const hpCons = (x) => (x.connectors || []).filter((q) => !q.archived).map((q) => { const f = (x.fixes || []).find((v) => v.key === 'connector|' + q.name); return { q, f, k: f ? (f.level === 'red' ? 'r' : 'a') : 'g' }; }).sort((a, b) => 'rag'.indexOf(a.k) - 'rag'.indexOf(b.k) || String(a.q.name).localeCompare(b.q.name));

/* ---------- agents ---------- */
// What AgentSystems.cs says about each agent on each operating system, as a colour: g the newest, l fine for now, s as new as that system can go, a behind, x losing support
const HP_AT = { newest: 'g', current: 'l', limit: 's', behind: 'a', ending: 'x' };
const HP_KEY = [['g', 'On the newest'], ['l', 'Fine for now'], ['s', 'As new as it can go'], ['a', 'Behind'], ['x', 'Losing support']];
// { l: a line for each operating system, n: devices read, good: where they should be, move: to upgrade, lose: losing support, stuck: can't go any further, by: devices for each colour }
function hpAgents(x) {
  // A reading saved before 25 Dec 2026 doesn't say which system each device is on, so everything is one line
  const from = (x.agentSystems || []).length ? x.agentSystems : (x.agentVersions || []).length ? [{ name: 'Every device', family: '', best: x.latestAgent || null, versions: x.agentVersions.map((v) => ({ version: v.version, devices: v.devices, support: v.support, at: v.support !== 'supported' ? 'ending' : v.current === 'current' ? 'current' : 'behind' })) }] : [];
  const l = from.map((s) => { const vs = (s.versions || []).map((v) => ({ v: v.version, d: v.devices, k: HP_AT[v.at] || 'l', over: v.support !== 'supported' })), sum = (f) => vs.filter(f).reduce((t, v) => t + v.d, 0);
    return { name: s.name, family: s.family, best: s.best, vs, n: sum(() => true), move: sum((v) => v.k === 'a' || v.k === 'x'), lose: sum((v) => v.over), stuck: sum((v) => v.k === 's') }; });
  const add = (f) => l.reduce((t, r) => t + f(r), 0), n = add((r) => r.n), move = add((r) => r.move);
  return { l, n, move, good: n - move, lose: add((r) => r.lose), stuck: add((r) => r.stuck), by: HP_KEY.map(([k]) => [k, add((r) => r.vs.filter((v) => v.k === k).reduce((t, v) => t + v.d, 0))]).filter((b) => b[1]) };
}
const hpSplit = (by, cls = '') => `<span class="hp-split ${cls}" aria-hidden="true">${by.map(([k, d]) => `<i class="k-${k}" style="flex:${d}"></i>`).join('')}</span>`;

/* ---------- the four together: k the colour, v the big words, s the small ones, pic the picture ---------- */
function hpParts(x) {
  const dk = hpDevK(x), ex = hpExts(x), on = ex.filter((e) => e.k !== 'no'), xk = hpWorst(on.map((e) => e.k)), xb = on.find((e) => e.k === xk), co = hpCons(x), ck = hpWorst(co.map((q) => q.k)), okc = co.filter((q) => q.k === 'g').length, bad = co.filter((q) => q.k === 'r').length, a = hpAgents(x), pa = a.n ? Math.floor((100 * a.good) / a.n) : 0, late = (x.fixes || []).find((f) => /^arriving\|/.test(f.key || ''));
  const nx = hpNone(x, 'extenders'), nc = hpNone(x, 'connectors'), na = hpNone(x, 'agents'), nd = hpNone(x, 'coverage');
  return {
    dev: x.reportingPct == null ? { k: 'no', v: nd[0], s: nd[1], pic: hpSeg(['no']) } : { k: dk, v: `${repPct(x)}%`, s: late ? fixWrong(late, x) : hpShort(x) ? `${hpNum(hpShort(x))} more to reach ${x.target}%` : `Over their ${x.target}% target`, pic: hpBar(x.reportingPct, dk, x.target) },
    ext: on.length && thPart(x, 'extenders').got != null ? { k: xk, v: xk === 'g' ? (on.length > 1 ? `${on.length} running` : 'Running') : xb.say, s: xk === 'g' ? (xb.e.release ? `On ${E(xb.e.release)}` : 'All working') : `${E(xb.e.name)}${xb.old && x.latestExtender ? `, should be ${E(x.latestExtender)}` : ''}`, pic: hpSeg(on.map((e) => e.k)) } : { k: 'no', v: nx[0], s: E(nx[1]), pic: hpSeg(['no']) },
    con: co.length && thPart(x, 'connectors').got != null ? { k: ck, v: `${okc} of ${co.length}`, s: bad ? `${bad} not working` : co.length > okc ? `${co.length - okc} to look at` : 'All working', pic: hpSeg(co.map((q) => q.k)) } : { k: 'no', v: nc[0], s: E(nc[1]), pic: hpSeg(['no']) },
    ag: a.n ? { k: a.lose ? 'r' : pa >= 90 ? 'g' : 'a', v: `${pa}%`, s: a.move ? `${hpNum(a.move)} to upgrade` : 'All where they should be', pic: hpSplit(a.by) } : { k: 'no', v: na[0], s: E(na[1]), pic: hpSeg(['no']) },
  };
}

/* ---------- everybody: the four at the top of the list. l is their readings ---------- */
// [part, words, big number, small words, how full its bar is, how many customers need help with it]
function hpAll(l) {
  const add = (f) => l.reduce((s, x) => s + f(x), 0), per = (a, b) => (b ? Math.floor((100 * a) / b) : 0), read = l.filter((x) => x.reportingPct != null), dev = read.reduce((s, x) => s + x.devices, 0), rep = read.reduce((s, x) => s + x.reporting, 0);
  const ex = l.flatMap((x) => hpExts(x).filter((e) => e.k !== 'no')), co = l.flatMap(hpCons), okx = ex.filter((e) => e.k === 'g').length, okc = co.filter((q) => q.k === 'g').length, n = add((x) => hpAgents(x).n), good = add((x) => hpAgents(x).good), parts = l.map(hpParts), help = (p) => parts.filter((q) => hpNeeds(q[p])).length;
  return [['dev', 'Devices checking in', dev ? `${per(rep, dev)}%` : '–', dev ? `${hpNum(rep)} of ${hpNum(dev)}` : 'Nothing read yet', per(rep, dev), help('dev')], ['ext', 'Extenders healthy', ex.length ? `${okx} of ${ex.length}` : '–', ex.length ? 'running well' : 'Nothing read yet', per(okx, ex.length), help('ext')],
    ['con', 'Connectors working', co.length ? `${okc} of ${co.length}` : '–', co.length ? 'that are set up' : 'Nothing read yet', per(okc, co.length), help('con')], ['ag', 'Agents up to date', n ? `${per(good, n)}%` : '–', n ? (n > good ? `${hpNum(n - good)} to upgrade` : 'All where they should be') : 'Nothing read yet', per(good, n), help('ag')]];
}
const hpTiles = (l, now) => hpAll(l).map(([p, t, v, s, pc, bad]) => `<button class="card hp-t ${now === p ? 'on' : ''}" data-tf="${p}" aria-pressed="${now === p}"><span class="hp-h">${hpIc(p)}${t}</span><b class="display">${v}</b><small>${s}</small>${hpBar(pc, pc >= 90 ? 'g' : pc >= 60 ? 'a' : 'r')}<em>${bad ? `<b>${bad}</b> ${bad === 1 ? 'customer needs' : 'customers need'} help` : `${hpIc('g')}Nobody needs help`}</em></button>`).join('');

/* ---------- a customer on the list ---------- */
// The ring: today's score, with where they could get to showing faintly behind it. SPEED: two plain circles, because there can be a hundred of these
function hpRing(x) {
  if (x.score == null) return '<span class="hp-ring none"><b>–</b></span>';
  const C = 2 * Math.PI * 25, to = (reachOf(x) || x).score, at = (v) => `stroke-dasharray="${C.toFixed(1)}" stroke-dashoffset="${(C * (1 - v / 100)).toFixed(1)}"`, a = (2 * Math.PI * x.score) / 100;
  return `<span class="hp-ring ${thBand(x)}" title="${x.score} now${to > x.score ? `, and ${to} with everything fixed` : ''}"><svg viewBox="0 0 60 60" aria-hidden="true"><circle class="bg" cx="30" cy="30" r="25"/><circle class="to" cx="30" cy="30" r="25" ${at(to)}/><circle class="now" cx="30" cy="30" r="25" ${at(x.score)}/><circle class="tip" cx="${(30 + 25 * Math.cos(a)).toFixed(1)}" cy="${(30 + 25 * Math.sin(a)).toFixed(1)}" r="3"/></svg><b class="display">${x.score}</b></span>`;
}
const hpWeek = (x) => { const d = sinceWeek(x); return d == null ? (x.score == null ? 'Too little could be read' : 'First week') : d ? `<i class="${d > 0 ? 'g' : 'r'}">${d > 0 ? '▲' : '▼'} ${Math.abs(d)}</i> this week` : 'Same as last week'; };
const hpHot = (c) => { const h = hotOf(c); return h ? `<span class="hp-hot" title="${E(hotSays(h))}">${FLAME}HOT</span>` : ''; };
// now: the part picked at the top, so it stands out, and it's the one that's open when the page opens
function hpCard(c, now) {
  const x = c.th, p = hpParts(x);
  return `<button class="hp-c ${thBand(x) || 'no'} ${hotOf(c) ? 'hot' : ''}" style="--av:${avCol(c.n)}" data-c="${E(c.n)}" data-open="1" data-hpart="${now || ''}"><span class="hp-ch">${custBadge(c)}<span><b>${E(c.n)}</b><small>${hpHot(c)}<span>${hpWeek(x)}</span></small></span>${hpRing(x)}</span>
    <span class="hp-cg">${HP_PARTS.map(([q, t]) => `<span class="${p[q].k} ${now === q ? 'on' : ''}" title="${t}: ${p[q].v}. ${p[q].s}"><small>${hpIc(q)}${t}</small><b>${p[q].v}</b>${p[q].pic}</span>`).join('')}</span></button>`;
}

/* ---------- one customer: the four as buttons, and the one that's open ---------- */
// Which part is open, and whose. It starts on whatever needs help most
let HP_AT_PART = { n: '', p: '' };
const hpOpen = (c, p) => { if (HP_AT_PART.n !== c.n || !HP_AT_PART.p || (HP_AT_PART.p === 'sow' && !soList(c))) HP_AT_PART = { n: c.n, p: ['r', 'a'].map((k) => ['ext', 'con', 'dev', 'ag'].find((q) => p[q].k === k)).find(Boolean) || 'dev' }; return HP_AT_PART.p; };
// The SOW is a fifth, once ORBIT can read them (sow.js)
const hpTabs = (c) => { const p = hpParts(c.th), at = hpOpen(c, p), sow = !!soList(c); if (sow) p.sow = soTile(c); return [...HP_PARTS, ...(sow ? [['sow', 'In the SOW']] : [])].map(([q, t]) => `<button class="card hp-p ${p[q].k} ${q === at ? 'on' : ''}" data-hp="${q}" aria-pressed="${q === at}"><span class="hp-h">${hpIc(q)}${q === 'ext' && (c.th.extenders || []).length > 1 ? 'Extenders' : t}<i>${hpIc(p[q].k)}</i></span><b class="display">${p[q].v}</b><small title="${p[q].s}">${p[q].s}</small>${p[q].pic}</button>`).join(''); };
const hpBox = (t, side, html) => `<section class="card hp-x"><header><h2>${t}</h2><p>${side}</p></header>${html}</section>`;

// When each device last checked in. Every device is in exactly one of these. seen comes from Snapshot() in SnowAtlas.cs
function hpDevices(c) {
  const x = c.th, s = x.seen || {}, no = x.devices - x.reporting, pc = repPct(x), over = (x.old90 || 0);
  if (x.reportingPct == null) return hpBox('Devices', '', `<p class="cl-none">${E(hpNone(x, 'coverage')[1])}</p>`);
  const age = s[7] != null && s[14] != null && s[30] != null ? [['Last 7 days', s[7], 'g'], ['8 to 14 days ago', s[14] - s[7], 'a1'], ['15 to 30 days ago', s[30] - s[14], 'a2'], ['Over 30 days ago', x.devices - s[30], 'r']] : [[`Last ${x.days || 7} days`, x.reporting, 'g'], ['Before that', no, 'a2']];
  return hpBox('Devices', `<b>${hpNum(x.devices)}</b> in ${E(x.platform || 'Snow Atlas')}`, `<div class="hp-two"><div class="g"><b class="display">${hpNum(x.reporting)}</b><span>Checking in<small>${pc}%, in the last ${x.days || 7} days</small></span></div><div class="${no ? hpDevK(x) : 'g'}"><b class="display">${hpNum(no)}</b><span>Gone quiet<small>${100 - pc}%, nothing in the last ${x.days || 7} days</small></span></div></div>
    <div class="hp-age"><span role="img" aria-label="${age.map((v) => `${hpNum(v[1])}, ${v[0].toLowerCase()}`).join('. ')}">${age.filter((v) => v[1] > 0).map(([t, n, k]) => `<i class="d-${k}" style="flex:${n}" title="${t}: ${hpNum(n)}"></i>`).join('')}</span><u style="left:${x.target}%"><em>Target ${x.target}%</em></u></div>
    <div class="hp-key">${age.map(([t, n, k]) => `<span><i class="d-${k}"></i><b>${hpNum(n)}</b><small>${t}</small></span>`).join('')}</div>
    <footer><span>${E(thPart(x, 'arriving').note || 'Newest scan not known')}</span><span>To reach the target <b>${hpShort(x) ? `${hpNum(hpShort(x))} more` : 'Already there'}</b></span>${over ? `<span>Not seen for 90 days <b>${hpNum(over)}</b></span>` : ''}</footer>`);
}

// Every release in order, with where they are and where they should be. extenderReleases is Flexera's own list, from agent-lifecycle.json
const hpMinor = (v) => String(v || '').split('.').slice(0, 2).join('.'), hpOrder = (v) => { const [a, b] = hpMinor(v).split('.').map((n) => parseInt(n, 10) || 0); return a * 1000 + b; };
const hpMonth = (d) => (d ? new Date(d + 'T00:00:00Z').toLocaleDateString('en-GB', { month: 'short', year: 'numeric', timeZone: 'UTC' }) : '');
function hpTrack(x, e) {
  if (!e.release || !x.latestExtender) return '';
  const all = new Map((x.extenderReleases || []).map((r) => [hpMinor(r.release), r.day])); [e.release, x.latestExtender].forEach((v) => { if (!all.has(hpMinor(v))) all.set(hpMinor(v), ''); });
  const l = [...all].sort((a, b) => hpOrder(a[0]) - hpOrder(b[0])).filter((r) => hpOrder(r[0]) <= hpOrder(x.latestExtender) || r[0] === hpMinor(e.release)), at = l.findIndex((r) => r[0] === hpMinor(e.release)), last = l.findIndex((r) => r[0] === hpMinor(x.latestExtender)), from = Math.max(0, Math.min(at, l.length - 5));
  return `<ol class="hp-rel">${l.slice(from).map(([v, d], i) => { const n = from + i; return `<li class="${n === at ? 'at' : ''} ${n > at && n <= last ? 'miss' : ''} ${n === last ? 'last' : ''}"><i></i><b>${E(v)}</b><small>${n === at ? (at >= last ? 'On the newest' : "They're here") : n === last ? 'Should be here' : hpMonth(d)}</small></li>`; }).join('')}</ol>`;
}
function hpExtenders(c) {
  const x = c.th, l = hpExts(x); if (!l.length) return hpBox('Extender', '', `<p class="cl-none">${E(hpNone(x, 'extenders')[1])}</p>`);
  const one = ({ e, k, say, old }) => `<div class="hp-e ${k}"><div class="hp-eh"><i>${hpIc(k)}</i><span><b>${E(e.name || 'Extender')}</b><small>${old ? 'Running, on an old release' : say === 'Warning' ? 'Running with a warning' : say}</small></span><span><b class="display">${e.behind ? `${hpNum(e.behind)} behind` : e.behind === 0 ? 'Newest' : e.release ? E(e.release) : 'Not known'}</b><small>${e.lastHeartbeat ? `Last heard ${ago(e.lastHeartbeat)}` : 'Never heard from'}</small></span></div>${hpTrack(x, e)}</div>`;
  return hpBox(l.length > 1 ? 'Extenders' : 'Extender', x.latestExtender ? `Newest is <b>${E(x.latestExtender)}</b>` : '', `<div class="hp-el">${l.map(one).join('')}</div>`);
}

// The ones that aren't working first, each with what it says and its case. Snow Atlas doesn't give a connector's version, so it isn't made up
function hpConnectors(c) {
  const x = c.th, l = hpCons(x); if (!l.length) return hpBox('Connectors', '', `<p class="cl-none">${E(hpNone(x, 'connectors')[1])}</p>`);
  const n = (k) => l.filter((q) => q.k === k).length, sum = [['r', 'not working'], ['a', 'to look at'], ['g', 'working']].filter(([k]) => n(k)).map(([k, t]) => `<span class="hp-n ${k}"><i></i><b>${n(k)}</b> ${t}</span>`).join('');
  const one = ({ q, k, f }) => { const hosted = q.kind === 'Container', kase = f && caseFor(c, f.key), who = kase && !kase.closedAt;
    return `<article class="hp-q ${k}"><header><i>${hpIc(k)}</i><div><b>${E(q.name)}</b><small>${{ r: 'Not working', a: 'Needs a look', g: 'Working' }[k]}</small></div></header>
      <dl><div><dt>Type</dt><dd>${hosted ? 'Container' : 'Cloud'}</dd></div><div><dt>Version</dt><dd>Not given</dd></div><div><dt>${k === 'g' ? 'Synced' : 'Last synced'}</dt><dd>${q.lastSync ? ago(q.lastSync) : hosted ? E(q.sync || 'Not given') : 'Never'}</dd></div></dl>
      ${k === 'g' ? '' : `<p>${E(q.message || fixWrong(f, x))}</p><div class="hp-qa">${who ? `<small>${hpHas(kase)}</small>` : hpRaise(c, f)}</div>`}</article>`; };
  return hpBox('Connectors', sum, `<div class="hp-ql">${l.map(one).join('')}</div>`);
}

// Each operating system: what it's on now, and the newest it can run. best: '' means Flexera makes no agent for it, and nothing at all means the name doesn't say enough to tell
function hpAgentsBox(c) {
  const x = c.th, a = hpAgents(x); if (!a.n) return hpBox('Agents', '', `<p class="cl-none">${E(hpNone(x, 'agents')[1])}</p>`);
  const fams = ['Windows', 'Windows Server', 'Mac', 'Linux', 'Unix', 'Other'].map((t) => [t, a.l.filter((r) => r.family === t).reduce((s, r) => s + r.n, 0)]).filter(([t, n]) => n || (t !== 'Other' && t !== 'Unix')), some = x.agentsChecked && x.agentsChecked < x.devices;
  const end = (r) => (r.move ? ['a', `${hpNum(r.move)} to upgrade`] : r.stuck ? ['no', 'As new as it can go'] : ['g', 'All good']);
  const row = (r) => { const [k, say] = end(r); return `<div class="hp-a"><span><b>${E(r.name)}</b><small>${hpMany(r.n, 'device')}</small></span>
    <span class="hp-am">${hpSplit(r.vs.map((v) => [v.k, v.d]), 'big')}<span class="hp-av">${r.vs.map((v) => `<em class="k-${v.k}"><i></i><b>${E(v.v)}</b> ${hpNum(v.d)}</em>`).join('')}</span></span><span class="hp-to" aria-hidden="true">→</span>
    <span class="hp-ab"><b class="display">${r.best ? E(r.best) : r.best === '' ? 'None' : '?'}</b><small>${r.best === x.latestAgent ? 'the newest' : r.best ? 'the newest it can run' : r.best === '' ? 'too old for an agent' : 'check which it can run'}</small></span>
    <span class="hp-aw ${r.lose ? 'r' : k}"><b>${k === 'g' ? hpIc('g') : ''}${say}</b>${r.lose ? `<small>${hpNum(r.lose)} losing support</small>` : ''}</span></div>`; };
  return hpBox('Agents', a.move ? `<b>${hpNum(a.move)}</b> of ${hpNum(a.n)} to upgrade` : 'Every device is where it should be', `${a.l.some((r) => r.family) ? `<div class="hp-fam">${fams.map(([t, n]) => `<div class="${n ? '' : 'none'}">${hpIc(t)}<span><small>${t === 'Windows Server' ? 'Servers' : t}</small><b class="display">${n ? hpNum(n) : 'None'}</b></span>${n ? `<em>${Math.max(1, Math.round((100 * n) / a.n))}%</em>` : ''}</div>`).join('')}</div>` : ''}
    <div class="hp-a hd"><span>Operating system</span><span>On now</span><span></span><span>Should be on</span><span></span></div>${a.l.map(row).join('')}<footer>${HP_KEY.filter(([k]) => a.by.some((b) => b[0] === k)).map(([k, t]) => `<em class="k-${k}"><i></i>${t}</em>`).join('')}${some ? `<span>From the ${hpNum(x.agentsChecked)} devices ${E(x.platform || 'Snow Atlas')} gave a version for</span>` : ''}${(x.agentVersions || []).filter((v) => v.support !== 'supported' && v.supportLabel).map((v) => `<span>${E(v.version)}<b>${E(v.supportLabel)}</b></span>`).join('')}</footer>`);
}
const hpPart = (c) => ({ dev: hpDevices, ext: hpExtenders, con: hpConnectors, ag: hpAgentsBox, sow: soBox }[hpOpen(c, hpParts(c.th))](c));

/* ---------- where they are now, where they could be, and what's stopping them ---------- */
// The line under their name: who to talk to. What's wrong is right below it, so it isn't said twice
const hpFacts = (c) => { const p = c.contacts[0], l = [c.am && `Account manager <b>${E(c.am)}</b>`, p && p[0] && `${E(p[1] || 'Contact')} <b>${E(p[0])}</b>`].filter(Boolean); return l.length ? `<p class="hp-facts">${l.map((s) => `<span>${s}</span>`).join('')}</p>` : ''; };
// The score with what's ticked done, or with all of it done when nothing is ticked
const hpWith = (c) => (ticked(c).length ? custScore(c).score : reachOf(c.th).score);
const hpWithSay = (c) => (ticked(c).length ? 'With what you ticked' : "Once it's all fixed");
function hpNow(c) {
  const x = c.th, to = hpWith(c), up = to - x.score, more = reachOf(x).score > x.score, ring = (v, cls) => `<div class="cl-ring ${cls}" data-v="${v}"><svg viewBox="0 0 200 200" aria-hidden="true">${ringArt(v)}</svg><div><b class="display">${v}</b></div></div>`;
  return `<section class="card hp-now ${thBand(x)}"><div class="hp-r"><div>${ring(x.score, '')}<b>Now</b><small>${hpWeek(x)}</small><button class="btn sm q why-btn" data-why aria-haspopup="dialog">Why this score?</button>${helpTip('the health score', HEALTH_HELP)} ${riskBtn(c)}</div>${more ? `<div class="hp-gain"><em>${up ? '+' + up : 'Same'}</em><svg viewBox="0 0 50 14" aria-hidden="true"><path d="M2 7h44M40 2l6 5-6 5"/></svg></div><div>${ring(to, 'with')}<b>With our help</b><small id="hpwith">${hpWithSay(c)}</small></div>` : ''}</div>${x.capped ? `<p class="hp-cap">Stays at 74 until ${x.target}% of devices check in</p>` : ''}<div id="hpsoon">${soonLine(c)}</div></section>`;
}
/* ---------- "what is this" (issue #678). KEEP IN STEP with the weights and bands in TechHealth.cs ---------- */
const HEALTH_HELP = 'Out of 100: green is 75 or more, amber 50 to 74, red under 50. It stays below green while reporting is under target. "Why this score?" shows each check.';
const CHECK_HELP = {
  coverage: 'The share of active devices that scanned in the reporting window, compared with the customer\'s check-in target.',
  arriving: 'Whether new scans are still coming in. Full points within 24 hours, half within 72.',
  extenders: 'Whether the customer\'s Snow Extenders are running properly. Left out if they have none.',
  connectors: 'Whether their SaaS and cloud connectors are working and syncing. Left out if they have none.',
  agents: 'The share of devices on a current Snow agent version.',
};
/* ---------- why this score: each check's points, and what moved it since last week. It only reads what TechHealth.cs worked out ---------- */
// The section of their page behind each check: [which of the four, what the link says]
const WHY_AT = { coverage: ['dev', 'See their devices'], arriving: ['dev', 'See their devices'], extenders: ['ext', 'See their Extenders'], connectors: ['con', 'See their connectors'], agents: ['ag', 'See their agents'] };
// From the same day as the arrow under the ring: the last score saved before this Monday (past.week in OrbitStore.cs)
function whyWeek(c, v = custView()) {
  if (!v.hist) return v.miss || 'Reading their saved scores…';
  const l = trailDays(c, v.hist), today = dayNo(ukDate.format(new Date())), monday = dayOn(today - ((new Date(dayOn(today)).getUTCDay() + 6) % 7));
  let a = l.length - 1, b = a; while (a >= 0 && l[a].d >= monday) a--; while (b > a && !l[b].p) b--;
  if (a < 0) return 'Nothing saved from before this week to compare with.';
  const by = l[l.length - 1].s - l[a].s, why = b > a ? trailWhy(l, a, b, c.th.parts) : '', moved = by ? `${by > 0 ? 'Up' : 'Down'} ${Math.abs(by)} since last week` : 'Same score as last week';
  if (!why) return by ? `${moved}. The saved days don't say which check moved it.` : `${moved}.`;
  return `${moved}${by ? ' because' : ', though'} ${why.replace(/\.$/, '')}.`;
}
function whyBody(c) {
  const x = c.th, parts = x.parts || [], on = parts.filter((p) => p.got != null), max = on.reduce((s, p) => s + p.max, 0), got = +on.reduce((s, p) => s + p.got, 0).toFixed(1);
  const row = (p) => {
    const no = p.got == null, met = !no && p.got >= p.max, at = WHY_AT[p.key];
    return `<li class="${no ? 'no' : met ? 'g' : p.got ? 'a' : 'r'}"><div><b>${E(p.name)}</b>${CHECK_HELP[p.key] ? helpTip(p.name, CHECK_HELP[p.key]) : ''}<em>${no ? 'Not counted' : met ? 'Met' : 'Not met'}</em></div>
      <p>${no ? `Worth ${p.max} points, left out of this score` : `${+p.got} of ${p.max} points · ${Math.round((100 * p.max) / max)}% of the score`}</p>${p.note ? `<small>${E(p.note)}</small>` : ''}${at ? `<button data-why-at="${at[0]}">${at[1]}<span aria-hidden="true"> ›</span></button>` : ''}</li>`;
  };
  return `<header><h2 id="why-h">Why ${E(c.n)} scores ${x.score}</h2><button class="btn sm q" data-why-x autofocus>Close</button></header>
    <p>${got} of the ${max} points measured${max === 100 ? '' : ', scaled up to 100'}.${x.capped ? ` Held at 74 until ${x.target}% of devices check in.` : ''}</p>
    <p class="why-week"><span id="why-week">${E(whyWeek(c))}</span>${x.samplePast ? smp() : ''}</p><ul>${parts.map(row).join('')}</ul>`;
}
const whyShut = (how) => document.getElementById('why')?.close(how);
function whyOpen(c) {
  const d = document.createElement('dialog'); d.id = 'why'; d.className = 'why hp'; d.setAttribute('aria-labelledby', 'why-h'); d.innerHTML = whyBody(c);
  // The page may have been drawn again underneath, so the button is found again. Following a link goes there instead
  d.addEventListener('close', () => { d.remove(); if (d.returnValue !== 'go') document.querySelector('[data-why]')?.focus(); });
  document.body.append(d); d.showModal();
}
// The score's ring opens it too, for a mouse. The button is the way in from the keyboard
document.addEventListener('click', (e) => {
  if (e.target.closest('[data-why], .hp-r .cl-ring:not(.with)')) { if (!document.getElementById('why')) whyOpen(find(S.cust)); return; }
  if (e.target.id === 'why' || e.target.closest('[data-why-x]')) { whyShut(); return; }   // e.target is the dialog itself only outside its box
  const at = e.target.closest('[data-why-at]'); if (!at) return; whyShut('go');
  const tile = document.querySelector(`[data-hp="${at.dataset.whyAt}"]`); if (!tile) return; tile.click(); tile.focus({ preventScroll: true }); tile.scrollIntoView({ block: 'start', behavior: calm() ? 'auto' : 'smooth' });
});
// Something was ticked: the second ring and the number between them move to match
function hpMoved(c) { const to = hpWith(c), up = to - c.th.score, g = document.querySelector('.hp-gain em'), s = document.getElementById('hpwith'); ringTo(to); if (g) g.textContent = up ? '+' + up : 'Same'; if (s) s.textContent = hpWithSay(c); }
// Where this came from and when, so nobody has to ask how fresh it is, then anything worth knowing that isn't in the score
const hpSrc = (c) => { const x = c.th, d = caseTime(x.checkedAt); return `<p class="hp-src">${d ? `<span>${hpIc('g')}Read from ${E(x.platform || 'Snow Atlas')} ${ago(x.checkedAt)}</span>` : ''}${x.serviceNowId ? `<span>${hpIc('g')}Cases from ServiceNow</span>` : ''}${thAside(x).map((s) => `<span>${E(s)}</span>`).join('')}</p>`; };
// Who has a case, in words
const hpWho = (k) => { const who = k.assignedTo || k.who; return who ? (who === ME.name ? 'You have it' : `${E(who)} has it`) : 'Nobody has picked it up'; };
const hpHas = (k) => `${hpWho(k)}, ${snLink(k)}`;
const hpRaise = (c, f) => (f && canRaise() && f.key && mayRaise(c, f.key) && !askedFor(c, f.key) ? `<button class="btn sm q" data-act="raisefix" data-c="${E(c.n)}" data-k="${E(f.key)}">${caseFor(c, f.key) ? 'Raise again' : 'Raise case'}</button>` : '');
/* What's in the way, from what ORBIT already knows: [colour, what, more]. Never a guess about why.
   A case waiting on them, a project on hold, what was agreed and never set up, problems nobody has picked up, systems too old for the newest agent, and anything Snow Atlas wouldn't let ORBIT read */
function hpStops(c) {
  const x = c.th, l = [], open = (c.ss ? c.ss.cases : x.cases) || [], wait = open.filter((k) => /await|on hold|pending/i.test(k.state || '')), p = projOf(c), bare = toFix(x).filter((f) => f.level !== 'info' && !askedFor(c, f.key) && mayRaise(c, f.key)), a = hpAgents(x), old = a.l.filter((r) => r.stuck);
  if (p && p.wait) l.push(['a', 'Their project is on hold', `Waiting for ${E(p.wait)}`]);
  if (wait.length) l.push(['a', `${plural(wait.length, 'case')} waiting on somebody`, wait.slice(0, 2).map((k) => `${E(k.number)}, ${E(k.state)}`).join('. ')]);
  l.push(...soStop(c));
  if (bare.length) l.push(['r', `${plural(bare.length, 'problem')} with no case yet`, 'Nobody is working on them until one is raised']);
  if (old.length) l.push(['a', `${hpMany(old.reduce((s, r) => s + r.stuck, 0), 'device')} can't go any further`, `${old.slice(0, 2).map((r) => `${E(r.name)} ${r.best ? `stops at agent ${E(r.best)}` : 'has no agent'}`).join('. ')}${old.length > 2 ? `. And ${old.length - 2} more systems` : ''}`]);
  [['extenders', 'Extenders'], ['connectors', 'Connectors'], ['agents', 'Agents']].forEach(([k, t]) => { const q = thPart(x, k); if (q.key && q.got == null && !/not counted|not read yet|no devices/i.test(q.note || '')) l.push(['no', `${t} couldn't be read`, E(q.note || '')]); });
  return l.slice(0, 4);
}
const hpWay = (c) => { const l = hpStops(c); return l.length ? `<section class="card hp-way"><h2>What's stopping them</h2><ul>${l.map(([k, t, s]) => `<li class="${k}"><i>${hpIc(k)}</i><span><b>${t}</b><small>${s}</small></span></li>`).join('')}</ul></section>` : ''; };

document.addEventListener('click', (e) => {
  const b = e.target.closest('[data-hp]'); if (!b) return; const c = find(S.cust), box = document.getElementById('hpd'); if (!c || !box) return; HP_AT_PART = { n: c.n, p: b.dataset.hp };
  document.querySelectorAll('[data-hp]').forEach((x) => { x.classList.toggle('on', x === b); x.setAttribute('aria-pressed', x === b); }); box.innerHTML = hpPart(c);
  if (!calm()) box.animate([{ opacity: 0, transform: 'translateY(10px)' }, { opacity: 1, transform: 'none' }], { duration: 240, easing: EASE });
});
// Coming from the list with a part picked: that one is open. This runs on the way down, before start.js opens the page
document.addEventListener('click', (e) => { const b = e.target.closest('[data-hpart]'); if (b) HP_AT_PART = { n: b.dataset.c, p: b.dataset.hpart }; }, true);
