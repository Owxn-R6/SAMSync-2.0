// The made-up customers, cases and sources. No real customer is ever written here
/* ============================================================ sample data (fictional) */
// The short names used for a customer everywhere in ORBIT's pages:
//   n name (also how everything saved is filed, so it must be unique) · logo file in web/logos · plat main platform · plats all their platforms (set in platforms.js)
//   dev devices · t technical health out of 100 · e engagement out of 100 · ren days until they renew · rd report readiness out of 100
//   save £ they could save · val £ contract value · am account manager · err their open problems · contacts [name, job]
// Added later by other files: th their real health reading, held a reading kept back until setup is signed off, added true when they came from Sources, sn their ServiceNow account
// SAMPLE: everything in this file goes when real customers arrive from SAMSync. The short names should stay, because every page reads them
const NAMED = [
  { n: 'Contoso Ltd', plat: 'Snow Atlas', dev: 1240, t: 58, e: 71, ren: 24, rd: 62, save: 18400, val: 96000, am: 'Hannah Price', err: ['2 connectors not reporting since Monday', 'Extender EXT-02 offline'], contacts: [['Sarah Jones', 'IT Asset Manager'], ['Tom Becker', 'Head of IT']] },
  { n: 'Woodgrove Bank', plat: 'Snow Atlas', dev: 4120, t: 76, e: 79, ren: 12, rd: 81, save: 41800, val: 212000, am: 'James Holt', err: [], contacts: [['Sofia Rossi', 'Software Asset Lead']] },
  { n: 'Litware Inc', plat: 'Snow Atlas', dev: 720, t: 35, e: 38, ren: 87, rd: 40, save: 9900, val: 44000, am: 'Hannah Price', err: ['No inventory received for 9 days', 'SLM service account password expired'], contacts: [['Aisha Khan', 'Infrastructure']] },
  { n: 'Northwind Traders', plat: 'Snow Atlas', dev: 2310, t: 41, e: 52, ren: 118, rd: 49, save: 32100, val: 131000, am: 'Owen Clarke', err: ['31% of devices not inventoried in 30 days', 'Snow site sync 3 days late'], contacts: [['Daniel Kim', 'Service Owner']] },
  { n: 'Tailspin Toys', plat: 'Snow Atlas', dev: 310, t: 67, e: 61, ren: 41, rd: 71, save: 5600, val: 21000, am: 'James Holt', err: ['Extender EXT-01 version out of date'], contacts: [['Liam Walsh', 'IT Manager']] },
  { n: 'Wide World Importers', plat: 'Snow Atlas', dev: 655, t: 72, e: 55, ren: 33, rd: 77, save: 7300, val: 38000, am: 'Owen Clarke', err: ['Snow Atlas token expires in 5 days'], contacts: [['Mei Chen', 'Procurement']] },
  { n: 'Fabrikam Inc', plat: 'Snow Atlas', dev: 860, t: 82, e: 44, ren: 63, rd: 88, save: 7200, val: 52000, am: 'Hannah Price', err: [], contacts: [['Elena Garcia', 'Procurement']] },
  { n: 'Adventure Works', logo: 'adventure-works.svg', plat: 'Snow Atlas', dev: 540, t: 90, e: 86, ren: 201, rd: 94, save: 3100, val: 29000, am: 'James Holt', err: [], contacts: [['Grace Okafor', 'CIO']] },
  { n: 'Proseware', plat: 'Snow Atlas', dev: 1980, t: 88, e: 72, ren: 150, rd: 90, save: 12600, val: 118000, am: 'Owen Clarke', err: [], contacts: [['Ravi Patel', 'IT Director']] },
];
// These customers get made-up numbers below. The seed is fixed, so everyone sees the same numbers every time ORBIT opens. Change the seed and they all change
const MORE = ['Alpine Ski House', 'Bellows College', 'Blue Yonder Airlines', 'City Power & Light', 'Coho Winery', 'Consolidated Messenger', 'Fourth Coffee', 'Graphic Design Institute', 'Humongous Insurance', 'Lamna Healthcare', 'Lucerne Publishing', "Margie's Travel", 'Nod Publishers', 'Relecloud', 'Southridge Video', 'Trey Research', 'VanArsdel', 'Wingtip Toys', 'A. Datum Corporation', 'First Up Consultants', 'Munson\'s Pickles', 'Olympia', 'Tailwind Traders', 'Cronus', 'Northridge', 'Fabrikam Residences', 'Contoso Pharmaceuticals', 'Best For You Organics', 'School of Fine Art', 'Liberty\'s Delightful', 'Datum Health', 'Woodgrove Retail', 'Lakeshore Retail'];
let seed = 7; const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
const CUST = NAMED.concat(MORE.map((n) => { const t = Math.round(52 + rnd() * 46), dev = Math.round(200 + rnd() * 3400); return { n, plat: ['Snow Atlas', 'Snow Atlas', 'SLM / SPE', 'SLM / SPE'][Math.floor(rnd() * 4)], dev, t, e: Math.round(45 + rnd() * 50), ren: Math.round(20 + rnd() * 220), rd: Math.min(98, t + Math.round(rnd() * 12)), save: Math.round(rnd() * 20) * 1000, val: Math.round(dev * (28 + rnd() * 40) / 1000) * 1000, am: ['Hannah Price', 'James Holt', 'Owen Clarke'][Math.floor(rnd() * 3)], err: t < 60 ? ['Inventory 4 days late'] : [], contacts: [['Account contact', 'IT']] }; }));
// SAMPLE: cases. you: 1 means it's waiting on us. Flexera cases will come from the vendor emails; ServiceNow ones already have a richer version in data/tech-health.json
const CASES = [
  { id: 'INC0019252', src: 'ServiceNow', title: 'Connector sync failing', cust: 'Contoso Ltd', pri: 'P2', state: 'Customer replied', age: '2h', you: 1 },
  { id: '03518455', src: 'Flexera', title: 'Renewal keys request', cust: 'Contoso Ltd', state: 'Needs your reply', age: '5h', you: 1 },
  { id: '03524416', src: 'Flexera', title: 'Usage report export failing', cust: 'Litware Inc', state: 'Needs your reply', age: '1d', you: 1 },
  { id: 'INC0019258', src: 'ServiceNow', title: 'Inventory gaps on Northwind site', cust: 'Northwind Traders', pri: 'P2', state: 'In progress', age: '3d' },
  { id: 'INC0019260', src: 'ServiceNow', title: 'Licence position for renewal', cust: 'Woodgrove Bank', pri: 'P3', state: 'New', age: '20m' },
  { id: 'INC0019251', src: 'ServiceNow', title: 'Extender upgrade', cust: 'Tailspin Toys', pri: 'P4', state: 'Waiting on customer', age: '6d' },
];
// SAMPLE: what Source health shows. state: g working, a needs a look, off not connected. k: the two small figures, [number, words]
const SOURCES = [
  { n: 'ServiceNow', c: '#62d84e', what: 'Cases, queues and SLAs. ORBIT raises cases here in one click.', state: 'g', k: [['6', 'open cases'], ['2 min', 'last read']] },
  { n: 'Snow Atlas', c: '#3aa0ff', what: 'Inventory, connectors and licence positions for every customer.', state: 'a', k: [['42', 'customers'], ['3', 'need attention']] },
  { n: 'Flexera', c: '#ff8a3d', what: 'Vendor cases, picked up from Flexera emails in Outlook.', state: 'g', k: [['2', 'waiting on you'], ['5 min', 'last read']] },
  { n: 'Aternity', c: '#20c4b5', what: 'Device experience: app crashes, slow boots, hardware health.', state: 'off', k: [['—', 'not connected'], ['108', 'data sets available']] },
  { n: 'SAMSync', c: '#A06BFF', what: 'Project steps, sign-off and stage, plus two-way case updates.', state: 'off', k: [['—', 'coming with Azure'], ['2-way', 'sync']] },
];
