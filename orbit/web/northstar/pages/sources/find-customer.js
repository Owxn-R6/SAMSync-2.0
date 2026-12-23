// Finding a customer from SAMSync when adding them
/* Customers come from SAMSync, which already holds each one's name and ServiceNow ID. You pick the customer, and ORBIT matches them to ServiceNow by that ID.
   The name is never typed or changed in ORBIT. Sample SAMSync customers nobody has added yet: [ServiceNow ID, record ID, name] */
// SAMPLE: until SAMSync is connected
const SYNCC = [['ACC0010101', 'd41f0c7a9b3e4f5286a1c0e7b25d9101', 'Harbour Lane Foods'], ['ACC0010102', 'd41f0c7a9b3e4f5286a1c0e7b25d9102', 'Oakfield University'], ['ACC0010103', 'd41f0c7a9b3e4f5286a1c0e7b25d9103', 'Penrose Legal'], ['ACC0010104', 'd41f0c7a9b3e4f5286a1c0e7b25d9104', 'Quayside Logistics'], ['ACC0010105', 'd41f0c7a9b3e4f5286a1c0e7b25d9105', 'Redwood Housing']].map(([id, sys, name]) => ({ id, sys, name, cases: 0 }));
// A customer's ServiceNow account, from their reading or from when they were added
const snOf = (c) => { const s = c && c.th && c.th.serviceNowSysId ? { id: c.th.serviceNowId, sys: c.th.serviceNowSysId, name: c.th.serviceNowName || '' } : c && c.sn; return s ? { ...s, cases: openSn(c).length } : null; };
// An exact match on the account number (ACC…) or the long record ID
const snLook = (v) => { const k = v.trim().toLowerCase(); return k ? allCust().map(snOf).filter(Boolean).concat(SYNCC).find((a) => a.id.toLowerCase() === k || a.sys.toLowerCase() === k) : null; };
// Is that customer in ORBIT already? Matched by record ID or name, so nobody is added twice
const snTaken = (m) => allCust().find((c) => { const s = snOf(c); return (s && s.sys && s.sys === m.sys) || c.n.toLowerCase() === m.name.toLowerCase(); });
// The green tick box with the account that was found
const snFound = (m, warn) => `<div class="found"><span class="pk ok">✓</span><div><b>${E(m.name)}</b><small>${E(m.id)} · record ID <code>${E(m.sys)}</code> · ${m.cases} open case${m.cases === 1 ? '' : 's'}</small>${warn ? `<small class="snwarn">${warn}</small>` : ''}</div></div>`;
function findSn() {   // an existing customer's ServiceNow ID
  const c = find(S.set), v = (document.getElementById('snid') || {}).value || '', out = document.getElementById('snout'); if (!out || !c) return;
  out.innerHTML = '<div class="found"><span class="pk spin"></span><div><b>Looking it up…</b></div></div>';
  // SAMPLE: the wait is for show. The real look-up will be a request to the service
  setTimeout(() => {
    if (!out.isConnected || document.getElementById('snid').value !== v) return;   // left the page, or typed something else meanwhile
    const m = snLook(v);
    out.innerHTML = m ? snFound(m, m.name.toLowerCase() !== c.n.toLowerCase() ? `That account is ${E(m.name)}, not ${E(c.n)}: check it's the right one.` : '')
      : `<div class="found"><span class="pk bad">✕</span><div><b>${v.trim() ? `No ServiceNow account matches “${E(v.trim())}”` : 'Enter an account number or sys_id'}</b></div></div>`;
  }, 650);
}
// Adding a customer: search SAMSync's customers by name or ServiceNow ID, then choose one
function pickList() {
  // Customers already in ORBIT are only listed while searching, at the bottom, so people can see why they can't be added
  const k = (S.sc || '').trim().toLowerCase(), words = k.split(/\s+/).filter(Boolean), here = allCust().map((c) => ({ id: '', sys: '', ...snOf(c), name: c.n, had: 1 }));
  const hit = (k ? here : []).concat(SYNCC.filter((m) => !snTaken(m))).filter((m) => words.every((w) => `${m.name} ${m.id} ${m.sys}`.toLowerCase().includes(w))).sort((a, b) => (a.had || 0) - (b.had || 0) || a.name.localeCompare(b.name));
  const row = (m) => (m.had ? `<div class="pickr had"><b>${E(m.name)}</b><small>${E(m.id)}</small><span>Already in ORBIT</span></div>` : `<button type="button" class="pickr" data-pickc="${E(m.sys)}"><b>${E(m.name)}</b><small>${E(m.id)}</small><span class="chev">›</span></button>`);
  return (k ? '' : '<p class="pickh">In SAMSync, not in ORBIT yet</p>') + (hit.slice(0, 6).map(row).join('') || `<p class="tnone">${k ? "No SAMSync customer matches. If they're new, add them in SAMSync first." : 'Every SAMSync customer is already in ORBIT.'}</p>`) + (hit.length > 6 ? `<p class="pickh">${hit.length - 6} more: keep typing to narrow it down</p>` : '');
}
const pickBox = () => (S.found ? `<div class="picked">${snFound(S.found)}<button type="button" class="plink" data-pickc="">Choose another</button></div>`
  : `<div class="form"><label class="fld"><span>Find the customer</span><input id="syncq" type="search" autocomplete="off" spellcheck="false" value="${E(S.sc || '')}" placeholder="Name or ServiceNow ID"></label></div><div class="picks" id="picks">${pickList()}</div>`);
document.addEventListener('input', (e) => { if (e.target.id === 'syncq') { S.sc = e.target.value; document.getElementById('picks').innerHTML = pickList(); document.getElementById('cerr').hidden = true; } });
document.addEventListener('click', (e) => { const b = e.target.closest('[data-pickc]'); if (!b) return; S.found = SYNCC.find((m) => m.sys === b.dataset.pickc) || null; if (!S.found) S.sc = '';
  document.getElementById('cerr').hidden = true; document.getElementById('pickbox').innerHTML = pickBox(); document.getElementById(S.found ? 'cam' : 'syncq').focus(); });
document.addEventListener('keydown', (e) => { if (e.key !== 'Enter') return; if (e.target.id === 'snid') { e.preventDefault(); findSn(); } if (e.target.id === 'syncq') { e.preventDefault(); if (S.sc && S.sc.trim()) document.querySelector('#picks button')?.click(); } });
