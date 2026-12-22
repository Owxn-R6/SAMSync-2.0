import { describe, expect, it } from 'vitest';
import { diffDocuments, diffLines, fieldValue } from './documentDiff';

const page = (header: string, body: string) => `<!DOCTYPE html><html><head><style>.a{}</style></head><body>
<table><thead><tr><td><div>${header}</div></td></tr></thead><tbody><tr><td><main>${body}</main></td></tr></tbody></table></body></html>`;
const section = (key: string, inner: string) => `<section class="doc-section" data-section-key="${key}">${inner}</section>`;

describe('diffLines', () => {
  it('keeps common lines out and reports removed and added ones', () => {
    expect(diffLines(['a', 'b', 'c', 'd'], ['a', 'c', 'x', 'd'])).toEqual([
      { type: 'removed', text: 'b' },
      { type: 'added', text: 'x' },
    ]);
    expect(diffLines(['a'], ['a'])).toEqual([]);
  });
});

describe('diffDocuments', () => {
  it('compares section by section, one line per block or table row, ignoring page headers', () => {
    const before = page(
      '1 Jan',
      section('intro', '<h1>1 Intro</h1><p>Same</p>') +
        section('servers', '<h1>2 Servers</h1><table><tr><td>SQL01</td><td><b>Green</b></td></tr></table>') +
        section('old', '<p>Gone</p>'),
    );
    const after = page(
      '2 Feb',
      section('intro', '<h1>1 Intro</h1>\n  <p>Same</p>') +
        section('servers', '<h1>2 Servers</h1><table><tr><td>SQL01</td><td><b>Red</b></td></tr></table>') +
        section('new', '<p>Added &lt;script&gt;</p>'),
    );
    expect(diffDocuments(before, after)).toEqual([
      {
        title: '2 Servers',
        status: 'changed',
        lines: [
          { type: 'removed', text: 'SQL01 | Green' },
          { type: 'added', text: 'SQL01 | Red' },
        ],
      },
      { title: 'new', status: 'added', lines: [{ type: 'added', text: 'Added <script>' }] },
      { title: 'old', status: 'removed', lines: [{ type: 'removed', text: 'Gone' }] },
    ]);
  });
});

describe('fieldValue', () => {
  it('shows JSON values as plain text', () => {
    expect([fieldValue('"Acme"'), fieldValue('3'), fieldValue('""'), fieldValue(null)]).toEqual(['Acme', '3', '(empty)', '(not set)']);
  });
});
