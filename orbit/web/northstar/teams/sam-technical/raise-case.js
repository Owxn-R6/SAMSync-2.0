// SAM Technical: raising a ServiceNow case from a problem
/* ============================================================ RAISING CASES: one ServiceNow case per problem.
   Each problem has a key from the engine (e.g. "connector|Microsoft 365"). ORBIT writes "ORBIT|<key>" into the case's
   correlation_id, so every case is tied to exactly one problem, a problem never gets two open cases, and audits can trace it. */
// Cases ORBIT raised: customer, then problem key, then the case. What's in each is in OrbitStore.cs (RaiseCase), which also follows them: closedAt, check and gone come from there.
// ServiceNow's own cases are snHas (team-actions.js). DUJ cases are filed under 'site:<name>'
const RAISED = {};
// Finds the case for a problem, if there is one, so nobody raises it twice
function caseFor(c, key) {
  if (!key) return null;
  const sn = snHas(c).find((k) => k.issue === key); if (sn) return sn;
  const r = (RAISED[c.n] || {})[key]; return r && r.id ? { ...r, local: true } : null;   // no id: made up by the prototype, before ORBIT could raise any
}
// One that has been asked for and has no case to show yet, because next to SAMSync it's only saved for review. The service says which (Asked in SamSyncCustomers.cs): { issue, at, auto: ORBIT raised it by itself }
// It doesn't stop somebody raising it: that puts their words in place of the ones saved
const askedFor = (c, key) => (key && c.ss && (c.ss.asked || []).find((a) => a.issue === key)) || null;
const raisedBy = (k) => (k.auto ? 'raised automatically by ORBIT' : 'raised from ORBIT');
// Does this case stop another being raised? Open ones do, and ones that have just closed, until a reading says whether it worked. KEEP IN STEP: Holds in OrbitStore.cs
const raisedHolds = (k) => !!k && (!k.local || !k.closedAt || (k.check === 'waiting' && Date.now() - new Date(k.closedAt) < 2 * 864e5));
const mayRaise = (c, key) => !raisedHolds(caseFor(c, key));
// The cases ORBIT raised for a customer. Open ones leave out any that ServiceNow's own list already has. Closed ones go from the page a month after they're known to be fixed
const raisedFor = (n) => Object.values(RAISED[n] || {}).filter((k) => k && k.id);
const openRaised = (n, has = []) => raisedFor(n).filter((k) => !k.closedAt && !has.some((h) => h.number === k.number));
const doneRaised = (n) => raisedFor(n).filter((k) => k.closedAt && (k.check !== 'fixed' || Date.now() - new Date(k.checkedAt) < 30 * 864e5)).sort((a, b) => b.closedAt.localeCompare(a.closedAt));
const CHECKED = { fixed: ['g', 'Fixed'], still: ['r', 'Still there'], waiting: ['', 'Not checked yet'] };
// One line about a problem's case, for the What to fix list
function caseLine(k) {
  if (!k.closedAt) return [`${k.number} · ${k.state || 'New'}${k.local || k.auto ? ` · ${raisedBy(k)}` : ''}`, ''];
  return k.check === 'still' ? [`${k.number} closed, but the problem is still there`, 'bad'] : k.check === 'fixed' ? [`${k.number} fixed this before, and it's back`, 'bad'] : [`${k.number} closed. ORBIT checks whether it worked at the next reading`, ''];
}
// The same line, ready for the page: its case, or that one is saved for review. null when there's neither. [the HTML, how it looks]
function caseNote(c, key) {
  const k = caseFor(c, key), a = !k && askedFor(c, key), say = k && caseLine(k);
  return k ? [caseSay(k, say), say[1]] : a ? [E(askedLine(a)), ''] : null;
}
const askedLine = (a) => `${a.auto ? 'Raised automatically by ORBIT and saved' : 'Saved'} for review ${ago(a.at)}. Not sent to ServiceNow yet`;
// Closed cases on the customer's page, and whether each one really worked
const doneCases = (c) => { const d = doneRaised(c.n); return d.length ? `<h4 class="casesub">Closed, raised from ORBIT</h4><div class="cases">${d.map((k) => { const [cl, w] = CHECKED[k.check] || CHECKED.waiting; return `<div class="case"><div class="t"><b>${E(k.number)}</b> ${E(k.title)}<small>closed ${ago(k.closedAt)} · <span class="pill ${cl}">${w}</span></small></div></div>`; }).join('')}</div>` : ''; };
// The category each kind of problem gets in ServiceNow. The first half of the problem's key chooses it. These need checking against Softcat's real categories
const KIND = { extender: 'Snow Atlas · Extender', 'extender-release': 'Snow Atlas · Extender upgrade', connector: 'Snow Atlas · Connector', agents: 'Snow Atlas · Agent upgrade', coverage: 'Snow Atlas · Inventory coverage', arriving: 'Snow Atlas · Data arriving', housekeeping: 'Snow Atlas · Housekeeping' };
/* ---------- the words in a case ----------
   CAREFUL: customers read the subject and the message. They're told what's wrong, the facts, what we'll do and what we need from them. They're never told how they score:
   no score, points, band or target (Rob, 23 Dec 2026). The score isn't in our own notes either, in case those are ever shared. tests/raise-case.test.js checks every kind of problem
   KEEP IN STEP: KIND above, and everything down to caseDraft, with CaseWords.cs, which writes the same case when ORBIT raises one by itself. tests/case-words.json has the exact words both must give */
