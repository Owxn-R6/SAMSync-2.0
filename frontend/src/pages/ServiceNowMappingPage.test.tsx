import { act } from 'react';
import { createRoot, Root } from 'react-dom/client';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { chooseOption } from '../components/chooseOption';
import { forgetListState } from '../hooks/useListState';
import { ServiceNowMappingPage } from './ServiceNowMappingPage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const showToast = vi.hoisted(() => vi.fn());
const updateMapping = vi.hoisted(() => vi.fn());
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ can: () => true }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast }) }));
vi.mock('../context/SamSyncDataContext', () => ({
  useSamSyncData: () => ({
    accounts: [{ id: 'a1', name: 'Contoso' }],
    mappings: [
      { id: 'm1', serviceNowAccountName: 'Waiting Ltd', serviceNowId: 'ACCT1', status: 'Pending', lastSeen: '2026-12-20' },
      { id: 'm2', serviceNowAccountName: 'Done Ltd', serviceNowId: 'ACCT2', status: 'Mapped', mappedAccountId: 'a1', mappedAccountName: 'Contoso', lastSeen: '2026-12-20' },
    ],
    updateMapping,
  }),
}));

let host: HTMLDivElement;
let root: Root;
beforeEach(async () => {
  forgetListState();
  vi.clearAllMocks();
  host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
  await act(async () => root.render(<ServiceNowMappingPage />));
});
afterEach(async () => {
  await act(async () => root.unmount());
  host.remove();
});

const names = () => [...host.querySelectorAll('tbody code')].map((c) => c.textContent);

it('hides mapped accounts until Show mapped is ticked', async () => {
  expect(names()).toEqual(['ACCT1']);
  await act(async () => host.querySelector<HTMLInputElement>('#show-mapped')!.click());
  expect(names()).toEqual(['ACCT1', 'ACCT2']);
});

it('says when a mapping is saved, and shows the error when it is not', async () => {
  const box = () => host.querySelector('tbody .combobox')!;
  updateMapping.mockResolvedValueOnce(undefined);
  await act(async () => chooseOption(box(), 'a1'));
  expect(showToast).toHaveBeenLastCalledWith('Waiting Ltd mapped.', 'success');
  updateMapping.mockRejectedValueOnce(new Error('No access'));
  await act(async () => chooseOption(box(), 'a1'));
  expect(showToast).toHaveBeenLastCalledWith('No access', 'error');
});
