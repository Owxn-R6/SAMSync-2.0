import React, { Suspense, lazy, useCallback, useEffect, useState } from 'react';
import { Link, useParams, useSearchParams } from 'react-router-dom';
import { AlertTriangle, ArrowLeft, X } from 'lucide-react';
import { PageSkeleton } from '../components/PageSkeleton';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';
import { useSaveShortcut } from '../hooks/useSaveShortcut';
import { DocumentReviewPanel } from '../components/DocumentReviewPanel';
import { useRecordDraft } from '../components/useRecordDraft';
import { ApiError, apiJson } from '../api/client';
import { TemplateFieldsCard } from '../components/TemplateFieldsCard';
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
  DocumentRecommendation,
  GeneratePdfResponse,
  MasterServer,
  SamDocument,
} from '../types';
import { DOC_TABS, mergeDraft, type DocTab } from './documentDetail/shared';
import { serversForAccount } from '../utils/serverHealth';
import { useDocumentSnapshots } from './documentDetail/useDocumentSnapshots';
import { usePublishedTemplates } from './documentDetail/usePublishedTemplates';
import { DocumentCommandBar } from './documentDetail/DocumentCommandBar';
import { FrozenBanner } from './documentDetail/FrozenBanner';
import { DocumentTabBar } from './documentDetail/DocumentTabBar';
import { DetailsTab } from './documentDetail/DetailsTab';

const PreviewTab = lazy(() => import('./documentDetail/PreviewTab').then((m) => ({ default: m.PreviewTab })));
const HistoryTab = lazy(() => import('./documentDetail/HistoryTab').then((m) => ({ default: m.HistoryTab })));
const SignOffTab = lazy(() => import('./documentDetail/SignOffTab').then((m) => ({ default: m.SignOffTab })));
const OverviewTab = lazy(() => import('./documentDetail/OverviewTab').then((m) => ({ default: m.OverviewTab })));
const AdviceTab = lazy(() => import('./documentDetail/AdviceTab').then((m) => ({ default: m.AdviceTab })));
const ServersTab = lazy(() => import('./documentDetail/ServersTab').then((m) => ({ default: m.ServersTab })));
const SmaccTab = lazy(() => import('./documentDetail/SmaccTab').then((m) => ({ default: m.SmaccTab })));
const AtlasTab = lazy(() => import('./documentDetail/AtlasTab').then((m) => ({ default: m.AtlasTab })));
const CurrencyTab = lazy(() => import('./documentDetail/CurrencyTab').then((m) => ({ default: m.CurrencyTab })));
const ConnectorsTab = lazy(() => import('./documentDetail/ConnectorsTab').then((m) => ({ default: m.ConnectorsTab })));
const UsersTab = lazy(() => import('./documentDetail/UsersTab').then((m) => ({ default: m.UsersTab })));
const AgentsTab = lazy(() => import('./documentDetail/AgentsTab').then((m) => ({ default: m.AgentsTab })));
const RecommendationDrawer = lazy(() => import('./documentDetail/RecommendationDrawer').then((m) => ({ default: m.RecommendationDrawer })));
const CurrencyDrawer = lazy(() => import('./documentDetail/CurrencyDrawer').then((m) => ({ default: m.CurrencyDrawer })));
const ServerDrawer = lazy(() => import('./documentDetail/ServerDrawer').then((m) => ({ default: m.ServerDrawer })));
const AgentDrawer = lazy(() => import('./documentDetail/AgentDrawer').then((m) => ({ default: m.AgentDrawer })));

