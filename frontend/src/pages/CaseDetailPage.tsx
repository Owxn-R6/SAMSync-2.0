import { HelpTip } from '../components/HelpTip';
import React, { useEffect, useState } from 'react';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { ArrowLeft, Link2, PhoneCall, RotateCcw, Save, Send, Trash2, X } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useRecordNotes, useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { SupportCase } from '../types';
import { CommentThread } from '../components/CommentThread';
import { PersonPicker } from '../components/PersonPicker';
import { useRecordDraft } from '../components/useRecordDraft';
import { LogActivityDialog } from '../components/LogActivityDialog';
import { CopyButton } from '../components/CopyButton';
import { CaseAiSummaryPanel } from '../components/CaseAiSummaryPanel';
import { ProblemBadges, ProblemMatchBanner } from '../components/ProblemBadges';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { caseRaisedVia, isClosedState, linkedCases } from '../data/caseColumns';
import { caseSync } from '../data/caseSync';
import { Combobox } from '../components/Combobox';
import { confirmDialog } from '../components/confirmDialog';
import { formatDateTime } from '../utils/localDate';

// ServiceNow's field names as the preview shows them (KEEP IN STEP with ServiceNowCaseFields.From)
const SERVICENOW_LABELS: Record<string, string> = {
  short_description: 'Short description',
  description: 'Description',
  account: 'Account',
  contact: 'Contact',
  category: 'Category',
  subcategory: 'Subcategory',
  priority: 'Priority',
  state: 'State',
  assignment_group: 'Assignment group',
  assigned_to: 'Assigned to',
  u_customer_ref: 'Customer reference',
  close_notes: 'Close notes',
};
const fieldLabel = (field: string) => SERVICENOW_LABELS[field] ?? field;

