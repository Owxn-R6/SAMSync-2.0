import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { AccountOption } from '../types';
import { ConnectionForm } from './ConnectionForm';
import { NewCustomerForm } from './NewCustomerForm';
import { likelyDuplicates, needsCustomer, PlatformDef, VENDORS } from './vendors';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const def = (type: string) => VENDORS.flatMap((v) => v.platforms).find((p) => p.type === type) as PlatformDef;
const accounts: AccountOption[] = [
  { id: 'a1', name: 'Contoso Health NHS Trust', code: 'SC-1' },
  { id: 'a2', name: 'Northwind Ltd', code: null },
];
const noop = () => undefined;

// Types into a controlled input the way React notices
const type = (input: HTMLInputElement, value: string) => {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value);
  input.dispatchEvent(new Event('input', { bubbles: true }));
};

const mount = (el: React.ReactElement) => {
  const host = document.createElement('div');
  document.body.appendChild(host);
  const root = createRoot(host);
  act(() => root.render(el));
  return { host, unmount: () => act(() => root.unmount()) };
};

afterEach(() => {
  vi.unstubAllGlobals();
  document.body.innerHTML = '';
});

describe('customer dropdown (issue #402)', () => {
  it('offers to create a customer, and asks for one on customer-only connections', () => {
    const atlas = renderToStaticMarkup(
      <ConnectionForm platform={def('SnowAtlas')} editing={null} accounts={accounts} onToast={noop} onPreview={noop} onChanged={async () => undefined} onClose={noop} />
    );
    expect(atlas).toContain('+ Create new customer…');
    expect(atlas).toMatch(/<select id="conn-account" required=""/);
    expect(atlas).toContain('Pick a customer');
    const aternity = renderToStaticMarkup(
      <ConnectionForm platform={def('Aternity')} editing={null} accounts={accounts} onToast={noop} onPreview={noop} onChanged={async () => undefined} onClose={noop} />
    );
    expect(aternity).toContain('Shared, not one customer');
    expect(aternity).toContain('+ Create new customer…');
  });

  it('opens the inline form from the dropdown', () => {
    const { host } = mount(
      <ConnectionForm platform={def('SnowAtlas')} editing={null} accounts={accounts} onToast={noop} onPreview={noop} onChanged={async () => undefined} onClose={noop} />
    );
    const select = host.querySelector<HTMLSelectElement>('#conn-account')!;
    act(() => {
      select.value = 'new';
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
    expect(host.querySelector('#new-customer-name')).not.toBeNull();
    expect(host.querySelector('#new-customer-sn')).not.toBeNull();
  });

  it('knows which platforms need a customer', () => {
    expect(needsCustomer(def('SnowAtlas'), false)).toBe(true);
    expect(needsCustomer(def('Xensam'), false)).toBe(true);
    expect(needsCustomer(def('SnowSLM'), false)).toBe(true);
    expect(needsCustomer(def('SnowSLM'), true)).toBe(false);
    expect(needsCustomer(def('ServiceNow'), false)).toBe(false);
  });
});

describe('likelyDuplicates', () => {
  it('finds the same customer however it is written', () => {
    expect(likelyDuplicates('northwind limited', accounts).map((a) => a.id)).toEqual(['a2']);
    expect(likelyDuplicates('Northwnd', accounts).map((a) => a.id)).toEqual(['a2']);
    expect(likelyDuplicates('Contoso', accounts).map((a) => a.id)).toEqual(['a1']);
  });

  it('leaves different customers alone', () => {
    expect(likelyDuplicates('Fabrikam', accounts)).toEqual([]);
    expect(likelyDuplicates('No', accounts)).toEqual([]);
  });
});

describe('NewCustomerForm', () => {
  it('warns about a likely duplicate and picks it instead', () => {
    const onPicked = vi.fn();
    const { host } = mount(<NewCustomerForm accounts={accounts} onPicked={onPicked} onCancel={noop} />);
    act(() => type(host.querySelector<HTMLInputElement>('#new-customer-name')!, 'Northwind'));
    expect(host.textContent).toContain('already exists');
    act(() => [...host.querySelectorAll('button')].find((b) => b.textContent === 'Use Northwind Ltd')!.click());
    expect(onPicked).toHaveBeenCalledWith(accounts[1], false);
  });

  it('creates the customer and hands it back', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify({ id: 'n1', name: 'Fabrikam', code: null }), { status: 201 }));
    vi.stubGlobal('fetch', fetchMock);
    const onPicked = vi.fn();
    const { host } = mount(<NewCustomerForm accounts={accounts} onPicked={onPicked} onCancel={noop} />);
    act(() => type(host.querySelector<HTMLInputElement>('#new-customer-name')!, ' Fabrikam '));
    act(() => type(host.querySelector<HTMLInputElement>('#new-customer-sn')!, 'sn-1'));
    expect(host.textContent).not.toContain('already exists');
    await act(async () => [...host.querySelectorAll('button')].find((b) => b.textContent === 'Create customer')!.click());
    expect(fetchMock).toHaveBeenCalledWith('/api/connections/customers', expect.objectContaining({ method: 'POST', body: JSON.stringify({ name: 'Fabrikam', serviceNowAccountId: 'sn-1' }) }));
    expect(onPicked).toHaveBeenCalledWith({ id: 'n1', name: 'Fabrikam', code: null }, true);
  });

  it('offers the customer the server says it clashes with', async () => {
    vi.stubGlobal('fetch', async () =>
      new Response(JSON.stringify({ error: '"Tailspin" already has that ServiceNow account ID.', account: { id: 't1', name: 'Tailspin', code: null } }), { status: 409 })
    );
    const { host } = mount(<NewCustomerForm accounts={accounts} onPicked={noop} onCancel={noop} />);
    act(() => type(host.querySelector<HTMLInputElement>('#new-customer-name')!, 'Fabrikam'));
    await act(async () => [...host.querySelectorAll('button')].find((b) => b.textContent === 'Create customer')!.click());
    expect(host.textContent).toContain('already has that ServiceNow account ID');
    expect(host.textContent).toContain('Use Tailspin');
  });
});

