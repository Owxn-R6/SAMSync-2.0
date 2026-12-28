// What's coming for a customer: their score for the next 90 days, if nobody acts and with our help. The Over time tab (trail.js) draws it
/* ============================================================ WHAT'S COMING (Rob, 28 Dec 2026)
   Two kinds of thing are worked out here, and nothing else:
     known    a date that's already set (their renewal, the day Flexera stops supporting an agent), and what the score's own rules do on a set day if nothing changes:
              a connector that has gone quiet earns nothing after 7 days, scans that have stopped earn nothing after 3, and no device counts as reporting once there have been none for a week
     likely   devices dropping off, carried on at the pace ORBIT has seen, and only for as long as it has seen it: 20 days of falling is carried on for 20 days, then held level
   A rise is never carried on, because somebody was behind it. One bad day, or a fall that has stopped, isn't a fall (aheadFall). With under two weeks of readings ORBIT says so and carries nothing on.
   With our help: one job a week, whatever gets worse soonest first, then the biggest gain. Each job is worth what ticking it on Technical health says it is (scoreWith in fixes.js), so the two tabs always agree.
   OUR EYES ONLY: customers never see a score, so Present and the packs never use anything here. tests/ahead.test.js checks that.
   KEEP IN STEP: the hours and days below are the ones in Score() in src/Orbit.Core/TechHealth.cs */
const AHEAD = { days: 90, seen: 14, look: 60, job: 7, conQuiet: 48, conGone: 168, scanLate: 24, scanGone: 72 };

/* ---------- devices dropping off ---------- */
// The % of devices reporting on a day, from the points it was saved with: covPts (technical-health.js) the other way round. Null at 0 points, because that's anything up to half the target
const aheadPct = (got, target) => (got == null || got <= 0 ? null : got < 30 ? (target / 2) * (1 + got / 30) : target + ((got - 30) / 10) * (100 - target));
const aheadMid = (l) => l[l.length >> 1];
// How fast it's falling: { span: the days seen, day: % lost each day, 0 when it isn't falling, short: too little to go on }. l: their days, from trailDays. The pace is the middle one of every pair of days, so one odd day changes nothing
function aheadFall(l, target) {
  const end = dayNo(l[l.length - 1].d), pts = l.map((h) => [dayNo(h.d), h.p ? aheadPct(h.p.coverage, target) : null]).filter(([d, v]) => v != null && d >= end - AHEAD.look), span = pts.length ? pts[pts.length - 1][0] - pts[0][0] : 0;
  if (span < AHEAD.seen || pts.length < 8) return { span, day: 0, short: true };
  const pace = (p) => { const s = []; p.forEach((a, i) => p.slice(i + 1).forEach((b) => s.push((b[1] - a[1]) / (b[0] - a[0])))); return s.sort((a, b) => a - b); };
  const all = pace(pts), late = pace(pts.filter(([d]) => d >= end - AHEAD.seen)), mid = aheadMid(all);
  // Falling for most of the time, and still falling in the last two weeks
  return { span, day: mid <= -0.03 && all.filter((s) => s < 0).length >= all.length * 0.7 && late.length && aheadMid(late) < 0 ? -mid : 0 };
}

/* ---------- the days to look back through ---------- */
// SAMPLE: a made-up customer's line has a score every week or two and no points, so the last two months are filled in, as if every change was devices coming and going
function aheadDays(c, l = trailDays(c)) {
  const x = c.th, cov = thPart(x, 'coverage'), end = dayNo(l[l.length - 1].d); if (!x.samplePast || cov.got == null || l.length < 2 || l.some((h) => h.p)) return l;
  const max = x.parts.reduce((s, p) => s + (p.got == null ? 0 : p.max), 0), near = []; let i = 0;
  for (let n = Math.max(dayNo(l[0].d), end - AHEAD.look); n <= end; n++) { while (i < l.length - 2 && dayNo(l[i + 1].d) <= n) i++;
    const a = l[i], b = l[i + 1], s = a.s + ((b.s - a.s) * (n - dayNo(a.d))) / Math.max(1, dayNo(b.d) - dayNo(a.d)); near.push({ d: dayOn(n), s: Math.round(s), p: { coverage: Math.min(40, Math.max(0, cov.got + ((s - x.score) * max) / 100)) } }); }
  return l.filter((h) => dayNo(h.d) < end - AHEAD.look).concat(near);
}

/* ---------- the next 90 days ---------- */
/* { none, help: their score on each day from today to 90 · jobs [{ key, t, day }] and when each one is done · every: days between jobs
     events [{ day, t what happens, k its colour, sure: a set date · from: only with our help }], soonest first · fall · falls: it's being carried on } */
