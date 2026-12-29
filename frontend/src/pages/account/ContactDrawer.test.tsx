import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';
import type { AccountContact } from '../../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const saved = {
  id: 'c1', accountId: 'a1', fullName: 'Chris Champion', email: '', applicationUsername: '', applicationRole: '', accountPermission: 'User',
  inviteDate: '', lastActivityDate: '', flagOnHealthcheck: false, isLeadContact: false, stakeholderRole: 'Champion', lastSpokeTo: '2026-12-01',
} satisfies AccountContact;
// The opt-out and personal data panels have their own tests (MailingOptOut, PersonalData) and need the role context
vi.mock('./MailingOptOut', () => ({ MailingOptOut: () => null }));
vi.mock('./PersonalData', () => ({ ContactPersonalData: () => null }));
vi.mock('../../context/SamSyncDataContext', () => ({ useSamSyncData: () => ({ contacts: [saved] }) }));

const { ContactDrawer } = await import('./ContactDrawer');

// Issue #180: a saved contact shows when we last spoke to them and can be removed by people who can edit accounts
describe('ContactDrawer', () => {
  const render = (contact: AccountContact, canWrite: boolean, onRemove = vi.fn()) => {
    const container = document.createElement('div');
    const root = createRoot(container);
    act(() => root.render(<ContactDrawer contact={contact} onChange={() => undefined} canWrite={canWrite} onSubmit={() => undefined} onRemove={onRemove} onClose={() => undefined} />));
    const remove = [...container.querySelectorAll('button')].find((b) => b.textContent?.includes('Remove from customer'));
    return { container, root, remove, onRemove };
  };

  it('shows last spoke to and removes a saved contact', () => {
    const { container, root, remove, onRemove } = render(saved, true);
    expect(container.textContent).toContain('Last spoke to: 1 Dec 2026');
    act(() => remove!.click());
    expect(onRemove).toHaveBeenCalledOnce();
    act(() => root.unmount());
  });

  it('offers no removal on a new contact or without write access', () => {
    for (const [contact, canWrite] of [[{ ...saved, id: 'new' }, true], [saved, false]] as const) {
      const { root, remove } = render(contact, canWrite);
      expect(remove).toBeUndefined();
      act(() => root.unmount());
    }
  });
});
