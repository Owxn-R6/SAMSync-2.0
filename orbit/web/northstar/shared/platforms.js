// The platforms a customer can be on, and their colours
// Every platform a customer can be on. A customer can have several, e.g. Snow Atlas for licences and Flexera CCO for cloud costs
// TO ADD A PLATFORM: add its name and colour here, then what it is in PLAT_WHAT and how it connects in CONN (both in pages/sources/connections.js), then a box in P_SRC (pages/how-orbit-works.js).
// The name is saved with each customer, so changing one later means old saves need converting, the way newNames does below
const PLAT = { 'Snow Atlas': '#3aa0ff', 'SLM / SPE': '#20c4b5', 'Flexera One': '#ff6f5e', 'IT Visibility': '#ffa347', 'Flexera CCO': '#f2d230', Xensam: '#F0569A' };
// Sample: which made-up customers have the Flexera platforms and Xensam. ORBIT can't read these yet
// SAMPLE: from here to the end of the loop
const ALSO = { 'Contoso Ltd': ['IT Visibility', 'Flexera CCO'], 'Woodgrove Bank': ['Flexera CCO'], Proseware: ['Flexera CCO'], 'Fabrikam Inc': ['Flexera One', 'IT Visibility'], 'Tailspin Toys': ['Flexera One'] };
CUST.forEach((c, i) => {
  if (ALSO[c.n] || i < NAMED.length) { c.plats = [c.plat, ...(ALSO[c.n] || [])]; return; }
  if (i % 6 === 3) c.plat = 'Xensam';
  c.plats = [c.plat, ...(i % 7 === 4 ? ['Flexera One'] : []), ...(i % 4 === 1 ? ['IT Visibility'] : []), ...(i % 5 === 2 ? ['Flexera CCO'] : [])];
});
function newNames(p) { return [...new Set(p.map((x) => (x === 'Hosted' || x === 'Dedicated' ? 'SLM / SPE' : x)))]; }   // saved before the two were combined
// A customer's platforms as small coloured labels
const platPills = (c) => !c.plats.length ? '<i class="cplat" style="--pc:var(--muted)">None set</i>' : c.plats.map((p) => `<i class="cplat" style="--pc:${PLAT[p]}">${E(p)}</i>`).join('');
