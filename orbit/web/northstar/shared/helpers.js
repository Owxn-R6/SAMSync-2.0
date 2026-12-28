// Small tools every page uses: finding a customer, colours, money, safe text (E), icons and the ORBIT wordmark
// Each source's colour, by name. A new source needs a colour here, or its tag shows in ORBIT purple
const SC = Object.fromEntries(SOURCES.map((s) => [s.n, s.c])); SC.Renewals = '#F06BC8'; SC.Engagement = '#e8a33d';
const ME = { name: '', team: '', home: 'tech', areas: [], admin: false, view: false, console: '', samsync: '' };   // whoever is signed in, as told by ORBIT's service (setMe). admin: sees People & access and Sources. home is '' when the admin console gives them no team ORBIT knows. view: can look but not change anything. console: the admin console's address, for admins next to SAMSync. samsync: SAMSync's address, for the switcher on the logo
SC['Snow License Manager'] = '#3aa0ff'; SC['Flexera One'] = '#ff6f5e'; SC['IT Visibility'] = '#ffa347'; SC['Flexera CCO'] = '#f2d230'; SC.Xensam = '#e04f8f';
// A customer added in Sources: the same shape as the sample ones, but with no numbers yet. added: true is how pages know not to expect any
const newCust = (o) => ({ n: o.n, am: o.am || '', plats: newNames(o.plats || []), plat: (o.plats || [])[0] || '', dev: 0, err: [], contacts: [], added: true, sn: o.sn || null });
const NEWC = [];   // customers added in Sources: filled by hydrate()
const SAMC = [];   // customers that came from SAMSync and aren't in ORBIT otherwise: filled by joinSamSync() (samsync.js)
const allCust = () => CUST.concat(NEWC, SAMC);
// A tag for made-up figures. Hidden while the demo banner is up (01-base.css), because the banner already says so
const smp = (t = 'sample') => `<span class="smp"> · ${t}</span>`;
// Customers are found by their exact name, and their saved work is filed under it too. Renaming one would lose its saved work, which is why names come from SAMSync and can't be typed
const find = (n) => allCust().find((c) => c.n === n);
// Score to colour: 75 and over green, 55 and over amber, under that red.
// CAREFUL: not for technical health, which has its own: healthLvl, below
const lvl = (s) => (s >= 75 ? 'g' : s >= 55 ? 'a' : 'r');
// Technical health to colour: amber starts at 50. KEEP IN STEP: the bands in TechHealth.cs and technical-health.js
const healthLvl = (s) => (s >= 75 ? 'g' : s >= 50 ? 'a' : 'r');
const col = (k) => ({ g: 'var(--green)', a: 'var(--amber)', r: 'var(--red)' }[k]);
// The coloured part of a score ring: deep colour building to a lit tip where the score ends (the look is in styles/23-glowing-bars.css). mid: the middle of the picture, r: the ring's radius,
// k: g, a or r, v: the score out of 100, cls and more: what the page already uses to fill it. The colour is short pieces, each a little brighter, and the page's own arc is the window they show through
// KEEP IN STEP: ScoreRing.tsx in SAMSync (frontend/src/components)
let ARCS = 0;
const arc = (mid, r, k, v, cls, more) => { const id = 'arc' + ++ARCS, n = 40, C = 2 * Math.PI * r, end = C * Math.max(0, Math.min(100, v)) / 100, cap = 6, piece = (end + 2 * cap) / n, at = (2 * Math.PI * end) / C;
  const shade = (f) => (f < 0.7 ? `color-mix(in srgb, var(--c) ${Math.round((f / 0.7) * 100)}%, var(--lo))` : `color-mix(in srgb, var(--hi) ${Math.round(((f - 0.7) / 0.3) * 100)}%, var(--c))`);
  const c = (x) => `<circle cx="${mid}" cy="${mid}" r="${r}" ${x}/>`;
  return `<g class="arc ${k}"><mask id="${id}">${c(`class="${cls} win" ${more}`)}</mask><g mask="url(#${id})">${Array.from({ length: n }, (_, i) => c(`stroke-dasharray="${(piece + 0.4).toFixed(2)} ${(C - piece - 0.4).toFixed(2)}" stroke-dashoffset="${(cap - i * piece).toFixed(2)}" style="stroke:${shade(i / (n - 1))}"`)).join('')}</g>${end > 0 ? `<circle class="litdot" cx="${(mid + r * Math.cos(at)).toFixed(2)}" cy="${(mid + r * Math.sin(at)).toFixed(2)}" r="${r > 30 ? 4.7 : 3.3}"/>` : ''}</g>`; };
