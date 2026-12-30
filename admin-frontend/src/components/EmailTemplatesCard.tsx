import React, { useEffect, useState } from 'react';
import { adminApi } from '../api/adminApi';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';
import { confirmDialog } from '../utils/confirmDialog';

export type EmailTemplateCategory = 'Vulnerability' | 'Maintenance' | 'ServiceUpdate' | 'Incident';

export interface EmailTemplate {
  id: string;
  name: string;
  category: EmailTemplateCategory;
  subject: string;
  body: string;
  isActive: boolean;
}

const CATEGORIES: { value: EmailTemplateCategory; label: string }[] = [
  { value: 'Vulnerability', label: 'Vulnerability' },
  { value: 'Maintenance', label: 'Maintenance' },
  { value: 'ServiceUpdate', label: 'Service update' },
  { value: 'Incident', label: 'Incident' },
];

const CATEGORY_LABEL: Record<EmailTemplateCategory, string> = {
  Vulnerability: 'Vulnerability',
  Maintenance: 'Maintenance',
  ServiceUpdate: 'Service update',
  Incident: 'Incident',
};

interface DraftForm {
  id: string | null;
  name: string;
  category: EmailTemplateCategory;
  subject: string;
  body: string;
  isActive: boolean;
}

const emptyDraft = (): DraftForm => ({
  id: null,
  name: '',
  category: 'ServiceUpdate',
  subject: '',
  body: '',
  isActive: true,
});

/**
 * Issue #595: Admins manage shared email draft templates offered in Sync.
 * Sync creates local drafts only and never sends email.
 */
