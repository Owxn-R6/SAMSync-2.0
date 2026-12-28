// Signing in, setting ORBIT up the first time, and choosing a password
// Puts the signed-in person into ME, using what the service says about them. Runs again if an admin changes their access while they're signed in,
// and takes them off a page they can no longer see. me.raw is kept to notice that change
function setMe(m) {
  // CAREFUL: ME.team is 'Technical' for SAM Technical (not its full name), and several places check for exactly that word. ME.home, the short key, is the safer one to check
  Object.assign(ME, { name: m.name, home: m.home, team: m.home === 'tech' ? 'Technical' : m.home ? teamOf(m.home).n : '', areas: m.areas, admin: m.admin, view: !!m.view, support: !!m.support, console: m.console || '', samsync: m.samsync || '', newsSeen: m.newsSeen || '', id: m.id, raw: m });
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
// [what's said when it's missing, its tick on the sign-in page, the test]
const PW_NEEDS = [['at least 12 characters', '12 characters', (p) => p.length >= 12], ['a capital letter', 'A capital letter', (p) => /\p{Lu}/u.test(p)], ['a small letter', 'A small letter', (p) => /\p{Ll}/u.test(p)], ['a number', 'A number', (p) => /\p{Nd}/u.test(p)], ['a special character (like ! ? # or £)', 'A special character', (p) => /[^\p{L}\p{Nd}\s]/u.test(p)]];
function pwRules(p) {
  const miss = PW_NEEDS.filter(([, , ok]) => !ok(p)).map(([say]) => say);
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
// ORBIT large, on its own moving light (Rob, 24 Dec 2026: "use the new theming as much as possible, make it so much clearer"). Nothing makes them wait: they can type from the first moment
const SI_SAY = ['We see everything.', 'So nothing gets missed.'], SI_SHUT = 'Except your password.';
const siPw = (label, id = 'p', about = '') => `<label for="${id}">${label}</label><span class="si-pw"><input id="${id}" type="password" aria-describedby="${about}gerr">${id === 'p' ? '<button type="button" class="si-show" aria-label="Show password">Show</button>' : ''}</span>`;
function signin() {
  // Still finding out whether they're signed in: a blank page, with the logo fading in only if it takes a moment
  if (S.wait) return `<div class="opening" aria-busy="true" aria-label="Opening ORBIT">${wm()}</div>`;
  const who = E(localStorage.getItem('orbit-user') || ''), again = siPw('Type it again', 'p2'), back = '<button class="quit" type="button" data-pp="cancelgate">Back to sign in</button>';
  // [the headline, the line under it, the button, the boxes, what goes under the button]
  const g = S.gate || OUTSIDE || 'in', [h, p, btn, body, more = ''] = {
    in: [...SI_SAY, 'Sign in', `<label for="u">Username</label><input id="u" value="${who}" spellcheck="false" autocapitalize="off">${siPw('Password')}`, '<p class="si-help">Forgotten your password? Ask your ORBIT admin to reset it.</p>'],
    setup: ['Set up ORBIT', "You're the first person here, so you'll be its admin. You can add everyone else afterwards.", 'Create my account', `<label for="nm">Your name</label><input id="nm"><label for="u">Username</label><input id="u" spellcheck="false" autocapitalize="off">${siPw('Choose a password', 'p', 'ph ')}<small id="ph">${pwHint}</small>${again}`],
    change: ['Choose your password', 'The one you just used only works once. Only you will know the new one.', 'Save and open ORBIT', `${siPw('New password', 'p', 'ph ')}<small id="ph">${pwHint}</small>${again}`, back],
    // BETA: the email and password go when single sign-on arrives
    samsync: [...SI_SAY, 'Sign in', `<label for="u">Email</label><input id="u" type="email" value="${who}" spellcheck="false" autocapitalize="off">${siPw('Password')}`, '<p class="si-fine"><b>Beta</b>Your Sync password, until single sign-on.</p><p class="si-help">Forgotten it? Reset it on the Sync sign-in page.</p>'],
    // KEEP IN STEP with SamSyncLogin.SignIn and SAMSync's own rule (at least 12 characters)
    samchange: ['Choose your password', 'Only you will know it. It works in ORBIT and Sync.', 'Save and open ORBIT', `${siPw('New password', 'p', 'ph pn ')}<ul class="si-rules" id="ph">${PW_NEEDS.map(([, tick]) => `<li>${tick}</li>`).join('')}</ul><small id="pn">Don't use your name or email.</small>${again}`, back],
    microsoft: [...SI_SAY, 'Sign in with Microsoft', S.gmsg ? '' : '<p class="si-note">Opening ORBIT with your Microsoft account.</p>'],
  }[g];
  return `<div class="signin${['setup', 'change', 'samchange'].includes(g) ? ' more' : ''}"><div class="si-in"><div class="hero-logo">${wm()}</div><h1 class="display">${h}</h1><p class="si-sub">${p}</p>
    <form id="signin" autocomplete="off" novalidate>${body}<div id="gerr" class="gerr" role="alert">${E(S.gmsg || '')}</div>
      <button class="btn" type="submit">${btn}</button>${more}${IN_APP ? '<button class="quit" type="button" data-win="close">Quit ORBIT</button>' : ''}</form></div></div>`;
}
// While they type a password the line under the headline says what ORBIT can't see. Only on the two pages that say it sees everything
function siLook() {
  const sub = document.querySelector('.signin .si-sub'), p = document.getElementById('p'); if (!sub || ![SI_SAY[1], SI_SHUT].includes(sub.textContent)) return;
  const t = document.activeElement === p && p.value ? SI_SHUT : SI_SAY[1]; if (sub.textContent === t) return; sub.textContent = t; if (!calm()) sub.animate([{ opacity: 0, transform: 'translateY(6px)' }, { opacity: 1, transform: 'none' }], { duration: 220, easing: 'ease-out' });
}
const inSignin = (e) => e.target.closest?.('#signin'), CAPS = 'Caps Lock is on.';
document.addEventListener('input', (e) => { if (!inSignin(e)) return; const err = document.getElementById('gerr'); if (err.textContent !== CAPS) err.textContent = ''; siLook(); document.querySelectorAll('.si-rules li').forEach((li, i) => li.classList.toggle('ok', PW_NEEDS[i][2](val('p')))); });
document.addEventListener('focusin', (e) => { if (inSignin(e)) siLook(); }); document.addEventListener('focusout', (e) => { if (inSignin(e)) setTimeout(siLook); });
// Says when Caps Lock is on, but never over an error they still have to read
for (const k of ['keydown', 'keyup']) document.addEventListener(k, (e) => { if (!inSignin(e) || !['p', 'p2'].includes(e.target.id) || !e.getModifierState) return; const err = document.getElementById('gerr'); if (!err.textContent || err.textContent === CAPS) err.textContent = e.getModifierState('CapsLock') ? CAPS : ''; });
document.addEventListener('click', (e) => { const b = e.target.closest('.si-show'); if (!b) return; const p = document.getElementById('p'), on = p.type === 'password'; siShow(on); p.focus({ preventScroll: true }); p.setSelectionRange(p.value.length, p.value.length); });
function siShow(on) { document.querySelectorAll('#p, #p2').forEach((i) => { i.type = on ? 'text' : 'password'; }); const b = document.querySelector('.si-show'); if (b) { b.textContent = on ? 'Hide' : 'Show'; b.setAttribute('aria-label', on ? 'Hide password' : 'Show password'); } }
const val = (id) => document.getElementById(id)?.value || '';
const twice = () => (val('p') !== val('p2') ? "Those two passwords don't match." : '');
// Sign-in always asks the service. This only catches boxes left empty, so the message is quicker
async function gateGo(form) {
  if (OUTSIDE === 'microsoft') { form.querySelector('.btn').disabled = true; outsideEnter(); return; }
  const g = S.gate || OUTSIDE || 'in', err = document.getElementById('gerr'), btn = form.querySelector('.btn'), word = btn.textContent;
  // Something's wrong: say what, give the button back, and a small shake of the head
  const say = (m) => { err.textContent = m; btn.disabled = false; btn.textContent = word; if (!calm()) form.animate([0, -9, 8, -6, 4, 0].map((x) => ({ transform: `translateX(${x}px)` })), { duration: 340, easing: 'ease-out' }); };
  if (btn.disabled) return;
  if (g === 'in' && (!val('u').trim() || !val('p'))) return say('Type your username and password.');
  if (g === 'samsync' && (!val('u').trim() || !val('p'))) return say('Type your email and password.');
  if (g !== 'in' && g !== 'samsync' && twice()) return say(twice());
  btn.disabled = true; err.textContent = '';
  if (g === 'samchange' && pwRules(val('p'))) return say(pwRules(val('p')));
  siShow(false); btn.textContent = g === 'in' || g === 'samsync' ? 'Signing in' : 'Saving';   // a password they chose to show goes back to dots before anything else happens
  const user = val('u').trim(), r = await api(g === 'samsync' ? { op: 'signin', email: user, pass: val('p') } : g === 'samchange' ? { op: 'signin', email: TEMP.email, pass: TEMP.pass, newPass: val('p') } : g === 'in' ? { op: 'login', user, pass: val('p') } : g === 'setup' ? { op: 'setup', name: val('nm'), user, pass: val('p') } : { op: 'password', pass: val('p') });
  // SAMSync's temporary password was right. It's held in this page only (never saved) until they've chosen their own
  if (!r.ok && g === 'samsync' && r.code === 'change') { TEMP = { email: user, pass: val('p') }; localStorage.setItem('orbit-user', user); go(() => { S.gate = 'samchange'; S.gmsg = ''; }); setTimeout(gateFocus, 60); return; }
  // Back to the start if the temporary password stopped working meanwhile (changed elsewhere, or a lockout)
  if (!r.ok && g === 'samchange' && r.code !== 'pass') { leave(r.error); return; }
  if (!r.ok) { if (r.code === 'signin') { leave(r.error); return; } say(r.error); if (g === 'in' || g === 'samsync') { const p = document.getElementById('p'); p.value = ''; p.focus(); siLook(); } return; }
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
