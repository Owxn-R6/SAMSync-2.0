// SAM Technical: a customer's health pack, for us or for the customer, over the page and ready to print, save as a PDF or copy (showPack in pages/customer/review-pack.js)
/* Everything in it is read from the same places as their page (health-parts.js, sow.js) and their cases (caseSays in raise-case.js), so the pack, the page and the cases can't disagree. Nothing is saved.
   CAREFUL: the customer's version never has a score, points, a target, HOT or their renewal in it, or a hint that there is a score. tests/health-pack.test.js reads the whole of every one.
   Anything somebody typed goes through hkSafe first, because they can type anything. What couldn't be read is said, never guessed. Everything starts with hk- */

const packHealth = (c, cls = 'btn q') => (scored(c) ? `<button class="${cls}" data-hpack="${E(c.n)}">Health pack</button>` : '');
let HKAT = null;   // the one that's open: { n: the customer, or '' for everybody, us, sow: the customer's version has their SOW in it }
const hkToday = () => new Date().toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric' }), hkTeam = () => (TEAMS.find((t) => t.k === ME.home) || {}).n || 'SAM Technical';
const HK_ONLY = "For Softcat only. Don't send this one to the customer.";
// Words somebody typed, ready for the customer: about them, not to us, and left out altogether if they mention how they're scored
const hkSafe = (t) => (HUSH.test(t) || /\bscor(e|es|ed|ing)\b/i.test(t) ? '' : String(t || '').replace(/\bthey\b/g, 'you').replace(/\bThey\b/g, 'You').replace(/\btheir\b/g, 'your').replace(/\bTheir\b/g, 'Your').replace(/\bthem\b/g, 'you'));

