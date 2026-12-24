import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';
import { TimelineNote } from '../types';
import { attachmentType, toAttachmentUrl } from '../utils/attachments';
import { CommentThread } from './CommentThread';

vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'ReadOnly', currentUserName: 'Test' }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => {} }) }));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('note attachments', () => {
  it('only links to data: URLs of allowed types', () => {
    const urls = [
      'javascript:alert(1)',
      'data:text/html;base64,PGI+',
      'https://example.com/a.pdf',
      'data:application/pdf;base64,JVBERg==',
    ];
    const note = {
      id: 'n',
      attachments: urls.map((dataUrl, i) => ({ id: `${i}`, fileName: `f${i}.pdf`, fileSizeBytes: 1, dataUrl })),
    } as TimelineNote;
    const container = document.createElement('div');
    act(() =>
      createRoot(container).render(
        <CommentThread
          entityType="Account"
          entityId="a"
          notes={[note]}
          onAddNote={async () => {}}
          onDeleteNote={async () => {}}
          canWrite={false}
        />
      )
    );

    const links = [...container.querySelectorAll('a')];
    expect(links.map((a) => a.getAttribute('href'))).toEqual([urls[3]]);
    expect(links[0].getAttribute('rel')).toBe('noopener noreferrer');
    expect(container.textContent).toContain('f0.pdf');
  });

  it('downloads a file the server keeps from the API', () => {
    const note = {
      id: 'n 1',
      attachments: [{ id: 'a/1', fileName: 'q.pdf', fileSizeBytes: 1, contentType: 'application/pdf' }],
    } as TimelineNote;
    const container = document.createElement('div');
    act(() =>
      createRoot(container).render(
        <CommentThread entityType="Account" entityId="a" notes={[note]} onAddNote={async () => {}} onDeleteNote={async () => {}} canWrite={false} />
      )
    );
    expect(container.querySelector('a')?.getAttribute('href')).toBe('/api/notes/n%201/attachments/a%2F1');
  });

  it('types an upload by its name, whatever the PC calls it', () => {
    expect(attachmentType('Export.CSV')).toBe('text/csv');
    expect(attachmentType('page.html')).toBeUndefined();
    expect(attachmentType('pdf')).toBeUndefined();
    expect(toAttachmentUrl('text/csv', 'data:application/octet-stream;base64,YQ==')).toBe('data:text/csv;base64,YQ==');
  });
});
