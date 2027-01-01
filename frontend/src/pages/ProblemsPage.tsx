import { doesWork } from '../data/people';
import React, { useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { ArrowLeft, Save, Search, Trash2, Layers, RotateCcw } from 'lucide-react';
import { apiJson, type ApiError } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { ProblemSummary, useProblemList } from '../data/problems';
import { MineToggle } from '../components/MineToggle';
import { SavedViews } from '../components/SavedViews';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { isMyProblem, useMe } from '../data/mine';
import { useListState } from '../hooks/useListState';
import { TableColumn } from '../utils/tableControls';
import { formatDate } from '../utils/localDate';
import { Combobox } from '../components/Combobox';
import { confirmDialog } from '../components/confirmDialog';
import { showThem } from '../utils/drill';
import { CopyButton } from '../components/CopyButton';
import { useSaveShortcut } from '../hooks/useSaveShortcut';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';

// Issue #485: problems (one issue hitting several customers) and the suggested groupings to accept or dismiss
// (GET/POST /api/problems...). Problems live in Sync only; nothing here is sent to ServiceNow.

const PROBLEM_STATUSES = ['Suspected', 'Investigating', 'Known error', 'Resolved'] as const;

interface SuggestionCase {
  id: string;
  caseNumber?: string | null;
  accountId?: string | null;
  accountName?: string | null;
  shortDescription?: string | null;
}

export interface ProblemSuggestion {
  id: string;
  rule: string;
  label: string;
  customerCount: number;
  cases: SuggestionCase[];
  /** Set when the suggestion is to link a case to this problem, instead of making a new one. */
  problemId?: string | null;
  alsoSeenAt?: number;
}

interface LinkedCase extends SuggestionCase {
  state: string;
  isActive: boolean;
  vendorName?: string | null;
  vendorCaseRef?: string | null;
}

export interface ProblemDetail {
  id: string;
  title: string;
  description: string;
  status: string;
  ownerUserId?: string | null;
  ownerName?: string | null;
  product?: string | null;
  rootCause: string;
  workaround: string;
  cases: LinkedCase[];
  vendorCases: LinkedCase[];
  customers: { id: string; name?: string | null; caseCount: number }[];
}

const EDITABLE = ['title', 'description', 'status', 'ownerUserId', 'product', 'rootCause', 'workaround'] as const;

/** A newer server copy of the same problem, with the fields the user has changed since `base` kept on top. */
const keepEdits = (draft: ProblemDetail | null, base: ProblemDetail | null, next: ProblemDetail): ProblemDetail => {
  if (!draft || !base || base.id !== next.id) return next;
  const edited = EDITABLE.filter((k) => draft[k] !== base[k]);
  return edited.length ? { ...next, ...Object.fromEntries(edited.map((k) => [k, draft[k]])) } : next;
};

const errorText = (err: unknown, fallback: string) => (err instanceof Error ? err.message : fallback);

const Suggestions: React.FC<{ problems: { id: string; title: string }[]; onChange: () => void }> = ({ problems, onChange }) => {
  const { role, can } = useRole();
  const { showToast } = useToast();
  const navigate = useNavigate();
  const reconnects = useReconnectCount();
  const [items, setItems] = useState<ProblemSuggestion[] | null>(null);
  const [reloads, setReloads] = useState(0);
  const [target, setTarget] = useState<Record<string, string>>({});
  const canWrite = can('cases:write');

  useEffect(() => {
    let live = true;
    apiJson<ProblemSuggestion[]>('/problems/suggestions', role)
      .then((r) => live && setItems(r))
      .catch(() => live && setItems([]));
    return () => {
      live = false;
    };
  }, [role, reconnects, reloads]);

  const act = async (work: () => Promise<unknown>, failed: string) => {
    try {
      await work();
      setReloads((n) => n + 1);
      onChange();
    } catch (err) {
      showToast(errorText(err, failed), 'error');
    }
  };

  const accept = (s: ProblemSuggestion) =>
    act(async () => {
      const problemId = target[s.id] || null;
      const res = await apiJson<{ problemId: string }>(`/problems/suggestions/${s.id}/accept`, role, { method: 'POST', body: { problemId } });
      if (!problemId) navigate(`/problems/${res.problemId}`);
    }, "The suggestion wasn't accepted.");

  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header">
        <h3>Suggested problems</h3>
        {canWrite && (
          <button
            type="button"
            className="btn"
            onClick={() =>
              act(async () => {
                await apiJson('/problems/suggestions/refresh', role, { method: 'POST' });
                showToast('Looked again for problems');
              }, "Couldn't look for problems.")
            }
          >
            Look again
          </button>
        )}
      </div>
      <div className="card-body">
        <p className="page-desc">
          Open cases from the last 30 days, across two or more customers, with similar short descriptions, the same category or the same
          error. The automation engine looks every hour. Accept one to make it a problem, or dismiss it: a dismissed group comes back only if a
          new case joins it. A single case that looks like an existing problem, or like a resolved one coming back, is listed too.
        </p>
        {items === null ? (
          <p>Loading suggestions…</p>
        ) : items.length === 0 ? (
          <p className="page-desc">Nothing to suggest right now.</p>
        ) : (
          items.map((s) => (
            <div key={s.id} className="card" style={{ marginBottom: 8 }}>
              <div className="card-body">
                <p style={{ margin: '0 0 6px' }}>
                  <span className="badge badge-gray">{s.rule}</span> <strong>{s.label}</strong> · {s.customerCount} customer{s.customerCount === 1 ? '' : 's'}
                </p>
                <ul style={{ margin: '0 0 8px', paddingLeft: 18 }}>
                  {s.cases.map((c) => (
                    <li key={c.id}>
                      <Link className="table-link" to={`/cases/${c.id}`}>{c.caseNumber}</Link> {c.accountName}: {c.shortDescription}
                    </li>
                  ))}
                </ul>
                {canWrite && (
                  <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                    {!s.problemId && (
                    <>
                    <label htmlFor={`target-${s.id}`}>Accept as</label>
                    <Combobox id={`target-${s.id}`} value={target[s.id] ?? ''} onChange={(e) => setTarget({ ...target, [s.id]: e.target.value })}>
                      <option value="">A new problem</option>
                      {problems.map((p) => (
                        <option key={p.id} value={p.id}>Add to: {p.title}</option>
                      ))}
                    </Combobox>
                    </>
                    )}
                    <button type="button" className="btn btn-sm btn-primary" onClick={() => void accept(s)}>{s.problemId ? 'Link to this problem' : 'Accept'}</button>
                    <button
                      type="button"
                      className="btn btn-sm"
                      onClick={() => act(() => apiJson(`/problems/suggestions/${s.id}/dismiss`, role, { method: 'POST' }), "The suggestion wasn't dismissed.")}
                    >
                      Dismiss
                    </button>
                  </div>
                )}
              </div>
            </div>
          ))
        )}
      </div>
    </div>
  );
};

