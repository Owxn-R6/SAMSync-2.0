// SAM Intelligence: everything this team's page, its door on the Briefing and its Team actions show
// n: name, c: colour, c2: the second colour in the light behind its pages (shared/light.js), job: the line under the title, kpis: the four numbers, areas: the three lists,
// cols: the columns in the customer table, sort: its order. A list row is [title, detail, pill, pill colour, customer it opens]
// A number in kpis is [words, number, how to show it ('' plain, 'pct', 'gbp'), small words, colour (good green, up red), who makes it up (every-team/open-numbers.js)]. Pill colours: r red, a amber, g green, '' grey
// A row in actions has c customer, t what to do, s small line, src colour of the dot, when or pill on the right, who it's with, act: 1 for a Reply button
// Uses: avg, bar and renPill from every-team/team-numbers.js, areaRows, snCases and caseRow from pages/team-actions.js, isManaged from pages/customer/services-and-people.js
const TEAM_INTELLIGENCE = { k: 'intel', n: 'SAM Intelligence', c: '#A06BFF', c2: '#e04fd0',
  job: 'Reports on the estate for managed customers, and makes sure they use their licences correctly.',
  // Its boxes on How ORBIT works: its line, the sources that feed it, and what it does with them
  how: { line: 'Reporting and licence use, for managed customers', feeds: ['atlas', 'slm', 'fxone', 'itv', 'xensam', 'aternity'], does: ['Send estate reports', 'to managed customers'] },
  // SAMPLE: rd (report readiness) and save (possible saving) are made up until ORBIT reads licence positions
  // The choices under its name in the menu (every-team/team-menu.js), and the platforms its Engagement page shows, in order (every-team/engagement.js)
  menu: ['health', 'eng'], eng: ['Snow Atlas', 'SLM / SPE', 'IT Visibility', 'Xensam'],
  // What Customer health means to this team. Each setting is explained in every-team/customer-health.js. Under 60 is blocked and 80 is ready, the same as the numbers at the top of the main page
  health: { line: 'Report readiness out of 100, and licences not being used properly. Lowest first', words: ['Report blocked', 'Nearly ready', 'Report ready'], score: (c) => c.rd, band: (c) => (c.rd < 60 ? 'r' : c.rd < 80 ? 'a' : 'g'),
    tags: (c) => (c.rd < 60 ? [c.err[0] || 'Licences not entered'] : []).concat(areaRows('intel', 1).filter((r) => r[4] === c.n && r[3] !== 'g').map((r) => `${r[0]}: ${r[1].split(' · ')[1]}`)), side: (c) => `<b>${gbp(c.save)}</b> could save` },
  kpis: () => { const rd = (c) => c.rd, all = averages(CUST, rd), stuck = counts(CUST.filter((c) => c.rd < 60), rd), ready = counts(CUST.filter((c) => c.rd >= 80), rd), save = adds(CUST, (c) => c.save); return [['Average report readiness', total(all), '', 'out of 100', '', all], ['Reports blocked', total(stuck), '', 'readiness under 60', 'up', stuck], ['Reports ready', total(ready), '', 'readiness 80 or more', 'good', ready], ['Savings found', total(save), 'gbp', 'spare licences at renewal', 'good', save]]; },
  areas: () => [
    ['Reports blocked', "what's stopping each report", CUST.filter((c) => c.rd < 60).sort((a, b) => a.rd - b.rd).slice(0, 5).map((c) => [c.n, c.err[0] || 'Licences not entered', c.rd + '/100', 'r'])],
    // SAMPLE: typed in by hand. Licence use against what they own is a new reading ORBIT will need
    ['Usage vs entitlement', 'biggest gaps this week', [['Microsoft 365 E3', 'Contoso Ltd · 120 short', 'Shortfall', 'r', 'Contoso Ltd'], ['Adobe Acrobat Pro', 'Contoso Ltd · 64 unused', 'Reclaim', 'a', 'Contoso Ltd'], ['Oracle Database EE', 'Contoso Ltd · 4 spare', 'Surplus', 'g', 'Contoso Ltd']]],
    ['Biggest savings', 'could come off at renewal', CUST.slice().sort((a, b) => b.save - a.save).slice(0, 5).map((c) => [c.n, `renews in ${plural(c.ren, 'day')}`, gbp(c.save), 'g'])],
  ],
  cols: [['Report readiness', (c) => bar(c.rd)], ['Could save', (c) => gbp(c.save)], ['Renews in', renPill]], sort: (a, b) => a.rd - b.rd,
  // Its line on a customer's page (Every team in pages/customer/customer-page.js): [the big number or word, what it is, sample data?]. An empty first one means there's nothing from this team yet
  sees: (c) => { const who = (CSET[c.n] || {}).intelName; return CUST.includes(c) ? [c.rd, c.rd < 60 ? 'Report blocked' : c.rd < 80 ? 'Report nearly ready' : 'Report ready', true] : ['', isManaged(c) ? `Managed service${who ? `, with ${who}` : ''}` : 'No managed service']; },
  // Its line on the Briefing: [number, words, sample data?]
  door: () => { const n = CUST.filter((c) => c.rd < 60).length; return [n, n === 1 ? 'report blocked' : 'reports blocked']; },

  // Its list on Team actions: todo is what to act on, now is what's already moving
  actions() {
    // Actions are only for customers with the Intelligence managed service, ticked in their settings. The page and the Briefing count everybody
    const man = CUST.filter(isManaged), mine = new Set(man.map((c) => c.n)), rd = (c) => ({ c: c.n, s: `Report readiness ${c.rd} out of 100` });
    return {
      todo: [
        ['Send the report', 'the data is ready', man.filter((c) => c.rd >= 70).sort((a, b) => b.rd - a.rd).map((c) => ({ ...rd(c), t: 'Estate report', pill: ['Ready', 'g'] }))],
        ['Check licence use', 'not being used correctly', areaRows('intel', 1).filter((r) => mine.has(r[4]) && r[3] !== 'g').map((r) => ({ c: r[4], t: r[0], s: r[1].split(' · ')[1], pill: [r[2], r[3]] }))],
      ],
      now: [
        ['Reports held up', "what's stopping them", man.filter((c) => c.rd < 70).sort((a, b) => a.rd - b.rd).map((c) => ({ ...rd(c), t: c.err[0] || 'Licences not entered', pill: ['Blocked', 'r'] }))],
        ['With SAM Technical', 'cases open for managed customers', snCases().filter((k) => mine.has(k.cust)).map(caseRow)],
      ],
    };
  },
};
