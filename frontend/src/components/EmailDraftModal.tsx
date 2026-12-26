import React, { useEffect, useMemo, useState } from 'react';
import { Copy, X } from 'lucide-react';
import { apiJson } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';

export type EmailTemplateCategory = 'Vulnerability' | 'Maintenance' | 'ServiceUpdate' | 'Incident';

export interface EmailTemplate {
  id: string;
  name: string;
  category: EmailTemplateCategory;
  subject: string;
  body: string;
}

export interface EmailDraftContext {
  customerName?: string;
  platform?: string;
  contactName?: string;
  date?: string;
}

const CATEGORIES: { value: '' | EmailTemplateCategory; label: string }[] = [
  { value: '', label: 'All categories' },
  { value: 'Vulnerability', label: 'Vulnerability' },
  { value: 'Maintenance', label: 'Maintenance' },
  { value: 'ServiceUpdate', label: 'Service update' },
  { value: 'Incident', label: 'Incident' },
];

const CATEGORY_LABEL: Record<string, string> = {
  Vulnerability: 'Vulnerability',
  Maintenance: 'Maintenance',
  ServiceUpdate: 'Service update',
  Incident: 'Incident',
};

const PLACEHOLDER_KEYS = ['customerName', 'platform', 'contactName', 'date'] as const;

function fillTemplateText(text: string, context: EmailDraftContext): string {
  let result = text;
  for (const key of PLACEHOLDER_KEYS) {
    const val = context[key]?.trim();
    if (val) {
      result = result.split(`{{${key}}}`).join(val);
    }
  }
  return result;
}

function findUnfilledPlaceholders(subject: string, body: string): string[] {
  const matches = `${subject}\n${body}`.match(/\{\{\w+\}\}/g) ?? [];
  return Array.from(new Set(matches));
}

interface EmailDraftModalProps {
  context?: EmailDraftContext;
  onClose: () => void;
}

/**
 * Issue #595: browse shared email templates, auto-fill known customer fields, edit locally,
 * and copy Subject/Body to clipboard. Sync creates drafts only and never sends email.
 */