// What must never be in a case. Checked again when somebody presses Raise, because they can type anything
// KEEP IN STEP: HealthScore in CaseRaising.cs, which has the last word
const HUSH = /\btech(?:nical)?[\s_-]*health\b|\bhealth[\s_.-]*(?:score|rating|check)|\bscor(?:e[sd]?|ing)\b[^\d\n]{0,15}\d|\b\d{1,3}\s*(?:\/|out\s+of)\s*100\b(?! ?(?:\/|mb))/i;
// A time from a reading. One with no zone is UTC, as in ago() in shared/helpers.js. Null when there isn't one
const caseTime = (s) => { if (!s) return null; const t = String(s).replace(' ', 'T'), d = new Date(/(Z|[+-]\d\d:?\d\d)$/i.test(t) ? t : t + 'Z'); return isNaN(d) ? null : d; };
// Written as a date, never "3 days ago", because the customer may read it next week
const caseDay = (s) => { const d = caseTime(s); return d ? d.toLocaleString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: 'Europe/London' }) : ''; };
const caseHello = (p) => (p && String(p[0] || '').trim() ? `Hi ${String(p[0]).trim().split(/\s+/)[0]},` : 'Hello,');
// Which agent each device in a problem should go to, because an old operating system can't run the newest one. x.agentSystems is worked out by AgentSystems.cs. item: 'older', or the line losing support ('6.x').
// { go: [[agent, how many]] biggest first, rows: { version: how many need to move } }. null when the reading doesn't say which system each device is on. KEEP IN STEP: AgentsTo in CaseWords.cs
function agentsTo(x, item) {
  if (!(x.agentSystems || []).length) return null; const go = new Map(), rows = {}, unix = item.includes('Unix');
  x.agentSystems.forEach((s) => (s.versions || []).forEach((v) => { const major = parseInt(v.version, 10), mine = item === 'older' ? v.at === 'behind' : v.at === 'ending' && String(v.version).includes('Unix') === unix && (item.startsWith('5') ? major <= 5 : major === parseInt(item, 10));
    if (mine) { rows[v.version] = (rows[v.version] || 0) + v.devices; if (s.best) go.set(s.best, (go.get(s.best) || 0) + v.devices); } }));
  return { go: [...go].sort((a, b) => b[1] - a[1]), rows };
}
/* What to say about one problem: { subject, wrong, facts, doing, need, ours }. x is their reading and f the problem. ours: facts only for our own notes.
   A fact is [label, value], and one ORBIT doesn't have is left out. A new kind of problem in TechHealth.cs needs its words here: the test fails until it has them */
