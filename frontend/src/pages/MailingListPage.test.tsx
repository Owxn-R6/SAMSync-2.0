import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { chooseOption, optionValues } from '../components/chooseOption';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const allRecipients = [
  { contactId: 'c1', name: 'Alex Example', email: 'alex@example.test', accountName: 'Contoso', platform: 'Snow Atlas' },
  { contactId: 'c3', name: 'Brianna Beta', email: 'brianna@example.test', accountName: 'Fabrikam', platform: 'FlexeraOne' },
];

const filtersResponse = {
  platforms: ['FlexeraOne', 'Snow Atlas'],
  agentVersions: ['6.14', '7.3'],
  platformLocations: ['UK South', 'US East'],
  customerTypes: ['Intelligence', 'Platform'],
};

const apiJson = vi.fn(async (path: string, _role?: string, init?: { body?: { platform?: string | null; managedServiceOnly?: boolean } }) => {
  if (path === '/mailing-list/filters') return filtersResponse;
  if (path.endsWith('/preview')) {
    const filtered = init?.body?.platform === 'Snow Atlas' || init?.body?.managedServiceOnly ? [allRecipients[0]] : allRecipients;
    return {
      recipients: filtered,
      excluded: [{ contactId: 'c2', name: 'Sam Sample', accountName: 'Contoso', reason: 'Unsubscribed' }],
      maxRecipients: 1000,
    };
  }
  return { count: 1, bcc: 'alex@example.test', unsubscribeUrl: 'https://sync.example.test/unsubscribe#t=l.x.y' };
});
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin', can: () => true }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: vi.fn() }) }));
vi.mock('../api/client', () => ({ apiJson }));

const { MailingListPage } = await import('./MailingListPage');

// Issue #138 & #597
describe('MailingListPage', () => {
  beforeEach(() => {
    apiJson.mockClear();
  });

  it('previews who is in and who is left out and why, then gives a BCC list and the unsubscribe link', async () => {
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);
    await act(async () =>
      root.render(
        <MemoryRouter>
          <MailingListPage />
        </MemoryRouter>
      )
    );
    await act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    expect(container.textContent).toContain('2 people to email');
    expect(container.textContent).toContain('Unsubscribed');
    // A left-out contact's address is never shown
    expect(container.textContent).not.toContain('sam@');

    await act(async () => [...container.querySelectorAll('button')].find((b) => b.textContent === 'Get the BCC list')!.click());
    expect(apiJson).toHaveBeenLastCalledWith('/mailing-list/export', 'Admin', {
      method: 'POST',
      body: {
        search: '',
        leadOnly: false,
        platform: null,
        agentVersion: null,
        platformLocation: null,
        customerType: null,
        managedServiceOnly: false,
      },
    });
    expect(container.querySelector<HTMLTextAreaElement>('#mailing-bcc')!.value).toBe('alex@example.test');
    expect(container.querySelector<HTMLInputElement>('#mailing-unsubscribe')!.value).toContain('/unsubscribe#t=');
    expect(container.textContent).toContain('BCC');

    // Changing the search puts the old list away, so the BCC list always matches what was shown
    const searchBox = container.querySelector<HTMLInputElement>('#mailing-search')!;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(searchBox, 'Fabrikam');
      searchBox.dispatchEvent(new Event('input', { bubbles: true }));
    });
    expect(container.querySelector('#mailing-bcc')).toBeNull();
    expect(container.textContent).not.toContain('people to email');
    act(() => root.unmount());
    container.remove();
  });

  it('ignores a preview or export that arrives after a filter changed', async () => {
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);
    await act(async () => root.render(<MemoryRouter><MailingListPage /></MemoryRouter>));
    const submit = () => act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    const changeFilter = () => act(async () => container.querySelector<HTMLInputElement>('#mailing-lead-only')!.click());
    const press = (text: string) => act(async () => [...container.querySelectorAll('button')].find((b) => b.textContent === text)!.click());
    const normal = apiJson.getMockImplementation()!;
    let arrive!: () => Promise<void>;
    const holdNext = () => apiJson.mockImplementationOnce((...args) => new Promise((resolve) => {
      arrive = () => act(async () => resolve(await normal(...args)));
    }));

    holdNext();
    await submit();
    await changeFilter();
    await arrive();
    expect(container.textContent).not.toContain('people to email');

    await submit();
    holdNext();
    await press('Get the BCC list');
    await changeFilter();
    await arrive();
    expect(container.querySelector('#mailing-bcc')).toBeNull();
    act(() => root.unmount());
    container.remove();
  });

  it('renders returned filter options, combines active filters on preview and export, updates count, and clears', async () => {
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);
    await act(async () =>
      root.render(
        <MemoryRouter>
          <MailingListPage />
        </MemoryRouter>
      )
    );

    const platformBox = container.querySelector('#mailing-platform')!;
    const agentBox = container.querySelector('#mailing-agent-version')!;
    const locationBox = container.querySelector('#mailing-location')!;
    const customerTypeBox = container.querySelector('#mailing-customer-type')!;

    expect(optionValues(platformBox)).toEqual(['', 'FlexeraOne', 'Snow Atlas']);
    expect(optionValues(agentBox)).toEqual(['', '6.14', '7.3']);
    expect(optionValues(locationBox)).toEqual(['', 'UK South', 'US East']);
    expect(optionValues(customerTypeBox)).toEqual(['', 'Intelligence', 'Platform']);

    await act(async () => {
      chooseOption(platformBox, 'Snow Atlas');
      chooseOption(agentBox, '7.3');
      chooseOption(locationBox, 'UK South');
      chooseOption(customerTypeBox, 'Platform');
      container.querySelector<HTMLInputElement>('#mailing-managed-only')!.click();
    });

    await act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    expect(container.textContent).toContain('1 person to email');
    expect(container.textContent).toContain('Snow Atlas');

    const expectedBody = {
      search: '',
      leadOnly: false,
      platform: 'Snow Atlas',
      agentVersion: '7.3',
      platformLocation: 'UK South',
      customerType: 'Platform',
      managedServiceOnly: true,
    };
    expect(apiJson).toHaveBeenCalledWith('/mailing-list/preview', 'Admin', { method: 'POST', body: expectedBody });

    await act(async () => [...container.querySelectorAll('button')].find((b) => b.textContent === 'Get the BCC list')!.click());
    expect(apiJson).toHaveBeenLastCalledWith('/mailing-list/export', 'Admin', { method: 'POST', body: expectedBody });

    await act(async () => [...container.querySelectorAll('button')].find((b) => b.textContent === 'Clear filters')!.click());
    expect(container.textContent).toContain('2 people to email');
    expect(apiJson).toHaveBeenLastCalledWith('/mailing-list/preview', 'Admin', {
      method: 'POST',
      body: {
        search: '',
        leadOnly: false,
        platform: null,
        agentVersion: null,
        platformLocation: null,
        customerType: null,
        managedServiceOnly: false,
      },
    });
    // /mailing-list/filters was fetched only once
    expect(apiJson.mock.calls.filter(([p]) => p === '/mailing-list/filters')).toHaveLength(1);

    act(() => root.unmount());
    container.remove();
  });
});
