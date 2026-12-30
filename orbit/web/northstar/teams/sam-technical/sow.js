// SAM Technical: what a customer agreed to in their SOW, against what Snow Atlas says is there today, and who agreed what and when
/* Everything comes from the project's SOW tab in Sync (samsync.sow_lines, db/141), where lines can only ever be added. ORBIT only reads it. A line somebody took back isn't sent, so it isn't here. Sync still shows it.
   c.ss.sow is a list, one for each project that has a SOW: { id: the project, name, ref: the SOW's name, lines: [{ kind, type, item, n, why, on, by }] }. There's no c.ss.sow at all until ORBIT can read them, and then nothing here shows.
   Only devices, Extenders and connectors can be checked. Anything else in a SOW, such as the platform, single sign-on or training, is shown and never judged, and nothing here changes the score.
   KEEP IN STEP: the kinds and types are also in SowEntities.cs, db/141, db/168 and SowCard.tsx. Everything starts with so-, styled in styles/sow.css */

const soSigned = (s) => s.lines.find((l) => l.kind === 'Signed');
// The ones that have been signed, newest first. null when ORBIT can't read them
const soList = (c) => (c.ss && c.ss.sow ? c.ss.sow.filter(soSigned).sort((a, b) => soSigned(b).on.localeCompare(soSigned(a).on)) : null);
const soUnsigned = (c) => !!(c.ss && c.ss.sow && c.ss.sow.length);   // asked only when none of them is signed
const soName = (l) => (l.type === 'SSO' ? `Single sign-on (${l.item})` : l.item);
let SO_AT = { n: '', id: '' };   // which SOW is showing, for a customer with more than one
const soNow = (c) => { const l = soList(c) || []; return (SO_AT.n === c.n && l.find((s) => s.id === SO_AT.id)) || l[0] || null; };
const soDay = (d) => new Date(d + 'T00:00:00Z').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });
// "Office 365 (Prod)" in Snow Atlas is the "Office 365" somebody typed in the SOW, and "AWS (Test)" is the "AWS". Whole words only, so "AWS" isn't found inside "Laws"
const soKey = (t) => String(t || '').toLowerCase().replace(/[^\p{L}\p{N}]/gu, ''), soWords = (t) => ` ${String(t || '').toLowerCase().replace(/[^\p{L}\p{N}]+/gu, ' ').trim()} `;
const soSame = (a, b) => { const x = soWords(a), y = soWords(b); return !!x.trim() && !!y.trim() && (soKey(a) === soKey(b) || x.includes(y) || y.includes(x)); };
/* Every line: { t: what, con: it's a connector, want, have, k: the colour, w: how it is in a few words, y: why, miss: agreed and not there, extra: there and not in the SOW, blind: ORBIT can't check it }
   have is null when it couldn't be read, so it's never called missing */
