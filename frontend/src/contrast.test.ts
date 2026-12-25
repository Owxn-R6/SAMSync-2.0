import { expect, it } from 'vitest';

// Vitest blanks CSS imports, even ?raw, so the file is read from disk, from the folder npm test runs in (no @types/node here, hence the loose import)
const fs = await import('node:fs' as string);
const css: string = fs.readFileSync('src/styles.css', 'utf8');

// Issue #143: jsdom can't measure contrast, so the colour names are checked here, in both themes (WCAG 2.1 AA, 4.5:1 for text)
type Rgba = [number, number, number, number];

function tokens(selectors: string[]) {
  const vars: Record<string, string> = {};
  for (const [, selector, body] of css.matchAll(/(^[^{}\n]+)\{([^}]*)\}/gm))
    if (selectors.includes(selector.trim())) for (const [, k, v] of body.matchAll(/--([\w-]+):\s*([^;]+);/g)) vars[k] = v.trim();
  return vars;
}

function parse(value: string): Rgba {
  const hex = value.match(/^#([0-9a-f]{6})$/i);
  if (hex) return [0, 2, 4].map((i) => parseInt(hex[1].slice(i, i + 2), 16)).concat(1) as Rgba;
  const rgba = value.match(/^rgba?\(([^)]+)\)$/);
  if (rgba) return rgba[1].split(',').map(Number).concat(1).slice(0, 4) as Rgba;
  throw new Error(`not a plain colour: ${value}`);
}

const over = ([r, g, b, a]: Rgba, under: Rgba): Rgba => [r * a + under[0] * (1 - a), g * a + under[1] * (1 - a), b * a + under[2] * (1 - a), 1];
const lum = (c: Rgba) =>
  c.slice(0, 3).map((v) => ((v /= 255) <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4)).reduce((s, v, i) => s + v * [0.2126, 0.7152, 0.0722][i], 0);
const ratio = (a: Rgba, b: Rgba) => {
  const [hi, lo] = [lum(a), lum(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
};

const texts = ['text', 'text-secondary', 'muted', 'green-fg', 'amber-fg', 'red-fg', 'blue-fg', 'gray-fg', 'info-fg', 'accent-secondary'];
const grounds = ['bg', 'surface', 'surface-raised', 'surface-alt', 'card-bg', 'canvas'];

it.each([
  ['light', [':root']],
  ['dark', [':root', "[data-theme='dark']"]],
])('%s theme text colours reach 4.5:1', (_theme, selectors) => {
  const v = tokens(selectors);
  const col = (k: string, under: Rgba = parse(v.surface)) => over(parse(v[k]), under);
  const fails: string[] = [];
  const check = (what: string, fg: Rgba, bg: Rgba) => ratio(fg, bg) < 4.5 && fails.push(`${what} ${ratio(fg, bg).toFixed(2)}`);
  for (const t of texts) for (const g of grounds) check(`${t} on ${g}`, col(t, col(g)), col(g));
  // Badges: the soft colour sits on a card
  for (const c of ['green', 'amber', 'red', 'blue', 'gray', 'info']) check(`${c} badge`, col(`${c}-fg`), col(`${c}-bg`));
  check('button', col('accent-fg', col('accent')), col('accent'));
  check('accent-secondary on accent-soft', col('accent-secondary'), col('accent-soft'));
  // The menu sits on the lightest end of the purple frame
  const frame = col('shell-top');
  for (const t of ['side-text', 'side-muted', 'side-faint']) check(`${t} on the menu`, col(t, frame), frame);
  expect(fails).toEqual([]);
});
