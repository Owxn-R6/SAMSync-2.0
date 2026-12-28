// Signing in, setting ORBIT up the first time, and choosing a password
// Puts the signed-in person into ME, using what the service says about them. Runs again if an admin changes their access while they're signed in,
// and takes them off a page they can no longer see. me.raw is kept to notice that change
function setMe(m) {
  // CAREFUL: ME.team is 'Technical' for SAM Technical (not its full name), and several places check for exactly that word. ME.home, the short key, is the safer one to check
  Object.assign(ME, { name: m.name, home: m.home, team: m.home === 'tech' ? 'Technical' : m.home ? teamOf(m.home).n : '', areas: m.areas, admin: m.admin, view: !!m.view, console: m.console || '', samsync: m.samsync || '', newsSeen: m.newsSeen || '', id: m.id, raw: m });
  if ((S.view === 'team' && !m.areas.includes(S.team)) || (!adminPages() && S.view === 'people') || (!ME.admin && S.view === 'sources')) { S.view = 'brief'; S.set = null; }
}
// People & access and Sources: admins only. People & access only away from SAMSync (next to it the admin console does that job). Next to SAMSync, Sources is only Source health and the Data check (sources.js)
const adminPages = () => ME.admin && OUTSIDE !== 'samsync';
// The teams this person may see, in the menu's order
const seen = () => TEAMS.filter((T) => ME.areas.includes(T.k));