function soRows(c, s = soNow(c)) {
  if (!s) return []; const x = c.th, at = (...k) => s.lines.filter((l) => k.includes(l.kind)), was = at('Agreed', 'Added'), why = (type, item = '') => (at('Left out').find((l) => l.type === type && l.item.toLowerCase() === item.toLowerCase()) || {}).why || '', sum = (type) => was.filter((l) => l.type === type).reduce((t, l) => t + (l.n || 0), 0), rows = [];
  const read = (key, have) => (!x || (thPart(x, key).got == null && hpNone(x, key)[0] !== 'None' && !have) ? null : have);
  const count = (t, type, have, bad) => { const want = sum(type); if (!want) return; const gap = have == null ? 0 : want - have; rows.push({ t, want: hpNum(want), have: have == null ? '?' : hpNum(have), blind: have == null, miss: gap > 0, k: have == null ? 'no' : gap > 0 ? 'a' : bad ? bad.k : 'g', w: have == null ? 'Not read yet' : gap > 0 ? `${hpNum(gap)} short` : bad ? `Set up, ${bad.say.toLowerCase()}` : 'Done', y: gap > 0 ? why(type) : gap < 0 ? `${hpNum(-gap)} more than agreed` : '' }); };
  const ex = x ? hpExts(x).filter((e) => e.k !== 'no') : []; count('Devices', 'Devices', x && x.devices != null ? x.devices : null); count(sum('Extenders') === 1 ? 'Extender' : 'Extenders', 'Extenders', read('extenders', ex.length), ex.find((e) => e.k === 'r') || ex.find((e) => e.k === 'a' && !e.old));
  const there = x ? hpCons(x) : [], left = new Set(there), can = read('connectors', there.length) != null;
  // The same name first, so "AWS" takes "AWS" and leaves "AWS (Test)" for whoever asked for that
  const cons = was.filter((l) => l.type === 'Connector'), got = new Map(); [(a, b) => soKey(a) === soKey(b), soSame].forEach((f) => cons.forEach((l) => { if (got.has(l)) return; const q = [...left].find((v) => f(v.q.name, l.item)); if (q) { got.set(l, q); left.delete(q); } }));
  cons.forEach((l) => { const q = got.get(l), later = l.kind === 'Added' ? `Agreed later, on ${soDay(l.on)}` : ''; rows.push({ t: l.item, con: true, want: 'Yes', have: q ? 'Yes' : can ? 'No' : '?', blind: !q && !can, miss: !q && can, k: q ? q.k : can ? 'a' : 'no', w: q ? { g: 'Done', a: 'Set up, needs a look', r: 'Set up, not working' }[q.k] : can ? 'Not set up' : 'Not read yet', y: q ? later : why('Connector', l.item) || later }); });
  was.filter((l) => /^(Platform|SSO|Other)$/.test(l.type)).forEach((l) => { const y = why(l.type, l.item); rows.push({ t: soName(l), want: l.n ? hpNum(l.n) : 'Yes', have: '', blind: true, k: 'no', w: y ? 'Left out' : at('Signed off').length ? 'Signed off' : 'In the SOW', y }); });
  // Working, but in none of their SOWs. If one of them says it isn't included, that's said, because somebody may think it is
  const every = (soList(c) || []).flatMap((v) => v.lines), out = every.filter((l) => l.kind === 'Not included');
  [...left].filter((q) => !every.some((l) => l.type === 'Connector' && l.kind !== 'Not included' && soSame(l.item, q.q.name))).forEach((q) => rows.push({ t: q.q.name, con: true, want: 'No', have: 'Yes', extra: true, k: 'no', w: 'Extra', y: out.some((l) => soSame(l.item, q.q.name)) ? 'The SOW says this isn\'t included' : "It's there, but it isn't in the SOW" }));
  return rows;
}
function soTile(c) {
  const s = soNow(c); if (!s) return { k: 'no', v: soUnsigned(c) ? 'Not signed' : 'None', s: soUnsigned(c) ? 'The SOW in Sync isn\'t signed' : 'No SOW in Sync', pic: hpSeg(['no']) };
  const l = soRows(c), can = l.filter((r) => !r.blind && !r.extra), miss = can.filter((r) => r.miss), more = l.filter((r) => r.extra).length;
  if (!can.length) return { k: 'no', v: 'Signed', s: soDay(soSigned(s).on), pic: hpSeg(['no']) };
  return { k: miss.length ? 'a' : 'g', v: `${can.length - miss.length} of ${can.length}`, s: miss.length ? `${miss.length} not done` : more ? `All done, and ${more} extra` : 'All done', pic: hpSeg(can.map((r) => (r.miss ? 'a' : 'g'))) };
}

// The history, oldest first. What was agreed on the same day, for the same reason, is one line: [day, what, more, who, colour]
function soPast(c, s = soNow(c)) {
  if (!s) return []; const name = (l) => (l.type === 'Devices' ? (l.n ? hpMany(l.n, 'device') : 'some of the devices') : l.type === 'Extenders' ? (l.n ? hpMany(l.n, 'Extender') : 'some of the Extenders') : soName(l)), list = (a) => (a.length > 1 ? `${a.slice(0, -1).join(', ')} and ${a.at(-1)}` : a[0] || ''), by = new Map();
  const signed = soSigned(s), first = s.lines.filter((l) => l.kind === 'Agreed'), cons = first.filter((l) => l.type === 'Connector').length;
  s.lines.filter((l) => l.kind === 'Added' || l.kind === 'Left out').forEach((l) => { const k = [l.on, l.kind, l.why, l.by].join('|'); by.set(k, [...(by.get(k) || []), l]); });
  return [[signed.on, 'SOW signed', list([...first.filter((l) => /^(Devices|Extenders)$/.test(l.type)).map(name), cons && plural(cons, 'connector'), ...first.filter((l) => /^(Platform|SSO|Other)$/.test(l.type)).map(name)].filter(Boolean)), signed.by, 'g'],
    ...[...by.values()].map((l) => [l[0].on, `${l[0].kind}: ${list(l.map(name))}`, l[0].why || 'A change to the SOW', l[0].by, l[0].kind === 'Added' ? 'p' : 'a']),
    ...s.lines.filter((l) => l.kind === 'Signed off').map((l) => [l.on, 'Work signed off', 'They agreed it was finished', l.by, 'g'])].map((l, i) => [l, i]).sort((a, b) => a[0][0].localeCompare(b[0][0]) || a[1] - b[1]).map((l) => l[0]);
}

