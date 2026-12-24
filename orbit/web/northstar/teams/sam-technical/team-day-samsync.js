// SAM Technical: Team Day, ORBIT and SAMSync together (23 Dec 2026): the two logos joining, and one customer's journey through both. The rest of Team Day is team-day.js, loaded first.
/* Six months of both, not just ORBIT. The two logos join when somebody clicks past the first slide.
   ITS NAME: SAMSync is called Sync everywhere people can read it (Rob, 23 Dec 2026). Its code and its addresses still say SAMSync, so the notes in here do too.
   CAREFUL: everything said about either of them is something it does today. If a page goes, its line goes from here too. */

/* ============================================================ WORDS TO CHANGE BEFORE THE DAY */
const TD_NAME = { o: 'ORBIT', s: 'Sync', b: 'ORBIT and Sync' };
// A customer's journey with us: [whose, a few words, one short line]. o ORBIT, s SAMSync, b both of them. Whose each one is came from Rob
const TD_PATH = [['s', 'They join us', 'Their people, their products, who looks after them.'], ['b', 'We set them up', 'The project in Sync. Their platforms in ORBIT.'], ['o', 'We watch over them', 'Checked and scored every day.'],
  ['o', 'We spot it first', 'The problem found, the case already written.'], ['b', "We're there for them", 'Their cases and ours, with HOT customers first.'], ['s', 'They renew', 'Seen coming, with everything it covers.']];
// The slides, in order. Each is one of tdPlan's in team-day.js, and the start and the finish go on by themselves.
// Three more are ready if they're ever wanted, and only need their name putting in here: td-how (How it works), td-tide (The tide) and td-orbit (Raised and gone)
const TD_STORY = ['td-path', 'td-first', 'td-built', 'td-found', 'td-kinds', 'td-cust', 'td-health', 'td-story', 'td-back', 'td-next'];
// Whose each slide is, and which step of the journey it's about. KEEP IN STEP: a slide about one step is whoever's that step is
const TD_WHOSE = { 'td-first': 'b', 'td-found': 'o', 'td-kinds': 'o', 'td-cust': 'b', 'td-health': 'o', 'td-story': 'o', 'td-back': 'o', 'td-tide': 'b', 'td-orbit': 'o' }, TD_AT = { 'td-first': 2, 'td-built': 3, 'td-found': 4, 'td-kinds': 4, 'td-cust': 5 };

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
/* The two joined: ORBIT in the middle, SAMSync's frame around it. 400 wide. Every piece rests where it ends up, and on the first slide it arrives from somewhere else (team-day-samsync.css), so somebody who asked for less movement just sees it joined */
const tdLock = () => `<g class="sam"><g class="pc tl"><path class="frame" d="M40 128V82a42 42 0 0 1 42-42h46"/></g><g class="pc br"><path class="frame" d="M360 272v46a42 42 0 0 1-42 42h-46"/></g><g class="pc dt"><circle class="dot" cx="334" cy="66" r="28"/></g><g class="pc bl"><rect class="sq" x="38" y="306" width="56" height="56" rx="15"/></g></g><g class="orb"><g transform="translate(40 40) scale(1.25)">${tdOrb()}</g></g>`;
// Each logo on its own. o ORBIT, s SAMSync, b the two of them joined
const tdMark = (k) => `<svg class="td-mk ${k}" viewBox="${{ o: '22 40 212 176', s: '4 4 32 32', b: '20 20 360 360' }[k]}" aria-hidden="true">${k === 'o' ? tdOrb() : k === 's' ? tdSync40 : tdLock()}</svg>`;
// SAMSync with its name, and the two of them side by side
const tdSam = () => `<span class="td-sam" aria-label="${TD_NAME.s}">${tdMark('s')}<b>${TD_NAME.s}</b></span>`, tdDuo = () => `<span class="td-duo">${wm()}<i aria-hidden="true"></i>${tdSam()}</span>`;
// Whose slide it is, beside the small words above its title
const tdWhose = (k) => (!k ? '' : `<span class="td-by">${k !== 's' ? tdMark('o') + TD_NAME.o : ''}${k === 'b' ? '<i>and</i>' : ''}${k !== 'o' ? tdMark('s') + TD_NAME.s : ''}</span>`);

/* ============================================================ THE SLIDES */
// The second half of the first slide: its words step aside, and the two logos slide past each other a corner at a time and click together. was: the first half, on its way out
function tdJoin(was) {
  const rays = Array.from({ length: 10 }, (_, i) => `<line x1="200" y1="20" x2="200" y2="-34" transform="rotate(${i * 36} 200 200)"/>`).join('');
  return `<div class="tdj"><div class="tdj-bye" aria-hidden="true" inert>${was}</div><svg class="tdj-art" viewBox="0 0 400 400" role="img" aria-label="${TD_NAME.b}, joined together"><circle class="wave" cx="200" cy="200" r="190"/><circle class="wave late" cx="200" cy="200" r="190"/><g class="done">${tdLock()}</g><g class="hit">${rays}</g></svg><h2 class="display">${TD_NAME.o} <i>and</i> ${TD_NAME.s}</h2><p>Two tools. One team. We built both.</p><small>They just clicked.</small></div>`;
}
// A customer's journey, handed from one tool to the other and back. A step that's both of theirs has the two logos joined, as the room has just seen them
const tdJourney = () => `${tdHead('One customer. Every step of the way.', '', true, 'SAM Technical')}<div class="td-path" style="--n:${TD_PATH.length}"><div class="line"><i></i><span><b></b></span></div><ol>${TD_PATH.map(([k, t, say], i) => `<li class="${k}" style="--i:${i}"><span class="td-stop">${tdMark(k)}</span><b class="display">${E(t)}</b><p>${E(say)}</p><small>${TD_NAME[k]}</small></li>`).join('')}</ol></div>`;
// Which step of that journey a slide is about
const tdStep = (n) => (n ? `<span class="td-step" role="img" aria-label="Step ${n} of ${TD_PATH.length}">${TD_PATH.map((x, i) => `<i class="${i + 1 === n ? 'on' : i + 1 < n ? 'was' : ''}"></i>`).join('')}</span>${E(TD_PATH[n - 1][1])}` : '');