/* ---------- what goes in it. The page and Copy are both made from these ---------- */
const hkS = (t, body, cls = '') => (body ? `<section class="${cls}"><h2>${t}</h2>${body}</section>` : ''), hkT = (heads, rows, cls = '') => `<table class="${cls}"><thead><tr>${heads.map((h) => `<th scope="col">${h}</th>`).join('')}</tr></thead><tbody>${rows.map((r) => `<tr>${r.map((v) => `<td>${v}</td>`).join('')}</tr>`).join('')}</tbody></table>`;
const hkIs = (k, t) => `<b class="${k}">${t}</b>`, hkJoin = (l) => (l.length > 1 ? `${l.slice(0, -1).join(', ')} and ${l[l.length - 1]}` : l[0] || '');
// When devices last checked in: [when, how many, colour]
const hkAge = (x) => { const s = x.seen || {}; return s[7] != null && s[14] != null && s[30] != null ? [['In the last 7 days', s[7], 'g'], ['8 to 14 days ago', s[14] - s[7], 'l'], ['15 to 30 days ago', s[30] - s[14], 'a'], ['Over 30 days ago', x.devices - s[30], 'x']] : [[`In the last ${x.days || 7} days`, x.reporting, 'g'], ['Before that', x.devices - x.reporting, 'a']]; };
const hkShare = (n, all) => `${all ? Math.floor((100 * n) / all) : 0}%`;
// Every operating system: { name, n, on: each agent and how many, to: where they should be, move: how many to upgrade }
const hkSys = (x) => hpAgents(x).l.map((r) => ({ ...r, on: r.vs.map((v) => `${hpNum(v.d)} on ${v.v}`).join(', '), to: r.best || (r.best === '' ? 'None made for it' : 'To be checked') }));
// Their problems: doing has nobody on it yet, going has an open case
function hkJobs(c) { const l = toFix(c.th).map((f) => { const k = caseFor(c, f.key); return { f, k: k && !k.closedAt ? k : null, s: caseSays(c.th, f) }; }); return { doing: l.filter((j) => !j.k), going: l.filter((j) => j.k) }; }
// What's working, for the customer
function hkWorks(c) {
  const x = c.th, on = hpExts(x).filter((e) => e.k === 'g'), co = hpCons(x).filter((q) => q.k === 'g'), a = hpAgents(x), few3 = (l) => (l.length > 3 ? `${l.slice(0, 3).join(', ')} and ${l.length - 3} more` : hkJoin(l));
  return [x.reporting && x.reportingPct >= x.target ? `${hpNum(x.reporting)} of your ${hpNum(x.devices)} devices are checking in` : '', on.length ? `${on.length === 1 ? 'Extender' : 'Extenders'} ${few3(on.map((e) => e.e.name || 'one'))} ${on.length === 1 ? 'is' : 'are'} running` : '', co.length ? `${few3(co.map((q) => q.q.name))} ${co.length === 1 ? 'is' : 'are'} connected and working` : '', a.good ? (a.move ? `${hpNum(a.good)} devices are on the right agent` : 'Every device is on the right agent') : ''].filter(Boolean);
}
function hkSum(c, us) {
  const x = c.th, { doing, going } = hkJobs(c);
  if (us) { const f = topFix(x), to = reachOf(x).score; return f ? `${fixWrong(f, x)}.${to > x.score ? ` With everything fixed they go from ${x.score} to ${to}.` : ''}` : 'Everything is healthy. Nothing to fix.'; }
  const seen = x.reporting != null && x.devices ? `${hpNum(x.reporting)} of your ${hpNum(x.devices)} devices checked in over the last ${x.days || 7} days. ` : '', n = doing.length, g = going.length;
  return seen + (n ? `${plural(n, 'thing')} ${n === 1 ? 'needs' : 'need'} doing${g ? `, and ${g} more ${g === 1 ? 'is' : 'are'} already in progress` : ''}.` : g ? `We're already working on the ${g === 1 ? 'one thing that needs' : `${g} things that need`} doing.` : 'Nothing needs doing.');
}
const hkFrom = (c) => { const d = caseDay(c.th.checkedAt), rest = c.plats.filter((p) => p !== (c.th.platform || 'Snow Atlas')); return `Read from ${c.th.platform || 'Snow Atlas'}${d ? ` on ${d}` : ''}.${rest.length ? ` ${hkJoin(rest)} ${rest.length > 1 ? "aren't" : "isn't"} included.` : ''}`; };
// Who has a problem, in our own version
const hkHas = (c, f) => { const k = caseFor(c, f.key); return k && !k.closedAt ? `${k.number}. ${(k.assignedTo || k.who) || 'Nobody has picked it up'}` : k ? `${k.number} is closed` : askedFor(c, f.key) ? 'Saved for review, not sent yet' : 'No case yet'; };
const hkOther = (c, us) => ((c.ss && c.ss.cases) || []).filter((k) => !k.issue && (us || !HUSH.test(k.title || ''))).slice(0, 12);

