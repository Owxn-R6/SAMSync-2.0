import React, { act, useState } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, expect, it } from 'vitest';
import { draftKeeper } from './draftKeeper';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const Form: React.FC<{ saved?: string }> = ({ saved = 'old title' }) => {
  const [title, setTitle] = useState(saved);
  const [pw, setPw] = useState('');
  return (
    <form aria-label="Case">
      <label>
        Notes
        <textarea value={title} onChange={(e) => setTitle(e.target.value)} />
      </label>
      <input type="password" aria-label="Password" value={pw} onChange={(e) => setPw(e.target.value)} />
      <input type="text" aria-label="API key" defaultValue="" />
      <input type="file" aria-label="Attachment" />
      <output>{title}</output>
    </form>
  );
};

let host: HTMLElement;
let root: Root;
const mount = async (saved?: string) => {
  host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
  await act(async () => root.render(<Form saved={saved} />));
};
const unmount = () => {
  act(() => root.unmount());
  host.remove();
};
const type = (selector: string, value: string) => {
  const el = host.querySelector<HTMLInputElement>(selector)!;
  act(() => {
    el.focus();
    Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), 'value')!.set!.call(el, value);
    el.dispatchEvent(new Event('input', { bubbles: true }));
  });
};
const expire = async () => {
  await mount();
  type('textarea', 'half written');
  type('[type=password]', 'hunter2');
  type('[aria-label="API key"]', 'sk-123');
  act(() => draftKeeper.keep());
  unmount();
};

beforeEach(() => draftKeeper.signedIn('a@softcat.com'));
afterEach(() => {
  unmount();
  draftKeeper.clear();
});

it('keeps unsaved text, never secrets, and puts it back once', async () => {
  await expire();
  const stored = window.sessionStorage.getItem('samsync_kept_text_v1')!;
  expect(stored).toContain('half written');
  expect(stored).not.toMatch(/hunter2|sk-123/);

  await mount();
  await act(async () => draftKeeper.signedIn('a@softcat.com'));
  expect(host.querySelector('output')!.textContent).toBe('half written'); // React's own state has it
  expect(window.sessionStorage.getItem('samsync_kept_text_v1')).toBeNull();
});

it('does not overwrite a value saved since', async () => {
  await expire();
  await mount('newer title');
  await act(async () => draftKeeper.signedIn('a@softcat.com'));
  expect(host.querySelector('textarea')!.value).toBe('newer title');
  expect(draftKeeper.count()).toBe(1);
});

it('throws the text away for another user, and on sign-out or discard', async () => {
  await expire();
  await mount();
  await act(async () => draftKeeper.signedIn('b@softcat.com'));
  expect(host.querySelector('textarea')!.value).toBe('old title');
  expect(draftKeeper.count()).toBe(0);
  unmount();

  draftKeeper.signedIn('a@softcat.com');
  await expire();
  draftKeeper.clear();
  await mount();
  expect(window.sessionStorage.getItem('samsync_kept_text_v1')).toBeNull();
});
