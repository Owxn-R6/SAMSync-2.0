import React, { useCallback, useEffect, useState } from 'react';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';
import { DocumentReviewPanel } from '../components/DocumentReviewPanel';
import { nextVersionLabel } from '../data/documentVersions';
import { Link, useParams } from 'react-router-dom';
import {
  AlertTriangle,
  ArrowLeft,
  Download,
  Eye,
  FileCheck2,
  FileOutput,
  History,
  Lock,
  Pencil,
  Plus,
  RefreshCw,
  RotateCcw,
  Save,
  Unlock,
  X,
} from 'lucide-react';
import { useOnChange } from '../components/useOnChange';
import { useRecordDraft } from '../components/useRecordDraft';
import { ApplicationVersionSelect } from '../components/ApplicationVersionSelect';
import { VersionCompare } from '../components/VersionCompare';
import { ApiError, apiJson, fetchWithFallback, getBlob } from '../api/client';
import { ScaledDocumentPreview } from '../components/ScaledDocumentPreview';
import { TemplateFieldsCard } from '../components/TemplateFieldsCard';
import { TemplateQuestionsCard } from '../components/TemplateQuestionsCard';
import {
  APPLICATIONS_LICENSES_GROUP,
  ATLAS_EXTRA_GROUP,
  INVENTORY_OVERVIEW_GROUP,
  PRODUCT_UTILISATION_GROUP,
  SIGNOFF_EXTRA_GROUP,
  SIM_CONFIG_GROUP,
  SMACC_DATACENTRE_GROUP,
  SUS_CONFIG_GROUP,
  type TemplateFieldGroup,
} from '../data/templateFieldGroups';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import {
  DocumentAgent,
  DocumentCurrency,
  DocumentPreviewResponse,
  DocumentProjectTask,
  DocumentRecommendation,
  DocumentSections,
  DocumentSnapshotSummary,
  GeneratePdfResponse,
  HealthStatus,
  MasterServer,
  PublishedTemplateSummary,
  SamDocument,
} from '../types';

type DocTab =
  | 'details'
  | 'preview'
  | 'history'
  | 'signoff'
  | 'overview'
  | 'advice'
  | 'servers'
  | 'smacc'
  | 'atlas'
  | 'currency'
  | 'connectors'
  | 'users'
  | 'agents'
  | 'utilisation'
  | 'modules';

/** Free-text agent detail fields printed in the buildsheet's Snow Agent Detail Record. */
const AGENT_TEXT_FIELDS: [keyof DocumentAgent, string][] = [
  ['siteName', 'Site Name'],
  ['proxyAddress', 'Proxy Address'],
  ['sslCertificate', 'SSL Certificate'],
  ['meteringDays', 'Metering Days'],
  ['meteringTimings', 'Metering Timings'],
  ['includeLocations', 'Specific Include Locations'],
  ['includeFileTypes', 'Specific Include File Types'],
  ['excludeLocations', 'Specific Exclude Locations'],
  ['additionalPackages', 'Additional Packages Required'],
];

const MODULE_TOGGLES: { key: keyof DocumentSections; label: string; tabId?: DocTab }[] = [
  { key: 'includeCoverLogo', label: 'Include Cover Logo' },
  { key: 'includeSignOff', label: 'Include Sign Off', tabId: 'signoff' },
  { key: 'includeCustomerOverview', label: 'Include Customer Overview', tabId: 'overview' },
  { key: 'includeSnowServers', label: 'Include Snow Servers', tabId: 'servers' },
  { key: 'includeSmaccSettings', label: 'Include SMACC Settings', tabId: 'smacc' },
  { key: 'includeAtlasPlatformSettings', label: 'Include Atlas Platform Settings', tabId: 'atlas' },
  { key: 'includeCurrencyManagement', label: 'Include Currency Management', tabId: 'currency' },
  { key: 'includeSimConnectors', label: 'Include SIM Connectors', tabId: 'connectors' },
  { key: 'includeUsers', label: 'Include Users', tabId: 'users' },
  { key: 'includeSnowAgents', label: 'Include Snow Agents', tabId: 'agents' },
  { key: 'includeAdditionalModules', label: 'Include Additional Modules', tabId: 'modules' },
  { key: 'includeHealthcheckAdvice', label: 'Include Healthcheck Advice', tabId: 'advice' },
  { key: 'includePlatformUtilisation', label: 'Include Platform Utilisation', tabId: 'utilisation' },
];

const SERVER_PURPOSES: MasterServer['purpose'][] = [
  'SLM',
  'Snow Inventory Server',
  'Snow DB',
  'Snow Gateway',
  'SIM',
  'Snow Extender',
];

const lockedLabel = (snapshots: DocumentSnapshotSummary[], frozenId?: string | null): string => {
  const snap = snapshots.find((s) => s.id === frozenId);
  return snap?.versionLabel ? ` v${snap.versionLabel}` : '';
};

