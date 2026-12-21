import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { SupportCase } from '../types';
import { VendorRef } from './VendorRef';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('VendorRef', () => {
  it('keeps the text as written and links each reference to its own vendor case', () => {
    const snCase = { id: 'sn', isVendorCase: false, customerReference: '05137938/ New one- 05140127' } as SupportCase;
    const flexera = { id: 'flex', caseNumber: '05137938', isVendorCase: true } as SupportCase;
    const flexera2 = { id: 'flex2', caseNumber: '05140127', isVendorCase: true } as SupportCase;
    const container = document.createElement('div');
    const root = createRoot(container);
    act(() =>
      root.render(
        <MemoryRouter>
          <VendorRef supportCase={snCase} cases={[snCase, flexera, flexera2]} />
        </MemoryRouter>
      )
    );

    expect(container.textContent).toBe('05137938/ New one- 05140127');
    const links = [...container.querySelectorAll('a')];
    expect(links.map((a) => [a.textContent, a.getAttribute('href')])).toEqual([
      ['05137938', '/cases/flex'],
      ['05140127', '/cases/flex2'],
    ]);
    act(() => root.unmount());
  });
});