/* ---------- on the page, and in words to paste into an email. The health pack uses soTable and soLine too ---------- */
const soNot = (s) => s.lines.filter((l) => l.kind === 'Not included').map((l) => (l.item ? soName(l) : l.type));
const soTable = (c, l = soRows(c), s = soNow(c)) => `<div class="so-t" role="table" aria-label="What they agreed to, and what's there"><div class="so-r so-h" role="row"><span role="columnheader">What</span><span role="columnheader">Agreed</span><span role="columnheader">There now</span><span role="columnheader">How it is</span></div>${l.map((r) => `<div class="so-r ${r.k}" role="row"><span role="cell"><i>${hpIc(r.k)}</i><span><b>${E(r.t)}</b>${r.con ? '<small>Connector</small>' : ''}</span></span><span role="cell">${r.want}</span><span role="cell">${r.have || '–'}</span><span role="cell"><b>${r.w}</b>${r.y ? `<small>${E(r.y)}</small>` : ''}</span></div>`).join('')}</div>${soNot(s).length ? `<div class="so-n"><b>Not included</b>${soNot(s).map((t) => `<span>${E(t)}</span>`).join('')}</div>` : ''}`;
const soLine = (c) => `<ol class="so-l">${soPast(c).map(([d, t, y, who, k]) => `<li class="${k}"><i></i><time datetime="${d}">${soDay(d)}</time><b>${E(t)}</b>${y ? `<span>${E(y)}</span>` : ''}${who ? `<small>Agreed by ${E(who)}</small>` : ''}</li>`).join('')}</ol>`;
function soBox(c) {
  const s = soNow(c), all = soList(c) || [], open = (cls) => ssProjOpen(s ? s.id : '', cls) || (s ? '' : ssOpen(c, cls));
  if (!s) return `<section class="card hp-x so-0"><i>${hpIc('sow')}</i><h2>${soUnsigned(c) ? `The SOW for ${E(c.n)} isn't signed` : `No SOW in Sync for ${E(c.n)}`}</h2><p>${soUnsigned(c) ? "Once it's marked as signed on their project's SOW tab, ORBIT checks it against what's there." : "Add what they agreed to on their project's SOW tab, and ORBIT checks it against what's there."}</p>${open('btn sm q')}</section>`;
  return `<section class="card hp-x so"><header><h2>What they agreed to</h2><p>${s.ref || s.name ? `<b>${E(s.ref || s.name)}</b>` : ''}<button class="btn sm q" data-socopy="1">Copy</button>${open('btn sm q')}</p></header>
    ${all.length > 1 ? `<div class="seg mini so-s" role="group" aria-label="Which SOW">${all.map((v) => `<button data-soat="${E(v.id)}" class="${v === s ? 'on' : ''}" aria-pressed="${v === s}">${E(v.ref || v.name)}, ${soDay(soSigned(v).on)}</button>`).join('')}</div>` : ''}
    <div class="so-g"><div>${soTable(c)}</div><aside><h3>Who agreed it, and when</h3>${soLine(c)}</aside></div></section>`;
}
// say: puts each line in the customer's words (hkSafe in health-pack.js), or leaves it out with ''
function soTxt(c, s = soNow(c), say = (t) => t) {
  if (!s) return ''; const not = soNot(s);
  return ['WHAT WAS AGREED', s.ref || s.name, ...soRows(c).map((r) => `- ${r.t}: ${r.extra ? 'not in the SOW' : r.blind || r.con ? 'agreed' : `${r.want} agreed, ${r.have} there now`}. ${r.w}.${r.y ? ` ${r.y}.` : ''}`), ...(not.length ? [`Not included: ${not.join(', ')}.`] : []), '', 'WHO AGREED IT, AND WHEN', ...soPast(c).map(([d, t, y, who]) => `- ${soDay(d)}: ${t}.${y ? ` ${y}.` : ''}${who ? ` Agreed by ${who}.` : ''}`)].map((l) => (l ? say(l) || null : l)).filter((l) => l != null).join('\n');
}
// For "What's stopping them": what was agreed and never set up, with the reason that was written down at the time. It looks in every SOW they've signed, not only the one showing
function soStop(c) { const l = (soList(c) || []).flatMap((s) => soRows(c, s)).filter((r, i, a) => r.miss && r.con && a.findIndex((v) => v.miss && v.con && soKey(v.t) === soKey(r.t)) === i); return l.length ? [['a', `${plural(l.length, 'connector')} agreed, not set up`, l.slice(0, 2).map((r) => `${E(r.t)}${r.y ? `: ${E(r.y)}` : ''}`).join('. ') + (l.length > 2 ? `. And ${l.length - 2} more` : '')]] : []; }

document.addEventListener('click', async (e) => {
  const at = e.target.closest('[data-soat]'), b = e.target.closest('[data-socopy]'), c = (at || b) && find(S.cust); if (!c) return;
  if (at) { SO_AT = { n: c.n, id: at.dataset.soat }; document.getElementById('hpd').innerHTML = soBox(c); document.querySelector(`[data-soat="${at.dataset.soat}"]`)?.focus({ preventScroll: true }); return; }
  let ok = true; try { await navigator.clipboard.writeText(`${c.n}\n\n${soTxt(c)}`); } catch (x) { ok = false; }
  b.textContent = ok ? 'Copied' : "Couldn't copy"; setTimeout(() => { b.textContent = 'Copy'; }, 2000);
});
