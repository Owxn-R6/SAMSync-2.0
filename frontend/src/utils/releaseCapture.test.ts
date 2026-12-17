import { describe, expect, it } from 'vitest';
import { buildBookmarklet, CAPTURE_TYPE, FLEXERA_DOCS_ORIGIN, readCaptureMessage } from './releaseCapture';

const opener = {};
const page = { type: CAPTURE_TYPE, url: 'https://docs.flexera.com/release-notes/on-premises/a/b/', html: '<main>x</main>' };

describe('readCaptureMessage', () => {
  it('accepts a page sent from docs.flexera.com by the window that opened this one', () => {
    expect(readCaptureMessage({ origin: FLEXERA_DOCS_ORIGIN, source: opener as Window, data: page }, opener)).toEqual({
      url: page.url,
      html: page.html,
    });
  });

  it.each([
    ['another origin', { origin: 'https://evil.example', source: opener, data: page }],
    ['another window', { origin: FLEXERA_DOCS_ORIGIN, source: {}, data: page }],
    ['another message type', { origin: FLEXERA_DOCS_ORIGIN, source: opener, data: { ...page, type: 'x' } }],
    ['a page from another site', { origin: FLEXERA_DOCS_ORIGIN, source: opener, data: { ...page, url: 'https://evil.example/a/' } }],
    ['no html', { origin: FLEXERA_DOCS_ORIGIN, source: opener, data: { ...page, html: '' } }],
    ['a string', { origin: FLEXERA_DOCS_ORIGIN, source: opener, data: 'hello' }],
  ])('ignores %s', (_, event) => {
    expect(readCaptureMessage(event as Pick<MessageEvent, 'origin' | 'source' | 'data'>, opener)).toBeNull();
  });

  it('ignores everything when nothing opened this window', () => {
    expect(readCaptureMessage({ origin: FLEXERA_DOCS_ORIGIN, source: null, data: page }, null)).toBeNull();
  });
});

describe('buildBookmarklet', () => {
  it('only talks to this SAMSync site and only runs on docs.flexera.com', () => {
    const code = buildBookmarklet('https://samsync.example.com/some/page?x=1');
    expect(code.startsWith('javascript:')).toBe(true);
    expect(code).toContain('var o="https://samsync.example.com";');
    expect(code).toContain('location.hostname!=="docs.flexera.com"');
    expect(code).toContain('e.origin!==o||e.source!==w');
    expect(code).toContain('w.postMessage(');
    expect(code).not.toContain("'*'");
    // It must parse as JavaScript
    expect(() => new Function(code.slice('javascript:'.length))).not.toThrow();
  });
});
