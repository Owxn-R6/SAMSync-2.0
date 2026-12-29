// Issue #682: unusual device and licence shortfall changes, noted beside the score and listed on My day. The automation engine finds them (UsageAnomalies.cs); the score never changes
/* Counts only. Acknowledge puts one away for good, Snooze for a while; both are saved in Sync's database (JourneyWork.cs). A case is only ever raised by a person, the usual way */

const USAGE_WHAT = { devices_total: 'Devices', devices_reporting: 'Reporting devices', licence_shortfall: 'Licences short' };
// KEEP IN STEP: Says in backend/SamSync.Automation/UsageAnomalies.cs
function usageSays(a) {
  const by = Math.abs(a.value - a.usual), up = a.value > a.usual, n = (v) => v.toLocaleString('en-GB');
  return `${USAGE_WHAT[a.metric] || 'A count'} (${a.source === 'SnowSLM' ? 'Snow License Manager' : 'Snow Atlas'}) ${up ? 'rose' : 'fell'} to ${n(a.value)} from a usual ${n(a.usual)} (${up ? 'up' : 'down'} ${n(by)}${a.usual ? `, ${Math.round((by * 100) / a.usual)}%` : ''}).`;
}
const usageOf = (c) => (c && c.ss && c.ss.alerts) || [];
// For My day: the customers you look after, or everybody for SAM Technical (dayWhose in my-day.js)
const usageMine = () => dayWhose().flatMap((c) => usageOf(c).map((a) => ({ c, a })));
const usageNote = (c) => usageOf(c).map((a) => `<p class="cl-lead" role="note"><span class="pill a">Unusual change</span> ${E(usageSays(a))}${jnOn() && !ME.view
  ? ` <button class="btn sm q" data-usage="alertack" data-c="${E(c.n)}" data-id="${E(a.id)}">Acknowledge</button>${[7, 30].map((d) => ` <button class="btn sm q" data-usage="alertsnooze" data-days="${d}" data-c="${E(c.n)}" data-id="${E(a.id)}">Snooze ${d} days</button>`).join('')}` : ''}</p>`).join('');
document.addEventListener('click', (e) => {
  const b = e.target.closest?.('[data-usage]'); if (!b) return; const c = find(b.dataset.c); if (!c) return;
  jnSave(b.dataset.usage, c, { id: b.dataset.id, ...(b.dataset.days ? { days: +b.dataset.days } : {}) });
});