export const DocumentDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const { can, role } = useRole();
  const { showToast } = useToast();
  const {
    accounts = [],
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
  // ?tab= keeps the tab over a reload or a shared link; replaced, so Back still leaves the document
  const [searchParams, setSearchParams] = useSearchParams();
  const [tab, setTab] = useState<DocTab>(() => DOC_TABS.find((t) => t === searchParams.get('tab')) ?? 'details');
  useEffect(() => {
    if ((searchParams.get('tab') ?? 'details') === tab) return;
    const next = new URLSearchParams(searchParams);
    if (tab === 'details') next.delete('tab');
    else next.set('tab', tab);
    setSearchParams(next, { replace: true });
    // eslint-disable-next-line react-hooks/exhaustive-deps -- when the tab or the document changes
  }, [tab, id]);

  const templates = usePublishedTemplates(role);
  const { snapshots, snapshotsLoading, loadSnapshots } = useDocumentSnapshots(id, role);
  const [preview, setPreview] = useState<DocumentPreviewResponse | null>(null);
  const [previewLoading, setPreviewLoading] = useState(false);
  const [generatingPdf, setGeneratingPdf] = useState<'Draft' | 'Final' | null>(null);
  const [sowRequireApproval, setSowRequireApproval] = useState(false);
  const [unfreezing, setUnfreezing] = useState(false);
  // Each generated version is a minor (1.2 -> 1.3) or major (1.2 -> 2.0) change
  const [change, setChange] = useState<'minor' | 'major'>('minor');
  const [revisionReason, setRevisionReason] = useState<string | null>(null);

  // Drawer state lives here so a drawer stays open (and keeps its edits) if the tab changes under it
  const [editingRec, setEditingRec] = useState<DocumentRecommendation | null>(null);
  const [editingCurrency, setEditingCurrency] = useState<DocumentCurrency | null>(null);
  const [editingServer, setEditingServer] = useState<MasterServer | null>(null);
  const [savingServer, setSavingServer] = useState(false);
  const [addingAgent, setAddingAgent] = useState<DocumentAgent | null>(null);
  const [newTaskName, setNewTaskName] = useState('');

  const selectedTemplate = templates.find((t) => t.id === draft?.templateId);
  const isSow = draft?.format === 'Statement of Work' || selectedTemplate?.documentType === 'Statement of Work';
  const sowApprovalRequired = isSow && sowRequireApproval;

  useEffect(() => {
    if (!isSow) return;
    let cancelled = false;
    void apiJson<{ requireApprovalForFinal?: boolean }>('/documents/sow-approval-settings', role)
      .then((res) => {
        if (!cancelled) setSowRequireApproval(Boolean(res?.requireApprovalForFinal));
      })
      .catch(() => {
        if (!cancelled) setSowRequireApproval(false);
      });
    return () => {
      cancelled = true;
    };
  }, [isSow, role]);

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

  // A link straight to the preview has no button press to render it
  const hasDraft = !!draft;
  useEffect(() => {
    if (tab === 'preview' && !preview && hasDraft) void Promise.resolve().then(() => loadPreview());
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once, when the document is there
  }, [hasDraft]);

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

  const saveFromShortcut = useCallback(() => void handleSave(), [handleSave]);
  useSaveShortcut(dirty && canEdit, saveFromShortcut);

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

  const docAccount = accounts.find((a) => a.id === draft.accountId);
  const linkedServers = docAccount
    ? serversForAccount(servers, docAccount)
    : servers.filter((s) => s.accountId === draft.accountId);
  const linkedProducts = accountProducts.filter((p) => p.accountId === draft.accountId);
  const linkedContacts = contacts.filter((c) => c.accountId === draft.accountId);

  const patch = (fields: Partial<SamDocument>) => {
    if (isFrozen) return;
    setDraft((prev) => (prev ? mergeDraft(prev, fields) : prev));
    setDirty(true);
    setSavedNotice(false);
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
    if (!canEdit || generatingPdf || (status === 'Final' && sowApprovalRequired)) return;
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

  const renderTemplateFields = (group: TemplateFieldGroup) => (
    <TemplateFieldsCard
      group={group}
      values={draft.templateFields}
      disabled={!canEdit}
      onChange={(templateFields) => patch({ templateFields })}
    />
  );

  const activeError = actionError || documentError;
  const tabProps = { draft, canEdit, patch };

  return (
    <div>
      <DocumentCommandBar
        draft={draft}
        isFrozen={isFrozen}
        dirty={dirty}
        changedElsewhere={changedElsewhere}
        savedNotice={savedNotice}
        change={change}
        setChange={setChange}
        canEdit={canEdit}
        generatingPdf={generatingPdf}
        sowApprovalRequired={sowApprovalRequired}
        snapshots={snapshots}
        saving={saving}
        handleOpenPreview={handleOpenPreview}
        handleGeneratePdf={handleGeneratePdf}
        handleDiscard={handleDiscard}
        handleSave={handleSave}
      />

      {sowApprovalRequired && !isFrozen && (
        <div className="alert-info" role="status" style={{ marginBottom: 14 }}>
          Statements of Work require review approval before being marked Final. Generate a Draft PDF and submit it for review.
        </div>
      )}

      {isFrozen && (
        <FrozenBanner
          draft={draft}
          snapshots={snapshots}
          canWrite={canWrite}
          revisionReason={revisionReason}
          setRevisionReason={setRevisionReason}
          unfreezing={unfreezing}
          handleUnfreezeRevision={handleUnfreezeRevision}
        />
      )}

      {activeError && (
        <div
          className="alert-error"
          role="alert"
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

      <DocumentTabBar
        draft={draft}
        tab={tab}
        setTab={setTab}
        snapshotCount={snapshots.length}
        handleOpenPreview={handleOpenPreview}
        loadSnapshots={loadSnapshots}
      />

      <Suspense fallback={<PageSkeleton />}>
        {tab === 'details' && <DetailsTab {...tabProps} templates={templates} sowApprovalRequired={sowApprovalRequired} />}
        {tab === 'preview' && (
          <PreviewTab
            {...tabProps}
            templates={templates}
            preview={preview}
            previewLoading={previewLoading}
            loadPreview={loadPreview}
            generatingPdf={generatingPdf}
            sowApprovalRequired={sowApprovalRequired}
            handleGeneratePdf={handleGeneratePdf}
          />
        )}
        {tab === 'history' && (
          <HistoryTab
            draft={draft}
            role={role}
            snapshots={snapshots}
            snapshotsLoading={snapshotsLoading}
            loadSnapshots={loadSnapshots}
          />
        )}
        {tab === 'signoff' && (
          <SignOffTab {...tabProps} newTaskName={newTaskName} setNewTaskName={setNewTaskName} />
        )}
        {tab === 'overview' && <OverviewTab {...tabProps} />}
        {tab === 'advice' && <AdviceTab draft={draft} canEdit={canEdit} dirty={dirty} setEditingRec={setEditingRec} />}
        {tab === 'servers' && (
          <ServersTab
            draft={draft}
            canEdit={canEdit}
            linkedServers={linkedServers}
            setEditingServer={setEditingServer}
          />
        )}
        {tab === 'smacc' && <SmaccTab {...tabProps} />}
        {tab === 'atlas' && <AtlasTab {...tabProps} />}
        {tab === 'currency' && (
          <CurrencyTab draft={draft} canEdit={canEdit} setEditingCurrency={setEditingCurrency} />
        )}
        {tab === 'connectors' && <ConnectorsTab linkedProducts={linkedProducts} />}
        {tab === 'users' && <UsersTab draft={draft} linkedContacts={linkedContacts} />}
        {tab === 'agents' && <AgentsTab draft={draft} canEdit={canEdit} setAddingAgent={setAddingAgent} />}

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
      </Suspense>

      <Suspense fallback={null}>
        {editingRec && (
          <RecommendationDrawer {...tabProps} editingRec={editingRec} setEditingRec={setEditingRec} />
        )}
        {editingCurrency && (
          <CurrencyDrawer {...tabProps} editingCurrency={editingCurrency} setEditingCurrency={setEditingCurrency} />
        )}
        {editingServer && (
          <ServerDrawer
            canEdit={canEdit}
            editingServer={editingServer}
            setEditingServer={setEditingServer}
            savingServer={savingServer}
            handleSaveServer={handleSaveServer}
          />
        )}
        {addingAgent && <AgentDrawer {...tabProps} addingAgent={addingAgent} setAddingAgent={setAddingAgent} />}
      </Suspense>
    </div>
  );
};
