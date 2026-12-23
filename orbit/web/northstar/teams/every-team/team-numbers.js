// Numbers more than one team uses
// The average of a list of numbers. The list can't be empty
const avg = (a) => a.reduce((s, v) => s + v, 0) / a.length;
// The made-up numbers below are only for the made-up customers: a real one gets null, so nothing invented is shown about them
const isSample = (c) => CUST.includes(c);
const checkin = (c) => (isSample(c) ? Math.min(99, c.t + 4) : null);                                   // sample: % of devices checking in
const dx = (c) => (isSample(c) ? 40 + ((c.t * 7 + c.e * 3 + c.dev) % 56) : null);                      // sample DEX score, until Aternity is connected
const poorDev = (c) => (isSample(c) ? Math.round(c.dev * (dx(c) < 55 ? 0.18 : 0.03)) : null);         // sample: devices in poor health, until Aternity is connected
const cloud = (c) => (isSample(c) ? Math.round((c.dev * (6 + (c.t % 9))) / 10) * 10 : null);           // sample monthly cloud spend, until Flexera CCO is connected
const waste = (c) => (isSample(c) ? 4 + ((c.dev * 3 + c.t) % 20) : null);                              // sample: % of cloud spend that could be cut, until Flexera CCO is connected
const saving = (c) => (isSample(c) ? Math.round((cloud(c) * waste(c)) / 100) : null);                  // the same in pounds a month
// A small bar with its number, green, amber or red by lvl() in helpers.js. For technical health use bar(c.t, healthLvl). Empty when there's no number
const bar = (v, level = lvl) => (v == null ? '' : `<span class="hbar"><i class="fill ${level(v)}" style="width:${v}%"></i></span>${v}`);
// A table order by f, lowest first, with anyone f has no number for at the end
const lowFirst = (f) => (a, b) => (f(a) ?? Infinity) - (f(b) ?? Infinity) || 0;
// How many days until a customer renews: a made-up number for the sample ones, or worked out from SAMSync's date. Null when nobody has given a date, and under 0 when it has passed
const renewsIn = (c) => { if (CUST.includes(c)) return c.ren; const t = c.ss && c.ss.renews ? Date.parse(c.ss.renews) : NaN; return Number.isNaN(t) ? null : Math.ceil((t - Date.now()) / 864e5); };
// Days to renewal: 30 or under red, 60 or under amber. Empty with no date
const renPill = (c) => { const d = renewsIn(c); return d == null ? '' : `<span class="pill ${d <= 30 ? 'r' : d <= 60 ? 'a' : ''}">${plural(d, 'day')}</span>`; };
// Everyone renewing from from to to days away, soonest first: SAMSync's dates for real customers
const renewing = (to, from = 0) => allCust().filter((c) => { const d = renewsIn(c); return d != null && d >= from && d <= to; }).sort(lowFirst(renewsIn));
const hasCase = (c) => CASES.some((k) => k.cust === c.n) || openSn(c).length > 0;
