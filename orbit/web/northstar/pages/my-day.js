// Your day: what to do first, today's calls, and what has changed since yesterday (27 Dec 2026). Asked for in the search bar (ask-answers.js)
/* ============================================================ YOUR DAY
   Nothing is worked out twice: jobs come from technical-actions.js, journey.js and each team's team.js, and calls from journey.js. One row for each customer, so it reads the same with 9 customers or 200.
   CAREFUL: it only says what ORBIT has saved. A row only ever opens something: jobs that a single click would finish (Done, on Customer Journey) open the customer instead. */

/* ---------- days ---------- */
// How many days back the last working day is: Friday on a Monday and at the weekend, otherwise yesterday. KEEP IN STEP: WorkDayBefore in OrbitStore.cs
const dayBack = () => { const w = new Date(jnNow()).getUTCDay(); return w === 1 ? 3 : w === 0 ? 2 : 1; };
const daySince = () => (dayBack() === 1 ? 'yesterday' : 'Friday');
// A saved day or time as days from today: 0 today, -1 yesterday. Null when there isn't one
const dayOf = (s) => { if (!s) return null; if (/^\d{4}-\d\d-\d\d$/.test(s)) return jnD(s); const t = caseTime(s); return t ? jnD(ukDate.format(t)) : null; };
const dayNew = (d) => d != null && d <= 0 && d >= -dayBack();
const dayWhen = (d) => (d === 0 ? 'Today' : d === -1 ? 'Yesterday' : jnF(d, { weekday: 'long' }));
// The time in the UK, in minutes since midnight, because that's how calls are booked
const dayMin = (t) => { const m = /^(\d\d?):(\d\d)/.exec(t || ''); return m ? +m[1] * 60 + +m[2] : null; };
const dayNow = () => dayMin(new Date().toLocaleTimeString('en-GB', { timeZone: 'Europe/London', hour: '2-digit', minute: '2-digit', hour12: false }));

/* ---------- 1. do first ---------- */
// What makes any job more urgent: a HOT customer, one you look after, and one renewing within 60 days
const dayMore = (c) => { const d = renewsIn(c); return (hotOf(c) ? 35 : 0) + (myRoles(c).length ? 25 : 0) + (d != null && d >= 0 && d <= 60 ? 15 : 0); };
/* SAM Technical. w is how urgent: a ticket nobody has starts at 50 and goes up the longer it waits (so between two old ones, the oldest is first), a red problem with no case at 45 and an amber one at 20, plus the points it's worth.
   Your own cases: one the customer is waiting on (55), one with no news for five days (50 and up), and one that can be closed (35). A job from the Monday meeting: 48, or 60 once it has carried over */
function dayTech() {
  const l = taQueue().map((x) => ({ n: x.n, t: x.t, s: `Nobody has this ticket${x.h == null ? '' : `. Waiting ${taFor(x.h)}`}`, w: 50 + Math.min(30, (x.h || 0) / 4) + (x.h || 0) / 1e4, a: { tacase: x.no } }));
  taIn('raise').forEach((x) => { const go = x.key && x.ok && canRaise(); l.push({ n: x.n, t: x.t, s: !x.key || !x.ok ? x.s : `No case yet${x.gain ? `. Worth ${plural(x.gain, 'point')}` : ''}`, w: (x.lv === 'r' ? 45 : 20) + Math.min(20, x.gain || 0) - (x.key && !x.ok ? 40 : 0), a: go ? { ready: x.n, rk: x.key } : null }); });
  taIn('going').forEach((x) => { if (x.reply) { l.push({ n: x.n, t: x.t, s: "You have it, and they're waiting for us", w: 55 }); return; } if (!x.k || x.who !== ME.name) return;
    const at = caseTime(x.k.updatedAt), quiet = at ? Math.floor((Date.now() - at) / DAY) : 0;
    if (x.k.gone) l.push({ n: x.n, t: x.t, s: 'You have it. The problem has gone, so it can be closed', w: 35, a: { tacase: x.no } }); else if (quiet >= 5) l.push({ n: x.n, t: x.t, s: `You have it. No news for ${plural(quiet, 'day')}`, w: 45 + Math.min(20, quiet), a: { tacase: x.no } }); });
  mnMine().filter((j) => j.c).forEach((j) => l.push({ n: j.c, t: j.t, s: 'You took this on at the Monday meeting', w: j.d < mnMon() ? 60 : 48 }));
  return l.map((x) => { const c = find(x.n); return c ? { ...x, w: x.w + dayMore(c) } : null; }).filter(Boolean);
}
// Customer Journey: its own order, with the customers you look after first. Only a button that opens a box is used from here
const dayJourney = () => jnJobs().map((j, i) => ({ n: j.c.n, t: j.t, s: j.why, w: (myRoles(j.c).length ? 1e4 : 0) - i, a: ['book', 'write', 'renew'].includes(j.b[1]) && jnMay(j.b[1]) ? { jn: j.b[1], id: j.b[2] || '' } : null }));
// Everybody else: their Team actions list from the top, yours first
const dayTeam = (T) => T.actions().todo.flatMap((s) => s[2]).map((r, i) => { const c = find(r.c); return c ? { n: r.c, t: r.t, s: [r.pill && /^Renews/.test(r.pill[0]) ? r.pill[0] : '', r.s].filter(Boolean).join('. '), w: (r.who === ME.name ? 2e4 : myRoles(c).length ? 1e4 : 0) - i } : null; }).filter(Boolean);
// The most urgent job for each customer, most urgent first.
function dayJobs() {
  const T = ME.home && teamOf(ME.home), best = new Map(); if (!T) return [];
  (T.k === 'tech' ? dayTech() : T.k === 'cjt' ? dayJourney() : dayTeam(T)).forEach((j) => { if (!best.has(j.n) || best.get(j.n).w < j.w) best.set(j.n, j); });
  return [...best.values()].sort((a, b) => b.w - a.w || a.n.localeCompare(b.n));
}

