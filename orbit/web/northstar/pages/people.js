// People & access (admins). On a PC, or with Microsoft's sign-in. Next to SAMSync the menu opens the admin console instead (menu.js)
/* ============================================================ PEOPLE & ACCESS (admins) */
// "today", "yesterday" or the number of days, counted by calendar day and not by 24 hours
const dayAgo = (t) => { const d = new Date(t), n = Math.round((new Date().setHours(0, 0, 0, 0) - new Date(d).setHours(0, 0, 0, 0)) / 864e5); return n <= 0 ? 'today' : n === 1 ? 'yesterday' : 'on ' + d.toLocaleDateString('en-GB', { day: 'numeric', month: 'short' }); };
// The small label by a name: turned off, one-time password ran out, or hasn't signed in yet
const pState = (p) => (!p.active ? '<i class="pst r">Turned off</i>' : p.expired ? '<i class="pst a">One-time password ran out</i>' : p.waiting ? '<i class="pst a">Waiting for first sign-in</i>' : p.lastIn ? `Signed in ${dayAgo(p.lastIn)}` : '');
// The table. A new team gets its own column by itself
function pplTable() {
  if (S.pplErr) return `<p class="tnone">${E(S.pplErr)}</p>`;
  if (!S.ppl) return '<p class="tnone">Loading people…</p>';
  return `<table class="tbl ptbl"><tr><th scope="col">Person</th><th scope="col">Team</th>${TEAMS.map((T) => `<th scope="col" class="c">${T.n}</th>`).join('')}<th scope="col" class="c">Admin</th><th scope="col"></th></tr>
    ${S.ppl.map((p) => `<tr class="${p.active ? '' : 'isoff'}"><td><b>${E(p.name)}</b><small>${E(p.user)}${pState(p) ? ' · ' + pState(p) : ''}</small></td><td><span class="pill">${TEAMS.find((T) => T.k === p.home).n}</span></td>${TEAMS.map((T) => p.areas.includes(T.k)).concat(p.admin).map((v) => `<td class="c"><span class="tick ${v ? 'on' : ''}" role="img" aria-label="${v ? 'Yes' : 'No'}">${v ? '✓' : ''}</span></td>`).join('')}<td><button class="btn sm q" data-pp="edit" data-id="${p.id}">Edit</button></td></tr>`).join('')}</table>`;
}
async function loadPeople() {
  // The last good list stays on screen if this fails, with the reason
  const r = await api({ op: 'people' }); S.ppl = r.ok ? r.people.sort((a, b) => b.active - a.active || a.name.localeCompare(b.name)) : S.ppl; S.pplErr = r.ok ? '' : r.error;
  const box = document.getElementById('ppl'); if (box) box.innerHTML = pplTable();
}
function people() {
  loadPeople();
  return `<div class="ph reveal"><div><h1 class="display">People & access</h1><p>Everyone who can sign in, and the teams each person can see. Their menu only shows the teams that are ticked.</p></div><button class="btn sp" data-pp="add">+ Add a person</button></div>
    <section class="card reveal ptw" style="--i:1" id="ppl">${pplTable()}</section>`;
}
// Every box on this page goes through this, so there's only ever one open
function pBox(html) {
  document.getElementById('pmodal')?.remove();
  document.body.insertAdjacentHTML('beforeend', `<div id="pmodal"><div class="scrim"></div><div class="rmodal psm" role="dialog" aria-modal="true" aria-labelledby="pmh">${html}</div></div>`);
  setTimeout(() => document.querySelector('#pmodal input:not([type=checkbox]), #pmodal .btn')?.focus(), 60);
}
const pClose = () => shut('pmodal');
// An on or off switch. lock: shown but can't be changed, such as somebody's home team
const tog = (id, on, label, note, c, lock) => `<label class="tog" style="--c:${c}"><input type="checkbox" data-area="${id}" ${on ? 'checked' : ''} ${lock ? 'disabled' : ''}><span class="sw"></span><span class="tl"><b>${label}</b>${note ? `<small>${note}</small>` : ''}</span></label>`;
// Adding somebody (p is null) or changing them. The service checks all of it again, including that the person saving is an admin
function personBox(p) {
  const self = p && p.id === ME.id, home = p ? p.home : 'tech', areas = p ? p.areas : [home];
  pBox(`<form id="pform" data-id="${p ? p.id : ''}" autocomplete="off" novalidate><div class="card-h"><h3 id="pmh">${p ? E(p.name) : 'Add a person'}</h3></div><div class="pform">
      <div class="pcols">${fld('Name', `<input id="pn" value="${p ? E(p.name) : ''}" maxlength="60">`)}${fld(OUTSIDE ? 'Work email' : 'Username', `<input id="pu" value="${p ? E(p.user) : ''}" spellcheck="false" autocapitalize="off" maxlength="${OUTSIDE ? 120 : 40}" ${p || OUTSIDE ? 'data-own="1"' : ''}>`, OUTSIDE ? `The one they sign in to ${OUTSIDE === 'samsync' ? 'Sync' : 'Microsoft'} with.` : '')}</div>
      ${fld('Home team', `<select id="ph2">${TEAMS.map((T) => `<option value="${T.k}" ${T.k === home ? 'selected' : ''}>${T.n}</option>`).join('')}</select>`, 'ORBIT opens in this team\'s version, and they can act on its list.')}
      <fieldset><legend>Teams they can see</legend><div class="ptogs">${TEAMS.map((T) => tog(T.k, areas.includes(T.k) || T.k === home, T.n, '', T.c, T.k === home)).join('')}</div></fieldset>
      <fieldset><legend>Admin</legend>${tog('admin', p && p.admin, 'ORBIT admin', self ? "You can't remove your own admin access." : 'Can add people, change access, and manage Sources.', 'var(--pink)', self)}</fieldset>
      <div id="perr" class="gerr" role="alert"></div></div>
    <div class="pfoot">${p && !self ? `${OUTSIDE ? '' : `<button type="button" class="btn sm q" data-pp="reset" data-id="${p.id}">Reset password</button>`}<button type="button" class="btn sm q" data-pp="${p.active ? 'off' : 'on'}" data-id="${p.id}">${p.active ? 'Turn off account' : 'Turn account on'}</button>` : ''}<span class="grow"></span><button type="button" class="btn sm q" data-pp="close">Cancel</button><button class="btn sm" type="submit">${p ? 'Save' : 'Add person'}</button></div></form>`);
}
// Shown once: ORBIT only keeps a scrambled copy, so nobody can look it up later
const tempBox = (p, temp) => pBox(`<div class="card-h"><span class="pk ok">✓</span><h3 id="pmh" style="margin-left:10px">${E(p.name)} can sign in</h3></div><div class="pform"><div class="ptemp"><div><small>Username</small><b>${E(p.user)}</b></div><div><small>One-time password</small><code id="ptemp">${E(temp)}</code></div></div>
    <p class="phint">This is the only time you'll see this password, so copy it now. They choose their own when they first sign in. It stops working after 7 days.</p></div><div class="pfoot"><span class="grow"></span><button type="button" class="btn sm q" data-pp="copy">Copy password</button><button type="button" class="btn sm" data-pp="close">Done</button></div>`);