function aheadOf(c, l = aheadDays(c)) {
  const x = c.th, now = dayNo(l[l.length - 1].d), base = x.base || x, on = (x.parts || []).filter((p) => p.got != null), max = on.reduce((s, p) => s + p.max, 0), cov = thPart(x, 'coverage'), scan = thPart(x, 'arriving');
  const days = (iso) => dayNo(ukDate.format(new Date(iso))) - now, read = Date.parse(x.checkedAt) || Date.now(), hours = (iso) => (read - Date.parse(iso)) / 36e5, events = [], loss = [], has = (key) => (x.fixes || []).find((f) => f.key === key);
  // hours: how long it had been when Snow Atlas was read, so a reading that's late never makes a customer look quiet
  // Another window than the readings were saved with can't be carried on at the same pace
  const fall = base.days && x.days !== base.days ? { span: 0, day: 0 } : aheadFall(l, base.target), pct0 = x.reportingPct, measured = cov.got != null && pct0 != null, falls = measured && fall.day > 0;

  // Scans that have stopped. newestScan is sent from 28 Dec 2026, so an older reading says nothing here
  const quiet = x.newestScan ? hours(x.newestScan) : 0, gone = quiet > AHEAD.conQuiet && measured && x.reporting > 0 ? Math.max(1, days(x.newestScan) + x.days) : null;
  if (quiet > AHEAD.scanLate && quiet <= AHEAD.scanGone && scan.got) { const at = Math.max(1, days(x.newestScan) + 3); loss.push({ key: 'arriving|scans', at: (d) => (d >= at ? scan.got : 0) }); events.push({ day: at, t: 'No new scans for 3 days, so nothing counts as arriving', k: 'r', sure: true }); }
  if (gone != null && gone <= AHEAD.days) events.push({ day: gone, t: `No new scans for ${x.days} days, so no device counts as reporting`, k: 'r', sure: true });
  const worst = (d) => Math.max(0, pct0 - (falls ? fall.day * Math.min(d, fall.span) : 0)), pct = (d, scansFixed) => (gone != null && !scansFixed ? Math.min(worst(d), pct0 * Math.max(0, 1 - d / gone)) : worst(d));
  const lost = (p) => Math.max(0, covPts(pct0, x.target) - covPts(p, x.target));

  // Connectors that have gone quiet but still earn half: a week after they last worked, they earn nothing
  const live = (x.connectors || []).filter((q) => !q.archived), con = thPart(x, 'connectors');
  live.forEach((q) => { const key = 'connector|' + q.name, f = has(key), h = q.kind !== 'Container' && q.lastSync ? hours(q.lastSync) : 0; if (!f || f.level !== 'amber' || con.got == null || h <= AHEAD.conQuiet || h > AHEAD.conGone) return;
    const at = Math.max(1, days(q.lastSync) + 7), part = con.max / live.length / 2; loss.push({ key, at: (d) => (d >= at ? part : 0) }); events.push({ day: at, t: `${q.name} connector: a week with nothing new, so it stops counting`, k: 'r', sure: true, key }); });

  // With our help. What gets worse soonest comes first, then the biggest gain
  const soon = (key) => (events.find((e) => e.key === key) || {}).day ?? (key === 'arriving|scans' && quiet > AHEAD.scanLate ? 0 : key === 'devices' ? 1 : Infinity), low = has('coverage|inventory');
  const jobs = toFix(x).map((f) => ({ key: f.key, t: reachStep(f, x, true)[0], pts: f.points || 0 })).concat(falls && !low ? [{ key: 'devices', t: 'Get the devices that dropped off reporting again', pts: 0 }] : [])
    .sort((a, b) => soon(a.key) - soon(b.key) || b.pts - a.pts || 0), every = jobs.length * AHEAD.job > AHEAD.days - 6 ? (AHEAD.days - 6) / jobs.length : AHEAD.job;
  jobs.forEach((j, i) => { j.day = Math.round((i + 1) * every); });

  const reach = reachOf(x), raw = (100 * on.reduce((s, p) => s + p.got, 0)) / max, pts = (v) => (v * 100) / max, whole = (v) => evenRound(Math.max(0, v)), under = (p) => measured && p < x.target;
  const noneAt = (d) => { const p = measured ? pct(d) : 0, gone1 = (measured ? lost(p) : 0) + loss.reduce((s, v) => s + v.at(d), 0); return !d || gone1 < 0.005 ? x.score : Math.min(x.score, whole((x.capped ? raw : x.score) - pts(gone1)), under(p) ? 74 : 100); };
  const helpAt = (d) => { const done = jobs.filter((j) => j.day <= d).map((j) => j.key); if (!done.length) return noneAt(d); if (done.length === jobs.length) return reach.score;
    const back = done.includes('coverage|inventory') || done.includes('devices'), p = !measured ? 0 : back ? (done.includes('arriving|scans') || gone == null ? pct0 : pct(0)) : pct(d, done.includes('arriving|scans'));
    const less = (measured && !back ? lost(p) : 0) + loss.filter((v) => !done.includes(v.key)).reduce((s, v) => s + v.at(d), 0), at = scoreWith(x, done);
    return Math.max(noneAt(d), Math.min(reach.score, whole(at.score - pts(less)), measured && !back && under(p) ? 74 : 100)); };
  const none = [], help = []; for (let d = 0; d <= AHEAD.days; d++) { none.push(noneAt(d)); help.push(helpAt(d)); }

  // Dates that are already set
  const ends = {}; (x.agentVersions || []).forEach((v) => { const m = v.support === 'ending' && /upport ends (\d+ \w+ \d{4})/.exec(v.supportLabel || ''); if (m) ends[m[1]] = (ends[m[1]] || 0) + v.devices; });
  Object.entries(ends).forEach(([t, n]) => { const day = Math.round(Date.parse(t + ' UTC') / DAY) - now; if (day >= 0 && day <= AHEAD.days) events.push({ day, t: `Flexera stops supporting the agent on ${plural(n, 'device')}`.replace(/\d+(?= device)/, (v) => (+v).toLocaleString('en-GB')), k: 'r', sure: true }); });
  const ren = renewsIn(c); if (ren != null && ren >= 0 && ren <= AHEAD.days) events.push({ day: ren, t: 'They renew', k: 'p', sure: true, ren: true });
  // The day each line changes colour
  const turn = (line, up) => { for (let d = 1; d <= AHEAD.days; d++) { const a = healthLvl(line[d - 1]), b = healthLvl(line[d]); if (a !== b && (up ? HOT_RANK[b] > HOT_RANK[a] : HOT_RANK[b] < HOT_RANK[a])) events.push({ day: d, t: up ? (b === 'g' ? "With our help, they're healthy" : 'With our help, they stop being critical') : b === 'r' ? 'If nobody acts, they turn critical' : 'If nobody acts, they stop being healthy', k: b, from: up }); } };
  turn(none, false); if (jobs.length) turn(help, true);
  return { none, help, jobs, every, fall, falls, events: events.sort((a, b) => a.day - b.day || !!a.from - !!b.from) };
}

