import React, { useState } from 'react';
import { Download, MessageSquare, Paperclip, Send, Trash2, X } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { NoteAttachment, TimelineNote } from '../types';

interface CommentThreadProps {
  entityType: 'Account' | 'Project';
  entityId: string;
  notes: TimelineNote[];
  onAddNote: (note: TimelineNote) => void;
  onDeleteNote: (noteId: string) => void;
  canWrite: boolean;
}

const MAX_FILE_BYTES = 5 * 1024 * 1024;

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
  const [body, setBody] = useState('');
  const [pendingAttachments, setPendingAttachments] = useState<NoteAttachment[]>([]);
  const [uploadError, setUploadError] = useState('');

  const handleFilePick = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const files = Array.from(e.target.files ?? []);
    if (files.length === 0) return;
    setUploadError('');

    const loaded: NoteAttachment[] = [];
    for (const file of files) {
      if (file.size > MAX_FILE_BYTES) {
        setUploadError(`Skipped "${file.name}" (exceeds 5 MB local preview limit).`);
        continue;
      }
      const dataUrl = await readFileAsDataUrl(file);
      loaded.push({
        id: `att-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`,
        fileName: file.name,
        fileSizeBytes: file.size,
        contentType: file.type || 'application/octet-stream',
        dataUrl,
      });
    }

    setPendingAttachments((prev) => [...prev, ...loaded]);
    e.target.value = '';
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!body.trim() && pendingAttachments.length === 0) return;

    const now = new Date();
    const stamp = `${now.toISOString().slice(0, 10)} ${now.toTimeString().slice(0, 5)}`;

    onAddNote({
      id: `note-${Date.now()}`,
      entityType,
      entityId,
      authorName: currentUserName,
      authorRole: role,
      body: body.trim() || '(Attached file)',
      createdAt: stamp,
      attachments: pendingAttachments,
    });

    setBody('');
    setPendingAttachments([]);
    setUploadError('');
  };

  return (
    <div>
      {canWrite ? (
        <form onSubmit={handleSubmit} className="card" style={{ marginBottom: 16 }}>
          <div className="card-body">
            <div className="form-group" style={{ marginBottom: 10 }}>
              <label>Add Comment or Timeline Note</label>
              <textarea
                className="textarea"
                rows={3}
                value={body}
                onChange={(e) => setBody(e.target.value)}
                placeholder={`Write an update for this ${entityType.toLowerCase()}...`}
              />
            </div>

            {uploadError && (
              <div style={{ color: '#991b1b', fontSize: 12, marginBottom: 8 }}>{uploadError}</div>
            )}

            {pendingAttachments.length > 0 && (
              <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, marginBottom: 10 }}>
                {pendingAttachments.map((att) => (
                  <span
                    key={att.id}
                    className="badge badge-blue"
                    style={{ padding: '4px 9px', gap: 6 }}
                  >
                    <Paperclip size={12} />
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
                      title="Remove attachment"
                    >
                      <X size={12} />
                    </button>
                  </span>
                ))}
              </div>
            )}

            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 10 }}>
              <label className="btn" style={{ cursor: 'pointer' }}>
                <Paperclip size={14} /> Attach Files
                <input type="file" multiple hidden onChange={handleFilePick} />
              </label>

              <button
                type="submit"
                className="btn btn-primary"
                disabled={!body.trim() && pendingAttachments.length === 0}
              >
                <Send size={14} /> Post Comment
              </button>
            </div>
          </div>
        </form>
      ) : (
        <div className="alert-info">
          Switch role from <code>ReadOnly</code> to post comments or upload attachments.
        </div>
      )}

      {notes.length === 0 ? (
        <div style={{ textAlign: 'center', padding: '24px 12px', color: 'var(--muted)' }}>
          <MessageSquare size={24} style={{ opacity: 0.4, marginBottom: 6 }} />
          <div>No comments or attachments yet.</div>
        </div>
      ) : (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
          {notes.map((note) => {
            const canDelete = role === 'Admin' || note.authorName === currentUserName;
            return (
              <div
                key={note.id}
                style={{
                  background: '#f8fafc',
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
                    <strong style={{ color: 'var(--navy)' }}>{note.authorName}</strong>
                    <span className="badge badge-gray">{note.authorRole}</span>
                    <span style={{ fontSize: 12, color: 'var(--muted)' }}>{note.createdAt}</span>
                  </div>
                  {canDelete && (
                    <button
                      type="button"
                      className="btn-icon"
                      style={{ color: 'var(--muted)' }}
                      onClick={() => onDeleteNote(note.id)}
                      title="Delete comment"
                    >
                      <Trash2 size={14} />
                    </button>
                  )}
                </div>

                <div style={{ whiteSpace: 'pre-wrap', fontSize: 13.5 }}>{note.body}</div>

                {note.attachments.length > 0 && (
                  <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, marginTop: 10 }}>
                    {note.attachments.map((att) => (
                      <a
                        key={att.id}
                        href={att.dataUrl}
                        download={att.fileName}
                        className="badge badge-blue"
                        style={{ textDecoration: 'none', padding: '4px 9px' }}
                      >
                        <Download size={12} />
                        {att.fileName} ({formatBytes(att.fileSizeBytes)})
                      </a>
                    ))}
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
