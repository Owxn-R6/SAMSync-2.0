// Delivery's Licence positions page: who renews next, whether their licence position (ELP) can be made yet, and how many of their devices it would cover
/* When they renew is Sync's date, and the devices checking in are from their technical health reading, so both are real.
   An ELP is due in the 60 days before they renew, the same as Delivery's numbers and Team actions (team.js). Whether the licence data is good enough (rd) is only known for the made-up
   customers until ORBIT reads licences, so a real one says Due now, never Ready */
const POS_DUE = 60;
function posCell(c, d) {
  if (d > POS_DUE) return tCell('Not due yet', `due in ${plural(d - POS_DUE, 'day')}`);
  return c.rd == null ? tCell('Due now', '', 'a') : c.rd >= 70 ? tCell('Ready to create', `licence data ${c.rd} out of 100`, 'g') : tCell('Waiting on data', c.err[0] ? E(c.err[0]) : `licence data ${c.rd} out of 100`, 'r');
}
function posDev(c) {
  const x = c.th; if (!x || x.reportingPct == null) return '<span class="tt-off">Not measured</span>';
  return `<span class="tt-bar"><span><b>${repPct(x)}%</b><small>target ${x.target}%</small></span>${hpBar(repPct(x), hpDevK(x), x.target)}</span>`;
}
const posDate = (d) => new Date(Date.now() + d * 864e5).toLocaleDateString('en-GB', { day: 'numeric', month: 'long', ...(d > 300 ? { year: 'numeric' } : {}), timeZone: 'UTC' });
function positions() {
  const all = allCust().map((c) => ({ c, d: renewsIn(c) })), l = all.filter((x) => x.d != null && x.d >= 0).sort((a, b) => a.d - b.d || a.c.n.localeCompare(b.c.n)), gone = all.filter((x) => x.d != null && x.d < 0).length, no = all.filter((x) => x.d == null).length, due = l.filter((x) => x.d <= POS_DUE).length;
  // Said out loud, because a customer who isn't in the table could still need one
  const foot = [no && `${plural(no, 'customer')} ${no === 1 ? 'has' : 'have'} no renewal date in Sync`, gone && `${plural(gone, 'customer')} ${gone === 1 ? 'has' : 'have'} one that's passed`].filter(Boolean);
  return { line: l.length ? `${due ? `${plural(due, 'licence position')} due` : 'None are due'}, soonest renewal first` : 'Who renews next, and what their licence position needs', none: 'No renewal dates yet. They come from Sync.', foot: foot.length ? `${andList(foot)}, so ${no + gone === 1 ? "it isn't" : "they aren't"} here.` : '',
    grid: 'minmax(0,1.5fr) minmax(0,.9fr) minmax(0,1.25fr) minmax(0,1.25fr) minmax(0,1fr)', cols: ['Renews in', 'Licence position', 'Devices checking in', 'Account manager'],
    rows: l.map(({ c, d }) => ({ c, cells: [tCell(d ? plural(d, 'day') : 'Today', posDate(d), d <= 30 ? 'r' : d <= POS_DUE ? 'a' : ''), posCell(c, d), posDev(c), tCell(E(c.am || 'Not set'))] })) };
}
