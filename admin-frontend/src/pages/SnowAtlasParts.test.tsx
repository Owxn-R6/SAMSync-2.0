import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { ReadPreview } from './SnowAtlasParts';

describe('ReadPreview', () => {
  it('shows the figures, tables and problems the test read', () => {
    const html = renderToStaticMarkup(
      <ReadPreview
        preview={{
          figures: [{ label: 'Active devices', value: '1,258' }],
          tables: [
            { title: 'Extenders', columns: ['Name', 'Status'], rows: [['ext-01', 'Running']] },
            { title: 'Connectors', columns: ['Name'], rows: [] },
          ],
          problems: ['connectors'],
        }}
      />
    );
    expect(html).toContain('Active devices');
    expect(html).toContain('1,258');
    expect(html).toContain('ext-01');
    expect(html).toContain('None found.');
    expect(html).toContain('connectors');
  });

  it('escapes what Snow Atlas sends back', () => {
    const html = renderToStaticMarkup(
      <ReadPreview preview={{ figures: [], tables: [{ title: 'Extenders', columns: ['Name'], rows: [['<img src=x onerror=alert(1)>']] }], problems: [] }} />
    );
    expect(html).not.toContain('<img');
  });
});
