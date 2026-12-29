import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { expect, it, vi } from 'vitest';
import type { Account, AccountRenewal, ConsultancyProject, SupportCase } from '../types';
import { CustomerSummaryStrip } from './CustomerSummaryStrip';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

it('shows the facts, each opening its tab, and hides the value from roles without finance', () => {
  const el = document.createElement('div');
  const root = createRoot(el);
  const onOpen = vi.fn();
  const show = (showValue: boolean) =>
    act(() =>
      root.render(
        <MemoryRouter>
          <CustomerSummaryStrip
            account={{ samSupportOwner: 'Kim Example' } as Account}
            renewals={[{ endDate: '2099-02-01', renewalValue: 1200 }, { endDate: '2020-01-01', expired: true }] as AccountRenewal[]}
            cases={[{ isActive: true }, { isActive: true, isVendorCase: true }, { isActive: false }] as SupportCase[]}
            projects={[{ status: 'New' }, { status: 'Completed' }] as ConsultancyProject[]}
            health={undefined}
            showValue={showValue}
            onOpen={onOpen}
          />
        </MemoryRouter>
      )
    );
  show(true);
  const links = [...el.querySelectorAll('a')];
  expect(links.map((a) => [a.textContent, a.getAttribute('href')])).toEqual([
    ['Contract end2099-02-01', '/?tab=renewals'],
    ['Renewal value\u00a31,200', '/?tab=renewals'],
    ['Open cases1', '/?tab=cases'],
    ['Active projects1', '/?tab=consultancy'],
    ['SAM SupportKim Example', '/?tab=intelligence'],
  ]);
  act(() => links[2].click());
  expect(onOpen).toHaveBeenCalledWith('cases');
  show(false);
  expect(el.textContent).not.toContain('Renewal value');
  act(() => root.unmount());
});
