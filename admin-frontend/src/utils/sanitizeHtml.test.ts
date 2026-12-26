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
    expect(sanitizeHtml('<img src="data:image/png;base64,AA==" onerror="alert(1)" ONLOAD="x()">')).toBe(
      '<img src="data:image/png;base64,AA==">',
    );
  });

  it('removes javascript: and data:text/html links', () => {
    expect(sanitizeHtml('<a href=" JavaScript:alert(1)">a</a><a href="data:text/html,<b>x</b>">b</a>')).toBe(
      '<a>a</a><a>b</a>',
    );
  });

  it('removes script links however the scheme is written', () => {
    expect(
      sanitizeHtml(
        '<a href="java\tscript:void(0)">a</a><a href="java&#10;script:void(0)">b</a><a href="&#1;javascript:void(0)">c</a><a href="vbscript:x">d</a>',
      ),
    ).toBe('<a>a</a><a>b</a><a>c</a><a>d</a>');
  });

  it('removes <style> elements with their rules', () => {
    expect(sanitizeHtml('<style>body{display:none}</style><p>ok</p>')).toBe('<p>ok</p>');
  });

  it('only keeps images embedded in the page, never ones loaded from a server', () => {
    expect(
      sanitizeHtml(
        '<img src="https://example.com/a.png" alt="a"><img src="http://example.com/b.gif"><img src="//example.com/c.png"><img src="/d.png"><img src="data:image/svg+xml,<svg/>">',
      ),
    ).toBe('<img alt="a"><img><img><img><img>');
  });

  it('drops a style attribute that could load something from elsewhere', () => {
    expect(
      sanitizeHtml(
        '<div style="background:url(https://example.com/t.png)">a</div><div style="background-image:image-set(\'x.png\' 1x)">b</div>' +
          '<div style="background:u\\72l(https://example.com/t.png)">c</div><p style="color: red;">d</p>',
      ),
    ).toBe('<div>a</div><div>b</div><div>c</div><p style="color: red;">d</p>');
  });

  it('removes forms and their controls but keeps the text', () => {
    expect(
      sanitizeHtml(
        '<form action="https://example.com"><p>Text</p><input type="password"><button formaction="https://example.com">Go</button></form>',
      ),
    ).toBe('<p>Text</p>Go');
  });

  it('removes SVG and MathML', () => {
    expect(
      sanitizeHtml('<p>ok</p><svg><a><animate attributeName="href" values="x"></animate>t</a></svg><math><mi>x</mi></math>'),
    ).toBe('<p>ok</p>');
  });

  it('keeps everyday formatting, relative and mail links, and inline images', () => {
    const html =
      '<div style="padding: 10px;" data-x="1" aria-label="n"><h3>T</h3><ul><li><em>a</em></li></ul>' +
      '<table><tbody><tr><td colspan="2">c</td></tr></tbody></table>' +
      '<a href="/accounts" target="_blank" rel="noopener">r</a><a href="#top">h</a><a href="mailto:a@example.com">m</a>' +
      '<img src="data:image/png;base64,iVBORw0KGgo=" alt="i" width="10"></div>';
    expect(sanitizeHtml(html)).toBe(html);
  });
});
