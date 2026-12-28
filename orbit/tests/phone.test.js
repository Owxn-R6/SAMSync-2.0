// Checks ORBIT on a phone (shared/phone.js and styles/33-phone.css): a laptop can't be changed by it, every page is still reachable, and a finger can do what a mouse can. build.ps1 runs it: node tests/phone.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');
const web = path.join(__dirname, '..', 'web', 'northstar'), read = (f) => fs.readFileSync(path.join(web, f), 'utf8'), files = (d, end) => fs.readdirSync(path.join(web, d), { withFileTypes: true }).flatMap((f) => (f.isDirectory() ? files(`${d}/${f.name}`, end) : f.name.endsWith(end) ? [`${d}/${f.name}`] : []));
const css = read('styles/33-phone.css').replace(/\/\*[\s\S]*?\*\//g, ''), js = read('shared/phone.js'), index = read('index.html');

/* ---------- the laptop version can't change ---------- */
{
  const at = css.indexOf('@media'), open = css.indexOf('{', at), when = css.slice(at + 6, open).trim(); let deep = 0, end = open; for (; end < css.length; end++) { if (css[end] === '{') deep++; if (css[end] === '}' && !--deep) break; }
  assert.strictEqual((css.slice(0, at) + css.slice(end + 1)).trim(), '.phbar, .phpages { display: none; }', 'outside the @media there is one rule only: hide the bar and the row of pages');
  assert.strictEqual(js.match(/const PHONE = matchMedia\('([^']+)'\)/)[1], when, 'phone.js and 33-phone.css agree on what a phone is');
  const sheets = [...index.matchAll(/<link rel="stylesheet" href="([^"]+)"/g)].map((m) => m[1]); assert.strictEqual(sheets[sheets.length - 1], 'styles/33-phone.css', 'it has the last word');
  assert(/<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">/.test(index), 'the page is as wide as the phone, and pinching to zoom still works');
}

/* ---------- a pretend page ---------- */
const on = {}, body = new Set(), clicked = [], TEAMS = [{ k: 'tech', n: 'SAM Technical', c: '#39f', menu: ['todo', 'health', 'eng'], main: 'health' }, { k: 'dex', n: 'Aternity DEX', c: '#1cb', menu: ['todo', 'eng'] }, { k: 'one', n: 'One page', c: '#fff', menu: ['todo'] }];
let phone = true, last = false, scroller = null;
const btn = (sel) => ({ sel, disabled: false, click() { clicked.push(sel); }, focus() {}, setAttribute() {}, querySelector: () => ({}) }), page = { console, clearTimeout() {}, setTimeout: () => 1, navigator: {}, location: {}, E: (s) => s, ic: (k) => `<svg ${k}/>`, plural: (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`,
  matchMedia: (q) => ({ q, get matches() { return phone; }, addEventListener() {} }), getComputedStyle: (e) => ({ overflowX: e.wide ? 'auto' : 'visible' }), S: { in: true, view: 'brief' }, ME: { home: 'tech', areas: ['tech', 'dex'] }, teamOf: (k) => TEAMS.find((t) => t.k === k), menuOn: (T) => page.S.tt || T.main || null, menuName: (T) => T.n.replace('SAM ', ''), menuWord: (T, k) => k, hotCust: () => [1, 2], prLast: () => last, closeLook() {}, openLook() {}, nameAt: () => null, rowName: () => null, LOOK_ROWS: '.row',
  document: { addEventListener: (k, f) => (on[k] = on[k] || []).push(f), body: { classList: { contains: (c) => body.has(c), toggle: (c, v) => (v ? body.add(c) : body.delete(c)) } }, querySelectorAll: () => { page.asked = (page.asked || 0) + 1; return []; }, querySelector: (s) => (s === '.side' ? {} : btn(s)) } };
page.window = page; vm.createContext(page); vm.runInContext(js, page, { filename: 'phone.js' }); const run = (c) => vm.runInContext(c, page), S = page.S;

/* ---------- every page is still there ---------- */
{
  const bar = run('phBar()'); for (const [data, word] of [['data-view="brief"', 'Home'], ['data-view="customers"', 'Customers'], ['data-team-go="tech"', 'Technical'], ['data-phmenu="1"', 'Menu']]) assert(bar.includes(data) && bar.includes(`<span>${word}</span>`), `the bar has ${word}`);
  assert(bar.includes('2 HOT customers') && /class="on" data-view="brief" aria-current="page"/.test(bar), 'how many are HOT, and where you are');
  page.ME.home = null; assert(!run('phBar()').includes('data-team-go'), 'somebody with no team gets the other three'); page.ME.home = 'tech';
  Object.assign(S, { view: 'team', team: 'tech' }); const row = run('phPages()'); for (const k of TEAMS[0].menu) assert(row.includes(`data-tt="${k}"`), `a team's pages are along the top: ${k}`);
  S.team = 'dex'; assert(/<button class="on" data-team-go="dex">/.test(run('phPages()')), "a team with a page of its own that isn't in its menu has that first"); S.team = 'one'; assert.strictEqual(run('phPages()'), '', 'one page needs no row'); Object.assign(S, { team: 'tech', cust: 'Contoso Ltd' }); assert.strictEqual(run('phPages()'), '', "and it isn't on a customer's page"); S.cust = null;
  // The menu is the laptop's own, so a page added there is on phones too
  const menu = read('shared/menu.js'); assert(menu.includes('<nav class="side" id="menu" aria-label="Main">') && menu.includes('${phPages()}<div class="page">') && menu.includes('${phBar()}</div>`') && !/\.side[^{]*\.(nav|tnav|grp|subnav|adm|me)\b[^{]*\{[^}]*display: none/.test(css.replace(/\.side > \.nav:is\(\[data-view="brief"\], \[data-view="customers"\]\) \{ display: none; \}/, '')), 'nothing is taken out of the menu except Home and Customers, which are in the bar');
  run('phMenu(true)'); assert(body.has('ph-open')); let stopped = 0; on.keydown[0]({ key: 'Escape', preventDefault() {}, stopImmediatePropagation() { stopped++; } }); assert(!body.has('ph-open') && stopped === 1, 'Esc closes the menu, and only the menu');
}

/* ---------- swiping through slides ---------- */
{
  const stage = { closest: (s) => (s === '#prstage' ? stage : null) }, inner = { parentElement: stage, scrollWidth: 300, clientWidth: 300, closest: stage.closest };
  const swipe = (x, y = 0, o = {}) => { clicked.length = 0; const target = o.target || inner; on.pointerdown.forEach((f) => f({ pointerType: o.type || 'touch', target, clientX: 200, clientY: 300 })); on.pointerup.forEach((f) => f({ target, clientX: 200 + x, clientY: 300 + y })); return clicked.join(); };
  assert(/data-prnext.*data-tdnext/.test(swipe(-120)) && /data-prback.*data-tdback/.test(swipe(120)), 'left is Next and right is Back, in Present and Team Day');
  assert.strictEqual(swipe(-40), '', 'a small wobble does nothing'); assert.strictEqual(swipe(-90, 200), '', 'nor does scrolling down a slide'); assert.strictEqual(swipe(-120, 0, { type: 'mouse' }), '', 'or a mouse');
  assert.strictEqual(swipe(-120, 0, { target: { ...inner, wide: true, scrollWidth: 900 } }), '', 'a table that slides sideways keeps its own swipes'); last = true; assert.strictEqual(swipe(-120), '', "the last slide stays put, so a swipe can't close it"); assert(swipe(120)); last = false;
  assert(/\.pr-stage[^{]*\{[^}]*touch-action: pan-y pinch-zoom/.test(css), "without this a phone takes the swipe for a scroll, and ORBIT never hears it finish");
}

/* ---------- the words the stylesheet adds ---------- */
// A list becomes cards on a phone, so each value says what it is. The words have to be the list's own headings, or the two would disagree
{
  const pages = ['pages', 'teams', 'shared'].flatMap((d) => files(d, '.js')).map(read).join('\n'), words = [...new Set([...css.matchAll(/content: '([^']+)'/g)].map((m) => m[1]))], short = { Consultant: 'SAM Technical consultant aligned' }; assert(words.length > 8);
  for (const w of words) assert(pages.toLowerCase().includes((short[w] || w).toLowerCase()), `"${w}" is what the page calls it too`);
}

/* ---------- a laptop does none of it ---------- */
phone = false; page.asked = 0; run('phAfter()'); assert.strictEqual(page.asked, 0); const start = read('start.js'); assert(start.includes("if (!PHONE.matches) document.getElementById('cq')?.focus(") && start.includes('if (!PHONE.matches && document.getElementById(\'askin\')'), "the search box is ready to type in on a laptop, and doesn't open a phone's keyboard");
assert(/tall = PHONE\.matches && innerWidth <= 760/.test(read('pages/how-orbit-works.js')), 'How ORBIT works only runs down the screen on a phone');

console.log('ORBIT on a phone: all good');