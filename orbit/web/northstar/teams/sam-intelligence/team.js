// SAM Intelligence: everything this team's page, its door on the Briefing and its Team actions show
// n: name, c: colour, c2: the second colour in the light behind its pages (shared/light.js), job: the line under the title, kpis: its numbers, areas: the three lists,
// page: its own page (service-page.js), instead of the standard one in every-team/team-page.js. A list row is [title, detail, pill, pill colour, customer it opens]
// A number in kpis is [words, number, how to show it ('' plain, 'pct', 'gbp'), small words, colour (good green, up red), who makes it up (every-team/open-numbers.js)]. Pill colours: r red, a amber, g green, '' grey
// A row in actions has c customer, t what to do, s small line, src colour of the dot, when or pill on the right, who it's with, act: 1 for a Reply button
// Uses: the service score from service-score.js, snCases and caseRow from pages/team-actions.js, isManaged from pages/customer/services-and-people.js
const TEAM_INTELLIGENCE = { k: 'intel', n: 'SAM Intelligence', c: '#A06BFF', c2: '#e04fd0',
  job: 'Is each managed customer getting what they pay for? One score each, out of 100.',
  // Its boxes on How ORBIT works: its line, the sources that feed it, and what it does with them
  how: { line: 'Reporting and licence use, for managed customers', feeds: ['atlas', 'slm', 'fxone', 'itv', 'xensam', 'aternity'], does: ['Send estate reports', 'to managed customers'] },
  // The choices under its name in the menu (every-team/team-menu.js), and the platforms its Engagement page shows, in order (every-team/engagement.js)
  // It has no Customer health choice: its own page lists every managed customer, and the only health score is technical health
  menu: ['eng'], eng: ['Snow Atlas', 'SLM / SPE', 'IT Visibility', 'Xensam'],
  page: (T) => svTeam(T),
  // The numbers in the card at the top of its page, in the order svTeam uses them: the average, falling behind, nearly there, on track, on hold
  kpis: () => { const all = svAll(), score = (r) => r.score, of = (l, f) => l.map((r) => [r.c.n, f(r)]), avg = { kind: 'averages', rows: of(all, score) }, hold = { kind: 'counts', fmt: 'pct', rows: of(all.filter((r) => r.hold), (r) => r.pct) };
    return [['Average service score', total(avg), '', 'out of 100', '', avg], ...RBANDS.map((b) => { const who = { kind: 'counts', rows: of(all.filter((r) => r.band === b), score) }; return [SV_WORDS[b], total(who), '', '', '', who]; }), ['reports on hold, and how many of their devices are reporting', total(hold), '', '', '', hold]]; },
  areas: () => { const all = svAll(), late = all.map((r) => ({ r, l: r.open.filter((j) => j.late).sort((a, b) => b.late - a.late) })).filter((x) => x.l.length).sort((a, b) => b.l[0].late - a.l[0].late), bad = all.flatMap((r) => r.bad.map((f) => ({ r, f })));
    return [
      ['Look at first', 'the biggest gap for each customer', all.filter((r) => r.band !== 'g').map((r) => [r.c.n, (svGap(r) || { t: r.hold ? 'Report on hold' : 'Waiting on the customer' }).t, r.score, r.band + ' sc'])],
      ['Overdue', 'longest first', late.map(({ r, l }) => [r.c.n, upper(andList([...new Set(l.map((j) => j.short))])), `${plural(l[0].late, 'day')} late`, l[0].late > 14 ? 'r' : 'a'])],
      ['Needs somebody', 'shortfalls and savings with no owner, or past their date', bad.map(({ r, f }) => [f.what, `${r.c.n} · ${svWho(f)}`, ...svFind(f), r.c.n])],
    ]; },
  // Its line on a customer's page (Every team in pages/customer/customer-page.js): [the big number or word, what it is, sample data?]. An empty first one means there's nothing from this team yet
  sees: (c) => { if (svHas(c)) { const r = svRead(c); return [r.score, `Service score, ${SV_WORDS[r.band].toLowerCase()}`, true]; } const who = (CSET[c.n] || {}).intelName; return ['', isManaged(c) ? `Managed service${who ? `, with ${who}` : ''}` : 'No managed service']; },
  // Its line on the Briefing: [number, words, sample data?]
  door: () => { const n = svAll().filter((r) => r.band === 'r').length; return [n, `${n === 1 ? 'customer' : 'customers'} falling behind`, true]; },

  // Its list on Team actions: todo is what to act on, now is what's already moving
  actions() {
    // Actions are only for customers with the Intelligence managed service, ticked in their settings
    const all = svAll(), mine = new Set(allCust().filter(isManaged).map((c) => c.n)), job = (k) => all.flatMap((r) => r.open.filter((j) => j.k === k || j.k.startsWith(k + '|')).map((j) => ({ c: r.c.n, t: j.t, s: j.w, who: r.who, pill: [svPts(r, j), ''] })));
    return {
      todo: [
        ['Send the report', 'enough devices are reporting', job('report')], ["Enter this month's purchases", 'due by the 10th', job('buy')], ['Hold the call', 'the last one was missed', job('call')], ['Send the second report', "it's in their agreement", job('second')],
        ['Tell them about a renewal', `it ends in the next ${SV_TELL} days`, job('ren')], ['Update the licence position', 'older than their agreement allows', job('elp')],
      ].filter((s) => s[2].length),
      now: [
        ['Reports on hold', 'SAM Technical is getting more devices reporting', all.filter((r) => r.hold).map((r) => ({ c: r.c.n, t: `${r.pct}% of devices reporting`, s: `Needs ${SV_SAFE}% before the numbers are safe to send`, pill: ['On hold', 'a'] }))],
        ['With SAM Technical', 'cases open for managed customers', snCases().filter((k) => mine.has(k.cust)).map(caseRow)],
      ],
    };
  },
};
