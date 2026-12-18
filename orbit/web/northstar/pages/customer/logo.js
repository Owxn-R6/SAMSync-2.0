// Customer logos, or their initials when there is no logo
const AVC = ['#F06BC8', '#A06BFF', '#3aa0ff', '#20c4b5', '#e8a33d', '#ff7a6b'];   // each customer always keeps the same colour
// Turns the name into one of the colours above. The same name always gives the same one, and nothing is saved
const avCol = (n) => AVC[[...n].reduce((s, ch) => (s * 31 + ch.charCodeAt(0)) >>> 0, 7) % AVC.length];
// First letters of the first two words: Harbour Lane Foods is HL
const initials = (n) => n.replace(/[^\p{L}\p{N} ]/gu, '').split(' ').filter(Boolean).map((w) => w[0]).join('').slice(0, 2).toUpperCase();
/* ============================================================ CUSTOMER LOGOS. Uploaded in the customer's settings and shared with everyone.
   ORBIT never looks logos up online, because that would send customer names to another company. No logo, or a broken one: initials. */
const LOGOS = {};          // customer -> picture, or '' when the logo was removed
// A logo chosen in settings wins, even when it's '' (removed on purpose). Otherwise the sample one, if there is one
const logoOf = (c) => LOGOS[c.n] ?? (c.logo ? `../logos/${c.logo}` : '');
// A logo that won't load is taken away, and the initials show instead. Listened for here because the web version doesn't allow code inside the HTML
document.addEventListener('error', (e) => { const i = e.target; if (i.tagName === 'IMG' && i.parentNode && i.parentNode.classList.contains('haslogo')) { i.parentNode.classList.remove('haslogo'); i.remove(); } }, true);
const badge = (n, src, big) => `<i class="cav ${src ? 'haslogo' : ''} ${big ? 'big' : ''}" style="--av:${avCol(n)}">${E(initials(n) || '?')}${src ? `<img src="${E(src)}" alt="">` : ''}</i>`;
const custBadge = (c, big) => badge(c.n, logoOf(c), big);
// The badge at the top of a customer's page, with a ring in their technical health colour: g calm, a slow, r pulsing. No score, no ring. It looks like this in styles/14-customer-page.css
const headBadge = (c, k) => (k ? `<span class="hring ${k}" title="Technical health: ${{ g: 'healthy', a: 'needs attention', r: 'critical' }[k]}">${custBadge(c, true)}</span>` : custBadge(c, true));
// The box in settings. S.logo is the unsaved choice: undefined = no change, '' = remove, otherwise the new picture
function logoBox(c) {
  const src = S.logo ?? (c ? logoOf(c) : ''), unsaved = S.logo !== undefined;
  return `${badge(c ? c.n : 'New', src, true)}<div><div class="lbtns"><button type="button" class="btn sm ${src ? 'q' : ''}" data-logo="pick">${src ? 'Change logo' : 'Upload logo'}</button>${src ? '<button type="button" class="btn sm q" data-logo="remove">Remove</button>' : ''}</div><small id="logomsg">${unsaved ? 'Not saved yet: press Save to keep it.' : 'PNG, JPG, WebP or SVG, up to 5 MB. Square logos look best.'}</small></div><input type="file" id="logofile" accept=".png,.jpg,.jpeg,.webp,.svg" hidden>`;
}
const redrawLogo = () => { document.getElementById('logobox').innerHTML = logoBox(S.set === '__new' ? null : find(S.set)); };
// Every upload is redrawn as a small PNG: quick to load, and nothing else hidden in the file is kept
// 160 pixels at most, so a logo stays far below the service's limit on one save. The service also refuses anything that isn't a PNG (SaveEntry in OrbitStore.cs)
async function readLogo(file) {
  const fail = (m) => { const el = document.getElementById('logomsg'); if (el) { el.textContent = m; el.className = 'bad'; } };
  if (!/^image\/(png|jpeg|webp|svg\+xml)$/.test(file.type)) return fail('That isn\'t a PNG, JPG, WebP or SVG picture.');
  if (file.size > 5 * 1024 * 1024) return fail('That picture is over 5 MB. Try a smaller one.');
  const url = URL.createObjectURL(file), set = S.set, img = new Image();
  try {
    img.src = url; await img.decode();
    const w = img.naturalWidth || 160, h = img.naturalHeight || 160, k = 160 / Math.max(w, h), cv = document.createElement('canvas');
    cv.width = Math.max(1, Math.round(w * k)); cv.height = Math.max(1, Math.round(h * k));
    const g = cv.getContext('2d'); g.imageSmoothingQuality = 'high'; g.drawImage(img, 0, 0, cv.width, cv.height);
    // They may have opened another customer while this was loading
    if (S.set !== set) return; S.logo = cv.toDataURL('image/png'); redrawLogo();
  } catch { fail('ORBIT couldn\'t open that picture. Try another file.'); } finally { URL.revokeObjectURL(url); }
}
function saveLogo() {
  const name = S.set; if (S.logo === undefined || !name || name === '__new') return;
  LOGOS[name] = S.logo; keep('logos', name, S.logo);
}
document.addEventListener('click', (e) => { const b = e.target.closest('[data-logo]'); if (!b) return; if (b.dataset.logo === 'pick') document.getElementById('logofile').click(); else { S.logo = ''; redrawLogo(); } });
document.addEventListener('change', (e) => { if (e.target.id === 'logofile' && e.target.files[0]) readLogo(e.target.files[0]); });