/* ---------- the paper ---------- */
// The four parts, the same in both, bar what's in us
function hkLook(c, us) {
  const x = c.th, age = hkAge(x), ex = hpExts(x), co = hpCons(x), sys = hkSys(x), a = hpAgents(x), bar = (l) => `<i class="sp">${l.filter((v) => v[1] > 0).map(([k, n]) => `<u class="k-${k}" style="flex:${n}"></u>`).join('')}</i>`, short = hpShort(x), one = (t, key, body) => hkS(t, body || `<p class="q">${E(hpNone(x, key)[1])}.</p>`);
  const fams = ['Windows', 'Windows Server', 'Mac', 'Linux', 'Unix'].map((t) => [t === 'Windows Server' ? 'Servers' : t, a.l.filter((r) => r.family === t).reduce((s, r) => s + r.n, 0)]).filter((f) => f[1]);
  return one('Devices', 'coverage', x.reportingPct == null ? '' : `<div class="figs"><div><b>${hpNum(x.devices)}</b><span>In Snow Atlas</span></div><div><b>${hpNum(x.reporting)}</b><span>Checking in</span><small>${repPct(x)}%, in the last ${x.days || 7} days</small></div><div><b>${hpNum(x.devices - x.reporting)}</b><span>Gone quiet</span><small>${us && short ? `${hpNum(short)} more to reach ${x.target}%` : x.old90 ? `${hpNum(x.old90)} not seen for 90 days` : ''}</small></div></div>${bar(age.map((v) => [v[2], v[1]]))}<p class="key">${age.map(([t, n, k]) => `<span><i class="k-${k}"></i><b>${hpNum(n)}</b> ${t.toLowerCase()}</span>`).join('')}</p>`)
    + hkS('Agents, by operating system', sys.length ? `${fams.length ? `<p class="key">${fams.map(([t, n]) => `<span><b>${hpNum(n)}</b> ${t}</span>`).join('')}</p>` : ''}${hkT(['Operating system', 'On now', 'Should be on', 'To upgrade'], sys.map((r) => [`<b>${E(r.name)}</b><small>${hpMany(r.n, 'device')}</small>`, `${bar(r.vs.map((v) => [v.k, v.d]))}<small>${E(r.on)}</small>`, `<b>${E(r.to)}</b>${r.best && r.best !== x.latestAgent ? '<small>The newest it can run</small>' : ''}`, `${r.move ? hkIs('a', hpNum(r.move)) : hkIs('g', 'None')}${r.lose ? `<small>${hpNum(r.lose)} losing support</small>` : ''}`]), 'ag')}` : `<p class="q">${E(hpNone(x, 'agents')[1])}.</p>`, 'long')
    + one(ex.length > 1 ? 'Extenders' : 'Extender', 'extenders', ex.length ? hkT(['Name', 'How it is', 'On now', 'Newest', 'Last heard from'], ex.map(({ e, k, say, old }) => [`<b>${E(e.name || 'Extender')}</b>`, hkIs(k, old ? 'Running, old release' : say), E(e.release || 'Not given'), E(x.latestExtender || 'Not given'), caseDay(e.lastHeartbeat) || 'Not given'])) : '')
    + one('Connectors', 'connectors', co.length ? hkT(['Name', 'Type', 'How it is', 'Last synced'], co.map(({ q, k }) => [`<b>${E(q.name)}</b>${k !== 'g' && q.message ? `<small>${E(us ? q.message : hkSafe(q.message))}</small>` : ''}`, q.kind === 'Container' ? 'Container' : 'Cloud', hkIs(k, { r: 'Not working', a: 'Needs a look', g: 'Working' }[k]), caseDay(q.lastSync) || 'Not given'])) : '');
}
function hkSow(c, us) {
  const s = soNow(c); if (!s) return ''; const t = (v) => E(us ? v : hkSafe(v)), not = soNot(s).map(t).filter(Boolean);
  return hkS(us ? 'What they agreed to' : 'What we agreed', `${s.ref || s.name ? `<p class="q">${t(s.ref || s.name)}</p>` : ''}${hkT(['What', 'Agreed', 'There now', 'How it is'], soRows(c, s).map((r) => [`<b>${t(r.t)}</b>`, r.want, r.have || '–', `${hkIs(r.k, r.w)}${r.y ? `<small>${t(r.y)}</small>` : ''}`]))}${not.length ? `<p class="key"><b>Not included</b> ${not.join(', ')}</p>` : ''}`, 'long')
    + hkS('Who agreed it, and when', hkT(['When', 'What', 'Agreed by'], soPast(c, s).map(([d, w, y, who]) => [soDay(d), `<b>${t(w)}</b>${y ? `<small>${t(y)}</small>` : ''}`, E(who || 'Not given')])), 'long');
}
// One problem, in the words of its case
const hkJob = (j, i) => `<article class="job">${i ? `<i>${i}</i>` : ''}<h3>${E(j.s.subject)}</h3>${j.k ? `<small>Case ${E(j.k.number)}${j.k.assignedTo || j.k.who ? `, with ${E(j.k.assignedTo || j.k.who)}` : ''}</small>` : ''}<p>${E(j.s.wrong)}</p><dl class="facts">${j.s.facts.filter((f) => f[1]).map(([a, b]) => `<div><dt>${E(a)}</dt><dd>${E(hkSafe(b))}</dd></div>`).join('')}</dl><div class="two"><div><b>What we'll do</b><span>${E(j.s.doing)}</span></div>${j.k ? '' : `<div class="need"><b>What we need from you</b><span>${E(j.s.need)}</span></div>`}</div></article>`;
function hkSheet(c, us, sow) {
  const x = c.th, p = c.contacts[0], r = reachOf(x), h = hotOf(c), d = askRenews(c), past = x.past || {}, { doing, going } = hkJobs(c), other = hkOther(c, us), len = 2 * Math.PI * 52;
  const right = us ? `<div class="sc ${healthLvl(x.score)}"><svg viewBox="0 0 120 120" aria-hidden="true"><circle cx="60" cy="60" r="52"/><circle class="on" cx="60" cy="60" r="52" stroke-dasharray="${len}" stroke-dashoffset="${len * (1 - x.score / 100)}"/></svg><b>${x.score}</b><p>Health score</p>${[['Last week', past.week], ['Last month', past.month], ['All fixed', r.score > x.score ? r.score : null]].filter((v) => v[1] != null).map(([t, v]) => `<p>${t} <b>${v}</b></p>`).join('')}</div>` : p ? `<div><p>For</p><p><b>${E(p[0])}</b></p><p>${E(p[1] || '')}</p></div>` : '';
  const head = `<header><div><p class="k">${us ? 'Technical health pack' : 'Health pack'}</p><h1>${E(c.n)}${us && h ? ' <em class="hot">HOT</em>' : ''}</h1><p>${hkToday()}</p></div>${right}</header>`;
  if (!us) return `<style>${JN_LOOK}${HK_LOOK}</style><article class="sheet">${head}<p class="lead">${E(hkSum(c, false))}</p>${hkS("What's working", `<ul>${hkWorks(c).map((t) => `<li>${E(t)}</li>`).join('')}</ul>`, 'ok')}${hkLook(c, false)}${sow ? hkSow(c, false) : ''}
    ${hkS('What needs doing', doing.length ? doing.map((j, i) => hkJob(j, doing.length > 1 ? i + 1 : 0)).join('') : `<p>${going.length ? "Nothing else. We're on the rest already." : 'Nothing needs doing.'}</p>`, 'long')}${going.length ? hkS('Already in progress', going.map((j) => hkJob(j)).join(''), 'long') : ''}${other.length ? hkS('Your other open cases', hkT(['Case', "What it's about", 'Who has it'], other.map((k) => [E(k.number), E(k.title), E(k.who || 'Our team')]))) : ''}
    <footer>${E(hkFrom(c))} ${E(ME.name)}, ${E(hkTeam())}, Softcat</footer></article>`;
  const plan = reachPlan(x, r, true), wrong = (k) => (x.fixes || []).find((f) => f.key === k), facts = [['Renews', d == null ? 'Not known' : `${askDay(d)}, in ${plural(d, 'day')}`], ['Account manager', c.am || 'Not set'], p ? [p[1] || 'Contact', p[0]] : null].filter(Boolean);
  return `<style>${JN_LOOK}${HK_LOOK}</style><article class="sheet">${head}<p class="only">${HK_ONLY}</p><dl class="facts">${facts.map(([a, b]) => `<div><dt>${E(a)}</dt><dd>${E(b)}</dd></div>`).join('')}</dl><p class="lead">${E(hkSum(c, true))}${h && h.why ? ` They're HOT: ${E(h.why)}.` : ''}</p>
    ${hkS('What needs doing, in order', plan.length ? hkT(["What's wrong", 'What to do', 'Who has it', 'Score then'], plan.map((s, i) => { const f = wrong(s.key); return [`<b>${i + 1}. ${E(fixWrong(f, x))}</b>`, E(s.t[0]), E(hkHas(c, f)), `<b>${s.at}</b>`]; })) : '<p>Nothing needs doing.</p>', 'long')}
    ${hkS("What's stopping them", hpStops(c).length ? `<ul>${hpStops(c).map(([, t, s]) => `<li><b>${t}</b>${s ? `<small>${s}</small>` : ''}</li>`).join('')}</ul>` : '')}${hkLook(c, true)}${hkSow(c, true)}
    ${hkS('Where the points are', hkT(['Part', 'How it is', 'Points'], r.parts.map((v) => [`<b>${E(v.name)}</b>`, E(v.note || ''), `${+Number(v.got).toFixed(1)} of ${v.max}`])))}${other.length ? hkS('Their other open cases', hkT(['Case', "What it's about", 'Who has it'], other.map((k) => [E(k.number), E(k.title), E(k.who || 'Nobody yet')]))) : ''}
    <footer>${E(hkFrom(c))}</footer></article>`;
}
// On top of the look Customer Journey's reports have (JN_LOOK in journey-report.js), so everything we hand over looks like one family
const HK_LOOK = `.long { break-inside: auto; } tr, .job, .figs { break-inside: avoid; } h2, h3 { break-after: avoid; } thead { display: table-header-group; } small { display: block; font-size: 13px; font-weight: 400; color: #6b6478; } td:first-child { white-space: normal; } td:last-child, th:last-child { padding-right: 0; } .ag td:nth-child(2) { width: 42%; } .q { margin-bottom: 8px; color: #5b5468; } h1 .hot { display: inline-block; padding: 3px 10px; border-radius: 99px; font-size: 14px; vertical-align: middle; color: #fff; background: #d9480f; }
:is(b, .sc).g { --c: #14804a; } :is(b, .sc).a { --c: #a85b00; } :is(b, .sc).r { --c: #c0272f; } b:is(.g, .a, .r) { color: var(--c); } b.no { color: #5b5468; } .k-g { background: #22a666; } .k-l { background: #8fd3b0; } .k-s { background: #a29cb0; } .k-a { background: #eb9a1c; } .k-x { background: #d9363e; } .sp { display: flex; gap: 2px; height: 11px; margin: 4px 0; } .figs + .sp { margin-top: 14px; } .sp u { min-width: 4px; border-radius: 3px; } .key { display: flex; flex-wrap: wrap; gap: 4px 20px; margin: 10px 0 4px; font-size: 13.5px; color: #5b5468; } .key b { color: #1a1722; } .key i { display: inline-block; width: 9px; height: 9px; margin-right: 7px; border-radius: 3px; }
.sc { position: relative; display: grid; grid-template-columns: 96px auto; align-items: center; gap: 0 18px; } .sc svg { grid-row: 1 / 6; width: 96px; transform: rotate(-90deg); } .sc circle { fill: none; stroke: #ebe8f1; stroke-width: 9; } .sc .on { stroke: var(--c); stroke-linecap: round; } .sc > b { position: absolute; left: 0; width: 96px; text-align: center; font-size: 30px; } .sc p { grid-column: 2; text-align: left; font-size: 13.5px; } .sc p b { color: #1a1722; }
.facts { grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 10px 20px; margin-top: 16px; } .facts dt { font-size: 13px; color: #6b6478; } .facts dd { text-align: left; overflow-wrap: anywhere; } .job { position: relative; width: auto; padding: 0; font: inherit; } .job + .job { margin-top: 20px; padding-top: 20px; border-top: 1px solid #e9e5f0; } .job:has(> i) { padding-left: 28px; } .job > i { position: absolute; left: 0; font-style: normal; font-weight: 650; color: #b02f8a; } h3 { margin: 0 0 4px; font-size: 15.5px; } .job .two { margin-top: 12px; } .job .two span { display: block; } .need { box-shadow: inset 3px 0 0 #d6409f; } li small { margin-bottom: 4px; }`;

/* ---------- the same thing in plain words, for an email ---------- */
function hkTxt(c, us, sow) {
  const x = c.th, p = c.contacts[0], { doing, going } = hkJobs(c), say = (t) => (us ? t : hkSafe(t)), other = hkOther(c, us), sec = (t, l) => (l.length ? ['', t, ...l] : []), sys = hkSys(x), s = soNow(c);
  const job = (j, i) => [`${i ? `${i}. ` : ''}${j.s.subject}${j.k ? ` (case ${j.k.number})` : ''}`, j.s.wrong, `What we'll do: ${j.s.doing}`, ...(j.k ? [] : [`What we need from you: ${j.s.need}`]), ''];
  return [...(us ? [HK_ONLY, '', `${c.n}: technical health pack, ${hkToday()}`, `Score: ${x.score}`] : [caseHello(p), '', `Here's the health pack for ${c.n}, ${hkToday()}.`]), '', hkSum(c, us), ...(us ? [] : sec("WHAT'S WORKING", hkWorks(c).map((t) => `- ${t}.`))),
    ...sec('DEVICES', x.reportingPct == null ? [] : [`- In Snow Atlas: ${hpNum(x.devices)}`, ...hkAge(x).map(([t, n]) => `- Checked in ${t.toLowerCase()}: ${hpNum(n)} (${hkShare(n, x.devices)})`)]), ...sec('AGENTS', sys.map((r) => `- ${r.name} (${hpNum(r.n)}): ${r.on}. Should be on: ${r.to}. ${r.move ? `${hpNum(r.move)} to upgrade` : 'None to upgrade'}.`)),
    ...sec('EXTENDERS', hpExts(x).map(({ e, say: w, old }) => `- ${e.name || 'Extender'}: ${old ? 'Running, old release' : w}.${e.release ? ` On ${e.release}${x.latestExtender ? `, newest is ${x.latestExtender}` : ''}.` : ''}`)), ...sec('CONNECTORS', hpCons(x).map(({ q, k }) => `- ${q.name}: ${{ r: 'not working', a: 'needs a look', g: 'working' }[k]}.${k !== 'g' && q.message ? ` ${say(q.message).replace(/\.$/, '')}.` : ''}`)),
    ...(s && (us || sow) ? ['', soTxt(c, s, say)] : []),
    ...(us ? sec('WHAT NEEDS DOING, IN ORDER', reachPlan(x, reachOf(x), true).map((v, i) => { const f = x.fixes.find((g) => g.key === v.key); return `${i + 1}. ${fixWrong(f, x)}. ${v.t[0]}. ${hkHas(c, f)}. Score then: ${v.at}.`; })) : [...sec('WHAT NEEDS DOING', doing.length ? doing.flatMap((j, i) => job(j, doing.length > 1 ? i + 1 : 0)) : [going.length ? "Nothing else. We're on the rest already." : 'Nothing needs doing.']), ...sec('ALREADY IN PROGRESS', going.flatMap((j) => job(j)))]),
    ...sec('OTHER OPEN CASES', other.map((k) => `- ${k.number}: ${k.title}. ${k.who || (us ? 'Nobody yet' : 'Our team')}.`)), '', hkFrom(c), ...(us ? [] : ['', ME.name, `${hkTeam()}, Softcat`])].join('\n').replace(/\n{3,}/g, '\n\n');
}

/* ---------- everybody, on one report. Ours only ---------- */
const hkEvery = () => { const l = allCust().filter(scored).sort(worstFirst), row = (c) => { const n = casesOpen(c); return { c, why: whyThem(c), n: n == null ? 'Not shared' : n || 'None' }; }; return { need: l.filter((c) => thBand(c.th) !== 'g').map(row), ok: l.filter((c) => thBand(c.th) === 'g').map(row), none: allCust().length - l.length }; };
const hkAllSay = (v) => (v.need.length ? `${plural(v.need.length, 'customer')} ${v.need.length === 1 ? 'needs' : 'need'} our help. Start with ${v.need[0].c.n}.` : 'Every customer ORBIT can measure is healthy.');
function hkAll() {
  const v = hkEvery(), t = (l) => hkT(['Customer', 'Score', 'Checking in', 'Main problem', 'Open cases'], l.map(({ c, why, n }, i) => [`<b>${i + 1}. ${E(c.n)}</b>`, hkIs(thBand(c.th), c.th.score), c.th.reportingPct == null ? 'Not read' : `${repPct(c.th)}%`, E(why), n]));
  return `<style>${JN_LOOK}${HK_LOOK}</style><article class="sheet"><header><div><p class="k">Technical health report</p><h1>Every customer</h1><p>${hkToday()}</p></div><div></div></header><p class="only">For Softcat only. Don't send this one to a customer.</p><p class="lead">${E(hkAllSay(v))}</p>${v.need.length ? hkS('Who needs help, first one first', t(v.need), 'long') : ''}${v.ok.length ? hkS('Healthy', t(v.ok), 'long') : ''}<footer>${v.none ? `${plural(v.none, 'more customer')} ${v.none === 1 ? "hasn't" : "haven't"} got a score yet.` : ''}</footer></article>`;
}
const hkAllTxt = () => { const v = hkEvery(), l = (a) => a.map(({ c, why, n }, i) => `${i + 1}. ${c.n}: ${c.th.score}. ${why}. Open cases: ${String(n).toLowerCase()}.`); return ["For Softcat only. Don't send this one to a customer.", '', `Every customer: technical health report, ${hkToday()}`, '', hkAllSay(v), '', 'WHO NEEDS HELP, FIRST ONE FIRST', ...l(v.need), '', 'HEALTHY', ...l(v.ok)].join('\n'); };

/* ---------- opening it, and changing it ---------- */
function hkOpen(n, us = true, sow = false) {
  const c = n && find(n); if (n && !scored(c)) return; HKAT = { n, us, sow }; const copy = '<button class="btn q" data-hkcopy="1">Copy</button>';
  if (!n) { showPack('Every customer', hkAll(), 'Technical health report (Softcat only)', copy); return; }
  showPack(n, hkSheet(c, us, sow), us ? 'Technical health pack (Softcat only)' : 'Health pack', `${!us && soNow(c) ? `<label class="pv-tick"><input type="checkbox" data-hksow="1" ${sow ? 'checked' : ''}>Include the SOW</label>` : ''}<span class="seg mini" role="group" aria-label="Who it's for">${[['us', 'For us'], ['them', 'For the customer']].map(([k, t]) => `<button data-hkfor="${k}" class="${(k === 'us') === us ? 'on' : ''}" aria-pressed="${(k === 'us') === us}">${t}</button>`).join('')}</span>${copy}`);
}
document.addEventListener('click', async (e) => {
  const b = e.target.closest('[data-hpack]'), f = e.target.closest('[data-hkfor]'), k = e.target.closest('[data-hkcopy]');
  if (b) { hkOpen(b.dataset.hpack); return; }
  if (f && HKAT) { const us = f.dataset.hkfor === 'us'; hkOpen(HKAT.n, us, HKAT.sow); document.querySelector(`[data-hkfor="${us ? 'us' : 'them'}"]`)?.focus(); return; }
  if (!k || !HKAT) return;
  let ok = true; try { await navigator.clipboard.writeText(HKAT.n ? hkTxt(find(HKAT.n), HKAT.us, HKAT.sow) : hkAllTxt()); } catch (x) { ok = false; }
  k.textContent = ok ? 'Copied' : "Couldn't copy"; setTimeout(() => { k.textContent = 'Copy'; }, 2000);
});
document.addEventListener('change', (e) => { if (!e.target.matches('[data-hksow]') || !HKAT) return; hkOpen(HKAT.n, false, e.target.checked); document.querySelector('[data-hksow]')?.focus(); });
