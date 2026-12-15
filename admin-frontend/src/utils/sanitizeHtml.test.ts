import { describe, expect, it } from 'vitest';
import { sanitizeHtml } from './sanitizeHtml';

describe('sanitizeHtml', () => {
  it('returns an empty string for blank input', () => {
    expect(sanitizeHtml('   ')).toBe('');
  });

  it('keeps ordinary markup', () => {
    expect(sanitizeHtml('<p class="x"><strong>Hi</strong> <a href="https://example.com">link</a></p>')).toBe(
      '<p class="x"><strong>Hi</strong> <a href="https://example.com">link</a></p>',
    );
  });

  it.each(['script', 'iframe', 'object', 'embed'])('removes <%s> elements', (tag) => {
    expect(sanitizeHtml(`<p>ok</p><${tag}></${tag}>`)).toBe('<p>ok</p>');
  });

  it('removes inline event handlers', () => {
    expect(sanitizeHtml('<img src="a.png" onerror="alert(1)" ONLOAD="x()">')).toBe('<img src="a.png">');
  });

  it('removes javascript: and data:text/html links', () => {
    expect(sanitizeHtml('<a href=" JavaScript:alert(1)">a</a><a href="data:text/html,<b>x</b>">b</a>')).toBe(
      '<a>a</a><a>b</a>',
    );
  });
});
