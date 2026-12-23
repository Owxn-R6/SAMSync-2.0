// SAM Technical: Team Day, the parts about SAMSync, and ORBIT and SAMSync together (23 Dec 2026). The rest of Team Day is team-day.js, loaded first.
/* Six months of both, not just ORBIT: what each one does, and the two logos joining together when somebody clicks past the first slide.
   CAREFUL: everything said about SAMSync here is something it does today. If a page goes from SAMSync, its line goes from here too. */

/* ============================================================ WORDS TO CHANGE BEFORE THE DAY */
// What SAMSync does: [icon, a few words, one short line]. Six at most
const TD_SYNC = [
  ['M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8M4.5 20.5a7.5 7.5 0 0 1 15 0', 'Every customer', 'Their people, their products and who looks after them.'],
  ['M4 7.5h16v12H4zM9 7.5V5h6v2.5M4 13h16', 'Every project', 'Our consultancy work, task by task.'],
  ['M6 3.5h8l4 4v13H6zM9 13.5l2.2 2.2L15.5 11', 'Every health check', 'Written, reviewed and signed off.'],
  ['M4 5h16v11H10l-4 4v-4H4zM8 10.5h8', 'Every case', 'From ServiceNow and from Flexera.'],
  ['M12 21c-3.9 0-6.5-2.5-6.5-6 0-4 3.6-5.6 4-11.5 3.4 1.6 4.6 4.4 4.4 6.6 1-.4 1.6-1.2 1.8-2.2 1.8 1.8 2.8 4.2 2.8 7.1 0 3.5-2.6 6-6.5 6', 'HOT customers', 'Who needs us most, since when, and why.'],
  ['M4 6h16v14H4zM4 10.5h16M8.5 3.5v4M15.5 3.5v4', 'Every renewal', 'Seen coming, with the products it covers.']];
// The two side by side: [a few words, one short line], four each
const TD_BOTH = {
  o: ["How they're doing", [['Checked every day', 'And scored out of 100.'], ['Problems spotted early', 'Often before they notice.'], ['The case, already written', 'We check it and raise it.'], ['Proof it worked', 'The next reading shows it has gone.']]],
  s: ['Who they are', [['Their people and products', 'And who looks after them.'], ['Our projects with them', 'Consultancy and health checks, to sign-off.'], ['Every case they have', 'With HOT customers first.'], ['When they renew', 'Seen coming, not found out.']]] };
// A customer's journey with us: [whose, a few words, one short line]. o: ORBIT, s: SAMSync
const TD_PATH = [['s', 'They join us', 'Their people, their products, who looks after them.'], ['s', 'We set them up', 'The project, task by task, to sign-off.'], ['o', 'We watch over them', 'Checked and scored every day.'],
  ['o', 'We spot it first', 'The problem found, the case already written.'], ['s', "We're there for them", 'Every case, with HOT customers first.'], ['s', 'They renew', 'Seen coming, with everything it covers.']];

/* ============================================================ THE TWO LOGOS, DRAWN
   Drawn rather than pictures, so they stay sharp on a big screen and each piece can move. ORBIT's was measured from web/orbit-mark.png. SAMSync's is its own. KEEP IN STEP: frontend/src/components/SamSyncLogo.tsx */