describe('default data sets (issue #420)', () => {
  const submit = async (host: HTMLElement) => {
    act(() => type(host.querySelector<HTMLInputElement>('#conn-name')!, 'Aternity one'));
    act(() => type(host.querySelector<HTMLInputElement>('#conn-url')!, 'https://api.example.test'));
    await act(async () => host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
  };
  const sent = (fetchMock: ReturnType<typeof vi.fn>) =>
    JSON.parse((fetchMock.mock.calls.find((c) => c[0] === '/api/connections')![1] as RequestInit).body as string) as { createDefaultDatasets: boolean };

  it('is on by default, says what was made and skipped, and can be switched off', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify({ id: 'c1', defaultDatasets: { created: ['device_health'], skipped: [] } }), { status: 201 }));
    vi.stubGlobal('fetch', fetchMock);
    const onToast = vi.fn();
    const { host } = mount(
      <ConnectionForm platform={def('Aternity')} editing={null} accounts={accounts} onToast={onToast} onPreview={noop} onChanged={async () => undefined} onClose={noop} />
    );
    const box = [...host.querySelectorAll('label')].find((l) => l.textContent === 'Create the default data sets')!.querySelector('input')!;
    expect(box.checked).toBe(true);
    await submit(host);
    expect(sent(fetchMock).createDefaultDatasets).toBe(true);
    expect(onToast).toHaveBeenCalledWith('Added "Aternity one", with data sets: device_health');

    fetchMock.mockClear();
    act(() => box.click());
    await submit(host);
    expect(sent(fetchMock).createDefaultDatasets).toBe(false);
  });

  it('is not offered when editing or for sign-in-only platforms', () => {
    const editing = { id: 'c1', platformType: 'Aternity', displayName: 'x', baseUrl: 'https://a.test', authMode: 'BasicApiKey' } as never;
    const edit = renderToStaticMarkup(
      <ConnectionForm platform={def('Aternity')} editing={editing} accounts={accounts} onToast={noop} onPreview={noop} onChanged={async () => undefined} onClose={noop} />
    );
    expect(edit).not.toContain('Create the default data sets');
    const signInOnly = VENDORS.flatMap((v) => v.platforms).find((p) => p.signInOnly)!;
    const html = renderToStaticMarkup(
      <ConnectionForm platform={signInOnly} editing={null} accounts={accounts} onToast={noop} onPreview={noop} onChanged={async () => undefined} onClose={noop} />
    );
    expect(html).not.toContain('Create the default data sets');
  });
});
