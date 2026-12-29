import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';
import { DocumentReview } from '../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const apiJson = vi.fn().mockResolvedValue([]);
vi.mock('../api/client', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/client')>()),
  apiJson,
}));
let role = 'Consultant';
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role }) }));

const { DocumentReviewPanel } = await import('./DocumentReviewPanel');

async function show(as: string, review: DocumentReview | null, frozen = false) {
  role = as;
  const container = document.createElement('div');
  const onChanged = vi.fn();
  await act(async () =>
    createRoot(container).render(
      <DocumentReviewPanel documentId="d-1" review={review} frozen={frozen} canWrite onChanged={onChanged} />
    )
  );
  const buttons = () => [...container.querySelectorAll('button')];
  return { container, buttons, onChanged };
}

describe('DocumentReviewPanel', () => {
  it('lets the author submit the latest version', async () => {
    const { container, buttons, onChanged } = await show('Consultant', null);
    expect(container.textContent).toContain('Not submitted');
    expect(buttons().map((b) => b.textContent)).toEqual(['Submit latest version for review']);
    await act(async () => buttons()[0].click());
    expect(apiJson).toHaveBeenCalledWith('/documents/d-1/review/submit', 'Consultant', expect.objectContaining({ method: 'POST' }));
    expect(onChanged).toHaveBeenCalled();
  });

  it('gives a Lead approve and return, and return needs a note', async () => {
    const { buttons } = await show('Lead', { status: 'In review', submittedBy: 'Author' });
    expect(buttons().map((b) => b.textContent)).toEqual(['Approve and sign off', 'Return with changes']);
    expect(buttons()[1].disabled).toBe(true);
  });

  it('shows the sign-off on an approved document and offers nothing while frozen', async () => {
    const { container, buttons } = await show('Lead', { status: 'Approved', reviewedBy: 'Rita', reviewedAt: '2026-12-22T10:00:00Z' }, true);
    expect(container.textContent).toContain('Signed off by Rita on 22 Dec 2026');
    expect(buttons()).toHaveLength(0);
  });
});