const problemColumns: TableColumn<ProblemSummary>[] = [
  { key: 'title', label: 'Problem', value: (p) => p.title },
  { key: 'status', label: 'Status', value: (p) => p.status },
  { key: 'owner', label: 'Owner', value: (p) => p.ownerName },
  { key: 'product', label: 'Product or platform', value: (p) => p.product },
  { key: 'customers', label: 'Customers', value: (p) => p.customerCount, type: 'number' },
  { key: 'cases', label: 'Cases', value: (p) => p.caseCount, type: 'number' },
  { key: 'updated', label: 'Updated', value: (p) => p.updatedAt, type: 'date' },
];

export const ProblemsPage: React.FC = () => {
  const { role, can } = useRole();
  const { showToast } = useToast();
  const navigate = useNavigate();
  const [reloads, setReloads] = useState(0);
  // A new query string reloads the list after a suggestion is accepted
  const problems = useProblemList(`?v=${reloads}`);
  const [title, setTitle] = useState('');
  const [search, setSearch] = useListState('problems.search', '');
  const [mineOnly, setMineOnly] = useListState('problems.mineOnly', false);
  const me = useMe();
  const hasFilters = search.trim() !== '' || mineOnly;
  const clearFilters = () => {
    setSearch('');
    setMineOnly(false);
  };
  const filtered = (problems ?? []).filter(
    (p) => p.title.toLowerCase().includes(search.trim().toLowerCase()) && (!mineOnly || isMyProblem(me, p))
  );
  const table = useTableControls(filtered, problemColumns, null, 'problems');

  const create = async (e: React.FormEvent) => {
    e.preventDefault();
    try {
      const made = await apiJson<ProblemDetail>('/problems', role, { method: 'POST', body: { title } });
      navigate(`/problems/${made.id}`);
    } catch (err) {
      showToast(errorText(err, "The problem wasn't created."), 'error');
    }
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Problems</h1>
          <p className="page-desc">Issues affecting several customers at once, with their linked customer and vendor cases.</p>
        </div>
        {can('cases:write') && (
          <form onSubmit={create} style={{ display: 'flex', gap: 8 }}>
            <label htmlFor="new-problem-title" className="sr-only">New problem title</label>
            <input id="new-problem-title" className="input" placeholder="New problem title" maxLength={200} value={title} onChange={(e) => setTitle(e.target.value)} />
            <button type="submit" className="btn btn-primary" disabled={!title.trim()}>New problem</button>
          </form>
        )}
      </div>
      <Suggestions problems={problems ?? []} onChange={() => setReloads((n) => n + 1)} />
      <div className="card">
        <div className="card-body">
          {problems === null ? (
            <p>Loading problems…</p>
          ) : problems.length === 0 ? (
            <div className="empty-state">
              <Layers size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
              <p>No problems yet.</p>
            </div>
          ) : (
            <>
              <div className="toolbar">
                <div className="toolbar-left">
                  <div className="search-box">
                    <Search size={16} strokeWidth={1.5} aria-hidden="true" />
                    <input
                      className="input"
                      aria-label="Search problems by title"
                      placeholder="Search problems"
                      value={search}
                      onChange={(e) => setSearch(e.target.value)}
                    />
                  </div>
                  <FiltersToggle table={table} />
                  <MineToggle id="my-problems" label="My problems" checked={mineOnly} onChange={setMineOnly} />
                  <SavedViews
                    page="problems"
                    current={{ search, mineOnly, columns: table.filters, sort: table.sort }}
                    onApply={(v) => {
                      setSearch(v.search);
                      setMineOnly(v.mineOnly);
                      table.restore(v.columns, v.sort);
                    }}
                  />
                  {hasFilters && (
                    <button type="button" className="btn" onClick={clearFilters}>
                      Clear filters
                    </button>
                  )}
                </div>
                <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
                  Showing {table.rows.length} of {problems.length} problems
                </span>
              </div>
              {filtered.length === 0 ? (
                <div className="empty-state">
                  <p>No problems match your current search or filters.</p>
                  <button type="button" className="btn" onClick={clearFilters}>
                    Clear filters
                  </button>
                </div>
              ) : (
                <div className="table-wrap">
                  <table className="data-table">
                    <SortFilterHead table={table} />
                    <tbody>
                      {table.rows.map((p) => (
                        <tr key={p.id}>
                          <td><Link className="table-link" to={`/problems/${p.id}`}>{p.title}</Link></td>
                          <td>{p.status}</td>
                          <td>{p.ownerName ?? ''}</td>
                          <td>{p.product ?? ''}</td>
                          <td>
                            {p.customerCount > 0 ? (
                              <Link className="table-link" to={`/problems/${p.id}`} aria-label={showThem(p.customerCount, `customers affected by ${p.title}`)}>
                                {p.customerCount}
                              </Link>
                            ) : 0}
                          </td>
                          <td>
                            {p.caseCount + p.vendorCaseCount > 0 ? (
                              <Link className="table-link" to={`/problems/${p.id}`} aria-label={`${p.caseCount}${p.vendorCaseCount > 0 ? ` (+${p.vendorCaseCount} vendor)` : ''} — ${showThem(p.caseCount + p.vendorCaseCount, `cases linked to ${p.title}`)}`}>
                                {p.caseCount}{p.vendorCaseCount > 0 ? ` (+${p.vendorCaseCount} vendor)` : ''}
                              </Link>
                            ) : 0}
                          </td>
                          <td className="mono-id">{formatDate(p.updatedAt)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </>
          )}
        </div>
      </div>
    </div>
  );
};

const CaseTable: React.FC<{ rows: LinkedCase[]; onUnlink?: (c: LinkedCase) => void; vendor?: boolean }> = ({ rows, onUnlink, vendor }) =>
  rows.length === 0 ? (
    <p className="page-desc">{vendor ? 'No vendor cases linked.' : 'No customer cases linked.'}</p>
  ) : (
    <div className="table-wrap">
      <table className="data-table">
        <thead>
          <tr>
            <th scope="col">Case</th>
            <th scope="col">{vendor ? 'Vendor reference' : 'Customer'}</th>
            <th scope="col">Short description</th>
            <th scope="col">State</th>
            {onUnlink && <th scope="col"><span className="sr-only">Unlink</span></th>}
          </tr>
        </thead>
        <tbody>
          {rows.map((c) => (
            <tr key={c.id}>
              <td><Link className="table-link" to={`/cases/${c.id}`}>{c.caseNumber}</Link></td>
              <td>{vendor ? [c.vendorName, c.vendorCaseRef].filter(Boolean).join(' ') : c.accountName}</td>
              <td>{c.shortDescription}</td>
              <td>{c.state}</td>
              {onUnlink && (
                <td><button type="button" className="btn btn-sm" onClick={() => onUnlink(c)}>Unlink</button></td>
              )}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );

export const ProblemDetailPage: React.FC = () => {
  const { id = '' } = useParams();
  const { role, can } = useRole();
  const { users, cases } = useSamSyncData();
  const { showToast } = useToast();
  const navigate = useNavigate();
  const reconnects = useReconnectCount();
  const [problem, setProblem] = useState<ProblemDetail | null>(null);
  const [draft, setDraft] = useState<ProblemDetail | null>(null);
  const [failed, setFailed] = useState(false);
  const [caseNumber, setCaseNumber] = useState('');
  const canWrite = can('cases:write');
  const canDelete = can('cases:delete');

  const server = useRef<ProblemDetail | null>(null);
  // `replace` after a save; every other new copy keeps the edits that aren't saved yet
  const show = (next: ProblemDetail, replace = false) => {
    const base = server.current;
    server.current = next;
    setProblem(next);
    setDraft((d) => (replace ? next : keepEdits(d, base, next)));
  };

  const loadedId = useRef('');
  useEffect(() => {
    let live = true;
    apiJson<ProblemDetail>(`/problems/${encodeURIComponent(id)}`, role)
      .then((p) => {
        if (!live) return;
        loadedId.current = id;
        setFailed(false);
        show(p);
      })
      .catch((e: ApiError) => {
        if (!live) return;
        // A failed reload must not take away the form and its unsaved edits
        if (e.status !== 404 && loadedId.current === id) showToast("The problem couldn't be refreshed.", 'error');
        else setFailed(true);
      });
    return () => {
      live = false;
    };
  }, [id, role, reconnects, showToast]);

  const dirty = !!problem && !!draft && draft !== problem;
  useUnsavedWarning(dirty);
  const base = `/problems/${encodeURIComponent(id)}`;
  const send = async (path: string, method: 'POST' | 'PUT' | 'DELETE', body: unknown, failedText: string, done?: string) => {
    try {
      show(await apiJson<ProblemDetail>(path, role, { method, body }), method === 'PUT');
      if (done) showToast(done);
    } catch (err) {
      showToast(errorText(err, failedText), 'error');
    }
  };
  const saveDraft = () => {
    if (!draft) return;
    const { title, description, status, ownerUserId, product, rootCause, workaround } = draft;
    void send(base, 'PUT', { title, description, status, ownerUserId: ownerUserId || null, product, rootCause, workaround }, "The problem wasn't saved.", 'Saved');
  };
  useSaveShortcut(dirty && canWrite && !!draft?.title.trim(), saveDraft);

  if (failed) {
    return (
      <div className="card">
        <div className="card-body">
          <h3>Problem not found</h3>
          <Link className="btn" to="/problems"><ArrowLeft size={14} /> Back to Problems</Link>
        </div>
      </div>
    );
  }
  if (!problem || !draft) return <p>Loading problem…</p>;

  const field = (key: 'title' | 'product' | 'description' | 'rootCause' | 'workaround') => ({
    value: draft[key] ?? '',
    disabled: !canWrite,
    onChange: (e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => setDraft({ ...draft, [key]: e.target.value }),
  });

  const save = (e: React.FormEvent) => {
    e.preventDefault();
    saveDraft();
  };

  const linkCase = (e: React.FormEvent) => {
    e.preventDefault();
    const found = cases.find((c) => c.caseNumber.toLowerCase() === caseNumber.trim().toLowerCase());
    if (!found) {
      showToast(`No case ${caseNumber.trim()} found.`, 'error');
      return;
    }
    setCaseNumber('');
    void send(`${base}/cases`, 'POST', { caseId: found.id }, "The case wasn't linked.", `Linked ${found.caseNumber}`);
  };

  const unlink = canDelete
    ? async (c: LinkedCase) => {
        if (!(await confirmDialog({ title: 'Unlink case?', message: `${c.caseNumber} will be unlinked from this problem. The case itself stays as it is.`, confirmLabel: 'Unlink case' }))) return;
        void send(`${base}/cases/${c.id}`, 'DELETE', undefined, "The case wasn't unlinked.", `Unlinked ${c.caseNumber}`);
      }
    : undefined;

  const remove = async () => {
    if (!(await confirmDialog({ title: 'Delete problem?', message: `${problem.title} will be deleted. Its cases stay as they are. This can't be undone.`, confirmLabel: 'Delete problem', danger: true }))) return;
    try {
      await apiJson(base, role, { method: 'DELETE' });
      navigate('/problems');
    } catch (err) {
      showToast(errorText(err, "The problem wasn't deleted."), 'error');
    }
  };

  return (
    <div>
      <Link className="breadcrumb-link" to="/problems"><ArrowLeft size={15} /> Problems</Link>
      <div className="page-header">
        <div>
          <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
            <h1>{problem.title}</h1>
            <CopyButton value={window.location.href} label="Copy link to this problem" />
          </div>
          <p className="page-desc">
            {problem.status} · affects {problem.customers.length} customer{problem.customers.length === 1 ? '' : 's'}
          </p>
        </div>
        {canDelete && (
          <button type="button" className="btn" onClick={() => void remove()}><Trash2 size={14} /> Delete</button>
        )}
      </div>

      <form className="card" onSubmit={save} style={{ marginBottom: 16 }}>
        <div className="card-body">
          <div className="form-grid">
            <div className="form-group">
              <label htmlFor="problem-title">Title</label>
              <input id="problem-title" required maxLength={200} {...field('title')} />
            </div>
            <div className="form-group">
              <label htmlFor="problem-status">Status</label>
              <Combobox id="problem-status" value={draft.status} disabled={!canWrite} onChange={(e) => setDraft({ ...draft, status: e.target.value })}>
                {PROBLEM_STATUSES.map((s) => <option key={s}>{s}</option>)}
              </Combobox>
            </div>
            <div className="form-group">
              <label htmlFor="problem-owner">Owner</label>
              <Combobox id="problem-owner" value={draft.ownerUserId ?? ''} disabled={!canWrite} onChange={(e) => setDraft({ ...draft, ownerUserId: e.target.value })}>
                <option value="">No owner</option>
                {users.filter((u) => (u.isActive && doesWork(u, 'problems')) || u.id === draft.ownerUserId).map((u) => <option key={u.id} value={u.id}>{u.fullName}</option>)}
              </Combobox>
            </div>
            <div className="form-group">
              <label htmlFor="problem-product">Product or platform</label>
              <input id="problem-product" maxLength={200} {...field('product')} />
            </div>
          </div>
          <div className="form-group">
            <label htmlFor="problem-description">Description</label>
            <textarea id="problem-description" rows={3} maxLength={8000} {...field('description')} />
          </div>
          <div className="form-group">
            <label htmlFor="problem-root-cause">Root cause</label>
            <textarea id="problem-root-cause" rows={2} maxLength={8000} {...field('rootCause')} />
          </div>
          <div className="form-group">
            <label htmlFor="problem-workaround">Workaround</label>
            <textarea id="problem-workaround" rows={2} maxLength={8000} {...field('workaround')} />
          </div>
          {canWrite && (
            <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
              <button type="submit" className="btn btn-primary" disabled={!dirty}><Save size={14} /> Save</button>
              <button type="button" className="btn" disabled={!dirty} onClick={() => setDraft(problem)}><RotateCcw size={14} /> Discard</button>
              {dirty && <span className="badge badge-amber">Unsaved Changes</span>}
            </div>
          )}
        </div>
      </form>

      <div className="card" style={{ marginBottom: 16 }}>
        <div className="card-header"><h3>Affected customers</h3></div>
        <div className="card-body">
          {problem.customers.length === 0 ? (
            <p className="page-desc">Link customer cases to see who is affected.</p>
          ) : (
            <ul style={{ margin: 0, paddingLeft: 18 }}>
              {problem.customers.map((c) => (
                <li key={c.id}>
                  <Link className="table-link" to={`/accounts/${c.id}`}>{c.name}</Link> ({c.caseCount} case{c.caseCount === 1 ? '' : 's'})
                </li>
              ))}
            </ul>
          )}
        </div>
      </div>

      <div className="card" style={{ marginBottom: 16 }}>
        <div className="card-header">
          <h3>Linked cases</h3>
          {canWrite && (
            <form onSubmit={linkCase} style={{ display: 'flex', gap: 8 }}>
              <label htmlFor="problem-link-case" className="sr-only">Case number to link</label>
              <input id="problem-link-case" className="input" placeholder="Case number" value={caseNumber} onChange={(e) => setCaseNumber(e.target.value)} />
              <button type="submit" className="btn" disabled={!caseNumber.trim()}>Link case</button>
            </form>
          )}
        </div>
        <div className="card-body">
          <CaseTable rows={problem.cases} onUnlink={unlink} />
          <h4>Vendor cases</h4>
          <CaseTable rows={problem.vendorCases} onUnlink={unlink} vendor />
        </div>
      </div>
    </div>
  );
};
