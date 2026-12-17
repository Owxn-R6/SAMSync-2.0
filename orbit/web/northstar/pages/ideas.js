// Suggest an idea
/* ============================================================ IDEAS. Anyone can suggest one from any page. Each goes to the Orbit Sync shared inbox with their name
   on it, and the team decides what to do from there. ORBIT has no list of ideas (Rob, 12 Dec 2026). */
const INBOX = 'Orbit Sync';   // the shared inbox ideas go to
// [key, words, colour]: r red, a amber, blank grey. The words go at the front of the email's subject
const PAIN = [['stop', 'Stops me working', 'r'], ['slow', 'Slows me down', 'a'], ['nice', 'Nice to have', '']];
const IKIND = ['New feature', 'Change something', "Something's broken"], IOFTEN = ['Daily', 'Weekly', 'Now and then'];
// A new team adds itself to this list. A new page has to be added by hand, and to herePage below
const IWHERE = () => ['The whole app', 'Home', 'Customers', "A customer's page", 'Team actions', 'How ORBIT works', ...TEAMS.map((T) => T.n), ...(OUTSIDE === 'samsync' ? [] : ['People & access', 'Sources']), 'Somewhere else'];
const myTeam = () => (ME.home ? teamOf(ME.home).n : 'No team yet');
/* ---- the form. What's typed is kept in IDRAFT, so closing it by accident loses nothing */
let IDRAFT = null;
// Fills in "Where in ORBIT?" with the page they were on
const herePage = () => (S.cust ? "A customer's page" : S.set ? 'Sources' : S.view === 'team' ? teamOf(S.team).n + (S.tt ? `: ${TEAM_MENU[S.tt]}` : '') : { brief: 'Home', customers: 'Customers', work: 'Team actions', platform: 'How ORBIT works', people: 'People & access', sources: 'Sources' }[S.view] || 'The whole app');
function openIdea() {
  const old = document.getElementById('ideawrap'); if (old && !old.classList.contains('closing')) return; if (old) old.remove();
  IDRAFT = IDRAFT || { kind: IKIND[0], want: '', help: '', pain: '', often: '', shot: '' }; IDRAFT.where = herePage(); const D = IDRAFT;
  const pick = (k, list) => `<div class="ipick" role="group">${list.map(([v, l]) => `<button type="button" data-ik="${k}" data-iv="${E(v)}" class="${D[k] === v ? 'on' : ''}" aria-pressed="${D[k] === v}">${E(l)}</button>`).join('')}</div>`, same = (a) => a.map((v) => [v, v]);
  const el = document.createElement('div'); el.id = 'ideawrap';
  el.innerHTML = `<div class="iscrim" data-ideaclose="1"></div><form class="rmodal" id="ideaform" role="dialog" aria-modal="true" aria-label="Suggest an idea">
    <div class="card-h"><h3>Suggest an idea</h3><small>from ${E(ME.name)}, ${E(myTeam())}</small></div>
    <div class="iform">
      <div class="fld"><span>What is it?</span>${pick('kind', same(IKIND))}</div>
      <label class="fld"><span>Where in ORBIT?</span><select data-if="where">${IWHERE().map((w) => `<option ${w === D.where ? 'selected' : ''}>${E(w)}</option>`).join('')}</select></label>
      <label class="fld"><span>What would you like?<b class="req">needed</b></span><textarea data-if="want" id="iwant" rows="3" placeholder="As much detail as you can">${E(D.want)}</textarea></label>
      <label class="fld"><span>How would it help your work?</span><textarea data-if="help" rows="2" placeholder="What takes too long today, or what it would save">${E(D.help)}</textarea></label>
      <div class="fld"><span>How much does it matter?<b class="req">needed</b></span>${pick('pain', PAIN)}</div>
      <div class="fld"><span>How often would you use it?</span>${pick('often', same(IOFTEN))}</div>
      <div class="fld"><span>Screenshot</span><div id="ishot">${shotBox()}</div><small>Please leave out customer names and details.</small></div>
      <p class="ierr" id="ierr" role="alert" hidden></p>
    </div>
    <div class="ract"><small class="ito">Goes to the ${INBOX} inbox with your name on it</small><button type="button" class="btn q" data-ideaclose="1">Cancel</button><button class="btn">Send idea</button></div></form>`;
  document.body.appendChild(el); setTimeout(() => document.getElementById('iwant')?.focus(), 50);
}
// What's shown for the screenshot: the picture with Remove, or the box to add one
const shotBox = () => (IDRAFT.shot ? `<div class="ishot"><img src="${IDRAFT.shot}" alt="Your screenshot"><button type="button" class="btn sm q" data-shotdel="1">Remove</button></div>` : '<label class="idrop">Choose a picture, or paste one with Ctrl+V<input type="file" accept="image/*" id="ifile"></label>');
const closeIdea = () => shut('ideawrap');
const ideaErr = (m) => { const p = document.getElementById('ierr'); p.textContent = m; p.hidden = !m; if (m) p.scrollIntoView({ block: 'nearest' }); };
// Screenshots are shrunk first, so they don't fill the space ORBIT has on this PC
function takeShot(file) {
  if (!file || !/^image\//.test(file.type)) { ideaErr('That file isn\'t a picture.'); return; }
  const url = URL.createObjectURL(file), im = new Image();
  im.onerror = () => { URL.revokeObjectURL(url); ideaErr('ORBIT couldn\'t open that picture.'); };
  im.onload = () => { const k = Math.min(1, 1200 / Math.max(im.width, im.height)), c = document.createElement('canvas'); c.width = Math.round(im.width * k); c.height = Math.round(im.height * k); c.getContext('2d').drawImage(im, 0, 0, c.width, c.height); URL.revokeObjectURL(url);
    IDRAFT.shot = c.toDataURL('image/jpeg', .8); const b = document.getElementById('ishot'); if (b) { b.innerHTML = shotBox(); ideaErr(''); } };
  im.src = url;
}
/* The email each idea becomes. Who sent it is always on it, and Reply goes straight to them.
   Prototype: shows the email instead of sending it. The real one needs the inbox's address and a way for ORBIT to send mail (IT). */
// TO MAKE IT REAL: send what this gives back, then change the "nothing was sent" words in sendIdea
function ideaMail(D) {
  const p = PAIN.find((x) => x[0] === D.pain), one = D.want.trim().split('\n')[0], about = one.length > 70 ? one.slice(0, 67).trimEnd() + '…' : one;
  return { subject: `${p[1]} · ${D.kind}: ${about}`, rows: [['From', `${ME.name}, ${myTeam()}`], ['Type', D.kind], ['Where in ORBIT', D.where], ['How much it matters', p[1]], ['How often', D.often || 'Not said'], ['Sent', new Date().toLocaleString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' })]] };
}
// Only two things are needed: what they'd like, and how much it matters
function sendIdea() {
  const D = IDRAFT; if (!D.want.trim()) { ideaErr('Tell us what you would like first.'); document.getElementById('iwant').focus(); return; } if (!D.pain) { ideaErr('Choose how much it matters.'); return; }
  const m = ideaMail(D), box = document.getElementById('ideaform');
  box.innerHTML = `<div class="card-h"><span class="pk ok">✓</span><h3 style="margin-left:10px">Thank you, ${E(ME.name)}</h3></div>
    <div class="iform"><p class="isent">The team will reply to you if they need to know more.</p>
      <div class="imail"><small>Prototype: nothing was sent. This is the email ${INBOX} would get.</small><h4>${E(m.subject)}</h4><dl>${m.rows.map(([a, b]) => `<dt>${a}</dt><dd>${E(b)}</dd>`).join('')}</dl>
        <b>What they would like</b><p>${E(D.want.trim())}</p>${D.help.trim() ? `<b>How it would help</b><p>${E(D.help.trim())}</p>` : ''}${D.shot ? `<b>Screenshot</b><img src="${D.shot}" alt="Your screenshot">` : ''}</div></div>
    <div class="ract"><button type="button" class="btn" id="idone" data-ideaclose="1">Close</button></div>`;
  IDRAFT = null; document.getElementById('idone').focus();
}
document.addEventListener('click', (e) => {
  const at = (k) => e.target.closest(`[data-${k}]`); let b;
  if (at('ideaopen')) openIdea();
  else if (at('ideaclose')) closeIdea();
  // data-ik is the question and data-iv the answer picked. Clicking the same answer again clears it, except for "What is it?", which always has one
  else if ((b = at('ik'))) { const k = b.dataset.ik; IDRAFT[k] = IDRAFT[k] === b.dataset.iv && k !== 'kind' ? '' : b.dataset.iv; b.parentElement.querySelectorAll('button').forEach((x) => { const on = x.dataset.iv === IDRAFT[k]; x.classList.toggle('on', on); x.setAttribute('aria-pressed', on); }); ideaErr(''); }
  else if (at('shotdel')) { IDRAFT.shot = ''; document.getElementById('ishot').innerHTML = shotBox(); }
});
document.addEventListener('input', (e) => { const f = e.target.dataset.if; if (f && IDRAFT) { IDRAFT[f] = e.target.value; ideaErr(''); } });
document.addEventListener('change', (e) => { if (e.target.id === 'ifile') takeShot(e.target.files[0]); });
document.addEventListener('paste', (e) => { if (!document.getElementById('ideawrap')) return; const f = [...(e.clipboardData?.files || [])].find((x) => /^image\//.test(x.type)); if (f) { e.preventDefault(); takeShot(f); } });
document.addEventListener('submit', (e) => { if (e.target.id === 'ideaform') { e.preventDefault(); if (IDRAFT) sendIdea(); } });
// true at the end means this hears Escape before the rest of ORBIT, so it only closes this box
document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && document.getElementById('ideawrap')) { e.stopImmediatePropagation(); closeIdea(); } }, true);
