// Checks ORBIT's words can be read in both themes (issue #143, WCAG 2.1 AA: 4.5:1), from the colour names in the stylesheets. build.ps1 runs it: node tests/contrast.test.js
const assert = require('assert'), fs = require('fs'), path = require('path');
const styles = path.join(__dirname, '..', 'web', 'northstar', 'styles'), css = ['01-base.css', '24-new-look.css'].map((f) => fs.readFileSync(path.join(styles, f), 'utf8')).join('\n');

function names(selectors) {   // later sheets win, as in the browser
  const v = {};
  for (const [, sel, body] of css.matchAll(/([^{}]+)\{([^}]*)\}/g)) if (selectors.includes(sel.replace(/\/\*[\s\S]*?\*\//g, '').trim())) for (const [, k, x] of body.matchAll(/--([\w-]+):\s*([^;]+);/g)) v[k] = x.trim();
  return v;
}
const parse = (x) => { const h = x.match(/^#([0-9a-f]{6})$/i); if (h) return [0, 2, 4].map((i) => parseInt(h[1].slice(i, i + 2), 16)).concat(1); const m = x.match(/^rgba?\(([^)]+)\)$/); if (m) return m[1].split(',').map(Number).concat(1).slice(0, 4); throw new Error('not a plain colour: ' + x); };
const over = ([r, g, b, a], u) => [r * a + u[0] * (1 - a), g * a + u[1] * (1 - a), b * a + u[2] * (1 - a), 1];
const lum = (c) => c.slice(0, 3).map((x) => ((x /= 255) <= 0.03928 ? x / 12.92 : ((x + 0.055) / 1.055) ** 2.4)).reduce((s, x, i) => s + x * [0.2126, 0.7152, 0.0722][i], 0);
const ratio = (a, b) => { const [hi, lo] = [lum(a), lum(b)].sort((x, y) => y - x); return (hi + 0.05) / (lo + 0.05); };

for (const theme of ['light', 'dark']) {
  const v = names([':root', `[data-theme="${theme}"]`]), c = (k, u) => over(parse(v[k]), u), bg = parse(v.bg), fails = [];
  // Solid panels, and the glass inside the page over the plain background (the moving light behind it isn't modelled)
  const grounds = { bg, surface: parse(v.surface), solid: parse(v.solid), glass: c('glass-c', bg) };
  grounds['surface-2'] = c('surface-2', grounds.surface);
  for (const t of ['text', 'text-2', 'muted', 'accent-text', 'red', 'amber', 'green', ...(theme === 'light' ? ['pink-ink', 'purple-ink'] : [])])
    for (const [g, under] of Object.entries(grounds)) { const r = ratio(c(t, under), under); if (r < 4.5) fails.push(`${t} on ${g} ${r.toFixed(2)}`); }
  // White words on the main button's pink-to-purple. Dark keeps the brand colours as they were (owner, 24 Dec 2026)
  if (theme === 'light') for (const k of ['pink-ink', 'purple-ink']) { const r = ratio([255, 255, 255, 1], parse(v[k])); if (r < 4.5) fails.push(`white on ${k} ${r.toFixed(2)}`); }
  assert.deepStrictEqual(fails, [], `${theme} theme`);
}
console.log('Contrast checks passed');