// Next to SAMSync it's SAMSync's password, with SAMSync's rules, and changing it here changes it there too
const myPassBox = () => pBox(`<form id="mypass" autocomplete="off" novalidate><div class="card-h"><h3 id="pmh">Change your password</h3></div><div class="pform">${OUTSIDE === 'samsync' ? '<p class="phint">One password opens both ORBIT and Sync, so this changes it for both.</p>' : ''}${fld('Current password', '<input id="mo" type="password">')}${fld('New password', '<input id="p" type="password">', OUTSIDE === 'samsync' ? samHint : pwHint)}${fld('Type it again', '<input id="p2" type="password">')}<div id="perr" class="gerr" role="alert"></div></div>
    <div class="pfoot"><span class="grow"></span><button type="button" class="btn sm q" data-pp="close">Cancel</button><button class="btn sm" type="submit">Change password</button></div></form>`);
// unlock lets the buttons be used again after an error; perr shows the error
const unlock = () => document.querySelectorAll('#pmodal .btn').forEach((b) => (b.disabled = false)), perr = (m) => { const e = document.getElementById('perr'); if (e) e.textContent = m; unlock(); };
async function personSave(form) {
  const btn = form.querySelector('[type=submit]'); if (btn.disabled) return; btn.disabled = true; perr(''); btn.disabled = true;
  const on = [...form.querySelectorAll('[data-area]:checked')].map((x) => x.dataset.area), id = form.dataset.id;
  const r = await api({ op: 'person', id, name: val('pn'), user: val('pu'), home: val('ph2'), areas: on.filter((x) => x !== 'admin'), admin: on.includes('admin') });
  if (!r.ok) return perr(r.error);
  // The answer only has a temp password for somebody new. That's the one time it exists in readable form
  if (r.temp) tempBox(r.person, r.temp); else { pClose(); toast(id ? `${r.person.name}'s details saved` : `${r.person.name} can now open ORBIT with their ${OUTSIDE === 'samsync' ? 'Sync sign-in' : 'Microsoft account'}`); }
  loadPeople(); if (id === ME.id) sync();
}
// For your own password, in the menu. People signed out by a reset choose theirs on the sign-in page instead
async function myPassSave(form) {
  const btn = form.querySelector('[type=submit]'); if (btn.disabled) return;
  const sam = OUTSIDE === 'samsync';
  if (sam && !val('mo')) return perr('Type your current password.');
  if (sam && pwRules(val('p'))) return perr(pwRules(val('p')));
  if (twice()) return perr(twice());
  perr(''); btn.disabled = true;
  const r = await api({ op: sam ? 'samsync.password' : 'password', old: val('mo'), pass: val('p') });
  if (!r.ok) { if (r.code === 'signin') { pClose(); leave(r.error); return; } return perr(r.error); }
  pClose(); toast(sam ? 'Password changed. Use the new one for ORBIT and Sync.' : 'Password changed');
}
// Suggests a username from the name, until they type their own (data-own remembers that they did)
const userFrom = (n) => { const w = n.normalize('NFD').replace(/[^\p{L}\p{N} ]/gu, '').toLowerCase().replace(/[^a-z0-9 ]/g, '').split(' ').filter(Boolean); return w.length > 1 ? w[0][0] + w[w.length - 1] : w[0] || ''; };
document.addEventListener('input', (e) => {
  if (e.target.id === 'pu') e.target.dataset.own = 1;
  if (e.target.id === 'pn') { const u = document.getElementById('pu'); if (!u.dataset.own) u.value = userFrom(e.target.value); }
});
document.addEventListener('change', (e) => { if (e.target.id !== 'ph2') return;
  document.querySelectorAll('#pmodal [data-area]').forEach((x) => { if (x.dataset.area === 'admin') return; const home = x.dataset.area === e.target.value; if (x.disabled && !home) x.checked = false; x.disabled = home; if (home) x.checked = true; }); });