/* ---------- 2. today's calls ---------- */
// { own are they yours?, today: [{ c, m the call, lv ready or not, us why not, st where it is now: '', soon, now or gone, say in words }], next the first one after today }. Null when calls can't be kept here
function dayCalls() {
  if (!jnOn()) return null; const now = dayNow();
  const all = allCust().flatMap((c) => { const role = myRoles(c).length > 0; return jnMeets(c).filter((m) => m.d >= 0 && (m.d === 0 || (m.time && !m.held))).map((m) => ({ c, m, own: role || sameName(m.who) })); }).sort((a, b) => a.m.d - b.m.d || (a.m.time || '99').localeCompare(b.m.time || '99'));
  const day = all.filter((x) => x.m.d === 0), own = day.some((x) => x.own), later = all.filter((x) => x.m.d > 0);
  const today = (own ? day.filter((x) => x.own) : day).map((x) => { const at = dayMin(x.m.time), r = jnReady(x.c), gone = at != null && now >= at + (x.m.mins || 30), on = at != null && now >= at && !gone, in_ = at == null ? 999 : at - now;
    const st = x.m.held || gone ? 'gone' : on ? 'now' : in_ <= 60 ? 'soon' : '';
    return { ...x, st, lv: r.lv, us: r.l[0] ? r.l[0].us : '', say: x.m.held ? 'Done' : gone ? 'Finished' : on ? 'On now' : in_ <= 60 ? `In ${plural(in_, 'minute')}` : JN_READY[r.lv] }; });
  return { own, today, next: later.find((x) => x.own) || later[0] || null };
}

/* ---------- 3. since yesterday ---------- */
// Everybody for SAM Technical, and the customers you look after for everyone else. The same rule as the Live pill's news (newsMap), but if you look after nobody it's everybody
const dayWhose = () => { const l = ME.home === 'tech' ? [] : mine(); return l.length ? l : allCust(); };
/* One row for each customer: the thing that matters most, and how many others there are. { n, t what, s a second line, d the day, k its colour, more }
   A score is only compared with the one saved on the last working day itself (past.day, from Trend in OrbitStore.cs). With none saved that day, nothing is said */
function dayNews() {
  const by = new Map(), add = (c, w, k, d, t, s = '') => { if (dayNew(d)) by.set(c.n, (by.get(c.n) || []).concat({ n: c.n, w, k, d, t, s })); }, who = dayWhose(), names = new Map(who.map((c) => [c.n, c]));
  who.forEach((c) => {
    const x = c.th, h = hotOf(c), s = c.ss || {};
    if (h && h.since) add(c, 90, 'r', dayOf(h.since), 'Made HOT', h.why || '');
    if (scored(c) && x.past) {
      const d = dayOf(x.checkedAt), was = x.past.day, by_ = was == null ? 0 : x.score - was, band = was == null ? 0 : BANDRANK[thBand(x)] - BANDRANK[healthLvl(was)];
      // Problems ORBIT found since then. Not at a customer it has only just started reading, where everything would be new
      const found = (was ?? x.past.week) == null ? [] : toFix(x).filter((f) => f.level === 'red' && dayNew(dayOf(f.since)));
      if (Math.abs(by_) >= MOVED || band) add(c, by_ < 0 ? 60 - by_ + (band < 0 ? 15 : 0) : 20 + by_, by_ < 0 ? 'r' : 'g', d, `Health ${by_ < 0 ? 'down' : 'up'} ${Math.abs(by_)}, from ${was} to ${x.score}`, by_ < 0 && found[0] ? fixWrong(found[0], x) : band > 0 && thBand(x) === 'g' ? 'Back to healthy' : '');
      else if (found[0]) add(c, 50, 'r', dayOf(found[0].since), fixWrong(found[0], x), 'New problem');
    }
    (s.deals || []).forEach((e) => { if (e.answer && e.answered) add(c, { Leaving: 95, 'Not sure': 55 }[e.answer] || 45, { Leaving: 'r', 'Not sure': 'a' }[e.answer] || 'g', dayOf(e.answered), { Leaving: "They're leaving", 'Not sure': "They're not sure about renewing", Staying: "They're staying" }[e.answer] || 'Renewal answered', e.end ? `Ends ${jnYear(jnD(e.end))}` : ''); });
    (s.projects || []).forEach((p) => { if (!p.open && p.finished) add(c, 45, 'g', dayOf(p.finished), `${p.name || p.work || 'Project'} finished`, p.who || ''); });
    jnSpoke(c).forEach((v) => add(c, 35, 'g', v.d, `${v.kind || 'Call'} written up${v.who ? ` by ${v.who}` : ''}`, v.outcome || ''));
  });
  const today = taToday();
  taRecent().forEach((k) => { const c = names.get(k.n); if (!c) return; const cust = k.via === 'cust';
    if (k.done) add(c, 15, 'g', dayOf(k.done), `Finished: ${k.t}`, k.no); else add(c, cust ? 40 : 25, 'a', k.d - today, `${cust ? 'New ticket' : 'Case raised'}: ${k.t}`, k.who ? `${k.who === ME.name ? 'You have' : `${k.who} has`} it` : 'Nobody has it yet'); });
  return [...by.values()].map((l) => { l.sort((a, b) => b.w - a.w); return { ...l[0], more: l.length - 1 }; }).sort((a, b) => b.w - a.w || b.d - a.d || a.n.localeCompare(b.n));
}