// Money, shortened: £950, £18k, £1.25m
const gbp = (n) => (n >= 1e6 ? '£' + (n / 1e6).toFixed(2) + 'm' : n >= 1000 ? '£' + Math.round(n / 1000) + 'k' : '£' + n);
// Makes text safe to put in a page. ALWAYS wrap anything a person typed or a source sent, e.g. ${E(c.n)}, or it could break the page or run as code.
// It doesn't change single quotes, so put the value inside "double quotes" when it's in an attribute
const E = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
const srcTag = (n) => `<span class="src" style="--c:${SC[n] || 'var(--purple)'}">${n}</span>`;
// The icons, each drawn as one line on a 24 by 24 grid. To add one, give it a name and its path, then use ic('name')
const I = { drop: 'M12 3s6.5 6.2 6.5 11a6.5 6.5 0 0 1-13 0C5.5 9.2 12 3 12 3zM9 14.5a3 3 0 0 0 3 3', bulb: 'M9 18h6M10 21h4M12 3a6 6 0 0 0-3.6 10.8c.7.6 1.1 1.3 1.1 2.2h5c0-.9.4-1.6 1.1-2.2A6 6 0 0 0 12 3z', gear: 'M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1z', home: 'M3 10.5 12 3l9 7.5V20a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z', spark: 'M12 3l1.8 5.2L19 10l-5.2 1.8L12 17l-1.8-5.2L5 10l5.2-1.8zM19 15l.7 2.3L22 18l-2.3.7L19 21l-.7-2.3L16 18l2.3-.7z', users: 'M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM22 21v-2a4 4 0 0 0-3-3.9M16 3.1a4 4 0 0 1 0 7.8', work: 'M9 11l3 3L22 4M21 12v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11', plug: 'M12 22v-5M9 8V2M15 8V2M18 8v5a4 4 0 0 1-4 4h-4a4 4 0 0 1-4-4V8z', shield: 'M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10zM9 12l2 2 4-4', out: 'M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4M16 17l5-5-5-5M21 12H9', arrow: 'M5 12h14M13 6l6 6-6 6', min: 'M5 12h14', fs: 'M4 9V4h5M15 4h5v5M20 15v5h-5M9 20H4v-5', fsout: 'M9 4v5H4M20 9h-5V4M15 20v-5h5M4 15h5v5', max: 'M5 5h14v14H5z', x: 'M6 6l12 12M18 6 6 18', search: 'M11 19a8 8 0 1 0 0-16 8 8 0 0 0 0 16zM21 21l-4.3-4.3', chev: 'M6 9l6 6 6-6', link: 'M10 13.500a4.500 4.500 0 0 0 6.700.500l3-3a4.500 4.500 0 0 0-6.400-6.400l-1.700 1.700M14 10.500a4.500 4.500 0 0 0-6.700-.500l-3 3a4.500 4.500 0 0 0 6.400 6.400l1.700-1.700', gauge: 'M4.6 18.500a9 9 0 1 1 14.800 0M12 14.500l3.800-4.800', play: 'M7 4.5v15l12.5-7.5z', pause: 'M8 5v14M16 5v14' };
// The ORBIT wordmark. onDark = always use the white-ring logo (e.g. on the purple sign-in panel).
const wm = (onDark) => `<span class="wm ${onDark ? 'on-dark' : ''}" aria-label="ORBIT"><img class="glow" src="../orbit-mark.png" alt=""><img class="ink" src="../orbit-mark-ink.png" alt=""><span>RBIT</span></span>`;
// The same one at the top of the menu, where light runs through R B I T every few seconds (Rob, 27 Dec 2026). The O stays as it is.
// The page is drawn again all the time, so --go says how far through it already is and it never starts over. The movement is in 15-page-parts.css
const WM_EVERY = 7, wmLive = () => wm().replace('class="wm ', `style="--go:-${((performance.now() / 1000) % WM_EVERY).toFixed(2)}s" class="wm wm-live `);
const ic = (k) => `<svg class="i" viewBox="0 0 24 24"><path d="${I[k]}"/></svg>`;
// How long ago, from a ServiceNow time. ServiceNow writes "2026-12-14 09:30:00" in UTC, so this adds the missing T and Z.
// A time that already has its zone (…Z or +01:00, as SAMSync's do) is read as it is
const ago = (s) => { if (!s) return ''; const t = s.replace(' ', 'T'), h = (Date.now() - new Date(/(Z|[+-]\d\d:?\d\d)$/i.test(t) ? t : t + 'Z')) / 36e5; return h < 1 ? 'just now' : h < 48 ? `${Math.floor(h)}h ago` : `${Math.floor(h / 24)}d ago`; };
