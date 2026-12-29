// @vitest-environment jsdom
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { expect, it, vi } from 'vitest';
import { adminApi } from '../api/adminApi';
import { DataModeCard } from './DataModeCard';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../api/adminApi', () => ({ adminApi: { get: vi.fn() } }));

it('a key setting has help that opens and closes', async () => {
  vi.mocked(adminApi.get).mockResolvedValue({ mode: 'live', available: true, demoConfigured: true } as never);
  const host = document.body.appendChild(document.createElement('div'));
  const root = createRoot(host);
  await act(async () => root.render(<DataModeCard />));
  const button = host.querySelector<HTMLButtonElement>('button[aria-label="What is data mode?"]')!;
  const tip = document.getElementById(button.getAttribute('aria-describedby')!)!;
  await act(async () => button.click());
  expect(tip.hidden).toBe(false);
  await act(async () => void button.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })));
  expect(tip.hidden).toBe(true);
  await act(async () => root.unmount());
});
