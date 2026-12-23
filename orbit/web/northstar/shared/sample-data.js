// The made-up customers, cases and sources. No real customer is ever written here
/* ============================================================ sample data (fictional) */
// The short names used for a customer everywhere in ORBIT's pages:
//   n name (also how everything saved is filed, so it must be unique) · logo file in web/logos · plat main platform · plats all their platforms (set in platforms.js)
//   dev devices · t technical health out of 100 · e engagement out of 100 · ren days until they renew · rd report readiness out of 100
//   save £ they could save · val £ contract value · am account manager · err their open problems · contacts [name, job]
// Added later by other files: th their real health reading, held a reading kept back until setup is signed off, added true when they came from Sources, sn their ServiceNow account
// SAMPLE: everything in this file goes when real customers arrive from SAMSync. The short names should stay, because every page reads them
// Next to SAMSync (PageBundle.cs adds the meta tag in Azure) real customers come from SAMSync, so none of the made-up ones below are shown
const BESIDE_SAMSYNC = document.querySelector('meta[name="orbit-signin"]')?.content === 'samsync';
const NAMED = [
  { n: 'Contoso Ltd', plat: 'Snow Atlas', dev: 1240, t: 58, e: 71, ren: 24, rd: 62, save: 18400, val: 96000, am: 'Hannah Price', err: ['2 connectors not reporting since Monday', 'Extender EXT-02 offline'], contacts: [['Sarah Jones', 'IT Asset Manager'], ['Tom Becker', 'Head of IT']] },
];
// SAMPLE: just one made-up customer, with something on every page, so ORBIT can be looked around while real customers start arriving from SAMSync
const CUST = BESIDE_SAMSYNC ? [] : NAMED.slice();
// SAMPLE: cases. you: 1 means it's waiting on us. Flexera cases will come from the vendor emails; ServiceNow ones already have a richer version in data/tech-health.json
const CASES = BESIDE_SAMSYNC ? [] : [
  { id: 'INC0019252', src: 'ServiceNow', title: 'Connector sync failing', cust: 'Contoso Ltd', pri: 'P2', state: 'Customer replied', age: '2h', you: 1 },
  { id: '03518455', src: 'Flexera', title: 'Renewal keys request', cust: 'Contoso Ltd', state: 'Needs your reply', age: '5h', you: 1 },
];
// SAMPLE: what Source health shows. state: g working, a needs a look, off not connected. k: the two small figures, [number, words]
const SOURCES = [
  { n: 'ServiceNow', c: '#62d84e', what: 'Cases, queues and SLAs. ORBIT raises cases here in one click.', state: 'g', k: [['1', 'open case'], ['2 min', 'last read']] },
  { n: 'Snow Atlas', c: '#3aa0ff', what: 'Inventory, connectors and licence positions for every customer.', state: 'a', k: [['1', 'customer'], ['1', 'needs attention']] },
  { n: 'Flexera', c: '#ff8a3d', what: 'Vendor cases, picked up from Flexera emails in Outlook.', state: 'g', k: [['1', 'waiting on you'], ['5 min', 'last read']] },
  { n: 'Aternity', c: '#20c4b5', what: 'Device experience: app crashes, slow boots, hardware health.', state: 'off', k: [['—', 'not connected'], ['108', 'data sets available']] },
  { n: 'SAMSync', c: '#A06BFF', what: 'Project steps, sign-off and stage, plus two-way case updates.', state: 'off', k: [['—', 'coming with Azure'], ['2-way', 'sync']] },
];
