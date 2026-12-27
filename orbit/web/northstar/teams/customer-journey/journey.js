// Customer Journey: where every customer is, who has them right now, what's next, and what we owe them. No page is drawn here
/* Everything comes from what Sync and ORBIT already hold in the one database they share (c.ss, SamSyncCustomers.cs), and nothing is copied. A call booked in either app is the same call.
   journey-pages.js draws the four pages, journey-customer.js one customer, journey-calls.js the boxes that save, journey-report.js the reports.
   CAREFUL: anything with "them" in its name is read by the customer. No health score, HOT, renewal or ticket priority ever goes in it (owner decision, 23 Dec 2026). tests/customer-journey.test.js checks
   Our services, and what each one promises, are typed in by an admin and live in the database. They're Softcat's own, so none of their words or dates ever go in this file: the code is public */

/* How often we speak, in days, for a customer whose service doesn't say. call: with a managed service, checkin: without, hot: while they're HOT.
   renewing: how long before they decide they move to Renewing. fresh: how long after sign-off is "first 90 days". book: how far ahead a review should have a time */
const JN = { call: 30, checkin: 91, hot: 14, renewing: 120, fresh: 90, book: 42 };
const JN_KINDS = ['QBR', 'Call', 'Check-in', 'Kick-off', 'Sign-off', 'Session', 'Healthcheck'];   // KEEP IN STEP: MeetingKinds in Journey.cs. Sync's calendar has other things in it too, which aren't meetings
const JN_WROTE = ['Call', 'Meeting', 'QBR', 'Workshop', 'Email', 'Site visit'];                    // KEEP IN STEP: WriteUpKinds in Journey.cs

/* ---------- days. A date is yyyy-MM-dd, and d is how many days away it is (under 0 has gone). Days are UK days, wherever the PC is ---------- */
const jnNow = () => Date.parse(new Date().toLocaleDateString('en-CA', { timeZone: 'Europe/London' }) + 'T00:00:00Z');
const jnD = (iso) => { const t = iso ? Date.parse(iso.slice(0, 10) + 'T00:00:00Z') : NaN; return Number.isNaN(t) ? null : Math.round((t - jnNow()) / 864e5); };
const jnIso = (d) => new Date(jnNow() + d * 864e5).toISOString().slice(0, 10);
const jnF = (d, o) => new Date(jnNow() + d * 864e5).toLocaleDateString('en-GB', { timeZone: 'UTC', ...o }).replace(',', '');
const jnShort = (d) => jnF(d, { day: 'numeric', month: 'short' }), jnDate = (d) => jnF(d, { day: 'numeric', month: 'long' }), jnYear = (d) => jnF(d, { day: 'numeric', month: 'long', year: 'numeric' }), jnLong = (d) => jnF(d, { weekday: 'long', day: 'numeric', month: 'long' });
const jnDay = (d) => (d === 0 ? 'Today' : d === 1 ? 'Tomorrow' : d > 1 && d < 7 ? jnF(d, { weekday: 'long' }) : jnShort(d));
const jnBack = (d) => (d <= 0 ? 'today' : d === 1 ? 'yesterday' : d < 14 ? `${d} days ago` : d < 60 ? `${Math.round(d / 7)} weeks ago` : `${Math.round(d / 30)} months ago`);
const jnIn = (d) => (d < 0 ? jnBack(-d) : d === 0 ? 'today' : d === 1 ? 'tomorrow' : `in ${d} days`);
// Today or tomorrow, or Monday to Friday
const jnWork = (d) => { const w = new Date(jnNow() + d * 864e5).getUTCDay(); return w === 6 ? d + 2 : w === 0 ? d + 1 : d; };