export const CaseDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const { can, role } = useRole();
  const [categories, setCategories] = useState<{ category: string; subcategories: string[] }[]>([]);
  const reconnects = useReconnectCount();
  useEffect(() => {
    // Issue #141: the fixed support category list, shared with the AI summary.
    apiJson<{ category: string; subcategories: string[] }[]>('/cases/categories', role)
      .then(setCategories)
      .catch(() => setCategories([]));
  }, [role, reconnects]);
  const { showToast } = useToast();
  const navigate = useNavigate();
  const { cases, accounts, projects, updateCase, deleteCase, setCaseLink, notes, addNote, deleteNote, loadClosedCases, allCasesLoaded } =
    useSamSyncData();
  useRecordNotes('Case', [id]);

  const source = cases.find((c) => c.id === id);
  const { draft, setDraft, dirty, setDirty, markSaved, changedElsewhere } = useRecordDraft(source);
  useUnsavedWarning(dirty);
  const [savedNotice, setSavedNotice] = useState(false);
  const [lookedUp, setLookedUp] = useState(false);
  const [linkNumber, setLinkNumber] = useState('');
  const [logging, setLogging] = useState(false);
  const [preview, setPreview] = useState<{ caseId: string; payload: Record<string, string>; missing: string[]; unmapped?: string[]; groupNote?: string | null }>();

  // A case closed long ago isn't in the regular load, so look through the older ones before saying it doesn't exist.
  const missing = !source;
  useEffect(() => {
    if (missing && !allCasesLoaded) {
      void loadClosedCases()
        .catch(() => {})
        .finally(() => setLookedUp(true));
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per missing case
  }, [id, missing]);


  const canWrite = can('cases:write');
  const canDelete = can('cases:delete');
  // Unlinking is a delete, and CJT never delete (KEEP IN STEP with CaseLinksDelete in AuthorizationPolicies.cs)
  const canUnlink = canWrite && role !== 'CJT';
  // A synced case's source decides the tick: Flexera cases are always vendor cases, and a case from or linked to
  // ServiceNow can't be one. KEEP IN STEP with CaseRules.VendorTickLocked in backend/SamSync.Api/Data/CaseRules.cs
  const vendorLocked =
    source?.caseSource === 'Flexera' || source?.caseSource === 'ServiceNow' || !!source?.serviceNowId;

  // Issue #693: what a sync writes over is read-only, shows the saved value and is saved as it is.
  const synced = source ? caseSync(source) : { state: false, assignee: false };
  const syncHint = synced.assignee ? 'Managed in ServiceNow' : 'Managed by Flexera';

  // Declared before the not-found return below so the hooks run in the same order on every render.
  const handleSave = async () => {
    if (!canWrite || !draft) return;
    const acc = accounts.find((a) => a.id === draft.accountId);
    try {
      await updateCase({
        ...draft,
        accountName: acc?.name ?? draft.accountName,
        ...(source && synced.state && { state: source.state, isActive: source.isActive }),
        ...(source && synced.assignee && { assignedUserId: source.assignedUserId, assignedUser: source.assignedUser }),
      });
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to save case.', 'error');
      return;
    }
    markSaved(draft);
    setSavedNotice(true);
    showToast(`Saved case ${draft.caseNumber}`);
  };

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's' && dirty && canWrite) {
        e.preventDefault();
        void handleSave();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  });

  if (!source || !draft) {
    return (
      <div className="card">
        <div className="card-body">
          <h3>{source || (!allCasesLoaded && !lookedUp) ? 'Loading case…' : 'Case not found'}</h3>
          <Link className="btn" to="/cases">
            <ArrowLeft size={14} /> Back to Cases
          </Link>
        </div>
      </div>
    );
  }

  const patch = (fields: Partial<SupportCase>) => {
    setDraft((prev) => (prev ? { ...prev, ...fields } : prev));
    setDirty(true);
    setSavedNotice(false);
  };

  const handleDelete = async () => {
    // A synced case stays deleted: the sync updates the archived row instead of bringing it back.
    if (!(await confirmDialog({ title: 'Delete case?', message: `Case ${source.caseNumber} will no longer show in Sync. You can't undo this in Sync.`, confirmLabel: 'Delete case', danger: true }))) return;
    try {
      await deleteCase(source.id);
      showToast(`Deleted case ${source.caseNumber}`);
      navigate('/cases');
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Unable to delete the case.', 'error');
    }
  };

  const handleRaise = async () => {
    try {
      const res = await apiJson<{ payload: Record<string, string>; missing: string[]; unmapped?: string[]; groupNote?: string | null }>(
        `/cases/${encodeURIComponent(source.id)}/servicenow/raise`, role, { method: 'POST' });
      setPreview({ ...res, caseId: source.id });
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Unable to prepare the ServiceNow case.', 'error');
    }
  };

  const otherKind = source.isVendorCase ? 'customer' : 'vendor';
  const handleLink = async (other: SupportCase, linked: boolean) => {
    try {
      await setCaseLink(source.id, other.id, linked);
      if (linked) setLinkNumber('');
      showToast(`${linked ? 'Linked' : 'Unlinked'} ${otherKind} case ${other.caseNumber}`);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Unable to change the link.', 'error');
    }
  };
  const linkTarget = () => {
    const number = linkNumber.trim().toLowerCase();
    return cases.find((c) => c.id !== source.id && c.isVendorCase !== source.isVendorCase && c.caseNumber.toLowerCase() === number);
  };

  const handleDiscard = () => {
    setDraft({ ...source });
    setDirty(false);
    setSavedNotice(false);
    showToast('Discarded unsaved case changes', 'info');
  };

  return (
    <div>
      <div className="record-command-bar">
        <div className="breadcrumb-row">
          <Link className="breadcrumb-link" to="/cases">
            <ArrowLeft size={15} /> Cases
          </Link>
          <span style={{ color: 'var(--muted)' }}>/</span>
          <h1 className="record-title">{draft.caseNumber}</h1>
          <CopyButton value={draft.caseNumber} label="Copy case number" />
          {/* State is the status. A synced case can be closed while its State says otherwise, so only that is flagged. */}
          {!draft.isActive && !isClosedState(draft.state) && <span className="badge badge-gray">Closed</span>}
          {draft.isVendorCase && <span className="badge badge-amber">Vendor Case</span>}
          <ProblemBadges caseId={source.id} />
          <span className="badge badge-gray" title="Where this case was raised">Raised via {caseRaisedVia(draft)}</span>
          <HelpTip field="raisedVia" />
          {dirty && <span className="badge badge-amber">Unsaved Changes</span>}
          {changedElsewhere && (
            <span className="badge badge-red" role="status" title="Someone else or a sync updated this record. Saving will overwrite their change; Discard shows it.">
              Changed elsewhere
            </span>
          )}
          {savedNotice && !dirty && <span className="badge badge-green">Saved</span>}
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          {canWrite && !source.isVendorCase && !source.serviceNowId && source.caseSource !== 'ServiceNow' && (
            <button className="btn" disabled={dirty} onClick={handleRaise} title={dirty ? 'Save the case first.' : 'Preview the ServiceNow case. Nothing is sent.'}>
              <Send size={14} /> Preview ServiceNow case
            </button>
          )}
          {can('accounts:write') && source.accountId && (
            <button type="button" className="btn" onClick={() => setLogging(true)}>
              <PhoneCall size={14} /> Log activity
            </button>
          )}
          {canDelete && (
            <button className="btn btn-danger" onClick={handleDelete} title="Delete this case. Admins and Leads only.">
              <Trash2 size={14} /> Delete
            </button>
          )}
          <button className="btn" disabled={!dirty} onClick={handleDiscard}>
            <RotateCcw size={14} /> Discard
          </button>
          <button className="btn btn-primary" disabled={!canWrite || !dirty} onClick={handleSave}>
            <Save size={14} /> Save
          </button>
        </div>
      </div>

      <ProblemMatchBanner caseId={source.id} />

      {logging && <LogActivityDialog accountId={source.accountId} link={{ caseId: source.id }} onClose={() => setLogging(false)} />}

      {preview?.caseId === source.id && (
        <div className="card" style={{ marginBottom: 16 }} role="status">
          <div className="card-header">
            <h3>ServiceNow case preview</h3>
            <span className="badge badge-amber">Not sent: sending disabled</span>
          </div>
          <div className="card-body">
            <p>This is a preview only. Nothing has been sent to ServiceNow.</p>
            {preview.missing.length > 0 && <p>No value for: {preview.missing.map(fieldLabel).join(', ')}</p>}
            {preview.groupNote && <p>{preview.groupNote}</p>}
          {!!preview.unmapped?.length && <p>No ServiceNow code for (the label is used): {preview.unmapped.map((u) => u.replace(/^\w+/, fieldLabel)).join(', ')}</p>}
            <dl>
              {Object.entries(preview.payload).map(([field, value]) => (
                <React.Fragment key={field}>
                  <dt style={{ color: 'var(--muted)' }}>{fieldLabel(field)}</dt>
                  <dd style={{ margin: '0 0 8px', whiteSpace: 'pre-wrap' }}>{value}</dd>
                </React.Fragment>
              ))}
            </dl>
          </div>
        </div>
      )}

      <div className="card">
        <div className="card-header">
          <h3>Case Details</h3>
        </div>
        <div className="card-body">
          <div className="form-grid">
            <div className="form-group" style={{ justifyContent: 'flex-end' }}>
              <label
                style={{ display: 'flex', alignItems: 'center', gap: 8 }}
                title={
                  vendorLocked
                    ? draft.isVendorCase
                      ? 'Flexera cases come from the vendor, so they are always vendor cases.'
                      : 'This case is in ServiceNow, so it can\'t be a vendor case.'
                    : 'A case raised with a vendor. It has no ServiceNow ID and is never sent to ServiceNow.'
                }
              >
                <input
                  type="checkbox"
                  disabled={!canWrite || vendorLocked}
                  checked={draft.isVendorCase}
                  onChange={(e) => patch({ isVendorCase: e.target.checked })}
                />
                Is Vendor Case
              </label>
              <HelpTip field="vendorCase" />
            </div>
            {/* ServiceNow ID hidden for now (ServiceNow test). The sync still saves it. */}
            <div className="form-group">
              <label htmlFor="case-customer">Customer</label>
              <Combobox
                id="case-customer"
                className="select"
                disabled={!canWrite}
                value={draft.accountId ?? ''}
                onChange={(e) => patch({ accountId: e.target.value })}
              >
                {/* Without this, an unmapped case showed the first account in the list as its customer */}
                {!draft.accountId && <option value="">Not mapped</option>}
                {accounts.map((a) => (
                  <option key={a.id} value={a.id}>
                    {a.name}
                  </option>
                ))}
              </Combobox>
            </div>
            {source.consultancyProjectId && (
              <div className="form-group">
                <span style={{ fontWeight: 600, fontSize: 13 }}>Consultancy Project</span>
                <Link to={`/consultancy/${source.consultancyProjectId}`} className="table-link">
                  {projects.find((p) => p.id === source.consultancyProjectId)?.projectName ?? 'Open project'}
                </Link>
              </div>
            )}
            <div className="form-group">
              <label htmlFor="case-contact">Contact</label>
              <input id="case-contact"
                className="input"
                disabled={!canWrite}
                value={draft.contactName}
                onChange={(e) => patch({ contactName: e.target.value })}
              />
            </div>
            <div className="form-group">
              <div className="label-row"><label htmlFor="case-assigned-user">Assigned User</label><HelpTip field="snowAssignee" /></div>
              <PersonPicker kind="cases" id="case-assigned-user"
                disabled={!canWrite || synced.assignee}
                userId={(synced.assignee ? source : draft).assignedUserId}
                name={(synced.assignee ? source : draft).assignedUser}
                onChange={(assignedUserId, assignedUser) => patch({ assignedUserId: assignedUserId || null, assignedUser })}
              />
              {synced.assignee && <small style={{ color: 'var(--muted)' }}>{syncHint}</small>}
            </div>
            <div className="form-group">
              <div className="label-row"><label htmlFor="case-priority">Priority</label><HelpTip field="priority" /></div>
              <Combobox id="case-priority"
                className="select"
                disabled={!canWrite}
                value={draft.priority}
                onChange={(e) => patch({ priority: e.target.value as SupportCase['priority'] })}
              >
                {!['P1', 'P2', 'P3', 'P4'].includes(draft.priority) && (
                  <option value={draft.priority}>{draft.priority}</option>
                )}
                <option value="P1">P1</option>
                <option value="P2">P2</option>
                <option value="P3">P3</option>
                <option value="P4">P4</option>
              </Combobox>
            </div>
            <div className="form-group">
              <div className="label-row"><label htmlFor="case-state">State</label><HelpTip field="snowState" /></div>
              <Combobox id="case-state"
                className="select"
                disabled={!canWrite || synced.state}
                value={(synced.state ? source : draft).state}
                onChange={(e) => {
                  const state = e.target.value as SupportCase['state'];
                  // Only a change of State moves the case in or out of the open lists.
                  patch({ state, isActive: !isClosedState(state) });
                }}
              >
                {!['Open', 'Awaiting Customer', 'Resolved', 'Closed'].includes((synced.state ? source : draft).state) && (
                  <option value={(synced.state ? source : draft).state}>{(synced.state ? source : draft).state}</option>
                )}
                <option value="Open">Open</option>
                <option value="Awaiting Customer">Awaiting Customer</option>
                <option value="Resolved">Resolved</option>
                <option value="Closed">Closed</option>
              </Combobox>
              {synced.state && <small style={{ color: 'var(--muted)' }}>{syncHint}</small>}
            </div>
            <div className="form-group">
              <label htmlFor="case-category">Category</label>
              <Combobox
                id="case-category"
                className="input"
                disabled={!canWrite}
                value={draft.category ?? ''}
                onChange={(e) => {
                  const picked = categories.find((c) => c.category === e.target.value);
                  patch({ category: e.target.value, subcategory: picked?.subcategories[0] ?? '' });
                }}
              >
                <option value="">None</option>
                {draft.category && !categories.some((c) => c.category === draft.category) && (
                  <option value={draft.category}>{draft.category}</option>
                )}
                {categories.map((c) => (
                  <option key={c.category} value={c.category}>
                    {c.category}
                  </option>
                ))}
              </Combobox>
              {draft.categorySetBy && (
                <small style={{ color: 'var(--muted)' }}>
                  {draft.categorySetBy === 'AI' ? 'Chosen by the AI summary. Change it to override.' : 'Set by a user. The AI won\'t change it.'}
                </small>
              )}
            </div>
            <div className="form-group">
              <label htmlFor="case-subcategory">Subcategory</label>
              <Combobox
                id="case-subcategory"
                className="input"
                disabled={!canWrite || !draft.category}
                value={draft.subcategory ?? ''}
                onChange={(e) => patch({ subcategory: e.target.value })}
              >
                {(categories.find((c) => c.category === draft.category)?.subcategories ?? [draft.subcategory ?? '']).map((s) => (
                  <option key={s} value={s}>
                    {s || 'None'}
                  </option>
                ))}
              </Combobox>
            </div>
            <div className="form-group full">
              <label htmlFor="case-short-description">Short Description</label>
              <input id="case-short-description"
                className="input"
                disabled={!canWrite}
                value={draft.shortDescription}
                onChange={(e) => patch({ shortDescription: e.target.value })}
              />
            </div>
            <div className="form-group full">
              <label htmlFor="case-description">Description</label>
              <textarea id="case-description"
                className="textarea"
                rows={3}
                disabled={!canWrite}
                value={draft.description ?? ''}
                onChange={(e) => patch({ description: e.target.value })}
              />
            </div>
            <div className="form-group full">
              <label htmlFor="case-close-notes">Close Notes</label>
              <textarea id="case-close-notes"
                className="textarea"
                rows={3}
                disabled={!canWrite}
                value={draft.closeNotes}
                onChange={(e) => patch({ closeNotes: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="case-vendor-reference">Vendor Reference</label>
              <input id="case-vendor-reference" className="input" disabled value={draft.customerReference ?? ''} placeholder="Not raised with a vendor" />
            </div>
            {/* Issue #484: the cases on the other side of the vendor link. Stored only in Sync: nothing goes to ServiceNow or Flexera. */}
            <div className="form-group full" aria-labelledby="case-linked-cases">
              <label id="case-linked-cases">{source.isVendorCase ? 'Customer Cases' : 'Vendor Cases'}</label>
              {linkedCases(source, cases).map(({ linked, manual }) => (
                <div key={linked.id} style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13 }}>
                  <Link to={`/cases/${linked.id}`} className="table-link">
                    {linked.caseNumber}
                  </Link>
                  <span style={{ color: 'var(--muted)' }}>
                    {[linked.accountName, linked.shortDescription, linked.state].filter(Boolean).join(' · ')}
                    {manual ? ' · linked by hand' : ' · from the Vendor Reference'}
                  </span>
                  {manual && canUnlink && (
                    <button type="button" className="btn" onClick={() => void handleLink(linked, false)} aria-label={`Unlink ${linked.caseNumber}`}>
                      <X size={12} /> Unlink
                    </button>
                  )}
                </div>
              ))}
              {linkedCases(source, cases).length === 0 && <small style={{ color: 'var(--muted)' }}>No linked {otherKind} cases.</small>}
              {canWrite && (
                <div style={{ display: 'flex', gap: 8, marginTop: 6 }}>
                  <input
                    className="input"
                    aria-label={`${otherKind} case number to link`}
                    placeholder={`Link a ${otherKind} case by number`}
                    value={linkNumber}
                    onChange={(e) => setLinkNumber(e.target.value)}
                  />
                  <button
                    type="button"
                    className="btn"
                    disabled={!linkTarget()}
                    title={linkNumber.trim() && !linkTarget() ? `No ${otherKind} case with this number in Sync` : undefined}
                    onClick={() => {
                      const target = linkTarget();
                      if (target) void handleLink(target, true);
                    }}
                  >
                    <Link2 size={14} /> Link
                  </button>
                </div>
              )}
            </div>
            <div className="form-group">
              <label htmlFor="case-opened-at">Opened At</label>
              <input id="case-opened-at" className="input" disabled value={draft.openedAt ? formatDateTime(draft.openedAt) : ''} />
            </div>
            <div className="form-group">
              <label htmlFor="case-updated-on-sn">Updated On SN</label>
              <input id="case-updated-on-sn"
                className="input"
                disabled
                value={draft.isVendorCase ? '' : draft.updatedOnSn}
                placeholder={draft.isVendorCase ? 'Not applicable: vendor case' : 'Filled in by the ServiceNow sync'}
              />
            </div>
          </div>
        </div>
      </div>

      {source?.caseSource === 'ServiceNow' && <CaseAiSummaryPanel supportCase={source} />}

      <div className="card" style={{ marginTop: 16 }}>
        <div className="card-header">
          <h3>Notes</h3>
        </div>
        <div className="card-body">
          <CommentThread
            entityType="Case"
            entityId={draft.id}
            notes={notes.filter((n) => n.entityType === 'Case' && n.entityId === draft.id)}
            onAddNote={addNote}
            onDeleteNote={deleteNote}
            canWrite={canWrite}
          />
        </div>
      </div>
    </div>
  );
};
