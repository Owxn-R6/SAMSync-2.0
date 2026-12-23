// Delivery: everything this team's page, its door on the Briefing and its Team actions show
// n: name, c: colour, c2: the second colour in the light behind its pages (shared/light.js), job: the line under the title, kpis: the four numbers, areas: the three lists,
// cols: the columns in the customer table, sort: its order. A list row is [title, detail, pill, pill colour, customer it opens]
// A number in kpis is [words, number, how to show it ('' plain, 'pct', 'gbp'), small words, colour (good green, up red), who makes it up (every-team/open-numbers.js)]. Pill colours: r red, a amber, g green, '' grey
// A row in actions has c customer, t what to do, s small line, src colour of the dot, when or pill on the right, who it's with, act: 1 for a Reply button
// Uses: bar and renPill from every-team/team-numbers.js, with ren (days to renewal) and rd (report readiness) from the customer
const TEAM_DELIVERY = { k: 'deliv', n: 'Delivery', c: '#5fc36b', c2: '#0fa3a3',
  job: "Creates each customer's licence position (ELP) and sends it before they renew.",
  // Its boxes on How ORBIT works: its line, the sources that feed it, and what it does with them
  how: { line: 'Licence positions (ELP) for customers', feeds: ['atlas', 'slm', 'fxone', 'itv', 'xensam', 'snow'], does: ['Create the ELP', 'and send the licence position'] },
  // An ELP is due when they renew within 60 days, and can be started when report readiness is 70 or more. Both numbers are used several times below: change them everywhere, and in customer-page.js
  // The choices under its name in the menu (every-team/team-menu.js), and the platforms its Engagement page shows, in order (every-team/engagement.js)
  menu: ['eng'], eng: ['Snow Atlas', 'SLM / SPE', 'IT Visibility', 'Xensam'],
  kpis: () => { const due = renewing(60), days = (l) => counts(l, renewsIn, 'days'), rd = (l) => counts(l, (c) => c.rd), [all, soon, ready, wait] = [days(due), days(renewing(30)), rd(due.filter((c) => c.rd >= 70)), rd(due.filter((c) => c.rd < 70))]; return [['ELPs due', total(all), '', 'renewing in 60 days', '', all], ['Due in 30 days', total(soon), '', 'start these first', 'up', soon], ['Ready to create', total(ready), '', 'licence data is good enough', 'good', ready], ['Waiting on data', total(wait), '', 'readiness under 70', '', wait]]; },
  // Real customers renew on SAMSync's date (renewsIn). Report readiness (rd) is only on the made-up ones until licence data is read, so real ones are in neither of the last two lists
  areas: () => { const due = renewing(60); return [
    ['Due next', 'soonest renewal first', due.slice(0, 5).map((c) => [c.n, c.am, `${plural(renewsIn(c), 'day')}`, renewsIn(c) <= 30 ? 'r' : 'a'])],
    ['Ready to create', 'licence data is good enough', due.filter((c) => c.rd >= 70).slice(0, 5).map((c) => [c.n, `readiness ${c.rd}/100`, 'Ready', 'g'])],
    ['Waiting on data', "what's holding each ELP up", due.filter((c) => c.rd < 70).slice(0, 5).map((c) => [c.n, c.err[0] || 'Licences not entered', c.rd + '/100', 'r'])],
  ]; },
  cols: [['Renews in', renPill], ['Report readiness', (c) => bar(c.rd)], ['Account manager', (c) => E(c.am)]], sort: lowFirst(renewsIn),
  // Its line on a customer's page (Every team in pages/customer/customer-page.js): [the big number or word, what it is, sample data?]. An empty first one means there's nothing from this team yet
  sees: (c) => { const d = renewsIn(c); return d == null ? ['', 'No renewal date yet'] : d < 0 ? ['', 'Renewal date has passed'] : [plural(d, 'day'), d <= 60 ? 'To renewal, ELP due' : 'To renewal', CUST.includes(c)]; },
  // Its line on the Briefing: [number, words, sample data?]
  door: () => { const n = renewing(60).length; return [n, `${n === 1 ? 'ELP' : 'ELPs'} due in the next 60 days`]; },

  // Its list on Team actions: todo is what to act on, now is what's already moving
  actions() {
    const due = renewing(60), row = (c, t) => { const d = renewsIn(c); return { c: c.n, t, s: [c.rd != null && `Licence data ${c.rd} out of 100`, c.am].filter(Boolean).join(' · '), pill: [`Renews in ${plural(d, 'day')}`, d <= 30 ? 'r' : d <= 60 ? 'a' : ''] }; };
    return {
      // A real customer has no readiness yet, so their due ELP is on the list too
      todo: [['Create the ELP', 'data is ready, soonest renewal first', due.filter((c) => !(c.rd < 70)).map((c) => row(c, c.rd == null ? 'ELP due' : 'ELP ready to create'))]],
      now: [['Waiting on data', "can't start yet", due.filter((c) => c.rd < 70).map((c) => row(c, c.err[0] || 'Licences not entered'))],
        ['Coming up', 'due next', renewing(90, 61).map((c) => row(c, 'ELP not due yet'))]],
    };
  },
};