function caseSays(x, f) {
  const [kind, ...rest] = f.key.split('|'), item = rest.join('|'), n = (v) => Number(v || 0).toLocaleString('en-GB'), many = (v, w) => `${n(v)} ${w}${+v === 1 ? '' : 's'}`;
  const said = (v) => { const s = typeof v === 'string' ? v.trim().replace(/\.$/, '') : ''; return /^(unknown|n\/?a|none|null|\?+|[-–—]+)$/i.test(s) ? '' : s; };   // Snow Atlas itself can say "Unknown"
  if (kind === 'extender' || kind === 'extender-release') {
    const e = (x.extenders || []).find((v) => v.name === item) || {}, status = said(e.status), release = said(e.release), latest = said(x.latestExtender), beat = caseTime(e.lastHeartbeat);
    const facts = [['Extender', item], ['Status', status], ['Last heartbeat', caseDay(e.lastHeartbeat)], ["Release it's on", release], ['Latest release', latest]];
    if (kind === 'extender-release') return { facts, subject: `Snow Extender ${item} needs upgrading${latest ? ` to ${latest}` : ''}`,
      wrong: `Your Snow Extender ${item} is on ${release ? `release ${release}` : 'an older release'}${latest ? `, and the latest is ${latest}` : ''}.`,
      doing: "We'll plan the upgrade with you, then check your inventory is still coming through.", need: 'Please tell us a day that suits, and who looks after the server it runs on.' };
    // The same order as TechHealth.cs: stopped or silent for a day is worse than a warning
    const quiet = !beat || (caseTime(x.checkedAt) || new Date()) - beat > 864e5, stopped = /error|stopped/i.test(status), warns = /warning/i.test(status);
    return { facts, subject: `Snow Extender ${item} ${stopped ? 'has stopped' : quiet ? "isn't in touch" : warns ? 'is running with a warning' : "isn't fully running"}`,
      wrong: `Your Snow Extender ${item} ${stopped ? 'has stopped' : quiet ? "isn't in touch with Snow Atlas" : warns ? 'is running, but with a warning' : "isn't fully running"}. Until that's sorted, some of your inventory may not reach Snow Atlas.`,
      doing: `We'll go through its log with you, find ${stopped || quiet ? 'out why' : "what's causing it"} and make sure your inventory is coming through.`,
      need: `Please check the server it runs on is switched on and the Snow Extender service is running.${stopped || quiet ? " If it isn't, start it again and let us know." : ''}` };
  }
  if (kind === 'connector') {
    const k = (x.connectors || []).find((v) => v.name === item) || {}, settings = said(k.settings), sync = said(k.sync), message = said(k.message), last = caseDay(k.lastSync), hosted = k.kind === 'Container', failed = /fail/i.test(settings + ' ' + sync);
    const how = hosted ? "isn't running properly" : failed ? 'has stopped collecting data' : last ? `hasn't collected new data since ${last}` : "hasn't collected any data yet";
    return { facts: [['Connector', item], ['What it says', message], ['Settings check', settings], ['Sync', sync], ['Last sync', last]], ours: [['Type', said(k.type)]],
      subject: `Snow Atlas connector ${item} ${hosted || failed ? how : "isn't collecting new data"}`, wrong: `Your ${item} connector in Snow Atlas ${how}. Until that's sorted, what you see for it will be out of date.`,
      doing: "Once you've checked it, we'll run it again and make sure your data is coming through.",
      need: hosted ? "Please check it's still running where you host it, and tell us if anything has changed there." : failed ? "Please check the account and secret it signs in with. They may have expired or lost a permission. If it's easier, we can go through it together." : 'Please check nothing has changed on the system it reads from, such as its address, account or permissions.' };
  }
  if (kind === 'agents') {
    // Without the operating systems, the agent to install is only in the problem's own words, because a real reading doesn't carry the rules file (TH.rules is the demo's)
    const older = item === 'older', plan = agentsTo(x, item), go = plan ? plan.go : [], to = plan ? (go.length === 1 ? go[0][0] : '') : (/(?:upgrade them to|roll out) (\d[\d.]*\d)/i.exec(f.text || '') || [])[1] || (TH && TH.rules && (TH.rules.currentAgents || [])[0]) || '', unix = item.includes('Unix');
    // Devices already on the newest agent they can run aren't behind, so they're not in the case
    const rows = (x.agentVersions || []).map((v) => (older && plan ? { ...v, devices: plan.rows[v.version] || 0 } : v)).filter((v) => { if (older && plan && !v.devices) return false; const major = parseInt(v.version, 10); return older ? v.support === 'supported' && v.current !== 'current' : v.support !== 'supported' && String(v.version).includes('Unix') === unix && (item.startsWith('5') ? major <= 5 : major === parseInt(item, 10)); });
    const all = rows.reduce((s, v) => s + (+v.devices || 0), 0) || +((/^([\d,]+)/.exec(f.text || '') || ['', '0'])[1].replace(/,/g, '')), are = all === 1 ? 'is' : 'are', over = rows.some((v) => v.support === 'unsupported'), some = /sampled/.test(f.text || '') ? 'the devices we looked at' : 'your devices';
    // rest: devices with no newer agent for their system, or whose system Snow Atlas didn't name
    const rest = plan ? all - go.reduce((s, g) => s + g[1], 0) : 0, split = go.length > 1 || (go.length === 1 && rest > 0), each = go.map(([v, d], i) => `${i ? '' : 'Snow agent '}${v} on ${many(d, 'device')}`), old = go.some(([v]) => v !== x.latestAgent);
    const say = split ? `Please install ${each.length > 1 ? `${each.slice(0, -1).join(', ')} and ${each[each.length - 1]}` : each[0]}.${old ? ' Some of your operating systems are too old for the newest one.' : ''}${rest > 0 ? ` We'll check which agent the other ${n(rest)} can run.` : ''} Or tell us when suits and we'll plan it with you.`
      : plan && !go.length ? `Please tell us which operating system ${all === 1 ? 'this device is' : 'these devices are'} on, so we can check which Snow agent ${all === 1 ? 'it' : 'they'} can run.` : '';
    return { facts: rows.map((v) => [`Agent ${v.version}`, many(v.devices, 'device')]).concat(older || !rows.length ? [] : [['Support', said(rows[0].supportLabel).replace(/ \(in \d+ days?\)/, '')]], [['Agent to install', split ? go.map(([v, d]) => `${v} on ${n(d)}`).join(', ') : to && `Snow agent ${to}`]]),
      subject: `${many(all, 'device')} need${all === 1 ? 's' : ''} ${to && !split ? `Snow agent ${to}` : 'a newer Snow agent'}`,
      wrong: `${n(all)} of ${some} ${are} on ${older ? "an older Snow agent. It's still supported, but there's a newer one" : `Snow agent ${item}, which Flexera ${over ? 'no longer supports' : 'is about to stop supporting'}`}.`,
      doing: "We'll send you the list of devices, help you plan it and check each one is reporting afterwards.",
      need: say || `Please install ${to ? `Snow agent ${to}` : 'the latest Snow agent'} on ${all === 1 ? 'this device' : 'these devices'}, or tell us when suits and we'll plan it with you.` };
  }
  if (kind === 'coverage') {
    const all = +x.devices || 0, seen = +x.reporting || 0, gone = Math.max(0, all - seen), days = x.days || 7, not = gone === 1 ? "hasn't" : "haven't";
    return { facts: all ? [['Active devices', n(all)], [`Heard from in the last ${days} days`, `${n(seen)} (${Math.floor((100 * seen) / all)}%)`], ['Not heard from', n(gone)]] : [], ours: [['Our target', x.target ? `${x.target}%` : '']],
      subject: `${all ? many(gone, 'device') : 'Some devices'} ${not} sent inventory in the last ${days} days`,
      wrong: `${all ? `${n(gone)} of your ${n(all)} active devices` : 'Some of your devices'} ${not} sent any inventory in the last ${days} days, so your figures may be missing software that's in use.`,
      doing: "We'll send you the list of devices and work through it with you.", need: 'Please check these devices are still in use, and that the Snow agent is installed and running on them.' };
  }
  if (kind === 'arriving') {
    const since = (/^No new scans for (.+?):/.exec(f.text || '') || [])[1] || '', up = (x.extenders || []).filter((e) => !e.disabled).slice(0, 5);
    return { facts: [['Nothing new for', since]].concat(up.map((e) => [`Extender ${e.name}`, [said(e.status), caseDay(e.lastHeartbeat) && `last heartbeat ${caseDay(e.lastHeartbeat)}`].filter(Boolean).join(', ')])),
      subject: `No new inventory has arrived${since ? ` for ${since}` : ''}`, wrong: `No new inventory has reached Snow Atlas${since ? ` for ${since}` : ' recently'}, so your figures aren't up to date.`,
      doing: "We'll check the Extenders and agents from our side and find where it stops.", need: 'Please check the servers your Extenders run on are switched on and can reach the internet.' };
  }
  if (kind === 'housekeeping') { const old = +x.old90 || 0;
    return { facts: [['Not seen for over 90 days', old ? many(old, 'device') : '']], subject: `${old ? many(old, 'device') : 'Some devices'} not seen for over 90 days`,
      wrong: `${old ? many(old, 'device') : 'Some devices'} ${old === 1 ? "hasn't" : "haven't"} been seen for over 90 days, but ${old === 1 ? 'is' : 'are'} still in your Snow Atlas.`,
      doing: "Once you've confirmed, we'll archive them so your figures stay accurate.", need: "We'll send you the list. Please tell us if any of them are still in use." }; }
  return { facts: [], subject: 'Something in your Snow Atlas needs a look', wrong: 'We found something in your Snow Atlas that needs a look.', doing: "We'll look into it and tell you what we find.", need: "Nothing yet. We'll let you know if that changes." };
}
// Writes the whole case from what ORBIT knows, ready to be checked: subject, message, notes, priority and contact. f is the problem: text, title, level, key.
// It doesn't need the form, so it can be used anywhere. A person checks every one of these. When automatic raising is on (db/069, off for now), the service writes its own with CaseWords.cs
function caseDraft(c, f) {
  const x = c.th, s = caseSays(x, f), kind = f.key.split('|')[0], has = (l) => (l || []).filter((v) => v[1]), list = (l, dot) => l.map(([a, b]) => `${dot}${a}: ${b}`).join('\n'), facts = has(s.facts), ours = facts.concat(has(s.ours));
  const team = (TEAMS.find((t) => t.k === ME.home) || {}).n || 'SAM Technical';   // Customer Journey can raise them too
  const msg = [caseHello(c.contacts[0]), s.wrong, facts.length && `What we can see\n${list(facts, '- ')}`, `What we'll do\n${s.doing}`, `What we need from you\n${s.need}`, `Raised from ORBIT by ${ME.name}, ${team}, Softcat.`].filter(Boolean).join('\n\n');
  // Priority comes from how bad the problem is: red is High, amber Moderate, anything else Low. People can change it before raising
  return { short: `${s.subject} – ${c.n}`, kind: KIND[kind] || 'Snow Atlas', priority: f.level === 'red' ? '2 - High' : f.level === 'amber' ? '3 - Moderate' : '4 - Low', contact: (c.contacts[0] || [''])[0], msg,
    desc: `${f.text}\n\n${ours.length ? list(ours, '') + '\n\n' : ''}Read from ${x.platform || 'Snow Atlas'}${caseDay(x.checkedAt) ? ' on ' + caseDay(x.checkedAt) : ''}.\nRaised from ORBIT by ${ME.name} (${team}) on ${caseDay(new Date().toISOString())}.`, corr: `ORBIT|${f.key}` };
}
// SAMPLE: the ServiceNow groups. The real ones will need their IDs, not only their names. KEEP IN STEP: CaseGroups in OrbitStore.cs
const GROUPS = ['SAM Technical', 'SAM Intelligence'];
// Their open ServiceNow cases, under the question about who spotted it, so whoever raises this can check before they answer. The ones ORBIT raised say so
function theirCases(c) {
  const l = snHas(c); if (!l.length) return ''; const some = few(l);
  return `<div class="rcases"><b>Their open cases</b>${some.map((k) => `<p>${c.ss ? ssCaseLink(k, E(k.number)) : snLink(k)} ${E(k.title || '')}${k.issue ? ` <small>${raisedBy(k)}</small>` : ''}</p>`).join('')}${some.length < l.length ? `<p><small>and ${l.length - some.length} more on their page</small></p>` : ''}</div>`;
}
// Has the customer raised one themselves that's still open? Then ORBIT can't say who spotted this first, so it asks. Team Day's biggest number counts the answers, so it's never guessed
const theirOwn = (c) => snHas(c).some((k) => !k.issue);
// Opens the form. A customer with no ServiceNow ID can be looked at, but not raised. ready: opened from the Ready to raise list, so it offers the next one afterwards (ready-to-raise.js)
function openRaise(cn, key, ready) {
  const c = find(cn), f = (c.th.fixes || []).find((v) => v.key === key); if (!f || !mayRaise(c, key)) return; const d = caseDraft(c, f), last = caseFor(c, key), saved = !last && askedFor(c, key), x = c.th, ok = !!x.serviceNowSysId, asked = theirOwn(c);
  closeRaise(true); const el = document.createElement('div'); el.id = 'raisewrap';
  el.innerHTML = `<div class="scrim" data-act="raiseclose"></div><div class="rmodal" role="dialog" aria-label="Raise a ServiceNow case">
    <div class="card-h"><span class="tdot" style="background:#62d84e"></span><h3>Raise a ServiceNow case</h3><small>one problem, one case</small>
      <span class="sp"><span class="seg mini"><button class="on" data-act="raiseedit">Edit</button><button data-act="raiseprev">Preview</button></span></span></div>
    <div class="set redit"><div class="form">
      ${last ? `<p class="fine">${E(caseLine(last)[0])}. This raises a new one.</p>` : saved ? `<p class="fine">${E(askedLine(saved))}. This one takes its place.</p>` : ''}
      <div class="row2"><label class="fld"><span>Company (account)</span><div class="ro">${ok ? `${E(x.serviceNowName)} · ${E(x.serviceNowId)}` : '<span style="color:var(--amber)">No ServiceNow ID: add it in Sources first</span>'}</div></label>
        ${c.contacts.length ? `<label class="fld"><span>Customer contact</span><select id="r-contact">${c.contacts.map((p, i) => `<option value="${i}">${E(p[0])}${p[1] ? ` · ${E(p[1])}` : ''}</option>`).join('')}</select></label>`
          : `<div class="fld"><span>Customer contact</span><div class="ro">No contact yet, so nobody is named on this case</div>${fromSamSync(c) ? '<small>You can add one on their customer page in Sync.</small>' : ''}</div>`}</div>
      <div class="fld rfirst"><span>Who spotted this first?</span><span class="seg mini" role="group" aria-label="Who spotted this first?"><button type="button" class="${asked ? '' : 'on'}" data-first="us" aria-pressed="${!asked}">We did</button><button type="button" data-first="customer" aria-pressed="false">The customer told us</button></span>
        <small>${asked ? "They have a case of their own open. Check if it's about this, then choose." : 'Team Day counts the ones we spotted first, so please check.'}</small>${theirCases(c)}</div>
      <label class="fld"><span>Subject (short description) <em class="vis">customer can see this</em></span><input id="r-short" maxlength="160" value="${E(d.short)}"></label>
      <div class="row2"><label class="fld"><span>Category</span><div class="ro">${E(d.kind)}</div></label>
        <label class="fld"><span>Priority</span><select id="r-pri">${['1 - Critical', '2 - High', '3 - Moderate', '4 - Low'].map((p) => `<option ${p === d.priority ? 'selected' : ''}>${p}</option>`).join('')}</select></label></div>
      <div class="row2"><label class="fld"><span>Assignment group</span><select id="r-group">${ME.raw && ME.raw.notSent ? '<option value="">ServiceNow connector\'s group</option>' : ''}${GROUPS.map((g) => `<option>${g}</option>`).join('')}</select></label>
        <label class="fld"><span>Assigned to</span><input id="r-assign" value="${E(ME.name)}"></label></div>
      <label class="fld"><span>Message to the customer <em class="vis">customer can see this</em></span><textarea id="r-msg" rows="17">${E(d.msg)}</textarea></label>
      <label class="fld"><span>Technical details <em class="vis int">internal work notes</em></span><textarea id="r-desc" rows="8">${E(d.desc)}</textarea></label>
      <label class="fld"><span>Problem ID (correlation_id)</span><div class="ro"><code>${E(d.corr)}</code></div><small>Ties this case to this one problem, for auditing</small></label>
    </div></div>
    ${ME.raw && ME.raw.notSent ? '<p class="fine" role="note">Nothing is sent to ServiceNow yet: this is saved for review in the Admin console.</p>' : ''}
    <div class="rprev" hidden></div>
    <div class="ract"><p class="rerr" id="r-err" role="alert" hidden></p><button class="btn q" data-act="raiseclose">Cancel</button><button class="btn q" data-act="raiseprev">Preview</button><button class="btn" data-act="raisego" data-c="${E(c.n)}" data-k="${E(key)}" ${ok ? '' : 'disabled'}>Raise in ServiceNow</button></div></div>`;
  el.dataset.c = cn; el.dataset.k = key; el.dataset.spotted = asked ? '' : 'us'; if (ready) el.dataset.oneByOne = '1';   // not data-first or data-ready: those are the buttons', and a click anywhere in the form would count as one
  document.body.appendChild(el); setTimeout(() => document.getElementById('r-short')?.focus(), 50);
}
// What the case will look like once it's in ServiceNow, built from what's in the form right now
// Reads the form as it is now, for the preview and for raising
function raiseVals() {
  const el = document.getElementById('raisewrap'), c = find(el.dataset.c), x = c.th, v = (id) => document.getElementById(id).value, who = document.getElementById('r-contact'), p = (who && c.contacts[+who.value]) || ['', ''];
  return { c, x, contact: p, short: v('r-short'), pri: v('r-pri'), group: v('r-group'), assign: v('r-assign'), msg: v('r-msg'), desc: v('r-desc'), first: el.dataset.spotted, corr: `ORBIT|${el.dataset.k}`, kind: caseDraft(c, c.th.fixes.find((f) => f.key === el.dataset.k)).kind };
}
function showPreview(on) {
  const el = document.getElementById('raisewrap'); if (!el) return;
  el.querySelector('.redit').hidden = on; const pv = el.querySelector('.rprev'); pv.hidden = !on;
  el.querySelectorAll('.card-h .seg button').forEach((b) => b.classList.toggle('on', (b.dataset.act === 'raiseprev') === on));
  el.querySelector('.ract [data-act="raiseprev"]').hidden = on;
  if (!on) return; const r = raiseVals(), now = new Date().toLocaleString('en-GB', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
  const f2 = (a, b) => `<div class="pf"><span>${a}</span><b>${b}</b></div>`;
  pv.innerHTML = `<div class="sncase"><div class="snbar"><b>Case</b><span>New record</span><span class="sp"></span><span class="snpill">${E(r.pri)}</span></div>
    <div class="sngrid">${f2('Number', 'Assigned on save')}${f2('State', 'New')}${f2('Account', E(r.x.serviceNowName) + ` <small>${E(r.x.serviceNowId)}</small>`)}${f2('Priority', E(r.pri))}
      ${f2('Contact', r.contact[0] ? `${E(r.contact[0])} <small>${E(r.contact[1])}</small>` : 'Nobody yet')}${f2('Category', E(r.kind))}${f2('Assignment group', E(r.group) || 'From the ServiceNow connector\'s case settings (the first, if it has several)')}${f2('Assigned to', E(r.assign) || '—')}
      ${f2('Opened by', `${E(ME.name)} <small>via ORBIT</small>`)}${f2('Correlation ID', `<code>${E(r.corr)}</code>`)}</div>
    <div class="snsec"><span>Short description</span><p class="snshort">${E(r.short)}</p></div>
    <div class="snsec"><span>Additional comments <em class="vis">customer visible</em></span><div class="snnote cust"><small>${E(ME.name)} · ${now}</small><pre>${E(r.msg)}</pre></div></div>
    <div class="snsec"><span>Work notes <em class="vis int">internal</em></span><div class="snnote"><small>${E(ME.name)} · ${now}</small><pre>${E(r.desc)}</pre></div></div></div>
    <p class="fine" style="padding:0 20px">This is how the case will look in ServiceNow. The customer gets the comment above by email, from ServiceNow.</p>`;
}
function closeRaise(now) { shut('raisewrap', now); }
// Why this can't be raised yet, or ''. r is raiseVals()
const raiseWrong = (r) => ([r.short, r.msg, r.desc].some((s) => HUSH.test(s)) ? 'Take their technical health out of the words first. Customers never see it.' : r.first ? '' : 'Say who spotted this first.');
// The service raises the case (RaiseCase in OrbitStore.cs). Next to SAMSync it's only saved for review (not sent). In a demo it goes to the practice ServiceNow
let RAISING = false;
function doRaise(cn, key) {
  if (RAISING) return; const r = raiseVals(), b = document.querySelector('#raisewrap [data-act="raisego"]'), err = document.getElementById('r-err'), from = document.getElementById('raisewrap').dataset.oneByOne;
  err.textContent = raiseWrong(r); err.hidden = !err.textContent; if (!err.hidden) return;
  const next = from ? readyNext(cn, key) : ''; b.disabled = true; b.textContent = 'Raising…';
  // If it didn't work the form stays as it was, so nothing typed is lost
  sendCase(cn, key, { title: r.short, kind: r.kind, priority: r.pri, group: r.group, assign: r.assign, contact: r.contact[0], msg: r.msg, notes: r.desc, first: r.first }).then((k) => {
    if (k) { if (from) readyDone(k, cn, key, next); else closeRaise(); quietDraw(); return; } if (b.isConnected) { b.disabled = false; b.textContent = 'Raise in ServiceNow'; } });
}
// Raises one case, and gives back the case, or null if it didn't happen (having said why)
// first: who spotted the problem, 'us' or 'customer'. Team Day counts it (OrbitStore.cs)
let SAID = '';   // what the last one said, for readyDone
async function sendCase(cn, issue, v) {
  RAISING = true; const r = await api({ op: 'case.raise', key: cn, issue, ...v }).finally(() => { RAISING = false; });
  if (!r.ok) { if (r.code !== 'signin') toast(r.error); if (r.code === 'taken' || r.code === 'gone') { closeRaise(); REV = 0; sync(); } return null; }
  if (r.before === REV) REV = r.rev;   // as keep() does in saving.js
  if (r.notSent) { toast(SAID = 'Saved for review in the Admin console. Nothing was sent to ServiceNow'); return {}; }
  (RAISED[cn] = RAISED[cn] || {})[issue] = r.case;
  toast(SAID = r.linked ? `${r.case.number} was already open for this, so ORBIT linked it` : `${r.case.number} raised${r.practice ? ' in the practice ServiceNow. Nothing was sent to the customer' : ` in ServiceNow for ${cn}`}`);
  return r.case;
}

// Picking a different customer contact on a case updates the greeting in the customer message
document.addEventListener('change', (e) => { if (e.target.id !== 'r-contact') return; const c = find(document.getElementById('raisewrap').dataset.c), p = c.contacts[+e.target.value], m = document.getElementById('r-msg'); if (p) m.value = m.value.replace(/^(Hi [^,\n]*|Hello),/, () => caseHello(p)); });
// Who spotted it first
document.addEventListener('click', (e) => { const b = e.target.closest('[data-first]'), el = b && document.getElementById('raisewrap'); if (!el) return; el.dataset.spotted = b.dataset.first; el.querySelectorAll('[data-first]').forEach((x) => { x.classList.toggle('on', x === b); x.setAttribute('aria-pressed', x === b); }); });