/* ---------- the customer ---------- */
const jnOn = () => !!(ME.raw && ME.raw.journey);                                          // can calls be kept here at all? Only next to Sync, once its database is ready
const jnPerson = (c) => (CSET[c.n] || {}).cjtName || '', jnManaged = (c) => !!(CSET[c.n] || {}).intel;
const jnFirst = (n) => String(n || '').trim().split(/\s+/)[0];
const jnMain = (c) => (c.contacts || []).find((p) => p[2]) || (c.contacts || [])[0] || null;   // who we speak to: [name, job, ...]
const jnServices = () => (SAMFEED && SAMFEED.services) || [];
const jnMeets = (c) => ((c.ss && c.ss.meets) || []).filter((m) => JN_KINDS.includes(m.kind) && m.day).map((m) => ({ ...m, d: jnD(m.day), held: m.status === 'Completed' }));
const jnSpoke = (c) => ((c.ss && c.ss.spoke) || []).map((s) => ({ ...s, d: jnD(s.day) })).filter((s) => s.d != null);
// The last time anybody spoke to them, from what's been written up and the calls that were held. Null when nobody has written one up
const jnLast = (c) => jnSpoke(c).concat(jnMeets(c).filter((m) => m.held)).filter((s) => s.d <= 0).sort((a, b) => b.d - a.d)[0] || null;
// What we'd normally do, in days
const jnEvery = (c) => (hotOf(c) ? JN.hot : jnEnds(c).map((e) => e.svc && e.svc.calls).filter(Boolean).sort((a, b) => a - b)[0] || (jnManaged(c) ? JN.call : JN.checkin));
// The next time we speak: what's booked, or a day ORBIT suggests (idea) from when they last spoke. Null when there's nothing to go on
function jnNext(c) {
  const m = jnMeets(c).filter((x) => !x.held && x.d >= 0).sort((a, b) => a.d - b.d || (a.time || '99').localeCompare(b.time || '99'))[0]; if (m) return m;
  const last = jnLast(c); return last ? { idea: true, d: jnWork(Math.max(0, last.d + jnEvery(c))), kind: jnManaged(c) || hotOf(c) ? 'Call' : 'Check-in', time: '', mins: 30 } : null;
}
const jnWhen = (e) => (!e ? 'Nothing booked' : e.idea ? (e.d === 0 ? 'Due a call now' : `Due a call ${jnDay(e.d).replace(/^T(?=o)/, 't')}`) : `${jnDay(e.d)}${e.time ? `, ${e.time}` : ', no time yet'}`);
// Has it been too long since anybody spoke to them? Not when nobody has ever written a call up, or everybody would be
const jnQuiet = (c) => { const s = jnLast(c); return !!s && -s.d > jnEvery(c) + 7; };
// Calls from the last two weeks that nobody has written up
const jnUnwritten = (c) => jnMeets(c).filter((m) => !m.held && m.d < 0 && m.d >= -14).sort((a, b) => b.d - a.d);

/* ---------- their deals: what they bought, when it ends, and the last day they can decide ---------- */
/* One for each service: { end and by in days, svc the service, deal Sync's row, kind what happens if nobody says anything (Renews, Stops, Ask or ''), k its colour, say in words }.
   by is worked out by Sync from the notice their service needs. A customer with only a renewal date in Sync still gets one, with nothing known about it */
function jnEnds(c) {
  const all = ((c.ss && c.ss.deals) || []).filter((x) => x.end).map((x) => ({ deal: x, end: jnD(x.end), start: jnD(x.start), by: jnD(x.by), svc: jnServices().find((s) => s.id === x.svc) || null })), best = new Map();
  all.forEach((e) => { const k = e.svc ? e.svc.id : e.end >= 0 ? e.deal.id : ''; if (!best.has(k) || best.get(k).end < e.end) best.set(k, e); });
  if (best.size > 1) best.delete('');   // one that has ended only matters when there's nothing newer
  const l = [...best.values()], d = renewsIn(c); if (!l.length && d != null) l.push({ deal: null, end: d, start: null, by: null, svc: null });
  return l.map((e) => { const a = e.deal ? e.deal.answer : '', told = !!(e.deal && e.deal.told), kind = e.svc ? e.svc.silent : '';
    const [k, say] = a === 'Staying' ? ['g', "They're staying"] : a === 'Leaving' ? ['r', "They're leaving"] : a === 'Not sure' ? ['a', "They're not sure yet"] : told && kind === 'Renews' ? ['g', 'They know it renews'] : kind === 'Stops' ? ['r', 'It stops'] : kind === 'Renews' ? ['a', 'It renews by itself'] : kind === 'Ask' ? ['a', 'Ask them'] : ['n', e.deal ? 'Say what they bought' : 'No deal in Sync'];
    return { ...e, kind, told, answer: a, k, say, ok: k === 'g', at: e.by ?? e.end }; }).sort((x, y) => x.at - y.at);
}