document.addEventListener('submit', (e) => {
  const f = { signin: gateGo, pform: personSave, mypass: myPassSave }[e.target.id]; if (!f) return; e.preventDefault(); f(e.target); });
// data-pp says which button it was: add, edit, close, mypass, cancelgate, copy, reset, off, on. Reset and off need a second click, so neither happens by accident
document.addEventListener('click', async (e) => {
  const b = e.target.closest('[data-pp]'); if (!b) return;
  const k = b.dataset.pp, p = (S.ppl || []).find((x) => x.id === b.dataset.id);
  if (k === 'add') personBox(null);
  if (k === 'edit' && p) personBox(p);
  if (k === 'close') pClose();
  if (k === 'mypass' && OUTSIDE !== 'microsoft') myPassBox();   // with Microsoft's sign-in, Microsoft looks after the password
  if (k === 'cancelgate') { api({ op: 'logout' }); leave(''); }
  if (k === 'copy') { try { await navigator.clipboard.writeText(document.getElementById('ptemp').textContent); b.textContent = 'Copied'; } catch { getSelection().selectAllChildren(document.getElementById('ptemp')); b.textContent = 'Press Ctrl+C'; } }
  if ((k === 'reset' || k === 'off') && !b.dataset.sure) { b.dataset.sure = 1; b.textContent = k === 'reset' ? 'Click again to reset' : 'Click again to turn off'; return; }
  if ((k === 'reset' || k === 'off' || k === 'on') && p) {
    b.disabled = true; const r = await api(k === 'reset' ? { op: 'reset', id: p.id } : { op: 'active', id: p.id, on: k === 'on' });
    if (!r.ok) return perr(r.error);
    if (k === 'reset') tempBox(p, r.temp); else { pClose(); toast(`${p.name}'s account is ${k === 'on' ? 'on' : 'off'}`); }
    loadPeople();
  }
});
document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && document.getElementById('pmodal')) { e.stopImmediatePropagation(); pClose(); } }, true);
