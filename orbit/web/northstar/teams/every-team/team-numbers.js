// Numbers more than one team uses
// The average of a list of numbers. The list can't be empty
const avg = (a) => a.reduce((s, v) => s + v, 0) / a.length;
const checkin = (c) => Math.min(99, c.t + 4);                                   // sample: % of devices checking in
const dx = (c) => 40 + ((c.t * 7 + c.e * 3 + c.dev) % 56);                      // sample DEX score, until Aternity is connected
const poorDev = (c) => Math.round(c.dev * (dx(c) < 55 ? 0.18 : 0.03));         // sample: devices in poor health, until Aternity is connected
const cloud = (c) => Math.round((c.dev * (6 + (c.t % 9))) / 10) * 10;           // sample monthly cloud spend, until Flexera CCO is connected
const waste = (c) => 4 + ((c.dev * 3 + c.t) % 20);                              // sample: % of cloud spend that could be cut, until Flexera CCO is connected
const saving = (c) => Math.round((cloud(c) * waste(c)) / 100);                  // the same in pounds a month
// A small bar with its number, green, amber or red by lvl() in helpers.js. For technical health use bar(c.t, healthLvl)
const bar = (v, level = lvl) => `<span class="hbar"><i class="fill ${level(v)}" style="width:${v}%"></i></span>${v}`;
// How many days until a customer renews: a made-up number for the sample ones, or worked out from SAMSync's date. Null when nobody has given a date, and under 0 when it has passed
const renewsIn = (c) => { if (CUST.includes(c)) return c.ren; const t = c.ss && c.ss.renews ? Date.parse(c.ss.renews) : NaN; return Number.isNaN(t) ? null : Math.ceil((t - Date.now()) / 864e5); };
// Days to renewal: 30 or under red, 60 or under amber
const renPill = (c) => `<span class="pill ${c.ren <= 30 ? 'r' : c.ren <= 60 ? 'a' : ''}">${plural(c.ren, 'day')}</span>`;
const hasCase = (c) => CASES.some((k) => k.cust === c.n);
