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
  const render = (supportCase: SupportCase, cases: SupportCase[]) => {
    const container = document.createElement('div');
    const root = createRoot(container);
    act(() =>
      root.render(
        <MemoryRouter>
          <VendorRef supportCase={supportCase} cases={cases} />
        </MemoryRouter>
      )
    );
    const links = [...container.querySelectorAll('a')].map((a) => [a.textContent, a.getAttribute('href')]);
    const text = container.textContent;
    act(() => root.unmount());
    return { links, text };
  };

  it('shows a vendor case\'s customer cases (#484)', () => {
    const flexera = { id: 'flex', caseNumber: '05137938', isVendorCase: true, linkedCaseIds: ['sn2'] } as SupportCase;
    const sn = { id: 'sn', caseNumber: 'CS0012345', isVendorCase: false, customerReference: '05137938' } as SupportCase;
    const sn2 = { id: 'sn2', caseNumber: 'CS0012346', isVendorCase: false, linkedCaseIds: ['flex'] } as SupportCase;
    expect(render(flexera, [flexera, sn, sn2]).links).toEqual([
      ['CS0012345', '/cases/sn'],
      ['CS0012346', '/cases/sn2'],
    ]);
    // A customer case linked by hand, with no reference, shows its vendor case rather than "Not raised"
    expect(render(sn2, [flexera, sn, sn2])).toEqual({ links: [['05137938', '/cases/flex']], text: '05137938' });
  });
});
