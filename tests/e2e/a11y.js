import AxeBuilder from '@axe-core/playwright';
import { expect } from './fixtures.js';

export const themes = ['dark', 'light'];

// Before the app runs, so the theme script paints the theme under test. Reduced motion so nothing is mid-fade when axe measures colour.
export async function useTheme(page, theme) {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.addInitScript((t) => {
    // Also runs in sandboxed frames (Document Studio's preview), which have no storage
    try {
      localStorage.setItem('samsync_theme_v2', t);
    } catch {
      // nothing to theme there
    }
  }, theme);
}

// WCAG 2.1 A and AA rules in a real browser, so colour contrast is measured too. Fails on serious or critical problems.
export async function expectAccessible(page, include) {
  await expect(page.locator('html')).toHaveAttribute('data-theme', /dark|light/);
  let axe = new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    // No preload: it fetches the font stylesheet, which the Content Security Policy blocks and logs as an error.
    // No frames: the only ones are sandboxed document previews, which refuse axe's script (and are not the app's own UI).
    .options({ preload: false, iframes: false });
  if (include) axe = axe.include(include);
  const { violations } = await axe.analyze();
  const bad = violations
    .filter((v) => v.impact === 'serious' || v.impact === 'critical')
    .map((v) => `${v.id} (${v.impact}): ${v.help}\n${v.nodes.map((n) => `  ${n.target.join(' ')}: ${n.failureSummary?.split('\n')[1]?.trim() ?? ''}`).join('\n')}`);
  expect(bad, bad.join('\n\n')).toEqual([]);
}

/** Opens each page as wide as a phone, which is also what a laptop shows at about 350% zoom */
export async function expectNoSidewaysScroll(page, paths) {
  await page.setViewportSize({ width: 375, height: 740 });
  for (const path of paths) {
    await page.goto(path);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth - innerWidth), { message: path }).toBeLessThanOrEqual(0);
  }
}
