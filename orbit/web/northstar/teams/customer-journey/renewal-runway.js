// Customer Journey: the renewal runway chart
// Draws the chart into the box in team.js. Runs after every draw, and does nothing on other pages. Across: days to renewal. Up: technical health. Bigger circle: more devices
function runway() {
  const el = document.getElementById('runway'); if (!el) return;
  // W and H are the drawing's size, L, R, T and B its edges. x() and y() turn days and health into a place on it: days stop at 240, and health starts at 30
  const W = 680, H = 320, L = 40, R = 16, T = 16, B = 34, x = (d) => L + (Math.min(d, 240) / 240) * (W - L - R), y = (h) => T + (1 - (h - 30) / 70) * (H - T - B);
  // r red: renewing within 60 days with problems or poor health. a amber: poor health but not renewing yet, or renewing soon with a report that isn't ready. p purple: fine. The words under the chart say the same, so change both
  const risk = (c) => (c.ren <= 60 && (c.t < 60 || c.err.length) ? 'r' : c.t < 60 || (c.ren <= 60 && c.rd < 70) ? 'a' : 'p');
  const fill = { r: '#e5484d', a: '#e8a33d', p: '#A06BFF' };
  // Everyone with a renewal still to come (SAMSync's date for real customers) and a technical health score. Devices from their reading when there is one
  const pts = allCust().map((c) => ({ ...c, ren: renewsIn(c), dev: (c.th && c.th.devices) || c.dev || 0 })).filter((c) => c.ren != null && c.ren >= 0 && c.t != null);
  let s = `<svg viewBox="0 0 ${W} ${H}">`;
  // The shaded corner is the danger area: renewing soon, with low health
  s += `<rect x="${x(0)}" y="${y(62)}" width="${x(60) - x(0)}" height="${y(30) - y(62)}" rx="8" fill="rgba(229,72,77,.07)"/><text x="${x(0) + 10}" y="${y(30) - 10}" class="ax" style="fill:var(--red);font-weight:600">Renewing soon with problems</text>`;
  [40, 60, 80, 100].forEach((h) => { s += `<line class="grid" x1="${L}" x2="${W - R}" y1="${y(h)}" y2="${y(h)}"/><text class="ax" x="${L - 8}" y="${y(h) + 4}" text-anchor="end">${h}</text>`; });
  [0, 30, 60, 90, 120, 180, 240].forEach((d) => { s += `<text class="ax" x="${x(d)}" y="${H - 12}" text-anchor="middle">${d === 240 ? '240+ days' : d}</text>`; });
  s += `<text class="ax" x="${L}" y="${T - 4}">Technical health</text><text class="ax" x="${W - R}" y="${T - 4}" text-anchor="end">Days until renewal →</text>`;
  pts.sort((a, b) => b.dev - a.dev).forEach((c, i) => { const r = 5 + Math.sqrt(c.dev) / 6.5, k = risk(c); s += `<circle class="b" data-c="${E(c.n)}" data-open="1" cx="${x(c.ren)}" cy="${y(c.t)}" r="0" data-r="${r.toFixed(1)}" fill="${fill[k]}" style="opacity:${k === 'p' ? .45 : .85};transition-delay:${300 + i * 18}ms"/>`; });
  pts.filter((c) => risk(c) === 'r').forEach((c) => { s += `<text class="lbl" x="${x(c.ren) + 10 + Math.sqrt(c.dev) / 6.5}" y="${y(c.t) + 4}">${E(c.n)}</text>`; });
  el.innerHTML = s + '</svg><div class="tip" hidden></div>';
  requestAnimationFrame(() => setTimeout(() => el.querySelectorAll('circle.b').forEach((b) => b.setAttribute('r', b.dataset.r)), 30));
  const tip = el.querySelector('.tip');
  el.addEventListener('mousemove', (e) => { const b = e.target.closest('circle.b'); if (!b) { tip.hidden = true; return; } const c = pts.find((p) => p.n === b.dataset.c), box = el.getBoundingClientRect(), bb = b.getBoundingClientRect(); tip.hidden = false; tip.style.left = bb.left + bb.width / 2 - box.left + 'px'; tip.style.top = bb.top - box.top + 'px'; tip.innerHTML = `<b>${E(c.n)}</b><br>Renews in ${plural(c.ren, 'day')}${c.val ? ` · ${gbp(c.val)}` : ''}<br>Technical ${c.t} · ${c.dev.toLocaleString('en-GB')} devices${c.err.length ? `<br>⚠ ${E(c.err[0])}` : ''}`; });
  el.addEventListener('mouseleave', () => (tip.hidden = true));
}