/* ---------- what we promised, and whether we've done it ---------- */
/* Worked out from the service they bought. st: ok, due (within two weeks), late, or none (nobody has written it down). last and next are days. It counts as done when somebody ticks it,
   or when a call of the right kind is written up */
function jnOwe(c) {
  const kept = (c.ss && c.ss.kept) || {}, calls = jnSpoke(c).concat(jnMeets(c).filter((m) => m.held)).filter((s) => s.d <= 0);
  return jnEnds(c).filter((e) => e.svc && e.end >= 0 && e.deal && e.start != null && e.start <= 0).flatMap((e) => (e.svc.promises || []).map((p) => {
    const last = [jnD(kept[p.id]), ...calls.filter((s) => p.counts && s.kind === p.counts).map((s) => s.d)].filter((d) => d != null).sort((a, b) => b - a)[0] ?? null;
    const next = p.every ? Math.round((last ?? e.start) + p.every * 30.44) : last == null ? e.start + 30 : null;
    const st = next == null || next > 14 ? 'ok' : next >= 0 ? 'due' : last == null ? 'none' : 'late';
    return { ...p, svc: e.svc.name, last, next, st, k: { ok: 'g', due: 'a', late: 'r', none: 'a' }[st],
      say: st === 'none' ? 'Nobody has written it down yet' : st === 'late' ? `${plural(-next, 'day')} late` : next == null ? `Done ${jnShort(last)}` : last == null ? `Due by ${jnShort(next)}` : `Last done ${jnShort(last)}, next by ${jnShort(next)}` };
  })).sort((a, b) => ['late', 'due', 'none', 'ok'].indexOf(a.st) - ['late', 'due', 'none', 'ok'].indexOf(b.st) || (a.next ?? 999) - (b.next ?? 999));
}

/* ---------- where they are ---------- */
const JN_STAGES = [['set', 'Being set up'], ['new', 'First 90 days'], ['on', 'Settled'], ['ren', 'Renewing']]; // KEEP IN STEP: CustomerJourneyStage in backend/SamSync.Api/Data/CustomerJourneyStage.cs
// How many days ago SAM Technical had them signed off, or null
const jnLive = (c) => { const p = ((c.ss && c.ss.projects) || []).filter((x) => !x.open && x.finished && !NOT_SETUP.test(x.work || '')).map((x) => -jnD(x.finished)).sort((a, b) => a - b)[0]; return p == null ? null : p; };
const jnStage = (c) => { const live = jnLive(c), e = jnEnds(c)[0]; return inSetup(c) ? 'set' : live != null && live < JN.fresh ? 'new' : e && e.at <= JN.renewing && !e.ok ? 'ren' : 'on'; };

