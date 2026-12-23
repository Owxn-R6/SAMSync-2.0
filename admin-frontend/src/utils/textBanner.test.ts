import { describe, expect, it } from 'vitest';
import { buildTextBanner, readTextBanner } from './textBanner';
import { sanitizeHtml } from './sanitizeHtml';

describe('text banner', () => {
  it('round-trips text and colour through sanitizing', () => {
    const html = sanitizeHtml(buildTextBanner('  Maintenance <tonight> & tomorrow ', 'warning'));
    expect(html).not.toContain('<tonight>');
    expect(readTextBanner(html)).toEqual({ text: 'Maintenance <tonight> & tomorrow', colour: 'warning' });
  });

  it('is empty for empty text', () => {
    expect(buildTextBanner('   ', 'info')).toBe('');
    expect(readTextBanner('')).toEqual({ text: '', colour: 'info' });
  });

  it('treats hand-written HTML as not a simple banner', () => {
    expect(readTextBanner('<div>Hi</div>')).toBeNull();
    expect(readTextBanner('<div data-banner="info"><b>Hi</b></div>')).toBeNull();
    expect(readTextBanner('<div data-banner="purple">Hi</div>')).toBeNull();
    expect(readTextBanner('<div data-banner="info">Hi</div><p>more</p>')).toBeNull();
  });
});