export const EmailDraftModal: React.FC<EmailDraftModalProps> = ({ context, onClose }) => {
  const { role } = useRole();
  const { showToast } = useToast();

  const ctx = useMemo<EmailDraftContext>(
    () => ({
      customerName: context?.customerName,
      platform: context?.platform,
      contactName: context?.contactName,
      date: context?.date,
    }),
    [context?.customerName, context?.platform, context?.contactName, context?.date]
  );

  const [templates, setTemplates] = useState<EmailTemplate[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [categoryFilter, setCategoryFilter] = useState<'' | EmailTemplateCategory>('');
  const [selectedId, setSelectedId] = useState('');
  const [subject, setSubject] = useState('');
  const [body, setBody] = useState('');

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [onClose]);

  useEffect(() => {
    let cancelled = false;
    apiJson<EmailTemplate[]>('/email-templates', role)
      .then((rows) => {
        if (cancelled) return;
        setTemplates(rows);
        if (rows.length > 0) {
          setSelectedId(rows[0].id);
          setSubject(fillTemplateText(rows[0].subject, ctx));
          setBody(fillTemplateText(rows[0].body, ctx));
        }
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(err instanceof Error ? err.message : 'Unable to load email templates.');
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [role, ctx]);

  const filteredTemplates = useMemo(
    () => (categoryFilter ? templates.filter((t) => t.category === categoryFilter) : templates),
    [templates, categoryFilter]
  );

  const applyTemplate = (tpl: EmailTemplate) => {
    setSelectedId(tpl.id);
    setSubject(fillTemplateText(tpl.subject, ctx));
    setBody(fillTemplateText(tpl.body, ctx));
  };

  const handleCategoryChange = (nextCategory: '' | EmailTemplateCategory) => {
    setCategoryFilter(nextCategory);
    const matching = nextCategory ? templates.filter((t) => t.category === nextCategory) : templates;
    if (matching.length > 0 && !matching.some((t) => t.id === selectedId)) {
      applyTemplate(matching[0]);
    }
  };

  const handleTemplateChange = (id: string) => {
    const found = filteredTemplates.find((t) => t.id === id);
    if (found) applyTemplate(found);
  };

  const copyText = async (value: string, label: string) => {
    try {
      await navigator.clipboard.writeText(value);
      showToast(`Copied ${label}`);
    } catch {
      showToast('Could not copy. Select the text and copy it by hand.', 'error');
    }
  };

  const unfilled = useMemo(() => findUnfilledPlaceholders(subject, body), [subject, body]);

  return (
    <div className="overlay-center" data-dismiss onClick={onClose}>
      <div
        className="modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="email-draft-title"
        style={{ maxWidth: 680, width: '95%' }}
        onClick={(e) => e.stopPropagation()}
      >
        <div className="modal-header">
          <h3 id="email-draft-title">Email draft</h3>
          <button type="button" className="btn-icon" aria-label="Close" onClick={onClose}>
            <X size={18} />
          </button>
        </div>

        <div className="modal-body" style={{ display: 'grid', gap: 12 }}>
          <div className="alert-info" role="note" style={{ marginBottom: 0 }}>
            Sync creates drafts only and never sends email. Edit the text below for your own mail client without changing the shared template.
          </div>

          {error && (
            <div className="alert-error" role="alert">
              {error}
            </div>
          )}

          {loading ? (
            <p className="page-desc">Loading templates...</p>
          ) : templates.length === 0 && !error ? (
            <p className="page-desc">No active email templates are available.</p>
          ) : (
            <>
              <div style={{ display: 'grid', gap: 10, gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))' }}>
                <div className="form-group">
                  <label htmlFor="draft-category">Category</label>
                  <select
                    id="draft-category"
                    className="input"
                    value={categoryFilter}
                    onChange={(e) => handleCategoryChange(e.target.value as '' | EmailTemplateCategory)}
                  >
                    {CATEGORIES.map((c) => (
                      <option key={c.value || 'all'} value={c.value}>
                        {c.label}
                      </option>
                    ))}
                  </select>
                </div>

                <div className="form-group">
                  <label htmlFor="draft-template">Template</label>
                  <select
                    id="draft-template"
                    className="input"
                    value={selectedId}
                    onChange={(e) => handleTemplateChange(e.target.value)}
                    disabled={filteredTemplates.length === 0}
                  >
                    {filteredTemplates.length === 0 ? (
                      <option value="">No templates in this category</option>
                    ) : (
                      filteredTemplates.map((t) => (
                        <option key={t.id} value={t.id}>
                          {t.name} ({CATEGORY_LABEL[t.category] ?? t.category})
                        </option>
                      ))
                    )}
                  </select>
                </div>
              </div>

              {unfilled.length > 0 && (
                <div className="badge badge-amber" role="status" style={{ justifySelf: 'start', whiteSpace: 'normal', textAlign: 'left' }}>
                  Unfilled placeholders: {unfilled.join(', ')}
                </div>
              )}

              <div className="form-group full">
                <label htmlFor="draft-subject">Subject</label>
                <input
                  id="draft-subject"
                  className="input"
                  value={subject}
                  onChange={(e) => setSubject(e.target.value)}
                />
              </div>

              <div className="form-group full">
                <label htmlFor="draft-body">Body</label>
                <textarea
                  id="draft-body"
                  className="input"
                  rows={10}
                  value={body}
                  onChange={(e) => setBody(e.target.value)}
                />
              </div>
            </>
          )}
        </div>

        <div className="modal-footer" style={{ justifyContent: 'space-between', flexWrap: 'wrap', gap: 8 }}>
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <button type="button" className="btn" disabled={loading || !subject} onClick={() => void copyText(subject, 'subject')}>
              <Copy size={14} aria-hidden="true" /> Copy subject
            </button>
            <button type="button" className="btn" disabled={loading || !body} onClick={() => void copyText(body, 'body')}>
              <Copy size={14} aria-hidden="true" /> Copy body
            </button>
            <button
              type="button"
              className="btn btn-primary"
              disabled={loading || (!subject && !body)}
              onClick={() => void copyText(`Subject: ${subject}\n\n${body}`, 'email draft')}
            >
              <Copy size={14} aria-hidden="true" /> Copy all
            </button>
          </div>
          <button type="button" className="btn" onClick={onClose}>
            Close
          </button>
        </div>
      </div>
    </div>
  );
};
