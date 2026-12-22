// Customer Journey: everything this team's page, its door on the Briefing and its Team actions show
// n: name, c: colour, c2: the second colour in the light behind its pages (shared/light.js), job: the line under the title, kpis: the four numbers, areas: the three lists,
// cols: the columns in the customer table, sort: its order. A list row is [title, detail, pill, pill colour, customer it opens]
// A number in kpis is [words, number, how to show it ('' plain, 'pct', 'gbp'), small words, colour (good green, up red), who makes it up (every-team/open-numbers.js)]. Pill colours: r red, a amber, g green, '' grey
// A row in actions has c customer, t what to do, s small line, src colour of the dot, when or pill on the right, who it's with, act: 1 for a Reply button
// Uses: e (engagement), ren (days to renewal) and val (contract value) from the customer, PROJ and stage from sam-technical/projects.js, snCases from pages/team-actions.js
const TEAM_JOURNEY = { k: 'cjt', n: 'Customer Journey', c: '#F06BC8', c2: '#ff7a59',
  job: 'Owns the relationship: engagement, renewals, QBR and health packs, and the people at each customer.',
  // Its boxes on How ORBIT works: its line, the sources that feed it, and what it does with them
  how: { line: 'Engagement, renewals, QBRs, and what stage each project is at', feeds: ['atlas', 'aternity', 'snow', 'samsync'], does: ['Update the customer', 'and take the report to the QBR'] },
  // SAMPLE: engagement. How it's scored is in every-team/engagement.js, but what each customer did is made up until ORBIT reads it
  // The choices under its name in the menu (every-team/team-menu.js), and the platforms its Engagement page shows, in order (every-team/engagement.js)
  menu: ['eng'], eng: ['Snow Atlas', 'SLM / SPE', 'IT Visibility', 'Flexera CCO', 'Xensam', 'Aternity'],
  kpis: () => { const eng = averages(CUST, (c) => c.e), ren = adds(CUST.filter((c) => c.ren <= 90), (c) => c.val), qbr = counts(CUST.filter((c) => c.ren > 60 && c.ren <= 150), (c) => c.ren, 'days'), quiet = counts(CUST.filter((c) => c.e < 50), (c) => c.e); return [['Average engagement', total(eng), '', 'out of 100', '', eng], ['Renewing in 90 days', total(ren), 'gbp', plural(ren.rows.length, 'customer'), '', ren], ['QBR packs due', total(qbr), '', 'in the next 90 days', '', qbr], ['Going quiet', total(quiet), '', 'engagement under 50', 'up', quiet]]; },
  areas: () => [
    ['Renewing soon', 'the next 60 days', CUST.filter((c) => c.ren <= 60).sort((a, b) => a.ren - b.ren).slice(0, 5).map((c) => [c.n, `${gbp(c.val)} · ${c.am}`, `${plural(c.ren, 'day')}`, c.ren <= 30 ? 'r' : 'a'])],
    ['Going quiet', 'lowest engagement: worth a call', CUST.slice().sort((a, b) => a.e - b.e).slice(0, 5).map((c) => [c.n, `engagement ${c.e} · ${c.am}`, 'Call', 'r'])],
    ['QBR packs due', 'ORBIT builds them from every source', CUST.filter((c) => c.ren > 60 && c.ren <= 150).sort((a, b) => a.ren - b.ren).slice(0, 5).map((c) => [c.n, `renews in ${plural(c.ren, 'day')}`, 'Make pack', ''])],
  ],
  cols: [['Engagement', (c) => bar(c.e, healthLvl)], ['Renews in', renPill], ['Value', (c) => gbp(c.val)]], sort: (a, b) => a.ren - b.ren,
  // Its line on a customer's page (Every team in pages/customer/customer-page.js): [the big number or word, what it is, sample data?]. An empty first one means there's nothing from this team yet
  sees: (c) => { const who = (CSET[c.n] || {}).cjtName; return CUST.includes(c) ? [c.e, 'Engagement score', true] : ['', who ? `Looked after by ${who}` : 'Nothing from this team yet']; },
  // Its line on the Briefing: [number, words, sample data?]
  // QBR packs are due for renewals 61 to 150 days away, and Team actions starts with those inside 90
  door: () => { const n = CUST.filter((c) => c.ren > 60 && c.ren <= 150).length; return [n, `QBR ${n === 1 ? 'pack' : 'packs'} due in the next 90 days`]; },
  // An extra card on this team's page only
  // extra is optional: any team can have one. The chart goes into the empty box with the id runway, drawn by renewal-runway.js
  extra: () => `<section class="card reveal runcard" style="--i:6"><div class="card-h"><h3>Renewal runway</h3><small>every customer: when they renew, and how healthy they are</small></div>
        <div class="chart" id="runway"></div>
        <div class="legend" style="padding:0 20px 18px"><span><span class="dot r"></span>Renewing soon with problems</span><span><span class="dot a"></span>Watch</span><span><span class="dot p"></span>Healthy</span><span style="margin-left:auto">Bubble size = devices · click to open</span></div></section>`,
  // Its list on Team actions: todo is what to act on, now is what's already moving
  actions() {
    const proj = (p, t) => ({ c: p.c, t, src: PLAT[p.p], s: `${p.scope} · ${p.who}`, pill: [stage(p), ''] }), cases = {};
    snCases().forEach((k) => { cases[k.cust] = (cases[k.cust] || 0) + 1; });
    return {
      todo: [['Update the customer', 'they asked how their project is going', PROJ.filter((p) => p.ask).map((p) => ({ ...proj(p, nextTask(p)), when: `asked ${p.ask}` }))],
        ['Prepare the QBR', 'soonest first', CUST.filter((c) => c.ren > 60 && c.ren <= 90).sort((a, b) => a.ren - b.ren).map((c) => ({ c: c.n, t: 'QBR pack', s: `Technical health ${c.t} · ${c.am}`, pill: [`Due in ${c.ren - 60} days`, c.ren <= 67 ? 'r' : 'a'] }))],
        ['Get in touch', 'going quiet', CUST.filter((c) => c.e < 50).sort((a, b) => a.e - b.e).map((c) => ({ c: c.n, t: `Engagement ${c.e} out of 100`, s: c.am, pill: ['Call', 'a'] }))]],
      now: [['Projects', 'what stage each one is at', PROJ.slice().sort((a, b) => (a.tasks.length - a.done) - (b.tasks.length - b.done)).map((p) => proj(p, nextTask(p)))],
        ['Being fixed', 'SAM Technical has cases open', Object.entries(cases).map(([n, k]) => ({ c: n, t: `${k} case${k === 1 ? '' : 's'} open`, s: 'Worth knowing before you ring them' }))]],
    };
  },
};
