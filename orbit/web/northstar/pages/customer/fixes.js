// What needs fixing at a customer, in short words, and what fixing it would do to their score
/* The short lists on Customers and the team pages, the customer's own page and the Ask box all use these, so they always say the same thing.
   x is a customer's health reading (c.th) and f one of its fixes: { text, title, level, points, key }, written by TechHealth.cs.
   KEEP IN STEP: the sums are reachOf and reachPlan in teams/sam-technical/present-customer.js, so Present, the review pack and the boxes people tick on the page all agree */

// How many a short list shows before "Show all". One more than that is simply shown, because "Show all 6" under five rows would be silly
const FEW = 5;
const few = (l) => (l.length <= FEW + 1 ? l : l.slice(0, FEW));

const FIX_RANK = { red: 0, amber: 1, info: 2 };
// The jobs worth doing, biggest gain first. Devices beyond the target are left out, because every device scanning every week isn't a fair thing to ask for
const isJob = (f) => !!f.key && f.key !== 'coverage|unscanned' && (f.points > 0 || f.level !== 'info');
const toFix = (x) => ((x && x.fixes) || []).filter(isJob).sort((a, b) => (b.points || 0) - (a.points || 0) || FIX_RANK[a.level] - FIX_RANK[b.level]);
// Everything else ORBIT noticed: worth knowing, but it wouldn't move the score
const toKnow = (x) => ((x && x.fixes) || []).filter((f) => !isJob(f));
// The one to talk about first. A real problem comes before a tidy-up, however many points the tidy-up has
const topFix = (x) => { const l = toFix(x); return l.find((f) => f.level !== 'info') || l[0] || null; };

// How many devices are reporting, as a whole percent. From the counts, because reportingPct is already rounded and 37.96 would turn into 38. TechHealth.cs says it the same way
const repPct = (x) => Math.floor(x.devices && x.reporting != null ? (100 * x.reporting) / x.devices : x.reportingPct);
// What's wrong, in one short line
function fixWrong(f, x) {
  const [k, ...rest] = f.key.split('|'), name = rest.join('|'), t = String(f.title || f.text || '');
  if (k === 'coverage' && x.reportingPct != null) return `Only ${repPct(x)}% of devices are reporting (target ${x.target}%)`;
  if (k === 'connector' && t.startsWith(`Snow Atlas connector ${name}: `)) return `${name} connector: ${t.slice(23 + name.length).replace(/^[A-Z](?=[a-z])/, (l) => l.toLowerCase())}`;
  return t.replace(/^Snow Extender /, 'Extender ').replace(/ Snow Extender /, ' Extender ').replace(/\.$/, '');
}
// The job itself, and a second line under it: [what to do, what's wrong or why it matters]
function fixJob(f, x) { const [what, why] = reachStep(f, x, true), wrong = fixWrong(f, x); return [what, wrong === what || /^Upgrade /.test(wrong) ? why : wrong]; }

/* The score they'd have with these jobs done: { score, held }. Never a guess: it's today's reading with those points added, as reachPlan does it.
   held: it could be higher, but a customer under their own reporting target can't be green, so it waits at 74 until that job is done too */
function scoreWith(x, keys) {
  const r = reachOf(x), all = toFix(x), on = all.filter((f) => keys.includes(f.key));
  if (!r || !on.length) return { score: x.score, held: false };
  if (on.length === all.length) return { score: r.score, held: false };
  const low = r.low && !on.some((f) => fixPart(f) === 'coverage'), sum = Math.min(r.score, Math.round(r.raw + on.reduce((s, f) => s + (f.points || 0), 0)));
  return { score: Math.max(x.score, low ? Math.min(74, sum) : sum), held: low && sum > 74 };
}

/* ---------- who to look at first ---------- */
// How a customer is doing, for sorting a list: worst score first, and anybody without a score after them
const scored = (c) => !!(c.th && c.th.score != null);
const HOT_RANK = { r: 0, a: 1, g: 2 };
const worstFirst = (a, b) => (scored(a) ? a.th.score : 999) - (scored(b) ? b.th.score : 999) || a.n.localeCompare(b.n);
// Splits a list into who needs a look and who doesn't. bad: measured, and red or amber. hot: made HOT in SAMSync and not already in bad. ok: measured and healthy. rest: how many have no score
function lookFirst(list) {
  const bad = list.filter((c) => scored(c) && thBand(c.th) !== 'g').sort(worstFirst), hot = list.filter((c) => hotOf(c) && !bad.includes(c)).sort((a, b) => HOT_RANK[hotRag(hotOf(a))] - HOT_RANK[hotRag(hotOf(b))] || worstFirst(a, b));
  return { bad, hot, rows: bad.concat(hot), ok: list.filter((c) => scored(c) && thBand(c.th) === 'g').length, rest: list.filter((c) => !scored(c)).length };
}
// Why they're on the list: their biggest problem, or why SAMSync made them HOT. hot: HOT comes first
function whyThem(c, hot) {
  const h = hotOf(c), f = scored(c) && topFix(c.th), say = h && (h.why || 'Made HOT in Sync');
  if (h && (hot || !f)) return say;
  return f ? fixWrong(f, c.th) : scored(c) ? 'Nothing to fix' : inSetup(c) ? 'Being set up' : 'No health score yet';
}
// Their score as a short glowing bar and a lit pill, both in the colour of their health. Nothing when they haven't been measured
const scoreBar = (c) => (scored(c) ? `<span class="cl-bar"><span class="hbar"><i class="fill ${thBand(c.th)}" style="width:${c.th.score}%"></i></span>${thScore(c.th)}</span>` : '');
// A customer in a short list: their name, one reason, one number. Nothing else (22 Dec 2026: "clean, not messy")
const fewRow = (c, why = whyThem(c), num = scoreBar(c)) => `<button class="cl-row" style="--av:${avCol(c.n)}" data-c="${E(c.n)}" data-open="1">${custBadge(c)}<span class="cl-why"><span><b>${E(c.n)}</b>${hotTag(c)}</span><small>${E(why)}</small></span>${num}<span class="chev">›</span></button>`;
