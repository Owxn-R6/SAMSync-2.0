import React, { useEffect, useState } from 'react';
import { Send, X } from 'lucide-react';
import { apiJson } from '../../api/client';
import { useRole } from '../../auth/RoleContext';
import type { DocumentRecommendation } from '../../types';
import { PRIORITIES, draftFor, type AdviceCaseDraft, type AdviceCaseStatus } from './adviceCase';
import { Combobox } from '../../components/Combobox';

interface Props {
  documentId: string;
  documentName: string;
  rec: DocumentRecommendation;
  customer: string;
  serviceNowAccount: string;
  onClose: () => void;
  onRaised: (status: AdviceCaseStatus) => void;
}

/** Issue #434: the confirm step for "Create case". Pre-filled from the advice item; nothing is sent to ServiceNow. */
export const AdviceCaseDialog: React.FC<Props> = ({ documentId, documentName, rec, customer, serviceNowAccount, onClose, onRaised }) => {
  const { role } = useRole();
  const [draft, setDraft] = useState<AdviceCaseDraft>(() => draftFor(rec, documentName));
  const [categories, setCategories] = useState<{ category: string; subcategories: string[] }[]>([]);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');

  useEffect(() => {
    apiJson<{ category: string; subcategories: string[] }[]>('/cases/categories', role)
      .then(setCategories)
      .catch(() => setCategories([]));
  }, [role]);

  const set = (fields: Partial<AdviceCaseDraft>) => setDraft((d) => ({ ...d, ...fields }));
  const pair = draft.category ? `${draft.category} > ${draft.subcategory}` : '';

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setSaving(true);
    setError('');
    try {
      const status = await apiJson<AdviceCaseStatus>(
        `/documents/${encodeURIComponent(documentId)}/advice/${encodeURIComponent(rec.id)}/case`, role, { method: 'POST', body: draft });
      onRaised(status);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to create the case.');
      setSaving(false);
    }
  };

  return (
    <div className="overlay-center" data-dismiss onClick={() => !saving && onClose()}>
      <div className="modal" role="dialog" aria-modal="true" aria-labelledby="advice-case-title" onClick={(e) => e.stopPropagation()}>
        <div className="modal-header">
          <h3 id="advice-case-title">Create case</h3>
          <button type="button" className="btn-icon" aria-label="Close" onClick={onClose} disabled={saving}>
            <X size={18} />
          </button>
        </div>
        <form onSubmit={submit} noValidate>
          <div className="modal-body">
            <p>
              Customer: <strong>{customer || 'Unknown'}</strong> · ServiceNow account: <strong>{serviceNowAccount || 'not set'}</strong>
            </p>
            <p className="form-hint">Nothing is sent to ServiceNow. The case is kept on the not sent list for review, the same way as ORBIT's.</p>
            {error && (
              <div className="alert-error" role="alert">
                {error}
              </div>
            )}
            <div className="form-group">
              <label htmlFor="ac-subject">Subject</label>
              <input id="ac-subject" className="input" maxLength={160} value={draft.shortDescription}
                onChange={(e) => set({ shortDescription: e.target.value })} disabled={saving} autoFocus />
            </div>
            <div className="form-group">
              <label htmlFor="ac-details">Message to the customer</label>
              <textarea id="ac-details" className="input" rows={8} maxLength={4000} value={draft.details}
                onChange={(e) => set({ details: e.target.value })} disabled={saving} />
            </div>
            <div className="form-group">
              <label htmlFor="ac-priority">Priority</label>
              <Combobox id="ac-priority" className="input" value={draft.priority} onChange={(e) => set({ priority: e.target.value })} disabled={saving}>
                {PRIORITIES.map((p) => <option key={p}>{p}</option>)}
              </Combobox>
            </div>
            <div className="form-group">
              <label htmlFor="ac-category">Category</label>
              <Combobox id="ac-category" className="input" value={pair} disabled={saving}
                onChange={(e) => {
                  const [category = '', subcategory = ''] = e.target.value ? e.target.value.split(' > ') : [];
                  set({ category, subcategory });
                }}>
                <option value="">None</option>
                {/* The default stays choosable before the list arrives */}
                {categories.length === 0 && pair && <option value={pair}>{pair}</option>}
                {categories.map((c) => (
                  <optgroup key={c.category} label={c.category}>
                    {c.subcategories.map((s) => <option key={s} value={`${c.category} > ${s}`}>{s}</option>)}
                  </optgroup>
                ))}
              </Combobox>
            </div>
          </div>
          <div className="modal-footer">
            <button type="button" className="btn" onClick={onClose} disabled={saving}>Cancel</button>
            <button type="submit" className="btn btn-primary" disabled={saving || !draft.shortDescription.trim() || !draft.details.trim()}>
              <Send size={15} aria-hidden="true" />
              <span>{saving ? 'Saving…' : 'Create case (not sent)'}</span>
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};
