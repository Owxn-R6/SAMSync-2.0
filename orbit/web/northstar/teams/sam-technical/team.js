// SAM Technical: everything this team's page, its door on the Briefing and its Team actions show
// n: name, c: colour, c2: the second colour in the light behind its pages (shared/light.js), job: the line under the title, kpis: the four numbers, areas: the three lists,
// cols: the columns in the customer table, sort: its order. A list row is [title, detail, pill, pill colour, customer it opens]
// A number in kpis is [words, number, how to show it ('' plain, 'pct', 'gbp'), small words, colour (good green, up red), who makes it up (every-team/open-numbers.js)]. Pill colours: r red, a amber, g green, '' grey
// A row in actions has c customer, t what to do, s small line, src colour of the dot, when or pill on the right, who it's with, act: 1 for a Reply button, score for a health score in place of the dot
// This team has its own page (team-page.js), so kpis, areas and cols below only show if the health data hasn't loaded. The door and actions always come from here
// Uses: checkin, avg, bar and hasCase from every-team/team-numbers.js, snCases and caseRow from pages/team-actions.js, PROJ, stage and nextTask from projects.js, dujActions from duj.js
const TEAM_TECHNICAL = { k: 'tech', n: 'SAM Technical', c: '#3aa0ff', c2: '#3b3bff',
  job: "Implements every platform for customers, then keeps the data flowing: check-ins, connectors, Extenders and agents, fixed before anyone else notices.",
  // Its boxes on How ORBIT works: its line, the sources that feed it, and what it does with them
  how: { line: 'Implements every platform, then keeps it healthy', feeds: ['atlas', 'slm', 'fxone', 'itv', 'cco', 'xensam', 'aternity', 'snow', 'samsync'], does: ['Implement the platforms', 'then raise and fix cases'] },
  // The choices under its name in the menu (every-team/team-menu.js), and the platforms its Engagement page shows, in order (every-team/engagement.js)
  menu: ['health', 'impl', 'eng'], eng: ['Snow Atlas', 'SLM / SPE', 'IT Visibility', 'Flexera CCO', 'Xensam', 'Aternity'],
  kpis: () => { const all = averages(CUST, checkin), low = counts(CUST.filter((c) => checkin(c) < 70), checkin, 'pct'), bad = adds(CUST, (c) => c.err.length); return [['Average check-in', total(all), 'pct', 'target 70%', 'good', all], ['Below check-in target', total(low), '', 'customers', '', low], ['Connector & Extender problems', total(bad), '', 'across every customer', 'up', bad], ['Open cases', CASES.length, '', `${CASES.filter((k) => k.you).length} need you`]]; },
  areas: () => [
    ['Below check-in target', 'fewer than 70% of devices checking in', CUST.filter((c) => checkin(c) < 70).sort((a, b) => checkin(a) - checkin(b)).slice(0, 5).map((c) => [c.n, `${c.dev.toLocaleString('en-GB')} devices`, checkin(c) + '%', 'r'])],
    ['Connectors & Extenders', 'not reporting, or out of date', CUST.filter((c) => c.err.length).slice(0, 5).map((c) => [c.n, c.err[0], hasCase(c) ? 'Case open' : 'No case', hasCase(c) ? 'a' : 'r'])],
    // SAMPLE: agent versions. The real ones are in each customer's health reading
    ['Agent versions', 'devices on an old agent', [['Contoso Ltd', '312 devices on agent 6.x', 'Upgrade', 'a']]],
  ],
  cols: [['Check-in', (c) => bar(checkin(c))], ['Technical health', (c) => bar(c.t, healthLvl)], ['Problems', (c) => (c.err.length ? `<span class="pill r">${c.err.length}</span>` : '<span class="pill g">None</span>')]], sort: (a, b) => a.t - b.t,
  // Its line on a customer's page (Every team in pages/customer/customer-page.js): [the big number or word, what it is, sample data?]. An empty first one means there's nothing from this team yet
  sees: (c) => { const n = toFix(c.th).length; return scored(c) ? [c.th.score, n ? `${plural(n, 'job')} to fix` : 'Nothing to fix'] : ['', 'No health score yet']; },
  // Its line on the Briefing: [number, words, sample data?]
  door: () => { const n = TH ? TH.customers.filter((x) => x.band === 'red' || x.band === 'amber').length : CUST.filter((c) => c.t < 75).length; return [n, n === 1 ? 'customer needs attention' : 'customers need attention']; },

  // Its list on Team actions: todo is what to act on, now is what's already moving
  actions() {
    const all = TH ? TH.customers : [], sn = snCases(), open = sn.filter((k) => !REPLIED[k.number]);
    return {
      todo: [
        ['Reply', 'someone is waiting for us', [
          ...sn.filter((k) => REPLIED[k.number]).map((k) => ({ ...caseRow(k), s: `ServiceNow ${k.number} · Customer replied`, when: REPLIED[k.number] + ' ago', who: ME.name, act: 1 })),
          ...CASES.filter((k) => k.src === 'Flexera' && k.you).map((k) => ({ c: k.cust, t: k.title, src: '#ff8a3d', s: `Flexera #${k.id} · Flexera is waiting`, when: k.age + ' ago', who: ME.name, act: 1 }))]],
        ['Pick up', 'cases with nobody on them', open.filter((k) => !k.assignedTo).sort((a, b) => (a.priority || '9').localeCompare(b.priority || '9')).map((k) => ({ ...caseRow(k), s: `ServiceNow ${k.number} · ${(k.priority || '').replace(/^\d - /, '')}` }))],
        // What ORBIT found out about its own cases: closed without working, or finished with but still open
        ['Check', 'closed, but the problem is still there', all.flatMap((x) => doneRaised(x.name).filter((k) => k.check === 'still').map((k) => ({ ...caseRow({ ...k, cust: x.name }), when: '', pill: ['Still there', 'r'] })))],
        ['Close', 'the problem has gone, but the case is open', all.flatMap((x) => openRaised(x.name).filter((k) => k.gone).map((k) => ({ ...caseRow({ ...k, cust: x.name }), when: '', pill: ['Fixed', 'g'] })))],
        ['Implement', 'from SAMSync, where you work on the project', PROJ.filter((p) => !p.wait).sort((a, b) => (a.tasks.length - a.done) - (b.tasks.length - b.done)).map((p) => ({ c: p.c, t: nextTask(p), src: PLAT[p.p], s: p.scope, pill: [stage(p), ''], who: p.who }))],
        // One row per customer, counting only problems that have a key and no case yet. The DUJ rows come first
        ['Raise', 'problems with no case yet, worst first', dujActions(false).concat(all.map((x) => { const c = find(x.name), n = c ? (x.fixes || []).filter((f) => f.level !== 'info' && f.key && !caseFor(c, f.key)).length : 0;
          return n && { c: x.name, t: `${n} problem${n === 1 ? '' : 's'} with no case`, score: x }; }).filter(Boolean))],
      ],
      now: [
        ['Cases in progress', 'someone is already on these', dujActions(true).concat(open.filter((k) => k.assignedTo).map((k) => ({ ...caseRow(k), s: `ServiceNow ${k.number} · ${k.state || 'Open'}` })))],
        ['Projects on hold', 'waiting on somebody else', PROJ.filter((p) => p.wait).map((p) => ({ c: p.c, t: nextTask(p), src: PLAT[p.p], s: p.scope, pill: [stage(p), ''], who: p.who }))],
      ],
    };
  },
};