let tdIds = 0;
// Its colours from top left to bottom right, [how far, colour, how solid], read off the picture
const TD_INK = [[.093, '#ff61cd', .86], [.213, '#ff52c7', .81], [.394, '#ff3abe', .74], [.5, '#ff2aba', .69], [.606, '#ff36e1', .64], [.704, '#f33eff', .63], [.787, '#cf3fff', .7], [.852, '#b941ff', .75], [.907, '#a942ff', .8]];
// ORBIT's: the ring, cut where the white line passes in front of it, the thin line behind, and the dot. 256 wide, its middle at 128, 128
function tdOrb() {
  const i = ++tdIds, l = '32,169.5', r = '222,84.5', line = (k, sweep) => `<path class="${k}" d="M${l}A104 27.5 -24.1 0 ${sweep} ${r}"/>`;
  return `<defs><linearGradient id="tdo${i}" gradientUnits="userSpaceOnUse" x1="74" y1="74" x2="182" y2="182">${TD_INK.map(([o, c, a]) => `<stop offset="${o}" stop-color="${c}" stop-opacity="${a}"/>`).join('')}</linearGradient>
    <mask id="tdk${i}" maskUnits="userSpaceOnUse" x="0" y="0" width="256" height="256"><rect width="256" height="256" fill="#fff"/><path d="M${l}A104 27.5 -24.1 0 0 ${r}" fill="none" stroke="#000" stroke-width="16.4"/></mask>
    <mask id="tdb${i}" maskUnits="userSpaceOnUse" x="0" y="0" width="256" height="256"><rect width="256" height="256" fill="#fff"/><circle cx="128" cy="128" r="62.5" fill="none" stroke="#000" style="stroke-width:26"/></mask></defs>
    <g mask="url(#tdb${i})">${line('back', 1)}</g><circle cx="128" cy="128" r="62.5" fill="none" stroke="url(#tdo${i})" style="stroke-width:26" mask="url(#tdk${i})"/>${line('front', 0)}<circle class="pip" cx="75.5" cy="174" r="10.2"/>`;
}
const tdSync40 = '<path class="frame" d="M 7 17.5 V 11 A 4 4 0 0 1 11 7 H 17.5"/><path class="frame" d="M 33 22.5 V 29 A 4 4 0 0 1 29 33 H 22.5"/><rect class="dot" x="21.5" y="6" width="12.5" height="12.5" rx="6.25"/><rect class="sq" x="6" y="21.5" width="12.5" height="12.5" rx="3.2"/>';
const tdMark = (k) => (k === 'o' ? `<svg class="td-mk o" viewBox="22 40 212 176" aria-hidden="true">${tdOrb()}</svg>` : `<svg class="td-mk s" viewBox="4 4 32 32" aria-hidden="true">${tdSync40}</svg>`);
// SAMSync with its name, the way SAMSync writes it, and the two of them side by side
const tdSam = () => `<span class="td-sam" aria-label="SAMSync">${tdMark('s')}<span><b>SAM</b>Sync</span></span>`, tdDuo = () => `<span class="td-duo">${wm()}<i aria-hidden="true"></i>${tdSam()}</span>`;
// Whose slide it is, beside the small words above its title. o ORBIT, s SAMSync, b both
const tdWhose = (k) => (!k ? '' : `<span class="td-by">${k !== 's' ? `${tdMark('o')}ORBIT` : ''}${k === 'b' ? '<i>and</i>' : ''}${k !== 'o' ? `${tdMark('s')}SAMSync` : ''}</span>`);

/* The two joined: ORBIT in the middle, SAMSync's frame around it. 400 wide. Every piece rests where it ends up, and arrives from somewhere else (team-day-samsync.css), so somebody who asked for less movement just sees it joined.
   how: 1 they bump into each other, and get it right the second time. 2 they spin round each other until they're one. 3 the pieces slide around, and click */
function tdLocked(how) {
  const orb = () => `<g transform="translate(40 40) scale(1.25)">${tdOrb()}</g>`, rays = Array.from({ length: 10 }, (_, i) => `<line x1="200" y1="${how === 1 ? 118 : 20}" x2="200" y2="${how === 1 ? 74 : -34}" transform="rotate(${i * 36} 200 200)"/>`).join('');
  // The spinning one shows each logo as it is, whirling round with two fainter ones behind it, and then what they turn into
  const whirl = how === 2 ? [2, 1, 0].map((n) => `<g class="whirl w${n}"><g class="wo">${orb()}</g><g class="ws"><g transform="translate(80 80) scale(6)">${tdSync40}</g></g></g>`).join('') : '';
  return `<svg class="tdj-art" viewBox="0 0 400 400" role="img" aria-label="ORBIT and SAMSync, joined together"><circle class="wave" cx="200" cy="200" r="190"/><circle class="wave late" cx="200" cy="200" r="190"/>${whirl}<g class="done"><g class="sam"><g class="pc tl"><path class="frame" d="M40 128V82a42 42 0 0 1 42-42h46"/></g><g class="pc br"><path class="frame" d="M360 272v46a42 42 0 0 1-42 42h-46"/></g><g class="pc dt"><circle class="dot" cx="334" cy="66" r="28"/></g><g class="pc bl"><rect class="sq" x="38" y="306" width="56" height="56" rx="15"/></g></g><g class="orb">${orb()}</g></g><g class="hit">${rays}</g></svg>`;
}
const TD_JOKE = { 1: 'It took a couple of goes.', 2: 'Now try telling them apart.', 3: 'They just clicked.' };
// The second half of the first slide: its words step aside and the two logos come together. was: the first half, on its way out
const tdJoin = (how, was) => `<div class="tdj how${how}"><div class="tdj-bye" aria-hidden="true" inert>${was}</div>${tdLocked(how)}<h2 class="display">ORBIT <i>and</i> SAMSync</h2><p>Two tools. One team. We built both.</p><small>${TD_JOKE[how]}</small></div>`;

