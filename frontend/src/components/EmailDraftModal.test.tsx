import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const templates = [
  {
    id: 'tpl-1',
    name: 'Vulnerability notification',
    category: 'Vulnerability',
    subject: '[Action] {{platform}} update for {{customerName}} ({{date}})',
    body: 'Hi {{contactName}},\nPlease update {{platform}} on {{date}}.',
  },
  {
    id: 'tpl-2',
    name: 'Incident update',
    category: 'Incident',
    subject: '[Incident] {{platform}} for {{customerName}}',
    body: 'Hi {{contactName}}, investigating incident on {{date}}.',
  },
];

const apiJson = vi.fn(async () => templates);
const showToast = vi.fn();
const writeText = vi.fn().mockResolvedValue(undefined);

vi.mock('../api/client', () => ({ apiJson }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Consultant' }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast }) }));

const { EmailDraftModal } = await import('./EmailDraftModal');

const setInput = (el: HTMLInputElement | HTMLTextAreaElement, value: string) => {
  const proto = el instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
  Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};
const setSelect = (el: HTMLSelectElement, value: string) => {
  Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event('change', { bubbles: true }));
};
const btn = (root: Element, text: string) =>
  [...root.querySelectorAll('button')].find((b) => b.textContent?.trim() === text)!;

describe('EmailDraftModal (issue #595)', () => {
  beforeEach(() => {
    vi.stubGlobal('navigator', { clipboard: { writeText } });
    apiJson.mockClear();
    showToast.mockClear();
    writeText.mockClear();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('auto-fills known fields, flags unfilled placeholders, keeps edits local, and copies draft parts', async () => {
    const onClose = vi.fn();
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);

    await act(async () =>
      root.render(
        <EmailDraftModal
          context={{ customerName: 'Contoso', platform: 'Snow Atlas' }}
          onClose={onClose}
        />
      )
    );

    expect(apiJson).toHaveBeenCalledWith('/email-templates', 'Consultant');
    expect(container.textContent).toContain('Sync creates drafts only and never sends email.');

    const subjectInput = container.querySelector('#draft-subject') as HTMLInputElement;
    const bodyInput = container.querySelector('#draft-body') as HTMLTextAreaElement;
    expect(subjectInput.value).toBe('[Action] Snow Atlas update for Contoso ({{date}})');
    expect(bodyInput.value).toBe('Hi {{contactName}},\nPlease update Snow Atlas on {{date}}.');
    expect(container.textContent).toContain('Unfilled placeholders: {{date}}, {{contactName}}');

    // Local edit does not mutate the saved template
    await act(async () => {
      setInput(subjectInput, 'Custom subject');
      setInput(bodyInput, 'Custom body');
    });
    expect(subjectInput.value).toBe('Custom subject');

    // Copy buttons work
    await act(async () => btn(container, 'Copy subject').click());
    expect(writeText).toHaveBeenCalledWith('Custom subject');
    await act(async () => btn(container, 'Copy body').click());
    expect(writeText).toHaveBeenCalledWith('Custom body');
    await act(async () => btn(container, 'Copy all').click());
    expect(writeText).toHaveBeenCalledWith('Subject: Custom subject\n\nCustom body');
    expect(showToast).toHaveBeenCalledTimes(3);

    // Switching category & back restores the original saved template (never mutated)
    await act(async () => setSelect(container.querySelector('#draft-category')!, 'Incident'));
    expect(subjectInput.value).toBe('[Incident] Snow Atlas for Contoso');
    await act(async () => setSelect(container.querySelector('#draft-category')!, ''));
    await act(async () => setSelect(container.querySelector('#draft-template')!, 'tpl-1'));
    expect(subjectInput.value).toBe('[Action] Snow Atlas update for Contoso ({{date}})');

    act(() => root.unmount());
    container.remove();
  });
});
