// Checks the menu (shared/menu.js): its order, the Other teams group, the Help tabs, and where Customers opens (custStart in pages/customers.js). build.ps1 runs it: node tests/menu.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');
const web = path.join(__dirname, '..', 'web', 'northstar'), read = (f) => fs.readFileSync(path.join(web, f), 'utf8');
const TEAMS = ['sam-technical', 'sam-intelligence', 'delivery'].map((f, i) => ({ k: ['tech', 'intel', 'deliv'][i], n: f }));
let seen = TEAMS, mine = [];
const page = { ME: { name: 'A Person', areas: ['tech'], home: 'intel' }, PAINT: null, IN_APP: false, OUTSIDE: 'samsync', NEWS: [], seen: () => seen, mine: () => mine,
  teamNav: (T, pin, hidden) => `[${T.k}${pin ? ' pinned' : ''}${hidden ? ' hidden' : ''}]`, teamOf: (k) => TEAMS.find((T) => T.k === k), hotCust: () => [], ic: () => '', wmLive: () => 'ORBIT', E: (s) => s, initials: () => 'AP', plural: (n, w) => `${n} ${w}`,
  adminPages: () => false, canPaint: () => page.ME.admin, paintNav: () => '<button>Team colours</button>', isFS: () => false, phPages: () => '', phBar: () => '', lightBtn: () => '', themePref: 'light', newsNew: () => false,
  brief: () => 'BRIEF', platform: () => 'PLATFORM', scoring: () => 'SCORING', news: () => 'NEWS', customers: () => '', sources: () => '', people: () => '', team: () => '', document: { addEventListener() {}, getElementById: () => null } };
vm.createContext(page); vm.runInContext(read('shared/menu.js'), page, { filename: 'menu.js' });
const run = (x) => vm.runInContext(x, page), words = (h) => h.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ').trim();
run('globalThis.setS = (o) => { Object.keys(S).forEach((k) => delete S[k]); Object.assign(S, o); }');
const set = (o) => page.setS(o);
set({ view: 'brief' });
const menu = () => run('shell()').split('</nav><main')[0], at = (h, list) => list.map((x) => { const i = h.indexOf(x); assert(i >= 0, `no ${x}`); return i; });

{ // The order: search, Home, My day, Customers, your own team, the other teams, Help. It's a <nav> named Main
  const h = menu(), p = at(h, ['data-ask=""', 'data-view="brief"', 'data-ask="My day"', 'data-view="customers"', '[intel pinned]', 'data-teamgrp', '[tech hidden]', '[deliv hidden]', 'data-view="platform"']);
  assert.deepStrictEqual([...p].sort((a, b) => a - b), p); assert(run('shell()').includes('<nav class="side" id="menu" aria-label="Main">')); assert(h.includes('Ctrl K') && words(h).includes('Other teams') && words(h).includes('Help'));
  assert(h.includes('aria-current="page"') && !h.includes('How scores work'), 'Help is one line'); assert(h.includes('data-teamgrp aria-expanded="false"'), 'closed to start with');
}
{ // Other teams opens when asked, or when you're on one of them. With no home team it's called Teams and starts open. One team needs no group
  set({ view: 'brief', teamsOpen: true }); assert(menu().includes('[tech]'));
  set({ view: 'team', team: 'tech' }); assert(menu().includes('[tech]') && menu().includes('aria-expanded="true"'));
  set({ view: 'brief' }); page.ME.home = ''; const h = menu(); assert(words(h).includes('Teams') && !words(h).includes('Other teams') && h.includes('[tech]') && !h.includes('hidden]'));
  seen = [TEAMS[0]]; assert(menu().includes('[tech]') && !menu().includes('data-teamgrp')); page.ME.home = 'tech'; assert(menu().includes('[tech pinned]') && !menu().includes('data-teamgrp')); seen = TEAMS; page.ME.home = 'intel';
}
{ // My day lights its own line, not Home
  set({ view: 'brief', ask: 'My day' }); assert(/data-ask="My day" title="My day" aria-current="page"/.test(menu()) && !/data-view="brief" title="Home" aria-current/.test(menu()));
}
{ // Help: three tabs over each of its pages, and the line in the menu lit on all of them
  for (const [v, body] of [['platform', 'PLATFORM'], ['scoring', 'SCORING'], ['news', 'NEWS']]) {
    set({ view: v }); const h = run('shell()'), main = h.split('<main')[1]; at(main, ['How ORBIT works', 'How scores work', "What's new", body]);
    assert(main.includes(`data-view="${v}" aria-current="page"`)); assert(menu().includes('class="nav on" data-view="platform"'), v);
  }
  set({ view: 'brief' }); assert(!run('shell()').split('<main')[1].includes('aria-label="Help"'));
}
{ // Admin things are behind your name, and the trailer is where Presentation was, for every admin
  page.ME.admin = true; assert(menu().split('memenu')[1].includes('data-trailer')); assert(!menu().includes('data-present') && !words(menu()).includes('Presentation')); page.ME.areas = ['intel']; assert(menu().includes('data-trailer'));
  page.ME.admin = false; assert(!menu().includes('class="adm"') && !menu().includes('data-trailer'));
}
{ // Customers opens on Yours when you have any, else everyone. A filter you chose yourself wins
  vm.runInContext(read('pages/customers.js').match(/^const custStart = .*$/m)[0], page);
  const start = () => run('custStart()'); set({}); assert.strictEqual(start(), null); mine = [1]; assert.strictEqual(start(), 'mine'); run("S.cpick = 'all'"); assert.strictEqual(start(), 'all'); run("S.cpick = 'hot'"); assert.strictEqual(start(), 'hot');
  assert(read('pages/customers.js').includes("S.cpick = S.cp || 'all';") && read('start.js').includes("v.dataset.view === 'customers' && custStart()"));
}
{ // The icon rail starts where the phone layout (33-phone.css) stops, so the two never both apply
  const phone = +read('styles/33-phone.css').match(/^@media \(max-width: (\d+)px\)/m)[1], rail = [...read('styles/32-menu.css').match(/^@media .*$/m)[0].matchAll(/min-width: (\d+)px/g)].map((m) => +m[1]);
  assert(rail.length && rail.every((w) => w === phone + 1)); assert(read('shared/menu.js').includes(`(min-width: ${phone + 1}px) and (max-width: 899px)`));
}
console.log('Menu checks passed');