/* ============================================================ THE SLIDES */
// Everything SAMSync does
const tdSync = () => `${tdHead('Everything about a customer.<em>All in SAMSync.</em>', '', true, "What we've built")}<ol class="td-sync">${TD_SYNC.map(([art, t, say], i) => `<li class="td-panel ${t.startsWith('HOT') ? 'hot' : ''}" style="--i:${i}"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="${art}"/></svg><b>${E(t)}</b><span>${E(say)}</span></li>`).join('')}</ol>`;
// The two of them side by side, and what each one tells the other. The lights really are what's passed across: ORBIT's score and cases go to SAMSync, and SAMSync's customers, people and projects come to ORBIT
function tdSides() {
  const side = (k, i) => `<section class="td-panel td-side ${k}" style="--i:${i}"><h3>${k === 'o' ? wm() : tdSam()}<span>${E(TD_BOTH[k][0])}</span></h3><ol>${TD_BOTH[k][1].map(([t, say], n) => `<li style="--i:${n}"><b>${E(t)}</b><span>${E(say)}</span></li>`).join('')}</ol></section>`;
  return `${tdHead(`Two tools. One picture.<em>${E(TD_BUILT_FOR)}</em>`, '', true, "What we've built")}<div class="td-sides">${side('o', 0)}<div class="td-swap" aria-hidden="true"><div class="to"><span>Health scores<br>and cases</span><p><i></i></p></div><div class="fro"><p><i></i></p><span>Customers, people<br>and projects</span></div></div>${side('s', 1)}</div>`;
}
// A customer's journey, handed from one tool to the other and back
const tdJourney = () => `${tdHead('One customer. Every step of the way.', '', true, 'SAM Technical')}<div class="td-path" style="--n:${TD_PATH.length}"><div class="line"><i></i><span><b></b></span></div><ol>${TD_PATH.map(([k, t, say], i) => `<li class="${k}" style="--i:${i}"><span class="td-stop">${tdMark(k)}</span><b class="display">${E(t)}</b><p>${E(say)}</p><small>${k === 'o' ? 'ORBIT' : 'SAMSync'}</small></li>`).join('')}</ol></div>`;
// Which step of that journey a slide is about
const tdStep = (n) => (n ? `<span class="td-step" role="img" aria-label="Step ${n} of ${TD_PATH.length}">${TD_PATH.map((x, i) => `<i class="${i + 1 === n ? 'on' : i + 1 < n ? 'was' : ''}"></i>`).join('')}</span>${E(TD_PATH[n - 1][1])}` : '');
// Every case, whoever spotted it: ORBIT's on the left, the customers' own from SAMSync on the right. rows: [how many, what it is, colour]
function tdBothCases(o, c) {
  const side = (k, i, big, words, rows) => `<section class="td-panel td-half ${k}" style="--i:${i}"><h3>${k === 'o' ? wm() : tdSam()}</h3><b class="display big">${tdN(big)}</b><p>${words}</p><ol>${rows.map(([v, t, kind], n) => `<li class="${kind}" style="--i:${n}"><span>${t}<b>${tdN(v)}</b></span><u><i style="width:${((100 * v) / Math.max(1, big)).toFixed(1)}%"></i></u></li>`).join('')}</ol></section>`;
  return `${tdHead('Every case. Whoever spots it.')}<div class="td-halves">${side('o', 0, o.raised, 'raised by us, from ORBIT', [[o.shut, 'Closed', 'g'], [o.done, 'Proven gone', 'g']])}${side('s', 1, c.raised, 'raised by customers, all in SAMSync', [[c.done, 'Closed', 'g']])}</div>`;
}
// What we've put right, and who we've brought on board
const tdBothDone = (p, l) => `${tdHead('Fixed. And delivered.')}<div class="td-halves tall">${[['o', p.gone, `${p.gone === 1 ? 'problem' : 'problems'} found, and now gone`, `Out of ${p.found.toLocaleString('en-GB')} ORBIT found.`], ['s', l.length, tdImps(l), 'New customers, set up as projects in SAMSync.']].map(([k, v, words, small], i) => `<section class="td-panel td-half ${k}" style="--i:${i}"><h3>${k === 'o' ? wm() : tdSam()}</h3><b class="display big">${tdN(v)}</b><p>${words}</p><small>${small}</small></section>`).join('')}</div>`;

/* ============================================================ THE STORY, IN ORDER
   Three ways of telling it, to pick from (23 Dec 2026). Each is a list of slides from tdPlan in team-day.js. [a slide, others]: when that one has to be left out, the others go in instead */
const TD_STORY = {
  1: ['td-how', 'td-found', 'td-tide', 'td-kinds', 'td-sync', 'td-cust', 'td-first', 'td-health', 'td-story', 'td-built', 'td-back', 'td-next'],
  2: ['td-sides', 'td-how', ['td-cases', 'td-orbit', 'td-cust'], 'td-tide', ['td-done', 'td-kinds', 'td-first'], 'td-health', 'td-story', 'td-back', 'td-next'],
  3: ['td-path', 'td-first', 'td-built', 'td-found', 'td-kinds', 'td-cust', 'td-health', 'td-story', 'td-back', 'td-next'] };
// Whose each slide is, and which step of the journey it's about in the third one
const TD_WHOSE = { 'td-found': 'o', 'td-orbit': 'o', 'td-kinds': 'o', 'td-tide': 'b', 'td-cust': 's', 'td-first': 's', 'td-health': 'o', 'td-story': 'o', 'td-back': 'o', 'td-cases': 'b', 'td-done': 'b' }, TD_AT = { 'td-first': 2, 'td-built': 3, 'td-found': 4, 'td-kinds': 4, 'td-cust': 5 };
