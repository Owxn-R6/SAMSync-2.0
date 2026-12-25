import AxeBuilder from '@axe-core/playwright';
import { expect } from './fixtures.js';

export const themes = ['dark', 'light'];

// Before the app runs, so the theme script paints the theme under test. Reduced motion so nothing is mid-fade when axe measures colour.
export async function useTheme(page, theme) {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.addInitScript((t) => localStorage.setItem('samsync_theme_v2', t), theme);
}

// WCAG 2.1 A and AA rules in a real browser, so colour contrast is measured too. Fails on serious or critical problems.
export async function expectAccessible(page, include) {
  await expect(page.locator('html')).toHaveAttribute('data-theme', /dark|light/);
  let axe = new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']);
  if (include) axe = axe.include(include);
  const { violations } = await axe.analyze();
  const bad = violations
    .filter((v) => v.impact === 'serious' || v.impact === 'critical')
    .map((v) => `${v.id} (${v.impact}): ${v.help}\n${v.nodes.map((n) => `  ${n.target.join(' ')}: ${n.failureSummary?.split('\n')[1]?.trim() ?? ''}`).join('\n')}`);
  expect(bad, bad.join('\n\n')).toEqual([]);
}