/* ---------- before a call: what somebody would walk into ---------- */
// Each one: { lv r stop and prepare or a read it first, k the team that has it, us our words, them what the customer can be told, if anything }
const JN_READY = { r: 'Prepare first', a: 'Read first', g: 'Good to call' };
function jnReady(c) {
  const l = [], add = (lv, k, us, them = '') => l.push({ lv, k, us, them }), p = projOf(c), h = hotOf(c), x = c.th, last = jnLast(c), t = c.ss && c.ss.tix;
  if (inSetup(c) && p) { if (p.wait) add('a', 'them', `On hold: ${p.wait}`, `We're ready for the next step, and need one thing from you: ${p.wait}.`); if (!p.who) add('a', 'tech', 'No consultant aligned yet'); }
  if (scored(c)) {
    toFix(x).filter((f) => f.level === 'red').slice(0, 2).forEach((f) => add(/^(connector|extender)\|/.test(f.key) ? 'r' : 'a', 'tech', fixWrong(f, x), caseSays(x, f).wrong));
    if (x.trend <= -5) add(x.trend <= -10 ? 'r' : 'a', 'tech', `Health is down ${-x.trend} this week, to ${x.score}`);
  }
  if (t && t[0] >= 5) { const usual = Math.max(1, t[1] / 3); if (t[0] >= 1.6 * usual) add(t[0] >= 2 * usual ? 'r' : 'a', 'tech', `${t[0]} tickets this month, against about ${Math.round(usual)} in a normal one`, "You've had more tickets than usual this month, and we know that's frustrating."); }
  if (h) add(hotRag(h) === 'r' ? 'r' : 'a', 'cjt', `HOT${h.since ? ` for ${ago(h.since).replace(' ago', '').replace(/(\d+)d/, (m, n) => plural(+n, 'day'))}` : ''}${h.why ? `: ${h.why}` : ''}`);
  if (jnQuiet(c)) add('a', 'cjt', `Nobody has spoken to them for ${-last.d} days`, "It's been longer than it should have been since we last spoke.");
  l.sort((a, b) => (b.lv === 'r') - (a.lv === 'r')); return { lv: l.some((v) => v.lv === 'r') ? 'r' : l.length ? 'a' : 'g', l };
}

/* ---------- who has the next move: { k the team, or them when we're waiting on the customer, or none, n the name to show, what } ---------- */
function jnWith(c) {
  const p = projOf(c), lead = jnMain(c), team = (k) => menuName(teamOf(k));
  if (inSetup(c)) return !p ? { k: 'tech', n: 'Technical', what: 'Being connected' } : p.wait || signingOff(p) ? { k: 'them', n: lead ? jnFirst(lead[0]) : 'them', what: p.wait || 'To sign it off' } : !p.who ? { k: 'none', n: '', what: 'Needs a consultant' } : { k: 'tech', n: p.who, what: nextTask(p) };
  const sig = jnReady(c).l.filter((v) => v.k === 'tech'), late = jnOwe(c).find((i) => i.st === 'late'), s = sig.find((v) => v.lv === 'r') || (late ? null : sig[0]);
  if (s) return { k: 'tech', n: team('tech'), what: s.us }; if (late) return { k: late.team, n: team(late.team), what: `${late.what}, ${late.say}` };
  return { k: 'cjt', n: jnPerson(c) || 'Customer Journey', what: jnWhen(jnNext(c)) };
}