/* ---------- was it right? ---------- */
// What this would have said two weeks ago for today, from devices alone, next to what happened: { said, is }. Null when it had nothing to carry on back then
function aheadCheck(c, l = aheadDays(c)) {
  const x = c.th, t = (x.base || x).target, end = l[l.length - 1], past = l.filter((h) => dayNo(h.d) <= dayNo(end.d) - AHEAD.seen), at = past[past.length - 1]; if (!at || !at.p || end.s == null || x.samplePast) return null;
  const f = aheadFall(past, t), was = aheadPct(at.p.coverage, t), max = (x.parts || []).reduce((s, p) => s + (at.p[p.key] == null ? 0 : p.max), 0); if (!f.day || was == null || !max) return null;
  const then = was - f.day * Math.min(f.span, dayNo(end.d) - dayNo(at.d)), said = Math.min(at.s, evenRound(at.s - ((covPts(was, t) - covPts(then, t)) * 100) / max), then < t ? 74 : 100); return { said: Math.max(0, said), is: end.s };
}

/* ---------- the one line on Technical health ---------- */
// Only when it's worth knowing: they'd change colour, or lose 5 points or more. { t, day }
function aheadSoon(c, a = aheadOf(c)) {
  const e = a.events.find((v) => !v.from && !v.sure), end = a.none[AHEAD.days], low = a.none.findIndex((s) => s === end); if (!e && a.none[0] - end < 5) return null;
  return e ? { t: `${healthLvl(a.none[e.day]) === 'r' ? 'Critical' : 'No longer healthy'} by ${dayWords(dayOn(dayNo(ukDate.format(new Date())) + e.day))} if nobody acts`, day: e.day } : { t: `Down to ${end} by ${dayWords(dayOn(dayNo(ukDate.format(new Date())) + low))} if nobody acts`, day: low };
}
