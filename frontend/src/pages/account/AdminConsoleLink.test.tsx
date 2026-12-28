import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { expect, it, vi } from 'vitest';
import { SnowAtlasCard } from '../../components/SnowAtlasCard';
import { SnowSlmCard } from '../../components/SnowSlmCard';
import { AccountPlaybooksCard } from '../../components/AccountPlaybooksCard';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let role = 'Admin';
vi.mock('../../auth/RoleContext', () => ({ useRole: () => ({ role, can: () => true }) }));
vi.mock('../../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));
vi.mock('../../api/client', () => ({ apiJson: async () => ({ playbooks: [], runs: [] }) }));

const noConnection = { status: 'no-connection' as const, connection: null, reading: null };

it('links Admins, and only Admins, from each empty card to the admin console', async () => {
  vi.stubGlobal('fetch', async () => ({ ok: true, json: async () => ({ adminConsoleUrl: 'https://admin.example' }) }));
  const links = async () => {
    const el = document.createElement('div');
    const root = createRoot(el);
    await act(async () =>
      root.render(
        <>
          <SnowAtlasCard data={noConnection} />
          <SnowSlmCard data={noConnection} />
          <AccountPlaybooksCard accountId="a1" />
        </>
      )
    );
    const found = [...el.querySelectorAll('a')].map((a) => a.getAttribute('href'));
    act(() => root.unmount());
    return found;
  };
  expect(await links()).toEqual(['https://admin.example/connections', 'https://admin.example/connections', 'https://admin.example/lists']);
  role = 'Lead';
  expect(await links()).toEqual([]);
  vi.unstubAllGlobals();
});
