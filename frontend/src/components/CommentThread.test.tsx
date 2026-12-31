import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { CommentThread } from './CommentThread';

let role = 'Lead';
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role, currentUserName: 'Me' }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: vi.fn() }) }));

const note = {
  id: 'n1', entityType: 'Account' as const, entityId: 'a1', authorName: 'Someone Else',
  authorRole: 'Support' as const, body: 'Hi', createdAt: '2026-01-01', attachments: [],
};

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

/** Renders the thread and returns the note's Delete button, if there is one. */
function deleteButton(authorName = note.authorName) {
  const host = document.createElement('div');
  const root = createRoot(host);
  act(() => root.render(
    <CommentThread entityType="Account" entityId="a1" notes={[{ ...note, authorName }]} onAddNote={vi.fn()} onDeleteNote={vi.fn()} canWrite />,
  ));
  const button = host.querySelector('button[title="Delete note"]');
  act(() => root.unmount());
  return button;
}

describe('CommentThread without write access', () => {
  it('says so, without naming a role the reader may not have', () => {
    const host = document.createElement('div');
    const root = createRoot(host);
    act(() => root.render(<CommentThread entityType="Case" entityId="c1" notes={[]} onAddNote={vi.fn()} onDeleteNote={vi.fn()} canWrite={false} />));
    expect(host.textContent).toContain('Your role can read these notes');
    expect(host.textContent).not.toContain('ReadOnly');
    act(() => root.unmount());
  });
});

describe('CommentThread delete button', () => {
  afterEach(() => { role = 'Lead'; });

  it.each(['Admin', 'Lead'])('is shown to %s on other people\'s notes', (r) => {
    role = r;
    expect(deleteButton()).not.toBeNull();
  });

  it('is hidden from anyone else', () => {
    role = 'Consultant';
    expect(deleteButton()).toBeNull();
  });

  it('is shown on your own notes, except to CJT, who never delete', () => {
    role = 'Consultant';
    expect(deleteButton('Me')).not.toBeNull();
    role = 'CJT';
    expect(deleteButton('Me')).toBeNull();
  });
});