/* ---------- signing in, setting ORBIT up the first time, and choosing your own password */
// What S goes back to when somebody signs out. Everything else in it is thrown away, so the next person never sees the last one's searches
const FRESH = { in: false, view: 'brief', cust: null, ask: null };
// A SAMSync temporary password, kept in memory only while they choose their own (see gateGo). Emptied by leave()
let TEMP = null;
// Signed in: remember the token, take the saved data, and show the Briefing
function enter(r) { TOKEN = r.token || TOKEN; setMe(r.me); takeSamSync(r.samsync); hydrate(r.data); REV = r.rev; const w = wanted(), from = launchFrom(); go(() => { S.in = true; S.wait = false; S.gate = null; S.gmsg = ''; if (w) S.cust = w; else placeFirst(); }); const m = document.querySelector('.main'); if (m && PLACE.top) m.scrollTop = PLACE.top; PLACE.top = 0; launch(from); }
// Signed out, by choice or because the service said so. Closes every open box and empties everything that was loaded
function leave(msg) {
  TEMP = null; if (!msg) placeForget();   // signed out by the service, they come back to the page they were on
  ['raisewrap', 'pmodal', 'peek'].forEach((id) => document.getElementById(id)?.remove());
  mnShut(); mnForget(); closePresent(); TD.d = null; wsForget(); closePaint(); TOKEN = ''; REV = 0; LAST = []; WAS = []; liveClear(); closeLook(true); takeSamSync(null); hydrate({});
  go(() => { Object.keys(S).forEach((k) => delete S[k]); Object.assign(S, FRESH, { gmsg: msg || '' }); });
  setTimeout(gateFocus, 60);
}
// Puts the cursor in the first empty box
const gateFocus = () => { const el = [...document.querySelectorAll('#signin input')].find((i) => !i.value); if (el) el.focus(); };
const pwHint = 'At least 10 characters. Three random words work well.';
// SAMSync accounts (Azure): KEEP IN STEP with PasswordRules.cs. The service checks again, including that it isn't their name or email
const samHint = "At least 12 characters, with a capital letter, a small letter, a number and a special character (like ! ? # or £). Don't use your name or email.";
function pwRules(p) {
  const miss = [];
  if (p.length < 12) miss.push('at least 12 characters');
  if (!/\p{Lu}/u.test(p)) miss.push('a capital letter');
  if (!/\p{Ll}/u.test(p)) miss.push('a small letter');
  if (!/\p{Nd}/u.test(p)) miss.push('a number');
  if (!/[^\p{L}\p{Nd}\s]/u.test(p)) miss.push('a special character (like ! ? # or £)');
  return miss.length ? 'Your password needs ' + (miss.length === 1 ? miss[0] : miss.slice(0, -1).join(', ') + ' and ' + miss[miss.length - 1]) + '.' : '';
}
// Azure only: if Microsoft or SAMSync has already signed them in, this just asks ORBIT to let them in. If it can't, the page says why
async function outsideEnter() {
  const r = await api({ op: 'enter' }); if (r.ok) { enter(r); return; }
  // Not signed in to SAMSync yet is normal: show the form without complaining
  S.wait = false; S.gmsg = OUTSIDE === 'samsync' && r.code === 'signin' ? '' : r.error; draw(); setTimeout(gateFocus, 60);
}
// One form with five uses, chosen by S.gate: in (sign in), setup (the very first person), change (swapping a one-time password),
// and in Azure: samsync (their SAMSync email and password) or microsoft (a button, because Microsoft asks for the password)
function signin() {
  // Still finding out whether they're signed in: a blank page, with the logo fading in only if it takes a moment
  if (S.wait) return `<div class="opening" aria-busy="true" aria-label="Opening ORBIT">${wm()}</div>`;
  const g = S.gate || OUTSIDE || 'in', [h, p, btn, body] = {
    in: ['Sign in', 'Use the account your ORBIT admin gave you.', 'Sign in', `<label for="u">Username</label><input id="u" value="${E(localStorage.getItem('orbit-user') || '')}" spellcheck="false" autocapitalize="off"><label for="p">Password</label><input id="p" type="password">`],
    setup: ['Set up ORBIT', "You're the first person here, so you'll be its admin. You can add everyone else afterwards.", 'Create my account', `<label for="nm">Your name</label><input id="nm"><label for="u">Username</label><input id="u" spellcheck="false" autocapitalize="off"><label for="p">Choose a password</label><input id="p" type="password" aria-describedby="ph"><small id="ph">${pwHint}</small><label for="p2">Type it again</label><input id="p2" type="password">`],
    change: ['Choose your password', 'The one you just used only works once. Only you will know the new one.', 'Save and open ORBIT', `<label for="p">New password</label><input id="p" type="password" aria-describedby="ph"><small id="ph">${pwHint}</small><label for="p2">Type it again</label><input id="p2" type="password">`],
    samsync: ['Sign in', 'Use the same email and password as Sync.', 'Sign in', `<label for="u">Email</label><input id="u" type="email" value="${E(localStorage.getItem('orbit-user') || '')}" spellcheck="false" autocapitalize="off"><label for="p">Password</label><input id="p" type="password">`],
    // KEEP IN STEP with SamSyncLogin.SignIn and SAMSync's own rule (at least 12 characters)
    samchange: ['Choose your password', "The one you just used was temporary. Your new one works in ORBIT and Sync, and only you will know it.", 'Save and open ORBIT', `<label for="p">New password</label><input id="p" type="password" aria-describedby="ph"><small id="ph">${samHint}</small><label for="p2">Type it again</label><input id="p2" type="password">`],
    microsoft: ['Sign in', S.gmsg ? '' : 'Opening ORBIT with your Microsoft account.', 'Sign in with Microsoft', ''],
  }[g];
  return `<div class="signin"><section class="brand">
      <div class="hero-logo"><div class="ring c"></div><div class="ring b"></div><div class="ring a"></div>${wm(true)}</div>
      <h1 class="display">Every team. Every source. One view.</h1><p>Connecting people, data and expertise to deliver a unified customer experience.</p></section>
    <form id="signin" autocomplete="off" novalidate><h2 class="display">${h}</h2><p>${p}</p>${body}
      <div id="gerr" class="gerr" role="alert">${E(S.gmsg || '')}</div>
      <button class="btn" type="submit">${btn} ${ic('arrow')}</button>
      ${g === 'in' ? '<div class="fine">Forgotten your password? Ask your ORBIT admin to reset it.</div>' : ''}${g === 'samsync' ? '<div class="fine">Forgotten your password? Use Forgot password on the Sync sign-in page. Your new password works here too.</div>' : ''}${g === 'change' || g === 'samchange' ?'<button class="quit" type="button" data-pp="cancelgate">Back to sign in</button>' : ''}${IN_APP ? '<button class="quit" type="button" data-win="close">Quit ORBIT</button>' : ''}</form></div>`;
}
const val = (id) => document.getElementById(id)?.value || '';
const twice = () => (val('p') !== val('p2') ? "Those two passwords don't match." : '');
// Sign-in always asks the service. This only catches boxes left empty, so the message is quicker
async function gateGo(form) {
  if (OUTSIDE === 'microsoft') { form.querySelector('.btn').disabled = true; outsideEnter(); return; }
  const g = S.gate || OUTSIDE || 'in', err = document.getElementById('gerr'), btn = form.querySelector('.btn'), say = (m) => { err.textContent = m; btn.disabled = false; };
  if (btn.disabled) return;
  if (g === 'in' && (!val('u').trim() || !val('p'))) return say('Type your username and password.');
  if (g === 'samsync' && (!val('u').trim() || !val('p'))) return say('Type your email and password.');
  if (g !== 'in' && g !== 'samsync' && twice()) return say(twice());
  btn.disabled = true; err.textContent = '';
  if (g === 'samchange' && pwRules(val('p'))) return say(pwRules(val('p')));
  const user = val('u').trim(), r = await api(g === 'samsync' ? { op: 'signin', email: user, pass: val('p') } : g === 'samchange' ? { op: 'signin', email: TEMP.email, pass: TEMP.pass, newPass: val('p') } : g === 'in' ? { op: 'login', user, pass: val('p') } : g === 'setup' ? { op: 'setup', name: val('nm'), user, pass: val('p') } : { op: 'password', pass: val('p') });
  // SAMSync's temporary password was right. It's held in this page only (never saved) until they've chosen their own
  if (!r.ok && g === 'samsync' && r.code === 'change') { TEMP = { email: user, pass: val('p') }; localStorage.setItem('orbit-user', user); go(() => { S.gate = 'samchange'; S.gmsg = ''; }); setTimeout(gateFocus, 60); return; }
  // Back to the start if the temporary password stopped working meanwhile (changed elsewhere, or a lockout)
  if (!r.ok && g === 'samchange' && r.code !== 'pass') { leave(r.error); return; }
  if (!r.ok) { if (r.code === 'signin') { leave(r.error); return; } say(r.error); if (g === 'in' || g === 'samsync') { const p = document.getElementById('p'); p.value = ''; p.focus(); } return; }
  TEMP = null;
  // Only the username is remembered on this PC, never the password
  if (user) localStorage.setItem('orbit-user', user);
  // A one-time password was right, but only lets them choose their own. They aren't in ORBIT until they have
  if (r.mustChange) { TOKEN = r.token; go(() => { S.gate = 'change'; S.gmsg = ''; }); setTimeout(gateFocus, 60); return; }
  enter(r);
  if (g === 'setup') bringOver();
}
// Anything saved on this PC before ORBIT had accounts moves into the shared store once, when the first admin sets ORBIT up
// Can go once nobody has work saved from before 12 Dec 2026
async function bringOver() {
  const read = (k) => { try { return JSON.parse(localStorage.getItem(k) || 'null') || {}; } catch { return {}; } }, old = { cust: {}, plats: read('orbit-plats'), am: read('orbit-am'), svc: read('orbit-cust-svc'), align: read('orbit-align'), rules: read('orbit-rules'), logos: read('orbit-logos') };
  const list = read('orbit-new-cust'); if (Array.isArray(list)) list.forEach((c) => { old.cust[c.n] = { am: c.am || '', plats: c.plats || [], sn: c.sn || null }; });
  const jobs = Object.entries(old).flatMap(([s, o]) => Object.entries(o).map(([k, v]) => [s, k, v])); if (!jobs.length) return;
  for (const [s, k, v] of jobs) keep(s, k, v);
  if (await saved('Your earlier changes have been brought over.')) ['new-cust', 'plats', 'am', 'cust-svc', 'align', 'rules', 'logos', 'raised'].forEach((k) => localStorage.removeItem('orbit-' + k));
  REV = 0; sync();
}
