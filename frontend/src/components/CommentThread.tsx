import React, { useRef, useState } from 'react';
import { Download, MessageSquare, Paperclip, Send, Trash2, X } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { NoteAttachment, TimelineNote } from '../types';
import { ATTACHMENT_ACCEPT, attachmentType, isSafeAttachmentUrl, MAX_ATTACHMENT_BYTES, toAttachmentUrl } from '../utils/attachments';
import { formatNoteTime } from '../utils/noteTime';

interface CommentThreadProps {
  entityType: TimelineNote['entityType'];
  entityId: string;
  notes: TimelineNote[];
  onAddNote: (note: TimelineNote) => Promise<void>;
  onDeleteNote: (noteId: string) => Promise<void>;
  canWrite: boolean;
}

function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

function readFileAsDataUrl(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result ?? ''));
    reader.onerror = () => reject(reader.error);
    reader.readAsDataURL(file);
  });
}

export const CommentThread: React.FC<CommentThreadProps> = ({
  entityType,
  entityId,
  notes,
  onAddNote,
  onDeleteNote,
  canWrite,
}) => {
  const { role, currentUserName } = useRole();
  const { showToast } = useToast();
  const [body, setBody] = useState('');
  const [pendingAttachments, setPendingAttachments] = useState<NoteAttachment[]>([]);
  const [uploadError, setUploadError] = useState('');
  const [posting, setPosting] = useState(false);
  const fileInput = useRef<HTMLInputElement>(null);

  const handleFilePick = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const files = Array.from(e.target.files ?? []);
    if (files.length === 0) return;
    setUploadError('');

    const loaded: NoteAttachment[] = [];
    for (const file of files) {
      const contentType = attachmentType(file.name);
      if (!contentType) {
        setUploadError(`Skipped "${file.name}" (only images, PDF, Office, CSV and text files with a plain name).`);
        continue;
      }
      if (file.size === 0 || file.size > MAX_ATTACHMENT_BYTES) {
        setUploadError(`Skipped "${file.name}" (empty or over 5 MB).`);
        continue;
      }
      const dataUrl = toAttachmentUrl(contentType, await readFileAsDataUrl(file));
      loaded.push({
        id: `att-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`,
        fileName: file.name,
        fileSizeBytes: file.size,
        contentType,
        dataUrl,
      });
    }

    setPendingAttachments((prev) => [...prev, ...loaded]);
    e.target.value = '';
  };

  const postComment = async () => {
    if (posting || (!body.trim() && pendingAttachments.length === 0)) return;

    const sentBody = body;
    const sentAttachments = pendingAttachments;
    const note: TimelineNote = {
      id: `note-${Date.now()}`,
      entityType,
      entityId,
      authorName: currentUserName,
      authorRole: role,
      body: body.trim() || '(Attached file)',
      createdAt: new Date().toISOString(),
      attachments: pendingAttachments,
    };

    setPosting(true);
    try {
      await onAddNote(note);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to post note.', 'error');
      return;
    } finally {
      setPosting(false);
    }

    // Keep anything typed or attached while it was posting
    setBody((now) => (now === sentBody ? '' : now));
    setPendingAttachments((now) => now.filter((a) => !sentAttachments.includes(a)));
    setUploadError('');
    showToast('Note posted');
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    void postComment();
  };

  const handleKeyDown = (e: React.KeyboardEvent<HTMLTextAreaElement>) => {
    if ((e.ctrlKey || e.metaKey) && e.key === 'Enter') {
      e.preventDefault();
      void postComment();
    }
  };

  const handleDelete = async (noteId: string) => {
    if (!window.confirm('Delete this note and its attachments?')) return;
    try {
      await onDeleteNote(noteId);
      showToast('Note deleted', 'info');
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to delete note.', 'error');
    }
  };

  return (
    <div>
      {canWrite ? (
        <form onSubmit={handleSubmit} className="card" style={{ marginBottom: 16 }}>
          <div className="card-body">
            <div className="form-group" style={{ marginBottom: 10 }}>
              <label htmlFor={`comment-input-${entityId}`}>
                Add a note <span style={{ fontWeight: 400 }}>(Ctrl+Enter to post)</span>
              </label>
              <textarea
                id={`comment-input-${entityId}`}
                className="textarea"
                rows={3}
                value={body}
                onChange={(e) => setBody(e.target.value)}
                onKeyDown={handleKeyDown}
                placeholder={`Write an update for this ${entityType.toLowerCase()}...`}
              />
            </div>

            {uploadError && (
              <div className="alert-error" role="alert" style={{ marginBottom: 10, padding: '8px 10px' }}>
                {uploadError}
              </div>
            )}

            {pendingAttachments.length > 0 && (
              <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, marginBottom: 10 }}>
                {pendingAttachments.map((att) => (
                  <span
                    key={att.id}
                    className="badge badge-blue"
                    style={{ padding: '4px 9px', gap: 6 }}
                  >
                    <Paperclip size={12} aria-hidden="true" />
                    {att.fileName} ({formatBytes(att.fileSizeBytes)})
                    <button
                      type="button"
                      onClick={() =>
                        setPendingAttachments((prev) => prev.filter((a) => a.id !== att.id))
                      }
                      style={{
                        background: 'none',
                        border: 'none',
                        cursor: 'pointer',
                        padding: 0,
                        color: 'inherit',
                        display: 'inline-flex',
                      }}
                      aria-label={`Remove attachment ${att.fileName}`}
                      title="Remove attachment"
                    >
                      <X size={12} />
                    </button>
                  </span>
                ))}
              </div>
            )}

            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 10 }}>
              <button type="button" className="btn" onClick={() => fileInput.current?.click()}>
                <Paperclip size={14} /> Attach Files
              </button>
              <input ref={fileInput} type="file" multiple hidden accept={ATTACHMENT_ACCEPT} onChange={handleFilePick} />

              <button
                type="submit"
                className="btn btn-primary"
                disabled={!body.trim() && pendingAttachments.length === 0}
              >
                <Send size={14} /> Post note
              </button>
            </div>
          </div>
        </form>
      ) : (
        <div className="alert-info">
          Switch role from <code>ReadOnly</code> to post notes or upload attachments.
        </div>
      )}

      {notes.length === 0 ? (
        <div className="empty-state">
          <MessageSquare size={24} style={{ opacity: 0.45 }} aria-hidden="true" />
          <p>No notes or attachments yet.</p>
        </div>
      ) : (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
          {notes.map((note) => {
            const canDelete = role === 'Admin' || role === 'Lead' || (role !== 'CJT' && note.authorName === currentUserName);
            return (
              <div
                key={note.id}
                style={{
                  background: 'var(--surface-alt)',
                  border: '1px solid var(--border)',
                  borderRadius: 8,
                  padding: '12px 14px',
                }}
              >
                <div
                  style={{
                    display: 'flex',
                    justifyContent: 'space-between',
                    alignItems: 'center',
                    marginBottom: 6,
                    gap: 8,
                  }}
                >
                  <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                    <strong style={{ color: 'var(--text)' }}>{note.authorName}</strong>
                    <span className="badge badge-gray">{note.authorRole}</span>
                    <span style={{ fontSize: 12, color: 'var(--muted)' }}>{formatNoteTime(note.createdAt)}</span>
                  </div>
                  {canDelete && (
                    <button
                      type="button"
                      className="btn-icon"
                      style={{ color: 'var(--muted)' }}
                      onClick={() => handleDelete(note.id)}
                      aria-label={`Delete note by ${note.authorName}`}
                      title="Delete note"
                    >
                      <Trash2 size={14} />
                    </button>
                  )}
                </div>

                <div style={{ whiteSpace: 'pre-wrap', fontSize: 13.5 }}>{note.body}</div>

                {note.attachments.length > 0 && (
                  <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, marginTop: 10 }}>
                    {note.attachments.map((att) => {
                      const label = (
                        <>
                          <Download size={12} aria-hidden="true" />
                          {att.fileName} ({formatBytes(att.fileSizeBytes)})
                        </>
                      );
                      // Issue #16: a file the server keeps comes from the API, which always sends it as a download
                      const href = !att.dataUrl
                        ? `/api/notes/${encodeURIComponent(note.id)}/attachments/${encodeURIComponent(att.id)}`
                        : isSafeAttachmentUrl(att.dataUrl) ? att.dataUrl : undefined;
                      return href ? (
                        <a
                          key={att.id}
                          href={href}
                          download={att.fileName}
                          rel="noopener noreferrer"
                          className="badge badge-blue"
                          style={{ textDecoration: 'none', padding: '4px 9px' }}
                        >
                          {label}
                        </a>
                      ) : (
                        <span key={att.id} className="badge badge-gray" title="Download not available" style={{ padding: '4px 9px' }}>
                          {label}
                        </span>
                      );
                    })}
                  </div>
                )}
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
};
