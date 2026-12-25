import { act, useState } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { chooseOption, chosenValue } from '../../components/chooseOption';
import type { Account, AccountRenewal, ServiceOption } from '../../types';
import { newRenewal } from './renewalEditing';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let services: ServiceOption[] = [];
vi.mock('../../api/client', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../../api/client')>()),
  fetchWithFallback: vi.fn(async () => ({ data: services, fromFallback: false })),
}));
vi.mock('../../auth/RoleContext', () => ({ useRole: () => ({ role: 'Lead', can: () => true }) }));
vi.mock('../../context/SamSyncDataContext', () => ({ useSamSyncData: () => ({ renewals: [], users: [] }) }));

const { RenewalDrawer } = await import('./RenewalDrawer');
const account = { id: 'a1', name: 'Contoso' } as Account;

let container: HTMLDivElement;
let root: Root;
const changed = vi.fn<(renewal: AccountRenewal) => void>();

function Drawer({ start }: { start: AccountRenewal }) {
  const [renewal, setRenewal] = useState(start);
  return <RenewalDrawer renewal={renewal} onChange={(r) => { changed(r); setRenewal(r); }} products={[]} onSubmit={(e) => e.preventDefault()} onClose={() => {}} />;
}
const show = (more: Partial<AccountRenewal> = {}) =>
  act(async () => root.render(<Drawer start={{ ...newRenewal(account, account), ...more }} />));

beforeEach(() => {
  services = [{ id: 's1', name: 'Service one' } as ServiceOption];
  container = document.createElement('div');
  document.body.appendChild(container);
  root = createRoot(container);
});

afterEach(() => {
  act(() => root.unmount());
  container.remove();
});

it('records what they bought, when we told them and what they answered', async () => {
  await show();
  act(() => chooseOption(container.querySelector('#renewal-service')!, 's1'));
  act(() => chooseOption(container.querySelector('#renewal-answer')!, 'Staying'));
  const told = container.querySelector<HTMLInputElement>('#renewal-told')!;
  act(() => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(told, '2027-01-14');
    told.dispatchEvent(new Event('input', { bubbles: true }));
  });
  expect(changed.mock.lastCall![0]).toMatchObject({ serviceId: 's1', answer: 'Staying', toldOn: '2027-01-14' });
});

it('keeps a service that has since been taken off the list', async () => {
  await show({ serviceId: 'gone' });
  expect(chosenValue(container.querySelector('#renewal-service')!)).toBe('gone');
});