export const EmailTemplatesCard: React.FC = () => {
  const [templates, setTemplates] = useState<EmailTemplate[]>([]);
  const [draft, setDraft] = useState<DraftForm | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const base = draft && (templates.find((t) => t.id === draft.id) ?? emptyDraft());
  useUnsavedWarning(!!draft && (['name', 'category', 'subject', 'body', 'isActive'] as const).some((k) => draft[k] !== base?.[k]));

  const load = () =>
    adminApi
      .get<EmailTemplate[]>('/api/email-templates')
      .then((rows) => setTemplates(rows))
      .catch((e: Error) => setError(e.message));

  useEffect(() => {
    void load();
  }, []);

  const run = async (work: () => Promise<string>) => {
    setBusy(true);
    setError('');
    setNotice('');
    try {
      const msg = await work();
      await load();
      setNotice(msg);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const saveDraft = (e: React.FormEvent) => {
    e.preventDefault();
    if (!draft) return;
    const payload = {
      name: draft.name.trim(),
      category: draft.category,
      subject: draft.subject.trim(),
      body: draft.body.trim(),
      isActive: draft.isActive,
    };
    void run(async () => {
      if (draft.id) {
        await adminApi.put(`/api/email-templates/${draft.id}`, payload);
        setDraft(null);
        return `Saved template "${payload.name}".`;
      }
      await adminApi.post('/api/email-templates', payload);
      setDraft(null);
      return `Created template "${payload.name}".`;
    });
  };

  const toggleActive = (t: EmailTemplate) =>
    void run(async () => {
      await adminApi.put(`/api/email-templates/${t.id}`, {
        name: t.name,
        category: t.category,
        subject: t.subject,
        body: t.body,
        isActive: !t.isActive,
      });
      return `${t.isActive ? 'Deactivated' : 'Activated'} "${t.name}".`;
    });

  const remove = async (t: EmailTemplate) => {
    if (!(await confirmDialog({ title: `Remove template "${t.name}"?`, message: 'It is no longer offered in Sync.', confirmLabel: 'Remove' }))) return;
    await run(async () => {
      await adminApi.del(`/api/email-templates/${t.id}`);
      if (draft?.id === t.id) setDraft(null);
      return `Removed "${t.name}".`;
    });
  };

  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header" style={{ marginBottom: 8 }}>
        <h2 className="card-title">Email draft templates</h2>
        {!draft && (
          <button type="button" className="btn btn-sm" onClick={() => setDraft(emptyDraft())}>
            New template
          </button>
        )}
      </div>
      <p style={{ margin: '0 0 10px', color: 'var(--muted)' }}>
        Shared templates offered in Sync when drafting customer communications. Sync creates drafts only and never sends email.
      </p>

      {templates.length > 0 && (
        <div className="table-wrap" tabIndex={0} role="region" aria-label="Email templates">
          <table style={{ marginBottom: 12 }}>
            <thead>
              <tr>
                <th scope="col">Name</th>
                <th scope="col">Category</th>
                <th scope="col">Status</th>
                <th scope="col">Subject</th>
                <th scope="col">Actions</th>
              </tr>
            </thead>
            <tbody>
              {templates.map((t) => (
                <tr key={t.id}>
                  <td>{t.name}</td>
                  <td>{CATEGORY_LABEL[t.category] ?? t.category}</td>
                  <td>
                    <span className={`pill ${t.isActive ? 'pill-green' : 'pill-amber'}`}>
                      {t.isActive ? 'Active' : 'Inactive'}
                    </span>
                  </td>
                  <td>{t.subject}</td>
                  <td>
                    <span style={{ display: 'inline-flex', gap: 6, flexWrap: 'wrap' }}>
                      <button
                        type="button"
                        className="btn btn-sm"
                        disabled={busy}
                        onClick={() =>
                          setDraft({
                            id: t.id,
                            name: t.name,
                            category: t.category,
                            subject: t.subject,
                            body: t.body,
                            isActive: t.isActive,
                          })
                        }
                      >
                        Edit
                      </button>
                      <button type="button" className="btn btn-sm" disabled={busy} onClick={() => toggleActive(t)}>
                        {t.isActive ? 'Deactivate' : 'Activate'}
                      </button>
                      <button type="button" className="btn btn-sm" disabled={busy} onClick={() => void remove(t)}>
                        Remove
                      </button>
                    </span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {draft && (
        <form onSubmit={saveDraft} style={{ display: 'grid', gap: 10, paddingTop: 8, borderTop: '1px solid var(--border)' }}>
          <h3 style={{ margin: 0, fontSize: 15 }}>{draft.id ? 'Edit template' : 'New template'}</h3>
          <div style={{ display: 'grid', gap: 8, gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))' }}>
            <div>
              <label htmlFor="et-name" style={{ display: 'block', marginBottom: 4 }}>Name</label>
              <input
                id="et-name"
                value={draft.name}
                maxLength={200}
                required
                onChange={(e) => setDraft({ ...draft, name: e.target.value })}
                style={{ width: '100%' }}
              />
            </div>
            <div>
              <label htmlFor="et-category" style={{ display: 'block', marginBottom: 4 }}>Category</label>
              <select
                id="et-category"
                value={draft.category}
                onChange={(e) => setDraft({ ...draft, category: e.target.value as EmailTemplateCategory })}
                style={{ width: '100%' }}
              >
                {CATEGORIES.map((c) => (
                  <option key={c.value} value={c.value}>
                    {c.label}
                  </option>
                ))}
              </select>
            </div>
          </div>
          <div>
            <label htmlFor="et-subject" style={{ display: 'block', marginBottom: 4 }}>Subject</label>
            <input
              id="et-subject"
              value={draft.subject}
              maxLength={300}
              required
              onChange={(e) => setDraft({ ...draft, subject: e.target.value })}
              style={{ width: '100%' }}
            />
          </div>
          <div>
            <label htmlFor="et-body" style={{ display: 'block', marginBottom: 4 }}>Body</label>
            <textarea
              id="et-body"
              rows={6}
              value={draft.body}
              maxLength={10000}
              required
              onChange={(e) => setDraft({ ...draft, body: e.target.value })}
              style={{ width: '100%' }}
            />
            <div style={{ fontSize: 12, color: 'var(--muted)', marginTop: 4 }}>
              Placeholders: <code>{'{{customerName}}'}</code>, <code>{'{{platform}}'}</code>, <code>{'{{contactName}}'}</code>, <code>{'{{date}}'}</code>
            </div>
          </div>
          <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
            <input
              type="checkbox"
              checked={draft.isActive}
              onChange={(e) => setDraft({ ...draft, isActive: e.target.checked })}
            />
            Active (offered in Sync)
          </label>
          <div style={{ display: 'flex', gap: 8 }}>
            <button type="submit" className="btn btn-sm btn-primary" disabled={busy}>
              {draft.id ? 'Save changes' : 'Create template'}
            </button>
            <button type="button" className="btn btn-sm" disabled={busy} onClick={() => setDraft(null)}>
              Cancel
            </button>
          </div>
        </form>
      )}

      {notice && <p role="status" style={{ marginBottom: 0 }}>{notice}</p>}
      {error && (
        <p role="alert" style={{ color: 'var(--red-fg)', marginBottom: 0 }}>
          {error}
        </p>
      )}
    </div>
  );
};
