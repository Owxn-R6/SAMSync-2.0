import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';
import { PreviewTab } from './PreviewTab';
import type { SamDocument } from '../../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('PreviewTab', () => {
  it('shows legal review notes and issue blockers beside the document, not in it', async () => {
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () => root.render(
      <PreviewTab
        draft={{ format: 'Statement of Work', templateId: null } as SamDocument}
        canEdit
        patch={vi.fn()}
        templates={[]}
        preview={{
          renderedHtml: '<p>Customer wording</p>',
          tocEntries: [],
          missingFields: ['answers.products', 'contact.name'],
          issueBlockers: ['Snow Atlas: in hours (days)'],
          legalReview: [{ id: 'ACC-01', section: 'Acceptance', text: 'Wording to check' }],
          templateId: 't',
          templateName: 'SOW',
        }}
        previewLoading={false}
        loadPreview={vi.fn()}
        generatingPdf={null}
        handleGeneratePdf={vi.fn()}
      />,
    ));
    expect(container.textContent).toContain('Needs legal review');
    expect(container.textContent).toContain('Wording to check');
    expect(container.textContent).toContain('Snow Atlas: in hours (days)');
    expect(container.textContent).toContain('contact.name');
    expect(container.textContent).not.toContain('answers.products');
    expect(container.querySelector('iframe')?.getAttribute('srcdoc') ?? '').not.toContain('legal review');
    await act(async () => root.unmount());
  });
});
