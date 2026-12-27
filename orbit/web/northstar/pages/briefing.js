// Home: the time, a greeting, one search bar (24 Dec 2026) and the daily brief under it (27 Dec 2026, home-brief.js). The view is still 'brief', so saved places keep working. What the search bar finds and answers is in search.js
/* ============================================================ HOME
   Nothing else goes here. All of a team's jobs are the first page under that team, your customers are a door in Customers, and What's new is behind your name (menu.js).
   S.askt is what's typed, S.ask the question being answered. While there's an answer the clock steps aside and the bar moves to the top (.asked) */
const homeTwo = (n) => String(n).padStart(2, '0'), homeSpans = (t) => [...t].map((x) => `<span>${x}</span>`).join('');
const hello = () => { const h = new Date().getHours(); return h < 12 ? 'Good morning' : h < 18 ? 'Good afternoon' : 'Good evening'; };
function brief() {
  const d = new Date(), on = !!S.ask, day = homeBrief();
  return `<div class="hm ${on ? 'asked' : ''} ${day ? 'briefed' : ''}">
    <div class="hm-hi"><time class="hm-t" id="hmt" aria-label="The time">${homeSpans(`${homeTwo(d.getHours())}:${homeTwo(d.getMinutes())}`)}<small>${homeSpans(homeTwo(d.getSeconds()))}</small></time>
      <h1><span id="hmh">${hello()}</span>, ${E(ME.name.split(' ')[0])}</h1><p>Welcome to ORBIT</p></div>
    <div class="hm-f"><label class="hm-b">${ic('search')}<input id="askin" type="text" autocomplete="off" spellcheck="false" maxlength="200" role="combobox" aria-expanded="false" aria-controls="askl" placeholder="Search for a customer, or ask a question" aria-label="Search for a customer, or ask a question" value="${E(S.askt || '')}"><button class="hm-x" data-act="closeask" aria-label="Back to the clock" ${on ? '' : 'hidden'}>×</button></label>
      <div class="hm-r" id="askl" role="listbox" aria-label="What it could be" hidden></div>
      ${day ? '' : `<p class="hm-say">${ME.home ? 'We see everything, so nothing gets missed.' : "ORBIT doesn't know which team you're in. Ask whoever looks after the admin console to set it."}</p>`}</div>
    ${day}
    <div class="hm-a" id="askbody" aria-live="polite">${on ? askBody() : ''}</div></div>`;
}
// Ticks on the second, and only the digits that changed move. It stops by itself when Home isn't showing
let homeTimer = 0;
function homeTick() {
  clearTimeout(homeTimer); const digits = document.querySelectorAll('#hmt span'); if (!digits.length) return;
  const d = new Date(), now = [d.getHours(), ':', d.getMinutes(), d.getSeconds()].map((x) => (x === ':' ? x : homeTwo(x))).join('');
  digits.forEach((el, i) => { if (el.textContent === now[i]) return; el.textContent = now[i]; if (!calm()) el.animate([{ opacity: 0, transform: 'translateY(-.22em)' }, { opacity: 1, transform: 'none' }], { duration: 240, easing: EASE }); });
  document.getElementById('hmh').textContent = hello(); hbTick(); homeTimer = setTimeout(homeTick, 1004 - d.getMilliseconds());
}

/* Your customers: the ones you look after, matched by your name (as the admin console has it) against each customer's people. A door in Customers, and "mine" in the search bar.
   Those people come from SAMSync (account manager, Intelligence analyst, support, consultant) and from each customer's settings in ORBIT */
const sameName = (a) => !!(a && ME.name && a.trim().toLowerCase() === ME.name.trim().toLowerCase());
// What you are to this customer, in words: [] when you're nobody to them
function myRoles(c) {
  const s = c.ss || {}, v = CSET[c.n] || {}, r = [];
  if (sameName(c.am)) r.push('Account manager');
  if ((v.intel && sameName(v.intelName)) || sameName(s.intel)) r.push('Intelligence');
  if (v.cjt && sameName(v.cjtName)) r.push('Customer Journey');
  if (sameName(alignedTo(c)) || (s.projects || []).some((p) => p.open && sameName(p.who))) r.push('Consultant');
  if (sameName(s.support)) r.push('SAM support'); if (sameName(s.l3)) r.push('L3'); if (sameName(s.itxm)) r.push('ITXM');
  return r;
}
const mine = () => allCust().filter((c) => myRoles(c).length);
/* Unassigned: SAMSync customers nobody looks after yet (16 Dec 2026). A new SAMSync account starts with its people empty,
   so it's in nobody's "Your customers" until someone is set. They're under Customers, in the Unassigned customers door (customers.js).
   KEEP IN STEP with myRoles above: the same people, matched to anybody instead of to you */
const hasPeople = (c) => { const s = c.ss || {}, v = CSET[c.n] || {}, set = (x) => !!(x && String(x).trim());
  return set(c.am) || set(s.intel) || set(s.support) || set(s.l3) || set(s.itxm) || (v.intel && set(v.intelName)) || (v.cjt && set(v.cjtName))
    || set(alignedTo(c)) || (s.projects || []).some((p) => p.open && set(p.who)); };
const unassigned = () => allCust().filter((c) => fromSamSync(c) && c.ss.active && !hasPeople(c));
