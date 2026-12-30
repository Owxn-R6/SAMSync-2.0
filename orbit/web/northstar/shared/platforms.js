// The platforms a customer can be on, and their colours
// Every platform a customer can be on. A customer can have several, e.g. Snow Atlas for licences and Flexera CCO for cloud costs
// TO ADD A PLATFORM: add its name and colour here, then put it under its vendor in VENDORS below, then what it is in PLAT_WHAT (pages/sources/connections.js), then a box in P_SRC (pages/how-orbit-works.js).
// KEEP IN STEP: Order and Platform in src/Orbit.Web/SamSyncCustomers.cs, which reads them from SAMSync
// The name is saved with each customer, so changing one later means old saves need converting, the way newNames does below
const PLAT = { 'Snow Atlas': '#3aa0ff', 'SLM / SPE': '#8f9bff', 'Flexera One': '#ff6f5e', 'IT Visibility': '#ffa347', 'Flexera CCO': '#f2d230', Xensam: '#F0569A', Aternity: '#20c4b5', Zluri: '#c58bff' };
// The vendors, and the platforms inside each one, in the order Customers shows them (22 Dec 2026): [vendor, what it is, colour, its platforms]. A vendor with one platform is a plain door.
// Snow is part of Flexera, so Snow Atlas and SLM / SPE are in there too
const VENDORS = [
  ['Flexera', 'Snow and Flexera, from licences to cloud costs', '#ff8a3d', ['Snow Atlas', 'Flexera One', 'IT Visibility', 'Flexera CCO', 'SLM / SPE']],
  ['Xensam', 'Software and licences', '#F0569A', ['Xensam']],
  ['Riverbed Aternity DEX', 'How devices and apps feel to use', '#20c4b5', ['Aternity']],
  ['Zluri', 'SaaS applications', '#c58bff', ['Zluri']],
];
const vendorOf = (p) => VENDORS.find((v) => v[3].includes(p));
// Sample: which made-up customers have the Flexera platforms and Xensam. ORBIT can't read these yet
// SAMPLE: from here to the end of the loop
const ALSO = { 'Contoso Ltd': ['SLM / SPE', 'IT Visibility', 'Flexera CCO', 'Aternity'] };
CUST.forEach((c, i) => {
  if (ALSO[c.n] || i < NAMED.length) { c.plats = [c.plat, ...(ALSO[c.n] || [])]; return; }
  if (i % 6 === 3) c.plat = 'Xensam';
  c.plats = [c.plat, ...(i % 7 === 4 ? ['Flexera One'] : []), ...(i % 4 === 1 ? ['IT Visibility'] : []), ...(i % 5 === 2 ? ['Flexera CCO'] : [])];
});
function newNames(p) { return [...new Set(p.map((x) => (x === 'Hosted' || x === 'Dedicated' ? 'SLM / SPE' : x)))]; }   // saved before the two were combined
// A customer's platforms as small coloured labels
const platPills = (c) => !c.plats.length ? '<i class="cplat" style="--pc:var(--muted)">None set</i>' : c.plats.map((p) => `<i class="cplat" style="--pc:${PLAT[p]}">${E(p)}</i>`).join('');
