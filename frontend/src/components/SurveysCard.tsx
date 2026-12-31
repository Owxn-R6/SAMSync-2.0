import React, { useCallback, useEffect, useState } from 'react';
import { Trash2 } from 'lucide-react';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { formatDate, localDate } from '../utils/localDate';
import { Combobox } from './Combobox';
import { confirmDialog } from './confirmDialog';

// Issue #553: NPS and CSAT answers per contact (GET /api/contact-surveys/...). Sync records answers; it sends no surveys.

type SurveyType = 'NPS' | 'CSAT';
interface Latest {
  score: number;
  respondedOn: string;
}

export interface SurveyDetail {
  accountId: string;
  summary: { npsResponses: number; promoters: number; detractors: number; nps: number | null; csatResponses: number; csatAverage: number | null; lastResponseOn: string | null };
  contacts: { contactId: string; fullName: string; suppressed: boolean; latestNps: Latest | null; latestCsat: Latest | null }[];
  responses: { id: string; contactId: string; contactName: string; surveyType: SurveyType; score: number; comment: string | null; respondedOn: string; source: 'Manual' | 'Import' }[];
}

type Draft = { contactId: string; surveyType: SurveyType; score: string; respondedOn: string; comment: string };

const signed = (n: number) => (n > 0 ? `+${n}` : String(n));
const latest = (l: Latest | null) => (l ? `${l.score} on ${formatDate(l.respondedOn)}` : '—');