export const DocumentDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const { can, role } = useRole();
  const { showToast } = useToast();
  const {
    documents,
    servers,
    loadServers,
    accountProducts,
    contacts,
    updateDocument,
    addServer,
    updateServer,
    patchLocalDocument,
    refreshDocuments,
    documentError,
    clearDocumentError,
  } = useSamSyncData();

  const source = documents.find((d) => d.id === id);
  const { draft, setDraft, dirty, setDirty, markSaved, changedElsewhere } = useRecordDraft(source);
  useUnsavedWarning(dirty);
  const [saving, setSaving] = useState(false);
  const [savedNotice, setSavedNotice] = useState(false);
  const [actionError, setActionError] = useState<string | null>(null);
  const [tab, setTab] = useState<DocTab>('details');

  const [templates, setTemplates] = useState<PublishedTemplateSummary[]>([]);
  const [preview, setPreview] = useState<DocumentPreviewResponse | null>(null);
  const [previewLoading, setPreviewLoading] = useState(false);
  const [generatingPdf, setGeneratingPdf] = useState<'Draft' | 'Final' | null>(null);
  const [unfreezing, setUnfreezing] = useState(false);
  // Each generated version is a minor (1.2 -> 1.3) or major (1.2 -> 2.0) change
  const [change, setChange] = useState<'minor' | 'major'>('minor');
  const [revisionReason, setRevisionReason] = useState<string | null>(null);
  const [snapshots, setSnapshots] = useState<DocumentSnapshotSummary[]>([]);
  const [snapshotsLoading, setSnapshotsLoading] = useState(Boolean(id));
  const [downloadingSnapshotId, setDownloadingSnapshotId] = useState<string | null>(null);

  const [editingRec, setEditingRec] = useState<DocumentRecommendation | null>(null);
  const [editingCurrency, setEditingCurrency] = useState<DocumentCurrency | null>(null);
  const [editingServer, setEditingServer] = useState<MasterServer | null>(null);
  const [savingServer, setSavingServer] = useState(false);
  const [addingAgent, setAddingAgent] = useState<DocumentAgent | null>(null);
  const [newTaskName, setNewTaskName] = useState('');


  useEffect(() => {
    let cancelled = false;
    void fetchWithFallback<PublishedTemplateSummary[]>('/documents/templates', role, []).then(
      (res) => {
        if (cancelled) return;
        if (Array.isArray(res.data)) {
          setTemplates(res.data);
        }
      }
    );
    return () => {
      cancelled = true;
    };
  }, [role]);

  const fetchSnapshots = useCallback(() => {
    if (!id) return Promise.resolve();
    return apiJson<DocumentSnapshotSummary[]>(`/documents/${encodeURIComponent(id)}/snapshots`, role)
      .then((list) => setSnapshots(Array.isArray(list) ? list : []))
      .catch(() => {
        // Snapshots endpoint may be unavailable in pure offline mode without backend
      })
      .finally(() => setSnapshotsLoading(false));
  }, [id, role]);
  const loadSnapshots = () => {
    setSnapshotsLoading(Boolean(id));
    return fetchSnapshots();
  };
  useOnChange(fetchSnapshots, () => setSnapshotsLoading(Boolean(id)));

  useEffect(() => {
    void fetchSnapshots();
  }, [fetchSnapshots]);

  useEffect(() => {
    if (tab === 'servers') void loadServers().catch(() => {});
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per visit to the tab, not on every context change
  }, [tab]);

  const loadPreview = useCallback(
    async (overrideTemplateId?: string | null) => {
      if (!draft) return;
      setPreviewLoading(true);
      setActionError(null);
      try {
        const res = await apiJson<DocumentPreviewResponse>(
          `/documents/${encodeURIComponent(draft.id)}/preview`,
          role,
          {
            method: 'POST',
            body: {
              templateId: overrideTemplateId ?? draft.templateId ?? undefined,
              customFieldsJson: draft.customFieldsJson ?? '{}',
              sectionFlags: draft.sections,
            },
            timeoutMs: 30000,
          }
        );
        setPreview(res);
      } catch (err) {
        const msg = err instanceof Error ? err.message : 'Failed to render document preview.';
        setActionError(msg);
        showToast(msg, 'error');
      } finally {
        setPreviewLoading(false);
      }
    },
    [draft, role, showToast]
  );

  const canWrite = can('documents:write');
  const isFrozen = Boolean(draft?.frozenSnapshotId);
  const canEdit = canWrite && !isFrozen;

  const handleSave = useCallback(async () => {
    if (!canWrite || !draft || saving) return;
    setSaving(true);
    setActionError(null);
    clearDocumentError();
    try {
      const saved = await updateDocument(draft);
      markSaved(draft);
      setSavedNotice(true);
      showToast(`Saved document "${saved.documentName}"`);
    } catch (err) {
      const msg =
        err instanceof ApiError && err.status === 409
          ? err.message
          : err instanceof Error
          ? err.message
          : 'Failed to save document.';
      setActionError(msg);
      showToast(msg, 'error');
    } finally {
      setSaving(false);
    }
  }, [canWrite, clearDocumentError, draft, markSaved, saving, showToast, updateDocument]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's' && dirty && canEdit) {
        e.preventDefault();
        void handleSave();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [canEdit, dirty, handleSave]);

  if (!source || !draft) {
    return (
      <div className="card">
        <div className="card-body">
          <h3>Document not found</h3>
          <Link className="btn" to="/documents">
            <ArrowLeft size={14} /> Back to Documents
          </Link>
        </div>
      </div>
    );
  }

  const linkedServers = servers.filter((s) => s.accountId === draft.accountId);
  const linkedProducts = accountProducts.filter((p) => p.accountId === draft.accountId);
  const linkedContacts = contacts.filter((c) => c.accountId === draft.accountId);

  const selectedTemplate = templates.find((t) => t.id === draft.templateId);
  const questions = selectedTemplate?.customFields.filter((f) => f.answer) ?? [];
  const plainFields = selectedTemplate?.customFields.filter((f) => !f.answer) ?? [];
  let customFieldsMap: Record<string, string> = {};
  try {
    const parsed = JSON.parse(draft.customFieldsJson || '{}') as unknown;
    if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
      customFieldsMap = Object.fromEntries(
        Object.entries(parsed as Record<string, unknown>).map(([k, v]) => [k, String(v ?? '')])
      );
    }
  } catch {
    customFieldsMap = {};
  }

  const patch = (fields: Partial<SamDocument>) => {
    if (isFrozen) return;
    setDraft((prev) => {
      if (!prev) return prev;
      const merged = { ...prev, ...fields };
      merged.totalConsultancyDays =
        Number(merged.daysInBusinessHours || 0) + Number(merged.daysOutOfHours || 0);
      return merged;
    });
    setDirty(true);
    setSavedNotice(false);
  };

  const toggleModule = (key: keyof DocumentSections) => {
    if (!canEdit) return;
    patch({
      sections: {
        ...draft.sections,
        [key]: !draft.sections[key],
      },
    });
  };

  const handleDiscard = () => {
    setDraft({ ...source });
    setDirty(false);
    setSavedNotice(false);
    setActionError(null);
    clearDocumentError();
    setTab('details');
    showToast('Discarded unsaved document changes', 'info');
  };

  const handleOpenPreview = () => {
    setTab('preview');
    void loadPreview();
  };

  const handleGeneratePdf = async (status: 'Draft' | 'Final') => {
    if (!canEdit || generatingPdf) return;
    setGeneratingPdf(status);
    setActionError(null);
    clearDocumentError();
    try {
      const res = await apiJson<GeneratePdfResponse>(
        `/documents/${encodeURIComponent(draft.id)}/generate-pdf`,
        role,
        {
          method: 'POST',
          body: {
            templateId: draft.templateId ?? undefined,
            status,
            change,
            customFieldsJson: draft.customFieldsJson ?? '{}',
            sectionFlags: draft.sections,
          },
          timeoutMs: 65000,
        }
      );

      const updatedFields: Partial<SamDocument> = {
        templateId: res.templateId ?? draft.templateId,
      };
      if (res.isFrozen) {
        updatedFields.frozenSnapshotId = res.snapshotId;
        updatedFields.status = 'Final';
      }
      setDraft((prev) => (prev ? { ...prev, ...updatedFields } : prev));
      patchLocalDocument(draft.id, updatedFields);
      await refreshDocuments().catch(() => {});
      // A frozen document can't be edited or saved, so show what was frozen
      if (res.isFrozen) setDirty(false);
      await loadSnapshots();
      setTab('history');
      showToast(
        res.isFrozen
          ? `Issued and locked Final v${res.versionLabel ?? res.versionNumber}`
          : `Generated Draft v${res.versionLabel ?? res.versionNumber}`
      );
    } catch (err) {
      const msg = err instanceof Error ? err.message : 'Failed to generate PDF.';
      setActionError(msg);
      showToast(msg, 'error');
    } finally {
      setGeneratingPdf(null);
    }
  };

  const handleUnfreezeRevision = async () => {
    if (!canWrite || unfreezing || !revisionReason?.trim()) return;
    setUnfreezing(true);
    setActionError(null);
    clearDocumentError();
    try {
      await apiJson<{ id: string; status: string; frozenSnapshotId: string | null }>(
        `/documents/${encodeURIComponent(draft.id)}/unfreeze-revision`,
        role,
        { method: 'POST', body: { reason: revisionReason.trim() } }
      );
      setRevisionReason(null);
      const updatedFields: Partial<SamDocument> = {
        frozenSnapshotId: null,
        status: 'Draft',
      };
      setDraft((prev) => (prev ? { ...prev, ...updatedFields } : prev));
      patchLocalDocument(draft.id, updatedFields);
      await refreshDocuments().catch(() => {});
      await loadSnapshots();
      showToast('New version started. The issued Final stays locked in Version History.');
    } catch (err) {
      const msg = err instanceof Error ? err.message : 'Failed to unfreeze revision.';
      setActionError(msg);
      showToast(msg, 'error');
    } finally {
      setUnfreezing(false);
    }
  };

  const handleDownloadSnapshotPdf = async (snap: DocumentSnapshotSummary) => {
    if (downloadingSnapshotId) return;
    setDownloadingSnapshotId(snap.id);
    try {
      const { blob, filename } = await getBlob(
        `/documents/${encodeURIComponent(draft.id)}/snapshots/${encodeURIComponent(snap.id)}/pdf`,
        role
      );
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = filename || `${draft.documentName}-v${snap.versionLabel ?? snap.versionNumber}.pdf`;
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(url);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to download snapshot PDF.', 'error');
    } finally {
      setDownloadingSnapshotId(null);
    }
  };

  const formatBytes = (bytes?: number | null) => {
    if (!bytes || bytes <= 0) return '—';
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
  };

  const ragBadge = (s: HealthStatus) =>
    s === 'Green' ? 'badge-green' : s === 'Amber' ? 'badge-amber' : 'badge-red';

  const handleAddProjectTask = (e: React.FormEvent) => {
    e.preventDefault();
    if (!newTaskName.trim() || !canEdit) return;
    const item: DocumentProjectTask = {
      id: `pt-${Date.now()}`,
      taskName: newTaskName.trim(),
      version: 'v1.0',
      taskStatus: 'New',
    };
    patch({ projectTasks: [...draft.projectTasks, item] });
    setNewTaskName('');
  };

  const handleSaveRec = (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingRec || !canEdit) return;
    const exists = draft.recommendations.some((r) => r.id === editingRec.id);
    patch({
      recommendations: exists
        ? draft.recommendations.map((r) => (r.id === editingRec.id ? editingRec : r))
        : [...draft.recommendations, editingRec],
    });
    setEditingRec(null);
  };

  const handleSaveCurrency = (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingCurrency || !canEdit) return;
    const exists = draft.currencies.some((c) => c.id === editingCurrency.id);
    patch({
      currencies: exists
        ? draft.currencies.map((c) => (c.id === editingCurrency.id ? editingCurrency : c))
        : [...draft.currencies, editingCurrency],
    });
    setEditingCurrency(null);
  };

  const newServer = (): MasterServer => ({
    id: '',
    serverName: '',
    accountId: draft.accountId,
    accountName: draft.accountName,
    owner: 'Softcat Owned',
    purpose: 'SLM',
    applicationVersion: '',
    operatingSystem: '',
    cpuSpec: '',
    ramGb: 0,
    diskStorageSummary: '',
    backupMethod: 'Druva',
    backupFrequency: '',
    backupRetentionPeriod: '',
    hardwareSpecStatus: 'Green',
    hardwareSpecComment: '',
    applicationVersionStatus: 'Green',
    applicationVersionComment: '',
    cpuUsagePercent: 0,
    ramUsageGb: 0,
    drives: [],
    services: [],
    automations: [],
  });

  const handleSaveServer = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingServer || !canEdit || savingServer) return;
    const isNew = !editingServer.id;
    if (isNew && !editingServer.serverName.trim()) {
      showToast('Enter a server name.', 'error');
      return;
    }
    setSavingServer(true);
    try {
      const saved = isNew ? await addServer(editingServer) : await updateServer(editingServer);
      showToast(`${isNew ? 'Added' : 'Saved'} server "${saved.serverName}"`);
      setEditingServer(null);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to save server.', 'error');
    } finally {
      setSavingServer(false);
    }
  };

  const handleSaveAgent = (e: React.FormEvent) => {
    e.preventDefault();
    if (!addingAgent || !addingAgent.agentName.trim() || !canEdit) return;
    const exists = draft.agents.some((a) => a.id === addingAgent.id);
    patch({
      agents: exists
        ? draft.agents.map((a) => (a.id === addingAgent.id ? addingAgent : a))
        : [...draft.agents, addingAgent],
    });
    setAddingAgent(null);
  };

  const renderTemplateFields = (group: TemplateFieldGroup) => (
    <TemplateFieldsCard
      group={group}
      values={draft.templateFields}
      disabled={!canEdit}
      onChange={(templateFields) => patch({ templateFields })}
    />
  );

  const activeError = actionError || documentError;

  return (
    <div>
      <div className="record-command-bar">
        <div className="breadcrumb-row">
          <Link className="breadcrumb-link" to="/documents">
            <ArrowLeft size={15} /> Documents
          </Link>
          <span style={{ color: 'var(--muted)' }}>/</span>
          <strong style={{ fontSize: 15 }}>{draft.documentName}</strong>
          <span className={`badge ${draft.status === 'Final' ? 'badge-green' : 'badge-amber'}`}>
            {draft.status}
          </span>
          {isFrozen && (
            <span className="badge badge-blue">
              <Lock size={11} style={{ marginRight: 4 }} aria-hidden="true" /> Final Frozen Snapshot
            </span>
          )}
          {dirty && <span className="badge badge-amber">Unsaved Changes</span>}
          {changedElsewhere && (
            <span className="badge badge-red" role="status" title="Someone else or a sync updated this record. Saving will overwrite their change; Discard shows it.">
              Changed elsewhere
            </span>
          )}
          {savedNotice && !dirty && <span className="badge badge-green">Saved</span>}
        </div>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <label className="sr-only" htmlFor="version-change">
            Version change
          </label>
          <select
            id="version-change"
            className="input"
            style={{ width: 'auto' }}
            value={change}
            disabled={!canEdit || generatingPdf !== null}
            onChange={(e) => setChange(e.target.value as 'minor' | 'major')}
          >
            <option value="minor">Minor change{nextVersionLabel(snapshots[0], false)}</option>
            <option value="major">Major change{nextVersionLabel(snapshots[0], true)}</option>
          </select>
          <button type="button" className="btn" onClick={handleOpenPreview}>
            <Eye size={14} /> Preview A4
          </button>
          <button
            type="button"
            className="btn"
            disabled={!canEdit || generatingPdf !== null}
            onClick={() => void handleGeneratePdf('Draft')}
          >
            <FileOutput size={14} /> {generatingPdf === 'Draft' ? 'Generating...' : 'Generate Draft PDF'}
          </button>
          <button
            type="button"
            className="btn"
            disabled={!canEdit || generatingPdf !== null}
            onClick={() => void handleGeneratePdf('Final')}
          >
            <FileCheck2 size={14} /> {generatingPdf === 'Final' ? 'Freezing...' : 'Generate Final PDF'}
          </button>
          <button type="button" className="btn" disabled={!dirty || isFrozen} onClick={handleDiscard}>
            <RotateCcw size={14} /> Discard
          </button>
          <button
            type="button"
            className="btn btn-primary"
            disabled={!canEdit || !dirty || saving}
            onClick={() => void handleSave()}
          >
            <Save size={14} /> {saving ? 'Saving...' : 'Save'}
          </button>
        </div>
      </div>

      {isFrozen && (
        <div
          className="alert-info"
          style={{
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
            gap: 12,
            marginBottom: 14,
            flexWrap: 'wrap',
          }}
        >
          <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            <Lock size={16} aria-hidden="true" />
            <span>
              <strong>Issued Final{lockedLabel(snapshots, draft.frozenSnapshotId)}:</strong> locked as the record of what was sent. Changes go into a new version; every issued PDF stays in Version History.
            </span>
          </div>
          {canWrite && revisionReason === null && (
            <button type="button" className="btn btn-primary" onClick={() => setRevisionReason('')}>
              <Unlock size={14} /> Start New Version
            </button>
          )}
          {canWrite && revisionReason !== null && (
            <div style={{ display: 'flex', gap: 8, alignItems: 'flex-end', flexWrap: 'wrap', width: '100%' }}>
              <div className="form-group" style={{ flex: 1, minWidth: 240 }}>
                <label htmlFor="revision-reason">Why is a new version needed?</label>
                <input
                  id="revision-reason"
                  className="input"
                  maxLength={1000}
                  value={revisionReason}
                  onChange={(e) => setRevisionReason(e.target.value)}
                />
              </div>
              <button
                type="button"
                className="btn btn-primary"
                disabled={unfreezing || !revisionReason.trim()}
                onClick={() => void handleUnfreezeRevision()}
              >
                {unfreezing ? 'Starting...' : 'Start New Version'}
              </button>
              <button type="button" className="btn" onClick={() => setRevisionReason(null)}>
                Cancel
              </button>
            </div>
          )}
        </div>
      )}

      {activeError && (
        <div
          className="alert-error"
          style={{
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
            gap: 12,
            marginBottom: 14,
          }}
        >
          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <AlertTriangle size={16} aria-hidden="true" />
            <span>{activeError}</span>
          </div>
          <button
            type="button"
            className="btn-icon"
            aria-label="Dismiss error"
            onClick={() => {
              setActionError(null);
              clearDocumentError();
            }}
          >
            <X size={15} />
          </button>
        </div>
      )}

      {/* Dynamic Tab Bar Driven by Document Modules + Preview & History */}
      <DocumentReviewPanel
        documentId={draft.id}
        review={draft.review}
        frozen={!!draft.frozenSnapshotId}
        canWrite={canWrite}
        onChanged={async () => {
          await refreshDocuments().catch(() => {});
          await loadSnapshots();
        }}
      />

      <div className="tabs">
        <button className={`tab-btn ${tab === 'details' ? 'active' : ''}`} onClick={() => setTab('details')}>
          Document Details
        </button>
        <button className={`tab-btn ${tab === 'preview' ? 'active' : ''}`} onClick={handleOpenPreview}>
          Live A4 Preview
        </button>
        <button
          className={`tab-btn ${tab === 'history' ? 'active' : ''}`}
          onClick={() => {
            setTab('history');
            void loadSnapshots();
          }}
        >
          Version History ({snapshots.length})
        </button>
        {draft.sections.includeSignOff && (
          <button className={`tab-btn ${tab === 'signoff' ? 'active' : ''}`} onClick={() => setTab('signoff')}>
            Sign-Off
          </button>
        )}
        {draft.sections.includeCustomerOverview && (
          <button className={`tab-btn ${tab === 'overview' ? 'active' : ''}`} onClick={() => setTab('overview')}>
            Customer Overview
          </button>
        )}
        {draft.sections.includeHealthcheckAdvice && (
          <button className={`tab-btn ${tab === 'advice' ? 'active' : ''}`} onClick={() => setTab('advice')}>
            Healthcheck Advice
          </button>
        )}
        {draft.sections.includeSnowServers && (
          <button className={`tab-btn ${tab === 'servers' ? 'active' : ''}`} onClick={() => setTab('servers')}>
            Servers
          </button>
        )}
        {draft.sections.includeSmaccSettings && (
          <button className={`tab-btn ${tab === 'smacc' ? 'active' : ''}`} onClick={() => setTab('smacc')}>
            SMACC Settings
          </button>
        )}
        {draft.sections.includeCurrencyManagement && (
          <button className={`tab-btn ${tab === 'currency' ? 'active' : ''}`} onClick={() => setTab('currency')}>
            Currency Management
          </button>
        )}
        {draft.sections.includeAtlasPlatformSettings && (
          <button className={`tab-btn ${tab === 'atlas' ? 'active' : ''}`} onClick={() => setTab('atlas')}>
            Atlas Settings
          </button>
        )}
        {draft.sections.includeSimConnectors && (
          <button className={`tab-btn ${tab === 'connectors' ? 'active' : ''}`} onClick={() => setTab('connectors')}>
            Connectors
          </button>
        )}
        {draft.sections.includeUsers && (
          <button className={`tab-btn ${tab === 'users' ? 'active' : ''}`} onClick={() => setTab('users')}>
            Users
          </button>
        )}
        {draft.sections.includeSnowAgents && (
          <button className={`tab-btn ${tab === 'agents' ? 'active' : ''}`} onClick={() => setTab('agents')}>
            Snow Agents
          </button>
        )}
        {draft.sections.includePlatformUtilisation && (
          <button className={`tab-btn ${tab === 'utilisation' ? 'active' : ''}`} onClick={() => setTab('utilisation')}>
            Platform Utilisation
          </button>
        )}
        {draft.sections.includeAdditionalModules && (
          <button className={`tab-btn ${tab === 'modules' ? 'active' : ''}`} onClick={() => setTab('modules')}>
            Additional Modules
          </button>
        )}
      </div>

      {/* TAB: Document Details + 12 Module Toggles */}
      {tab === 'details' && (
        <div>
          <div className="card">
            <div className="card-header">
              <h3>Document Details</h3>
            </div>
            <div className="card-body">
              <div className="form-grid">
                <div className="form-group">
                  <label htmlFor="doc-document-status">Document Status</label>
                  <select id="doc-document-status"
                    className="select"
                    disabled={!canEdit}
                    value={draft.status}
                    onChange={(e) => patch({ status: e.target.value as SamDocument['status'] })}
                  >
                    <option value="Draft">Draft</option>
                    <option value="Final">Final</option>
                  </select>
                </div>
                <div className="form-group">
                  <label htmlFor="doc-customer">Customer</label>
                  <input id="doc-customer" className="input" disabled value={draft.accountName} />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-document-name">Document Name</label>
                  <input id="doc-document-name"
                    className="input"
                    disabled={!canEdit}
                    value={draft.documentName}
                    onChange={(e) => patch({ documentName: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-consultant">Consultant</label>
                  <input id="doc-consultant"
                    className="input"
                    disabled={!canEdit}
                    value={draft.consultant}
                    onChange={(e) => patch({ consultant: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-document-date">Document Date</label>
                  <input id="doc-document-date"
                    className="input"
                    type="date"
                    disabled={!canEdit}
                    value={draft.documentDate}
                    onChange={(e) => patch({ documentDate: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-project">Project</label>
                  <input id="doc-project" className="input" disabled value={draft.projectName} />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-published-template">Published Template</label>
                  <select id="doc-published-template"
                    className="select"
                    aria-label="Published Template"
                    disabled={!canEdit}
                    value={draft.templateId ?? ''}
                    onChange={(e) => {
                      const nextId = e.target.value || null;
                      const tpl = templates.find((t) => t.id === nextId);
                      patch({
                        templateId: nextId,
                        ...(tpl ? { format: tpl.documentType as SamDocument['format'] } : {}),
                      });
                    }}
                  >
                    <option value="">Auto-match by Document Type</option>
                    {templates.map((tpl) => (
                      <option key={tpl.id} value={tpl.id}>
                        {tpl.name} (v{tpl.version})
                      </option>
                    ))}
                  </select>
                </div>
                <div className="form-group">
                  <label htmlFor="doc-document-type">Document Type</label>
                  <select id="doc-document-type"
                    className="select"
                    disabled={!canEdit}
                    value={draft.format}
                    onChange={(e) => patch({ format: e.target.value as SamDocument['format'] })}
                  >
                    <option value="Classic Snow BuildSheet">Classic Snow BuildSheet</option>
                    <option value="Classic Snow Healthcheck">Classic Snow Healthcheck</option>
                    <option value="Atlas Buildsheet">Atlas Buildsheet</option>
                    <option value="Atlas Healthcheck">Atlas Healthcheck</option>
                    <option value="Standard Consultancy">Standard Consultancy</option>
                    <option value="Statement of Work">Statement of Work</option>
                    <option value="ORBIT QBR Pack">ORBIT QBR Pack</option>
                    <option value="Custom">Custom</option>
                  </select>
                </div>
                <div className="form-group full">
                  <label htmlFor="doc-generated-document-filename">Generated Document Filename</label>
                  <input id="doc-generated-document-filename"
                    className="input"
                    disabled={!canEdit}
                    value={draft.generatedFileName}
                    onChange={(e) => patch({ generatedFileName: e.target.value })}
                  />
                </div>
              </div>
            </div>
          </div>

          {questions.length > 0 && (
            <TemplateQuestionsCard
              questions={questions}
              values={draft.answers}
              disabled={!canEdit}
              onChange={(answers) => patch({ answers })}
            />
          )}

          {selectedTemplate && plainFields.length > 0 && (
            <div className="card">
              <div className="card-header">
                <h3>Template Custom Fields ({selectedTemplate.name})</h3>
              </div>
              <div className="card-body">
                <div className="form-grid">
                  {plainFields.map((cf) => (
                    <div key={cf.key} className="form-group">
                      <label htmlFor={`doc-cf-${cf.key}`}>
                        {cf.label || cf.key}
                        {cf.required ? ' *' : ''}
                      </label>
                      {cf.options && cf.options.length > 0 ? (
                        <select
                          id={`doc-cf-${cf.key}`}
                          className="select"
                          disabled={!canEdit}
                          value={customFieldsMap[cf.key] ?? cf.defaultValue ?? ''}
                          onChange={(e) => {
                            const updatedMap = { ...customFieldsMap, [cf.key]: e.target.value };
                            patch({ customFieldsJson: JSON.stringify(updatedMap) });
                          }}
                        >
                          <option value="">Select...</option>
                          {cf.options.map((opt) => (
                            <option key={opt} value={opt}>
                              {opt}
                            </option>
                          ))}
                        </select>
                      ) : (
                        <input
                          id={`doc-cf-${cf.key}`}
                          className="input"
                          disabled={!canEdit}
                          value={customFieldsMap[cf.key] ?? cf.defaultValue ?? ''}
                          onChange={(e) => {
                            const updatedMap = { ...customFieldsMap, [cf.key]: e.target.value };
                            patch({ customFieldsJson: JSON.stringify(updatedMap) });
                          }}
                        />
                      )}
                    </div>
                  ))}
                </div>
              </div>
            </div>
          )}

          <div className="card">
            <div className="card-header">
              <h3>Document Modules (Dynamically Controls Visible Tabs Above)</h3>
            </div>
            <div className="card-body">
              <div className="toggle-grid">
                {MODULE_TOGGLES.map((m) => (
                  <label key={m.key} className="toggle-item">
                    <span style={{ fontWeight: 600, fontSize: 13 }}>{m.label}</span>
                    <input
                      type="checkbox"
                      disabled={!canEdit}
                      checked={draft.sections[m.key]}
                      onChange={() => toggleModule(m.key)}
                    />
                  </label>
                ))}
              </div>
            </div>
          </div>
        </div>
      )}

      {/* TAB: Live A4 Preview & PDF Generation */}
      {tab === 'preview' && (
        <div>
          <div className="card">
            <div className="card-header">
              <h3>Live A4 Document Preview</h3>
              <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                <select
                  className="select"
                  aria-label="Preview Template Picker"
                  style={{ minWidth: 230 }}
                  disabled={!canEdit}
                  value={draft.templateId ?? ''}
                  onChange={(e) => {
                    const nextId = e.target.value || null;
                    const tpl = templates.find((t) => t.id === nextId);
                    patch({
                      templateId: nextId,
                      ...(tpl ? { format: tpl.documentType as SamDocument['format'] } : {}),
                    });
                    void loadPreview(nextId);
                  }}
                >
                  <option value="">Auto-match ({draft.format})</option>
                  {templates.map((tpl) => (
                    <option key={tpl.id} value={tpl.id}>
                      {tpl.name} (v{tpl.version})
                    </option>
                  ))}
                </select>
                <button
                  type="button"
                  className="btn"
                  disabled={previewLoading}
                  onClick={() => void loadPreview()}
                >
                  <RefreshCw size={14} /> {previewLoading ? 'Rendering...' : 'Refresh Preview'}
                </button>
                <button
                  type="button"
                  className="btn"
                  disabled={!canEdit || generatingPdf !== null}
                  onClick={() => void handleGeneratePdf('Draft')}
                >
                  <FileOutput size={14} /> {generatingPdf === 'Draft' ? 'Generating...' : 'Generate Draft PDF'}
                </button>
                <button
                  type="button"
                  className="btn btn-primary"
                  disabled={!canEdit || generatingPdf !== null}
                  onClick={() => void handleGeneratePdf('Final')}
                >
                  <FileCheck2 size={14} /> {generatingPdf === 'Final' ? 'Freezing...' : 'Generate Final PDF'}
                </button>
              </div>
            </div>
            <div className="card-body">
              {preview && preview.missingFields.length > 0 && (
                <div className="alert-info" style={{ marginBottom: 12 }}>
                  <strong>Unpopulated placeholders ({preview.missingFields.length}):</strong>{' '}
                  {preview.missingFields.slice(0, 8).join(', ')}
                  {preview.missingFields.length > 8 ? ` (+${preview.missingFields.length - 8} more)` : ''}
                </div>
              )}

              {preview ? (
                <div className="doc-preview-grid">
                  <div className="card" style={{ margin: 0 }}>
                    <div className="card-header">
                      <h3 style={{ fontSize: 13.5 }}>Table of Contents ({preview.tocEntries.length})</h3>
                    </div>
                    <div className="card-body" style={{ padding: 10 }}>
                      <div style={{ fontSize: 12, color: 'var(--muted)', marginBottom: 8 }}>
                        Template: <strong>{preview.templateName}</strong>
                      </div>
                      {preview.tocEntries.length === 0 ? (
                        <p style={{ fontSize: 12.5, color: 'var(--muted)', margin: 0 }}>
                          No TOC entries visible for current module toggles.
                        </p>
                      ) : (
                        <ol style={{ margin: 0, paddingLeft: 18, fontSize: 12.5, lineHeight: 1.65 }}>
                          {preview.tocEntries.map((entry) => (
                            <li key={entry.id}>{entry.title}</li>
                          ))}
                        </ol>
                      )}
                    </div>
                  </div>
                  <ScaledDocumentPreview
                    html={preview.renderedHtml}
                    title="A4 Document Preview"
                  />
                </div>
              ) : (
                <div className="empty-state">
                  <Eye size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
                  <p>
                    {previewLoading
                      ? 'Rendering A4 print HTML preview...'
                      : 'Click "Refresh Preview" to render the live A4 document preview.'}
                  </p>
                </div>
              )}
            </div>
          </div>
        </div>
      )}

      {/* TAB: Version History & PDF Snapshots */}
      {tab === 'history' && (
        <div className="card">
          <div className="card-header">
            <h3>Immutable Snapshot &amp; PDF Version History ({snapshots.length})</h3>
            <button
              type="button"
              className="btn"
              disabled={snapshotsLoading}
              onClick={() => void loadSnapshots()}
            >
              <RefreshCw size={14} /> {snapshotsLoading ? 'Refreshing...' : 'Refresh'}
            </button>
          </div>
          <div className="card-body">
            {snapshots.length === 0 ? (
              <div className="empty-state">
                <History size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
                <p>No PDF snapshots generated for this document yet.</p>
              </div>
            ) : (
              <div className="table-wrap">
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Version</th>
                      <th>Status</th>
                      <th>Reason for new version</th>
                      <th>Immutability</th>
                      <th>Generated At</th>
                      <th>Generated By</th>
                      <th>PDF Size</th>
                      <th>Action</th>
                    </tr>
                  </thead>
                  <tbody>
                    {snapshots.map((snap) => (
                      <tr key={snap.id}>
                        <td style={{ fontWeight: 600 }}>v{snap.versionLabel ?? snap.versionNumber}</td>
                        <td>
                          <span
                            className={`badge ${snap.status === 'Final' ? 'badge-green' : 'badge-amber'}`}
                          >
                            {snap.status}
                          </span>
                        </td>
                        <td>{snap.changeReason || '—'}</td>
                        <td>
                          {snap.isFrozen ? (
                            <span className="badge badge-blue">
                              <Lock size={11} style={{ marginRight: 4 }} aria-hidden="true" /> Frozen
                            </span>
                          ) : (
                            <span className="badge badge-gray">Draft Snapshot</span>
                          )}
                        </td>
                        <td>{new Date(snap.createdAt).toLocaleString()}</td>
                        <td>{snap.createdByEmail || '—'}</td>
                        <td>{formatBytes(snap.pdfSizeBytes)}</td>
                        <td>
                          <button
                            type="button"
                            className="btn"
                            style={{ padding: '4px 10px', fontSize: 12.5 }}
                            disabled={downloadingSnapshotId === snap.id}
                            onClick={() => void handleDownloadSnapshotPdf(snap)}
                          >
                            <Download size={13} />{' '}
                            {downloadingSnapshotId === snap.id ? 'Downloading...' : 'Download PDF'}
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </div>
      )}

      {tab === 'history' && snapshots.length > 1 && (
        <VersionCompare key={snapshots[0].id} documentId={draft.id} snapshots={snapshots} role={role} />
      )}

      {/* TAB: Sign-Off + Project Tasks */}
      {tab === 'signoff' && (
        <div>
          <div className="card">
            <div className="card-header">
              <h3>Sign-Off Details</h3>
            </div>
            <div className="card-body">
              <div className="form-grid">
                <div className="form-group">
                  <label htmlFor="doc-order-ref">Order Ref</label>
                  <input id="doc-order-ref"
                    className="input"
                    disabled={!canEdit}
                    value={draft.orderReference}
                    onChange={(e) => patch({ orderReference: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-po-number">PO Number</label>
                  <input id="doc-po-number"
                    className="input"
                    disabled={!canEdit}
                    value={draft.purchaseOrderNumber}
                    onChange={(e) => patch({ purchaseOrderNumber: e.target.value })}
                  />
                </div>
                <div className="form-group full">
                  <label htmlFor="doc-name-of-scope-of-work">Name of Scope of Work</label>
                  <input id="doc-name-of-scope-of-work"
                    className="input"
                    disabled={!canEdit}
                    value={draft.scopeOfWorkName}
                    onChange={(e) => patch({ scopeOfWorkName: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-number-of-days-in-hours">Number of Days (In Hours)</label>
                  <input id="doc-number-of-days-in-hours"
                    className="input"
                    type="number"
                    step="0.5"
                    disabled={!canEdit}
                    value={draft.daysInBusinessHours}
                    onChange={(e) => patch({ daysInBusinessHours: Number(e.target.value) })}
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-number-of-days-out-of-hours">Number of Days (Out of Hours)</label>
                  <input id="doc-number-of-days-out-of-hours"
                    className="input"
                    type="number"
                    step="0.5"
                    disabled={!canEdit}
                    value={draft.daysOutOfHours}
                    onChange={(e) => patch({ daysOutOfHours: Number(e.target.value) })}
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-consultancy-days-computed">Consultancy Days (Computed)</label>
                  <input id="doc-consultancy-days-computed" className="input" disabled value={draft.totalConsultancyDays} />
                </div>
                <div className="form-group full">
                  <label htmlFor="doc-details-of-work">Details of Work</label>
                  <textarea id="doc-details-of-work"
                    className="textarea"
                    rows={3}
                    disabled={!canEdit}
                    value={draft.detailsOfWork}
                    onChange={(e) => patch({ detailsOfWork: e.target.value })}
                  />
                </div>
              </div>
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <h3>Project Tasks ({draft.projectTasks.length})</h3>
            </div>
            <div className="card-body">
              {canEdit && (
                <form onSubmit={handleAddProjectTask} style={{ display: 'flex', gap: 10, marginBottom: 12 }}>
                  <input aria-label="New document task"
                    className="input"
                    style={{ maxWidth: 340 }}
                    placeholder="Add document project task..."
                    value={newTaskName}
                    onChange={(e) => setNewTaskName(e.target.value)}
                  />
                  <button type="submit" className="btn btn-primary">
                    <Plus size={14} /> Add Project Task
                  </button>
                </form>
              )}
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Task</th>
                    <th>Version</th>
                    <th>Status</th>
                  </tr>
                </thead>
                <tbody>
                  {draft.projectTasks.map((pt) => (
                    <tr key={pt.id}>
                      <td style={{ fontWeight: 600 }}>{pt.taskName}</td>
                      <td>{pt.version}</td>
                      <td>
                        <select aria-label="Task status"
                          className="select"
                          disabled={!canEdit}
                          value={pt.taskStatus}
                          onChange={(e) =>
                            patch({
                              projectTasks: draft.projectTasks.map((t) =>
                                t.id === pt.id
                                  ? {
                                      ...t,
                                      taskStatus: e.target.value as DocumentProjectTask['taskStatus'],
                                    }
                                  : t
                              ),
                            })
                          }
                        >
                          <option value="New">New</option>
                          <option value="Ongoing">Ongoing</option>
                          <option value="Completed">Completed</option>
                          <option value="Cancelled">Cancelled</option>
                        </select>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}

      {/* TAB: Customer Overview */}
      {tab === 'overview' && (
        <div className="card">
          <div className="card-header">
            <h3>Customer Overview Metrics</h3>
          </div>
          <div className="card-body">
            <div className="form-grid">
              <div className="form-group">
                <label htmlFor="doc-inventoried-devices">Inventoried Devices</label>
                <input id="doc-inventoried-devices"
                  className="input"
                  type="number"
                  disabled={!canEdit}
                  value={draft.overviewInventoriedDevices}
                  onChange={(e) => patch({ overviewInventoriedDevices: Number(e.target.value) })}
                />
              </div>
              <div className="form-group">
                <label htmlFor="doc-licensed-devices">Licensed Devices</label>
                <input id="doc-licensed-devices"
                  className="input"
                  type="number"
                  disabled={!canEdit}
                  value={draft.overviewLicensedDevices}
                  onChange={(e) => patch({ overviewLicensedDevices: Number(e.target.value) })}
                />
              </div>
              <div className="form-group">
                <label htmlFor="doc-renewal-date">Renewal Date</label>
                <input id="doc-renewal-date"
                  className="input"
                  type="date"
                  disabled={!canEdit}
                  value={draft.overviewRenewalDate}
                  onChange={(e) => patch({ overviewRenewalDate: e.target.value })}
                />
              </div>
              <div className="form-group">
                <label htmlFor="doc-support-cases-last-12-months">Support Cases (Last 12 Months)</label>
                <input id="doc-support-cases-last-12-months"
                  className="input"
                  type="number"
                  disabled={!canEdit}
                  value={draft.overviewSupportCases12M}
                  onChange={(e) => patch({ overviewSupportCases12M: Number(e.target.value) })}
                />
              </div>
            </div>
          </div>
        </div>
      )}

      {/* TAB: Healthcheck Advice */}
      {tab === 'advice' && (
        <div className="card">
          <div className="card-header">
            <h3>Healthcheck Recommendations ({draft.recommendations.length})</h3>
            {canEdit && (
              <button
                className="btn btn-primary"
                onClick={() =>
                  setEditingRec({
                    id: `rec-${Date.now()}`,
                    severity: 'PRIORITY IMPROVEMENTS REQUIRED',
                    comment: '',
                  })
                }
              >
                <Plus size={14} /> New Recommendation
              </button>
            )}
          </div>
          <div className="card-body">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Recommendation Comment</th>
                  <th>Severity</th>
                  {canEdit && <th>Action</th>}
                </tr>
              </thead>
              <tbody>
                {draft.recommendations.map((r) => (
                  <tr key={r.id}>
                    <td>{r.comment}</td>
                    <td>
                      <span
                        className={`badge ${
                          r.severity === 'PRIORITY IMPROVEMENTS REQUIRED'
                            ? 'badge-red'
                            : r.severity === 'ENHANCED UTILISATION OPPORTUNITIES'
                            ? 'badge-amber'
                            : 'badge-blue'
                        }`}
                      >
                        {r.severity}
                      </span>
                    </td>
                    {canEdit && (
                      <td>
                        <button
                          className="btn"
                          style={{ padding: '3px 8px', fontSize: 12 }}
                          onClick={() => setEditingRec({ ...r })}
                        >
                          <Pencil size={12} /> Edit
                        </button>
                      </td>
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* TAB: Servers */}
      {tab === 'servers' && (
        <div className="card">
          <div className="card-header">
            <h3>Server List ({linkedServers.length})</h3>
            {canEdit && (
              <button className="btn btn-primary" onClick={() => setEditingServer(newServer())}>
                <Plus size={14} /> Add Server
              </button>
            )}
          </div>
          <div className="card-body">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Server Name</th>
                  <th>Purpose</th>
                  <th>App Version</th>
                  <th>OS</th>
                  <th>Spec / Version RAG</th>
                  <th>Backup</th>
                </tr>
              </thead>
              <tbody>
                {linkedServers.map((s) => (
                  <tr
                    key={s.id}
                    className="clickable"
                    onClick={() => setEditingServer({ ...s })}
                  >
                    <td style={{ fontWeight: 600, color: 'var(--accent-secondary)' }}>
                      <button type="button" className="table-link">{s.serverName}</button>
                    </td>
                    <td>{s.purpose}</td>
                    <td>{s.applicationVersion}</td>
                    <td>{s.operatingSystem}</td>
                    <td>
                      <span className={`badge ${ragBadge(s.hardwareSpecStatus)}`}>
                        Spec: {s.hardwareSpecStatus}
                      </span>{' '}
                      <span className={`badge ${ragBadge(s.applicationVersionStatus)}`}>
                        Ver: {s.applicationVersionStatus}
                      </span>
                    </td>
                    <td>{s.backupMethod}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* TAB: SMACC Settings (3-column matching video) */}
      {tab === 'smacc' && (
        <div className="card">
          <div className="card-header">
            <h3>SMACC Settings</h3>
          </div>
          <div className="card-body">
            <div className="settings-3col">
              <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
                <div className="form-group">
                  <label htmlFor="doc-slm-portal-url">SLM Portal URL</label>
                  <input id="doc-slm-portal-url"
                    className="input"
                    disabled={!canEdit}
                    value={draft.smaccSettings.portalUrl}
                    onChange={(e) =>
                      patch({
                        smaccSettings: { ...draft.smaccSettings, portalUrl: e.target.value },
                      })
                    }
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-portal-authentication-method">Portal Authentication Method</label>
                  <select id="doc-portal-authentication-method"
                    className="select"
                    disabled={!canEdit}
                    value={draft.smaccSettings.portalAuthMethod}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          portalAuthMethod: e.target.value as 'SSO' | 'User Accounts',
                        },
                      })
                    }
                  >
                    <option value="SSO">SSO</option>
                    <option value="User Accounts">User Accounts</option>
                  </select>
                </div>
                <label className="toggle-item">
                  <span>AD Device Discovery</span>
                  <input
                    type="checkbox"
                    disabled={!canEdit}
                    checked={draft.smaccSettings.adDeviceDiscovery}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          adDeviceDiscovery: e.target.checked,
                        },
                      })
                    }
                  />
                </label>
                <label className="toggle-item">
                  <span>Cloud App Metering</span>
                  <input
                    type="checkbox"
                    disabled={!canEdit}
                    checked={draft.smaccSettings.cloudAppMetering}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          cloudAppMetering: e.target.checked,
                        },
                      })
                    }
                  />
                </label>
              </div>

              <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
                <label className="toggle-item">
                  <span>Device Quarantine Active</span>
                  <input
                    type="checkbox"
                    disabled={!canEdit}
                    checked={draft.smaccSettings.deviceQuarantineActive}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          deviceQuarantineActive: e.target.checked,
                        },
                      })
                    }
                  />
                </label>
                <div className="form-group">
                  <label htmlFor="doc-device-quarantine-days">Device Quarantine Days</label>
                  <input id="doc-device-quarantine-days"
                    className="input"
                    type="number"
                    disabled={!canEdit}
                    value={draft.smaccSettings.deviceQuarantineDays}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          deviceQuarantineDays: Number(e.target.value),
                        },
                      })
                    }
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-quarantine-delete-action">Quarantine Delete Action</label>
                  <select id="doc-quarantine-delete-action"
                    className="select"
                    disabled={!canEdit}
                    value={draft.smaccSettings.quarantineAction}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          quarantineAction: e.target.value as 'Delete' | 'Inactive' | 'Archive',
                        },
                      })
                    }
                  >
                    <option value="Delete">Delete</option>
                    <option value="Inactive">Inactive</option>
                    <option value="Archive">Archive</option>
                  </select>
                </div>
              </div>

              <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
                <label className="toggle-item">
                  <span>User Quarantine Active</span>
                  <input
                    type="checkbox"
                    disabled={!canEdit}
                    checked={draft.smaccSettings.userQuarantineActive}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          userQuarantineActive: e.target.checked,
                        },
                      })
                    }
                  />
                </label>
                <div className="form-group">
                  <label htmlFor="doc-user-quarantine-days">User Quarantine Days</label>
                  <input id="doc-user-quarantine-days"
                    className="input"
                    type="number"
                    disabled={!canEdit}
                    value={draft.smaccSettings.userQuarantineDays}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          userQuarantineDays: Number(e.target.value),
                        },
                      })
                    }
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-compliance-cleanup-months">Compliance Cleanup Months</label>
                  <input id="doc-compliance-cleanup-months"
                    className="input"
                    type="number"
                    disabled={!canEdit}
                    value={draft.smaccSettings.complianceCleanupMonths}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          complianceCleanupMonths: Number(e.target.value),
                        },
                      })
                    }
                  />
                </div>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* TAB: Atlas Settings (3-column matching video) */}
      {tab === 'atlas' && (
        <div className="card">
          <div className="card-header">
            <h3>Atlas Platform Settings</h3>
          </div>
          <div className="card-body">
            <div className="settings-3col">
              <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
                <div className="form-group">
                  <label htmlFor="doc-portal-authentication-method-2">Portal Authentication Method</label>
                  <select id="doc-portal-authentication-method-2"
                    className="select"
                    disabled={!canEdit}
                    value={draft.atlasSettings.portalAuthMethod}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          portalAuthMethod: e.target.value as 'SSO' | 'User Accounts',
                        },
                      })
                    }
                  >
                    <option value="SSO">SSO</option>
                    <option value="User Accounts">User Accounts</option>
                  </select>
                </div>
                <div className="form-group">
                  <label htmlFor="doc-external-access">External Access</label>
                  <input id="doc-external-access"
                    className="input"
                    disabled={!canEdit}
                    value={draft.atlasSettings.externalAccess}
                    onChange={(e) =>
                      patch({
                        atlasSettings: { ...draft.atlasSettings, externalAccess: e.target.value },
                      })
                    }
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-allowlist-file-extensions">Allowlist File Extensions</label>
                  <input id="doc-allowlist-file-extensions"
                    className="input"
                    disabled={!canEdit}
                    value={draft.atlasSettings.allowlistFileExtensions}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          allowlistFileExtensions: e.target.value,
                        },
                      })
                    }
                  />
                </div>
              </div>

              <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
                <div className="form-group">
                  <label htmlFor="doc-device-quarantine-days-2">Device Quarantine Days</label>
                  <input id="doc-device-quarantine-days-2"
                    className="input"
                    type="number"
                    disabled={!canEdit}
                    value={draft.atlasSettings.deviceQuarantineDays}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          deviceQuarantineDays: Number(e.target.value),
                        },
                      })
                    }
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-quarantine-delete-action-2">Quarantine Delete Action</label>
                  <select id="doc-quarantine-delete-action-2"
                    className="select"
                    disabled={!canEdit}
                    value={draft.atlasSettings.deviceQuarantineDeleteAction}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          deviceQuarantineDeleteAction: e.target.value as
                            | 'Delete'
                            | 'Inactive'
                            | 'Archive',
                        },
                      })
                    }
                  >
                    <option value="Delete">Delete</option>
                    <option value="Inactive">Inactive</option>
                    <option value="Archive">Archive</option>
                  </select>
                </div>
                <label className="toggle-item">
                  <span>Enable Atlassian Integration</span>
                  <input
                    type="checkbox"
                    disabled={!canEdit}
                    checked={draft.atlasSettings.enableAtlassianIntegration}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          enableAtlassianIntegration: e.target.checked,
                        },
                      })
                    }
                  />
                </label>
              </div>

              <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
                <div className="form-group">
                  <label htmlFor="doc-historic-software-usage-metering-months">Historic Software Usage Metering (Months)</label>
                  <input id="doc-historic-software-usage-metering-months"
                    className="input"
                    type="number"
                    disabled={!canEdit}
                    value={draft.atlasSettings.historicSoftwareUsageMeteringMonths}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          historicSoftwareUsageMeteringMonths: Number(e.target.value),
                        },
                      })
                    }
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="doc-user-quarantine-days-2">User Quarantine Days</label>
                  <input id="doc-user-quarantine-days-2"
                    className="input"
                    type="number"
                    disabled={!canEdit}
                    value={draft.atlasSettings.userQuarantineDays}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          userQuarantineDays: Number(e.target.value),
                        },
                      })
                    }
                  />
                </div>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* TAB: Currency Management */}
      {tab === 'currency' && (
        <div className="card">
          <div className="card-header">
            <h3>Currency Management ({draft.currencies.length})</h3>
            {canEdit && (
              <button
                className="btn btn-primary"
                onClick={() =>
                  setEditingCurrency({
                    id: `cur-${Date.now()}`,
                    currencyName: '',
                    description: '',
                    currencyRate: 1,
                    isBaseCurrency: false,
                    healthcheckState: 'Green',
                    comment: '',
                  })
                }
              >
                <Plus size={14} /> New Currency
              </button>
            )}
          </div>
          <div className="card-body">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Currency</th>
                  <th>Description</th>
                  <th>Rate</th>
                  <th>Base</th>
                  <th>HC State</th>
                  <th>Comment</th>
                </tr>
              </thead>
              <tbody>
                {draft.currencies.map((c) => (
                  <tr
                    key={c.id}
                    className="clickable"
                    onClick={() => canEdit && setEditingCurrency({ ...c })}
                  >
                    <td style={{ fontWeight: 600 }}>
                      {canEdit ? <button type="button" className="table-link">{c.currencyName}</button> : c.currencyName}
                    </td>
                    <td>{c.description}</td>
                    <td>{c.currencyRate}</td>
                    <td>{c.isBaseCurrency ? 'Yes' : 'No'}</td>
                    <td>
                      <span className={`badge ${ragBadge(c.healthcheckState)}`}>
                        {c.healthcheckState}
                      </span>
                    </td>
                    <td>{c.comment}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* TAB: Connectors */}
      {tab === 'connectors' && (
        <div className="card">
          <div className="card-header">
            <h3>SIM Connectors &amp; Product Tests ({linkedProducts.length})</h3>
          </div>
          <div className="card-body">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Product</th>
                  <th>Product Set</th>
                  <th>Schedule</th>
                  <th>Passed Portal Test</th>
                  <th>Passed Aggregation Test</th>
                  <th>Testing Note</th>
                </tr>
              </thead>
              <tbody>
                {linkedProducts.map((p) => (
                  <tr key={p.id}>
                    <td style={{ fontWeight: 600 }}>{p.productName}</td>
                    <td>{p.productSet}</td>
                    <td>{p.schedule}</td>
                    <td>
                      <span className={`badge ${p.passedPortalTest ? 'badge-green' : 'badge-red'}`}>
                        {p.passedPortalTest ? 'Yes' : 'No'}
                      </span>
                    </td>
                    <td>
                      <span
                        className={`badge ${p.passedAggregationTest ? 'badge-green' : 'badge-red'}`}
                      >
                        {p.passedAggregationTest ? 'Yes' : 'No'}
                      </span>
                    </td>
                    <td>{p.testingNote}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* TAB: Users & Contact Imports */}
      {tab === 'users' && (
        <div>
          <div className="card">
            <div className="card-header">
              <h3>Contact Imports ({draft.contactImports.length})</h3>
            </div>
            <div className="card-body">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Import Name</th>
                    <th>Import File</th>
                    <th>Status</th>
                    <th>Imported Records</th>
                    <th>Failed Records</th>
                  </tr>
                </thead>
                <tbody>
                  {draft.contactImports.map((ci) => (
                    <tr key={ci.id}>
                      <td style={{ fontWeight: 600 }}>{ci.importName}</td>
                      <td>{ci.importFile}</td>
                      <td>
                        <span className="badge badge-green">{ci.status}</span>
                      </td>
                      <td>{ci.importedRecords}</td>
                      <td>{ci.failedRecords}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <h3>Users / Contacts ({linkedContacts.length})</h3>
            </div>
            <div className="card-body">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Full Name</th>
                    <th>Application Username</th>
                    <th>Email</th>
                    <th>Flag on HC (90d+)</th>
                    <th>Application Role</th>
                    <th>Last Activity</th>
                  </tr>
                </thead>
                <tbody>
                  {linkedContacts.map((c) => (
                    <tr key={c.id}>
                      <td style={{ fontWeight: 600 }}>{c.fullName}</td>
                      <td>{c.applicationUsername}</td>
                      <td>{c.email}</td>
                      <td>
                        <span
                          className={`badge ${c.flagOnHealthcheck ? 'badge-amber' : 'badge-green'}`}
                        >
                          {c.flagOnHealthcheck ? 'Yes' : 'No'}
                        </span>
                      </td>
                      <td>{c.applicationRole}</td>
                      <td>{c.lastActivityDate}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}

      {/* TAB: Snow Agents */}
      {tab === 'agents' && (
        <div className="card">
          <div className="card-header">
            <h3>Snow Agents ({draft.agents.length})</h3>
            {canEdit && (
              <button
                className="btn btn-primary"
                onClick={() =>
                  setAddingAgent({
                    id: `agt-${Date.now()}`,
                    agentName: '',
                    operatingSystem: 'Windows',
                    endpointAddress: '',
                    agentVersion: '7.1.0',
                    loggingLevel: 'Info',
                    cloudAppMetering: true,
                  })
                }
              >
                <Plus size={14} /> New Agent
              </button>
            )}
          </div>
          <div className="card-body">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Agent Name</th>
                  <th>Operating System</th>
                  <th>Endpoint Address</th>
                  <th>Version</th>
                  <th>Cloud App Metering</th>
                </tr>
              </thead>
              <tbody>
                {draft.agents.map((a) => (
                  <tr
                    key={a.id}
                    className={canEdit ? 'clickable' : undefined}
                    onClick={() => canEdit && setAddingAgent({ ...a })}
                  >
                    <td style={{ fontWeight: 600 }}>
                      {canEdit ? <button type="button" className="table-link">{a.agentName}</button> : a.agentName}
                    </td>
                    <td>{a.operatingSystem}</td>
                    <td>{a.endpointAddress}</td>
                    <td>{a.agentVersion}</td>
                    <td>{a.cloudAppMetering ? 'Yes' : 'No'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* Template fields with no other home (saved in templateFields under the tag name) */}
      {tab === 'signoff' && renderTemplateFields(SIGNOFF_EXTRA_GROUP)}
      {tab === 'smacc' && renderTemplateFields(SMACC_DATACENTRE_GROUP)}
      {tab === 'atlas' && renderTemplateFields(ATLAS_EXTRA_GROUP)}
      {tab === 'connectors' && renderTemplateFields(SIM_CONFIG_GROUP)}
      {tab === 'agents' && renderTemplateFields(INVENTORY_OVERVIEW_GROUP)}
      {tab === 'utilisation' && (
        <>
          {renderTemplateFields(PRODUCT_UTILISATION_GROUP)}
          {renderTemplateFields(APPLICATIONS_LICENSES_GROUP)}
        </>
      )}
      {tab === 'modules' && renderTemplateFields(SUS_CONFIG_GROUP)}

      {/* Drawer: Recommendation */}
      {editingRec && (
        <div className="overlay" data-dismiss onClick={() => setEditingRec(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <h3>Healthcheck Recommendation</h3>
              <button className="btn-icon" aria-label="Close" onClick={() => setEditingRec(null)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleSaveRec} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
              <div className="drawer-body">
                <div className="form-group" style={{ marginBottom: 12 }}>
                  <label htmlFor="doc-severity">Severity</label>
                  <select id="doc-severity"
                    className="select"
                    value={editingRec.severity}
                    onChange={(e) =>
                      setEditingRec({
                        ...editingRec,
                        severity: e.target.value as DocumentRecommendation['severity'],
                      })
                    }
                  >
                    <option value="PRIORITY IMPROVEMENTS REQUIRED">PRIORITY IMPROVEMENTS REQUIRED</option>
                    <option value="ENHANCED UTILISATION OPPORTUNITIES">ENHANCED UTILISATION OPPORTUNITIES</option>
                    <option value="BEST PRACTICE ADJUSTMENTS">BEST PRACTICE ADJUSTMENTS</option>
                  </select>
                </div>
                <div className="form-group">
                  <label htmlFor="doc-comment">Comment *</label>
                  <textarea id="doc-comment"
                    className="textarea"
                    rows={4}
                    required
                    value={editingRec.comment}
                    onChange={(e) => setEditingRec({ ...editingRec, comment: e.target.value })}
                  />
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setEditingRec(null)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  Save Recommendation
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Drawer: Currency */}
      {editingCurrency && (
        <div className="overlay" data-dismiss onClick={() => setEditingCurrency(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <h3>Currency Management</h3>
              <button className="btn-icon" aria-label="Close" onClick={() => setEditingCurrency(null)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleSaveCurrency} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
              <div className="drawer-body">
                <div className="form-grid">
                  <div className="form-group">
                    <label htmlFor="doc-currency-name">Currency Name *</label>
                    <input id="doc-currency-name"
                      className="input"
                      required
                      value={editingCurrency.currencyName}
                      onChange={(e) =>
                        setEditingCurrency({ ...editingCurrency, currencyName: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-rate">Rate</label>
                    <input id="doc-rate"
                      className="input"
                      type="number"
                      step="0.01"
                      value={editingCurrency.currencyRate}
                      onChange={(e) =>
                        setEditingCurrency({
                          ...editingCurrency,
                          currencyRate: Number(e.target.value),
                        })
                      }
                    />
                  </div>
                  <div className="form-group full">
                    <label htmlFor="doc-description">Description</label>
                    <input id="doc-description"
                      className="input"
                      value={editingCurrency.description}
                      onChange={(e) =>
                        setEditingCurrency({ ...editingCurrency, description: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-hc-state">HC State</label>
                    <select id="doc-hc-state"
                      className="select"
                      value={editingCurrency.healthcheckState}
                      onChange={(e) =>
                        setEditingCurrency({
                          ...editingCurrency,
                          healthcheckState: e.target.value as HealthStatus,
                        })
                      }
                    >
                      <option value="Green">Green</option>
                      <option value="Amber">Amber</option>
                      <option value="Red">Red</option>
                    </select>
                  </div>
                  <div className="form-group full">
                    <label htmlFor="doc-hc-comment">HC Comment</label>
                    <textarea id="doc-hc-comment"
                      className="textarea"
                      rows={3}
                      value={editingCurrency.comment}
                      onChange={(e) =>
                        setEditingCurrency({ ...editingCurrency, comment: e.target.value })
                      }
                    />
                  </div>
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setEditingCurrency(null)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  Save Currency
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Drawer: Edit Server RAG / Spec */}
      {editingServer && (
        <div className="overlay" data-dismiss onClick={() => setEditingServer(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <h3>{editingServer.id ? editingServer.serverName : 'Add Server'}</h3>
              <button className="btn-icon" aria-label="Close" onClick={() => setEditingServer(null)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleSaveServer} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
              <div className="drawer-body">
                <div className="form-grid">
                  <div className="form-group full">
                    <label htmlFor="doc-server-name">Server Name</label>
                    <input id="doc-server-name"
                      className="input"
                      disabled={!canEdit}
                      required
                      maxLength={200}
                      placeholder="e.g. SC-SLM-CP01.softcat.local"
                      value={editingServer.serverName}
                      onChange={(e) => setEditingServer({ ...editingServer, serverName: e.target.value })}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-owner">Owner</label>
                    <select id="doc-owner"
                      className="select"
                      disabled={!canEdit}
                      value={editingServer.owner}
                      onChange={(e) =>
                        setEditingServer({ ...editingServer, owner: e.target.value as MasterServer['owner'] })
                      }
                    >
                      <option value="Softcat Owned">Softcat Owned</option>
                      <option value="Customer Owned">Customer Owned</option>
                    </select>
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-purpose">Purpose</label>
                    <select id="doc-purpose"
                      className="select"
                      disabled={!canEdit}
                      value={editingServer.purpose}
                      onChange={(e) =>
                        setEditingServer({ ...editingServer, purpose: e.target.value as MasterServer['purpose'] })
                      }
                    >
                      {SERVER_PURPOSES.map((p) => (
                        <option key={p} value={p}>
                          {p}
                        </option>
                      ))}
                    </select>
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-operating-system">Operating System</label>
                    <input id="doc-operating-system"
                      className="input"
                      disabled={!canEdit}
                      value={editingServer.operatingSystem}
                      onChange={(e) => setEditingServer({ ...editingServer, operatingSystem: e.target.value })}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-cpu">CPU</label>
                    <input id="doc-cpu"
                      className="input"
                      disabled={!canEdit}
                      placeholder="e.g. 8 vCPU"
                      value={editingServer.cpuSpec}
                      onChange={(e) => setEditingServer({ ...editingServer, cpuSpec: e.target.value })}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-ram-gb">RAM (GB)</label>
                    <input id="doc-ram-gb"
                      className="input"
                      type="number"
                      min={0}
                      max={65536}
                      disabled={!canEdit}
                      value={editingServer.ramGb}
                      onChange={(e) =>
                        setEditingServer({ ...editingServer, ramGb: Math.max(0, Number(e.target.value) || 0) })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-disk-storage">Disk Storage</label>
                    <input id="doc-disk-storage"
                      className="input"
                      disabled={!canEdit}
                      placeholder="e.g. C: 120 GB, D: 500 GB"
                      value={editingServer.diskStorageSummary}
                      onChange={(e) => setEditingServer({ ...editingServer, diskStorageSummary: e.target.value })}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-backup-method">Backup Method</label>
                    <select id="doc-backup-method"
                      className="select"
                      disabled={!canEdit}
                      value={editingServer.backupMethod}
                      onChange={(e) =>
                        setEditingServer({
                          ...editingServer,
                          backupMethod: e.target.value as MasterServer['backupMethod'],
                        })
                      }
                    >
                      <option value="Druva">Druva</option>
                      <option value="Local">Local</option>
                      <option value="No Backups">No Backups</option>
                    </select>
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-backup-frequency">Backup Frequency</label>
                    <input id="doc-backup-frequency"
                      className="input"
                      disabled={!canEdit}
                      placeholder="e.g. Daily"
                      value={editingServer.backupFrequency}
                      onChange={(e) => setEditingServer({ ...editingServer, backupFrequency: e.target.value })}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-backup-retention">Backup Retention</label>
                    <input id="doc-backup-retention"
                      className="input"
                      disabled={!canEdit}
                      placeholder="e.g. 30 days"
                      value={editingServer.backupRetentionPeriod}
                      onChange={(e) =>
                        setEditingServer({ ...editingServer, backupRetentionPeriod: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-application-version">Application Version</label>
                    <ApplicationVersionSelect
                      id="doc-application-version"
                      disabled={!canEdit}
                      value={editingServer.applicationVersion}
                      onChange={(applicationVersion) => setEditingServer({ ...editingServer, applicationVersion })}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-spec-rag">Spec RAG</label>
                    <select id="doc-spec-rag"
                      className="select"
                      disabled={!canEdit}
                      value={editingServer.hardwareSpecStatus}
                      onChange={(e) =>
                        setEditingServer({
                          ...editingServer,
                          hardwareSpecStatus: e.target.value as HealthStatus,
                        })
                      }
                    >
                      <option value="Green">Green</option>
                      <option value="Amber">Amber</option>
                      <option value="Red">Red</option>
                    </select>
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-version-rag">Version RAG</label>
                    <select id="doc-version-rag"
                      className="select"
                      disabled={!canEdit}
                      value={editingServer.applicationVersionStatus}
                      onChange={(e) =>
                        setEditingServer({
                          ...editingServer,
                          applicationVersionStatus: e.target.value as HealthStatus,
                        })
                      }
                    >
                      <option value="Green">Green</option>
                      <option value="Amber">Amber</option>
                      <option value="Red">Red</option>
                    </select>
                  </div>
                  <div className="form-group full">
                    <label htmlFor="doc-spec-comment">Spec Comment</label>
                    <input id="doc-spec-comment"
                      className="input"
                      disabled={!canEdit}
                      value={editingServer.hardwareSpecComment}
                      onChange={(e) =>
                        setEditingServer({ ...editingServer, hardwareSpecComment: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group full">
                    <label htmlFor="doc-version-comment">Version Comment</label>
                    <input id="doc-version-comment"
                      className="input"
                      disabled={!canEdit}
                      value={editingServer.applicationVersionComment}
                      onChange={(e) =>
                        setEditingServer({
                          ...editingServer,
                          applicationVersionComment: e.target.value,
                        })
                      }
                    />
                  </div>
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setEditingServer(null)}>
                  Cancel
                </button>
                {canEdit && (
                  <button type="submit" className="btn btn-primary" disabled={savingServer}>
                    {savingServer ? 'Saving…' : editingServer.id ? 'Save Server' : 'Add Server'}
                  </button>
                )}
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Drawer: Add Agent */}
      {addingAgent && (
        <div className="overlay" data-dismiss onClick={() => setAddingAgent(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <h3>{draft.agents.some((a) => a.id === addingAgent.id) ? 'Edit Snow Agent' : 'New Snow Agent'}</h3>
              <button className="btn-icon" aria-label="Close" onClick={() => setAddingAgent(null)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleSaveAgent} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
              <div className="drawer-body">
                <div className="form-grid">
                  <div className="form-group full">
                    <label htmlFor="doc-agent-name">Agent Name *</label>
                    <input id="doc-agent-name"
                      className="input"
                      required
                      value={addingAgent.agentName}
                      onChange={(e) => setAddingAgent({ ...addingAgent, agentName: e.target.value })}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-operating-system-2">Operating System</label>
                    <select id="doc-operating-system-2"
                      className="select"
                      value={addingAgent.operatingSystem}
                      onChange={(e) =>
                        setAddingAgent({
                          ...addingAgent,
                          operatingSystem: e.target.value as DocumentAgent['operatingSystem'],
                        })
                      }
                    >
                      <option value="Windows">Windows</option>
                      <option value="Mac">Mac</option>
                      <option value="Linux">Linux</option>
                      <option value="Unix">Unix</option>
                      <option value="Other">Other</option>
                    </select>
                  </div>
                  <div className="form-group">
                    <label htmlFor="doc-agent-version">Agent Version</label>
                    <input id="doc-agent-version"
                      className="input"
                      value={addingAgent.agentVersion}
                      onChange={(e) =>
                        setAddingAgent({ ...addingAgent, agentVersion: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group full">
                    <label htmlFor="doc-endpoint-address">Endpoint Address</label>
                    <input id="doc-endpoint-address"
                      className="input"
                      value={addingAgent.endpointAddress}
                      onChange={(e) =>
                        setAddingAgent({ ...addingAgent, endpointAddress: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="agent-logging">Logging Level</label>
                    <input
                      id="agent-logging"
                      className="input"
                      value={addingAgent.loggingLevel}
                      onChange={(e) => setAddingAgent({ ...addingAgent, loggingLevel: e.target.value })}
                    />
                  </div>
                  <label className="toggle-item">
                    <span>SaaS / Cloud App Metering</span>
                    <input
                      type="checkbox"
                      checked={addingAgent.cloudAppMetering}
                      onChange={(e) => setAddingAgent({ ...addingAgent, cloudAppMetering: e.target.checked })}
                    />
                  </label>
                  {AGENT_TEXT_FIELDS.map(([key, label]) => (
                    <div className="form-group" key={key}>
                      <label htmlFor={`agent-${key}`}>{label}</label>
                      <input
                        id={`agent-${key}`}
                        className="input"
                        value={(addingAgent[key] as string | undefined) ?? ''}
                        onChange={(e) => setAddingAgent({ ...addingAgent, [key]: e.target.value })}
                      />
                    </div>
                  ))}
                  <label className="toggle-item">
                    <span>SSL Verify</span>
                    <input
                      type="checkbox"
                      checked={addingAgent.sslVerify ?? false}
                      onChange={(e) => setAddingAgent({ ...addingAgent, sslVerify: e.target.checked })}
                    />
                  </label>
                  <div className="form-group">
                    <label htmlFor="agent-installations">Deployed Installations</label>
                    <input
                      id="agent-installations"
                      className="input"
                      type="number"
                      min={0}
                      value={addingAgent.installationsCount ?? ''}
                      onChange={(e) =>
                        setAddingAgent({
                          ...addingAgent,
                          installationsCount: e.target.value === '' ? undefined : Number(e.target.value),
                        })
                      }
                    />
                  </div>
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setAddingAgent(null)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  {draft.agents.some((a) => a.id === addingAgent.id) ? 'Save Agent' : 'Add Agent'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