/* ---------- Team actions: one job for each customer, the one that matters most ---------- */
// { c, t what to do, why, by in how many days, lv its colour, b the button [words, what it does (jnDo in journey-calls.js), which one] }. Null when there's nothing to do
function jnJob(c) {
  const e = jnNext(c), r = jnReady(c), p = projOf(c), job = (t, why, by, lv, b) => ({ c, t, why, by, lv, b }), who = jnMain(c), them = who ? jnFirst(who[0]) : 'them';
  if (e && !e.idea && e.d <= 2 && r.lv === 'r') return job(`Prepare for ${e.d === 0 ? "today's" : e.d === 1 ? "tomorrow's" : `${jnDay(e.d)}'s`} ${jnKind(e.kind)}`, r.l[0].us, Math.max(0, e.d - 1), 'r', ['Get ready', 'open', '']);
  const gone = jnUnwritten(c)[0]; if (gone) return job(`Write up ${gone.d === -1 ? "yesterday's" : `the ${jnShort(gone.d)}`} ${jnKind(gone.kind)}`, 'Everybody can see what was agreed', 0, 'a', ['Write it up', 'write', gone.id]);
  const f = jnSpoke(c).filter((s) => s.next && !s.done && jnD(s.next) <= 7).sort((a, b) => a.next.localeCompare(b.next))[0]; if (f) return job(f.outcome || f.summary || 'Follow up', `Promised for ${jnShort(jnD(f.next))}${f.nextWho ? `, ${f.nextWho}` : ''}`, Math.max(0, jnD(f.next)), jnD(f.next) < 0 ? 'r' : 'a', ['Done', 'follow', f.id]);
  if (inSetup(c)) return p && p.wait ? job(`Ask ${them} for ${p.wait}`, 'Their project is on hold until we have it', 0, 'a', ['Open', 'open', '']) : p && !p.who ? job('Get them a consultant', `${p.scope} has nobody`, 1, 'r', ['Open', 'open', '']) : null;
  const d = jnEnds(c).find((x) => x.deal && !x.ok && x.answer !== 'Leaving' && x.svc && (x.at <= 60 && x.at >= -30));
  if (d) return job(d.kind === 'Renews' ? `Tell ${them} it renews by itself` : `Ask ${them} if they're staying`, `${d.svc.name}: last day to decide ${d.at < 0 ? 'was' : 'is'} ${jnShort(d.at)}`, Math.max(0, d.at - 30), d.at <= 14 ? 'r' : 'a', [d.kind === 'Renews' ? "I've told them" : 'Write it down', 'renew', d.deal.id]);
  const o = jnOwe(c).find((i) => i.team === 'cjt' && (i.st === 'late' || i.st === 'due')); if (o) return job(o.what, o.st === 'late' ? o.say : `Due by ${jnShort(o.next)}`, Math.max(0, o.next), o.k, ['Done', 'kept', o.id]);
  if (e && !e.idea && !e.time && e.d <= JN.book) return job(`Book their ${jnKind(e.kind)}`, `Planned for ${jnShort(e.d)}, with no time yet`, Math.max(0, e.d - 21), e.d <= 7 ? 'r' : 'a', ['Book it', 'book', e.id]);
  if (e && e.idea && e.d <= 14) return job('Book a call', `Last spoke ${jnBack(-jnLast(c).d)}`, e.d, r.lv === 'r' ? 'r' : 'a', ['Book it', 'book', '']);
  if (!e && (hotOf(c) || jnManaged(c))) return job('Book a call', 'Nothing is booked, and none has been written up', hotOf(c) ? 0 : 8, hotOf(c) ? 'r' : 'a', ['Book it', 'book', '']);
  const u = jnServices().length && jnEnds(c).find((x) => x.deal && !x.svc && x.end >= 0 && x.end <= JN.renewing); return u ? job('Say which service they bought', `So ORBIT knows their last day to decide. It ends ${jnShort(u.end)}`, 8, 'a', ['Choose', 'renew', u.deal.id]) : null;
}
const jnKind = (k) => (k === 'QBR' ? 'QBR' : k.toLowerCase());
const jnJobs = (l = allCust()) => l.map(jnJob).filter(Boolean).sort((a, b) => a.by - b.by || !!hotOf(b.c) - !!hotOf(a.c) || (b.lv === 'r') - (a.lv === 'r') || a.c.n.localeCompare(b.c.n));

/* ---------- workshops to offer: only for what they own. plats: every platform it needs, and somebody who doesn't have them all is never offered it. The words are the customer's own copy ---------- */
const JN_SHOPS = [
  { plats: ['IT Visibility', 'Aternity'], t: 'Replace once, fix twice', d: 'Find the devices that are both slow and losing support, and plan them together.' },
  { plats: ['Flexera One', 'Flexera CCO'], t: 'Take your licences to the cloud', d: 'See where a licence you already own could come off the cloud bill.' },
  { plats: ['Snow Atlas', 'Aternity'], t: 'Paid for, but not opened', d: 'Put what you bought next to what people really use.' },
  { plats: ['Snow Atlas', 'Flexera CCO'], t: 'Take your licences to the cloud', d: 'See where a licence you already own could come off the cloud bill.' },
  { plats: ['Flexera One', 'IT Visibility'], t: 'Moving off old software', d: "Match what's losing support to the newer versions you already own." },
  { plats: ['Xensam', 'Aternity'], t: 'Apps that slow people down', d: 'See which cloud apps get in the way of the working day.' },
  { plats: ['Flexera CCO'], t: 'Cloud savings', d: "Go through what's running in the cloud and choose what to switch off." },
  { plats: ['Xensam'], t: 'AI and cloud apps', d: 'Decide which of the AI tools in use your people should be using.' },
  { plats: ['IT Visibility'], t: 'Planning for old software', d: 'Put dates and owners against the products losing support.' },
  { plats: ['Aternity'], t: 'Faster devices', d: 'Pick the next thing that slows people down, and fix it.' },
  { plats: ['Snow Atlas'], t: 'Unused licences', d: 'Find a home for the licences nobody is using.' },
  { plats: ['Flexera One'], t: 'Your licence position', d: 'See where you stand with your biggest vendors.' },
  { plats: ['SLM / SPE'], t: 'Your licence position', d: 'See where you stand with your biggest vendors.' },
];
const jnShops = (c) => (inSetup(c) ? [] : JN_SHOPS.filter((s) => s.plats.every((p) => c.plats.includes(p))).filter((s, i, l) => l.findIndex((q) => q.t === s.t) === i).slice(0, 3));

/* ---------- what a call is about, and the two emails that can go before it. them: the customer reads these ---------- */
const jnAgendaThem = (c, e) => { const s = jnShops(c)[0], p = projOf(c), n = ((c.ss && c.ss.cases) || []).length;
  if (e.kind === 'Kick-off') return ['Who everybody is', 'The plan, step by step', 'What we need from each other', 'Dates'];
  if (e.kind === 'Sign-off') return ['What you now have', 'Anything that isn\'t right yet', 'Signing it off', 'Who looks after you from here'];
  if (inSetup(c)) return ["What's done", p && stepNow(p) ? `What's next: ${stepNow(p).name}` : "What's next", 'What we need from each other', 'Dates'];
  if (e.kind === 'QBR') return ['Where we said we would be', 'What got done', `How your ${c.plats.length > 1 ? 'platforms are' : 'platform is'} doing`, s ? `What to do next: ${s.t}` : 'What to do next', 'Dates'];
  return ['How things are with you', n ? `Your open ticket${n > 1 ? 's' : ''}` : 'Anything you need from us', s ? `An idea for you: ${s.t}` : 'What you want from us next', 'What happens next']; };
const jnSign = (c) => `${jnPerson(c) || ME.name}\nCustomer Journey, Softcat`, jnHi = (c) => { const m = jnMain(c); return m ? `Hi ${jnFirst(m[0])},` : 'Hello,'; };
// Two days before a call. { s the subject, b the words }
const jnBeforeThem = (c, e) => ({ s: `Our ${e.kind === 'QBR' ? 'quarterly review' : jnKind(e.kind)} on ${jnLong(e.d)}${e.time ? `, ${e.time}` : ''}`, b: [jnHi(c), `We're speaking on ${jnLong(e.d)}${e.time ? ` at ${e.time}` : ''}. This is what I'd like to go through:`, jnAgendaThem(c, e).map((a) => `- ${a}`).join('\n'), "If there's anything else on your mind, reply and I'll add it.", jnSign(c)].join('\n\n') });
// When something's wrong, so they hear it from us first. Null when there's nothing they should be told
const jnHeadsThem = (c) => { const l = jnReady(c).l.map((v) => v.them).filter(Boolean), e = jnNext(c); return l.length ? { s: e && !e.idea ? `Before we speak on ${jnDate(e.d)}` : 'A quick heads-up', b: [jnHi(c), 'I wanted you to hear this from me first.', ...l.slice(0, 3), "We're on it. If it's getting in your way now, ring me and we'll sort it out today.", jnSign(c)].join('\n\n') } : null; };