/** The account page's survey answers: the account's NPS and CSAT over 12 months, each contact's latest, and a form to add one. */
export const SurveysCard: React.FC<{ accountId: string }> = ({ accountId }) => {
  const { role, can } = useRole();
  const { showToast } = useToast();
  const canWrite = can('accounts:write');
  const [detail, setDetail] = useState<SurveyDetail | null>(null);
  const [draft, setDraft] = useState<Draft | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  const load = useCallback(
    () =>
      apiJson<SurveyDetail>(`/contact-surveys/${encodeURIComponent(accountId)}`, role)
        // Anything without a summary (an old API, a stand-in) shows nothing rather than breaking the page
        .then((d) => setDetail(d?.summary && Array.isArray(d.contacts) && Array.isArray(d.responses) ? d : null))
        .catch(() => setDetail(null)),
    [accountId, role]
  );
  const reconnects = useReconnectCount();
  useEffect(() => {
    void load();
  }, [load, reconnects]);

  const run = async (work: () => Promise<SurveyDetail | void>, done: string, failed: string) => {
    if (busy) return false;
    setBusy(true);
    try {
      const result = await work();
      if (result?.summary) setDetail(result);
      else await load();
      setError('');
      showToast(done);
      return true;
    } catch (err) {
      setError(err instanceof Error ? err.message : failed);
      return false;
    } finally {
      setBusy(false);
    }
  };

  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!draft) return;
    const body = { contactId: draft.contactId, surveyType: draft.surveyType, score: Number(draft.score), respondedOn: draft.respondedOn, comment: draft.comment || null };
    if (await run(() => apiJson<SurveyDetail>(`/contact-surveys/${accountId}`, role, { method: 'POST', body }), 'Answer saved', "The answer wasn't saved.")) setDraft(null);
  };

  const remove = async (r: SurveyDetail['responses'][number]) => {
    if (!(await confirmDialog({ title: 'Delete survey answer?', message: `${r.contactName}'s ${r.surveyType} answer from ${formatDate(r.respondedOn)} will be deleted. This can't be undone.`, confirmLabel: 'Delete', danger: true }))) return;
    void run(() => apiJson<void>(`/contact-surveys/${accountId}/${r.id}`, role, { method: 'DELETE' }), 'Answer deleted', "It wasn't deleted.");
  };

  if (!detail) return null;
  const { summary } = detail;
  const patch = (p: Partial<Draft>) => setDraft((d) => (d ? { ...d, ...p } : d));
  const answered = detail.contacts.filter((c) => c.latestNps || c.latestCsat || c.suppressed);

  return (
    <div className="card" style={{ marginTop: 16 }}>
      <div className="card-header">
        <h3>NPS and CSAT</h3>
        {canWrite && !draft && detail.contacts.length > 0 && (
          <button type="button" className="btn" style={{ padding: '4px 9px', fontSize: 12 }}
            onClick={() => setDraft({ contactId: detail.contacts[0].contactId, surveyType: 'NPS', score: '', respondedOn: localDate(), comment: '' })}>
            Add answer
          </button>
        )}
      </div>
      <div className="card-body">
        {error && (
          <div className="alert-error" role="alert" style={{ marginBottom: 10 }}>
            {error}
          </div>
        )}
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12, marginBottom: 10 }}>
          <div>
            <div style={{ fontSize: 12.5, color: 'var(--muted)' }}>NPS, last 12 months</div>
            <div style={{ fontSize: 20, fontWeight: 600 }}>{summary.nps == null ? '—' : signed(summary.nps)}</div>
            <div style={{ fontSize: 12, color: 'var(--muted)' }}>
              {summary.npsResponses} answer{summary.npsResponses === 1 ? '' : 's'}: {summary.promoters} promoter{summary.promoters === 1 ? '' : 's'}, {summary.detractors} detractor{summary.detractors === 1 ? '' : 's'}
            </div>
          </div>
          <div>
            <div style={{ fontSize: 12.5, color: 'var(--muted)' }}>CSAT, last 12 months</div>
            <div style={{ fontSize: 20, fontWeight: 600 }}>{summary.csatAverage == null ? '—' : `${summary.csatAverage.toFixed(1)} of 5`}</div>
            <div style={{ fontSize: 12, color: 'var(--muted)' }}>
              {summary.csatResponses} answer{summary.csatResponses === 1 ? '' : 's'}
            </div>
          </div>
        </div>
        {draft && (
          <form onSubmit={save} style={{ marginBottom: 12 }}>
            <div className="form-grid">
              <div className="form-group full">
                <label htmlFor="survey-contact">Contact</label>
                <Combobox id="survey-contact" className="select" value={draft.contactId} onChange={(e) => patch({ contactId: e.target.value })}>
                  {detail.contacts.map((c) => (
                    <option key={c.contactId} value={c.contactId}>
                      {c.fullName}
                    </option>
                  ))}
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="survey-type">Survey</label>
                <Combobox id="survey-type" className="select" value={draft.surveyType} onChange={(e) => patch({ surveyType: e.target.value as SurveyType, score: '' })}>
                  <option value="NPS">NPS (0 to 10)</option>
                  <option value="CSAT">CSAT (1 to 5)</option>
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="survey-score">Score</label>
                <input id="survey-score" type="number" className="input" required step={1} min={draft.surveyType === 'NPS' ? 0 : 1} max={draft.surveyType === 'NPS' ? 10 : 5}
                  value={draft.score} onChange={(e) => patch({ score: e.target.value })} />
              </div>
              <div className="form-group">
                <label htmlFor="survey-date">Answered on</label>
                <input id="survey-date" type="date" className="input" required max={localDate()} value={draft.respondedOn} onChange={(e) => patch({ respondedOn: e.target.value })} />
              </div>
              <div className="form-group full">
                <label htmlFor="survey-comment">Comment</label>
                <textarea id="survey-comment" className="textarea" rows={2} maxLength={2000} value={draft.comment} onChange={(e) => patch({ comment: e.target.value })} />
              </div>
            </div>
            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
              <button type="button" className="btn" onClick={() => setDraft(null)}>
                Cancel
              </button>
              <button type="submit" className="btn btn-primary" disabled={busy}>
                {busy ? 'Saving...' : 'Save'}
              </button>
            </div>
          </form>
        )}
        {answered.length === 0 && <span style={{ color: 'var(--muted)' }}>No answers recorded yet.</span>}
        {answered.length > 0 && (
          <div className="table-wrap" role="region" aria-label="Survey answers" tabIndex={0}>
            <table className="data-table">
              <thead>
                <tr>
                  <th scope="col">Contact</th>
                  <th scope="col">Latest NPS</th>
                  <th scope="col">Latest CSAT</th>
                </tr>
              </thead>
              <tbody>
                {answered.map((c) => (
                  <tr key={c.contactId}>
                    <td>
                      {c.fullName}
                      {c.suppressed && (
                        <span className="pill" style={{ marginLeft: 6 }} title="Opted out of mailings: don't send them surveys">
                          Opted out
                        </span>
                      )}
                    </td>
                    <td>{latest(c.latestNps)}</td>
                    <td>{latest(c.latestCsat)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {detail.responses.length > 0 && (
          <details style={{ marginTop: 8 }}>
            <summary style={{ cursor: 'pointer', fontSize: 12.5 }}>Every answer ({detail.responses.length})</summary>
            <ul style={{ listStyle: 'none', padding: 0, margin: '6px 0 0', fontSize: 12.5 }}>
              {detail.responses.map((r) => (
                <li key={r.id} style={{ display: 'flex', gap: 6, alignItems: 'flex-start', padding: '3px 0' }}>
                  <span style={{ flex: 1 }}>
                    {formatDate(r.respondedOn)} · {r.contactName} · {r.surveyType} {r.score}
                    {r.source === 'Import' ? ' · imported' : ''}
                    {r.comment && <div style={{ color: 'var(--muted)', whiteSpace: 'pre-wrap' }}>{r.comment}</div>}
                  </span>
                  {can('accounts:delete') && (
                    <button type="button" className="btn-icon" aria-label={`Delete ${r.contactName}'s ${r.surveyType} answer from ${formatDate(r.respondedOn)}`} title="Delete" onClick={() => remove(r)}>
                      <Trash2 size={14} />
                    </button>
                  )}
                </li>
              ))}
            </ul>
          </details>
        )}
      </div>
    </div>
  );
};
