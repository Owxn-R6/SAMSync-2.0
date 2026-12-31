import { HelpTip } from '../components/HelpTip';
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { Navigate, useParams, useSearchParams } from 'react-router-dom';
import { appLabel } from '../utils/appLabel';
import {
  Activity,
  Database,
  KeyRound,
  Pencil,
  Play,
  Plus,
  RefreshCw,
  RotateCcw,
  Trash2,
  Archive,
  X,
  Zap,
} from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { useReconnectCount } from '../api/connection';
import { AUTHORIZATION_CODE_AUTH_MODE, SIGN_IN_STORAGE_KEY } from '../utils/oauthSignIn';
import {
  AccountOption,
  BulkTestResponse,
  ConnectionDataset,
  ConnectionPollResponse,
  ConnectorDatasetDefinition,
  ConnectorTestLog,
  ConnectorTestPreview,
  ConnectorTestResponse,
  DatasetPollResult,
  OutboundProcessResponse,
  OutboundSyncJob,
  PlatformConnection,
} from '../types';
import { readOnlyByDefault } from './connectionDirection';
import { regionFor, regionLabel, SnowAtlasStep } from './snowAtlas';
import { ConnectionForm } from './ConnectionForm';
import { AutomaticRaising } from './AutomaticRaising';
import { ServiceNowCodes } from './ServiceNowCodes';
import { PlatformDoors, Trail, VendorDoors } from './VendorCards';
import { connectionState, isPlatform, isRetired, JOB_FED_TYPES, platformFor, STATE_TEXT, vendorBySlug } from './vendors';
import { ReadPreviewOverlay, StepList, TestOutcome } from './SnowAtlasParts';
import { useOnChange } from '../hooks/useOnChange';
import { ConnectionListView, RetiredConnections, ViewSwitch } from './ConnectionListView';
import { Area, ConnectionsView, groupByArea, loadView, saveView } from './connectionAreas';
import { PollAllProgress } from './PollAllRun';
import { summaryOf, usePollAllRun } from './pollAll';
import { Combobox } from '../components/Combobox';
import { ServerMonitorCard } from '../components/ServerMonitorCard';

import { SLM_TEST_STEPS } from './snowSlm';
import { TabPanel, Tabs } from '../components/Tabs';
import { confirmDialog } from '../utils/confirmDialog';
const SNOW_ATLAS = 'SnowAtlas';
const SNOW_SLM = 'SnowSLM';
const isStepTestPlatform = (platformType: string) => platformType === SNOW_ATLAS || platformType === SNOW_SLM;

interface ConnectionsPageProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
  // Keeps the chosen view per admin
  currentUserId?: string;
  // Where Sync is, for links into it
  syncUrl?: string | null;
}

// Stands for "every shown connection" where a connection id goes
const ALL = 'all';

type ControlPlaneTab = 'connections' | 'datasets' | 'operations' | 'server-monitor';

// With more connections than this, a platform's page gets a search box
const SEARCH_FROM = 7;

function formatTimestamp(iso: string | null | undefined): string {
  if (!iso) return '—';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return d.toLocaleString();
}

function payloadText(payloadJson: string, field: string): string {
  try {
    return (JSON.parse(payloadJson) as Record<string, string | undefined>)[field] ?? '';
  } catch {
    return '';
  }
}

function statusPillClass(status: string | null | undefined): string {
  switch ((status ?? '').toLowerCase()) {
    case 'succeeded':
    case 'success':
    case 'closed':
      return 'pill-green';
    case 'halfopen':
    case 'pending':
    case 'processing':
      return 'pill-amber';
    case 'failed':
    case 'blocked':
    case 'open':
    case 'deadletter':
      return 'pill-red';
    default:
      return 'pill-muted';
  }
}

export const ConnectionsPage: React.FC<ConnectionsPageProps> = ({ onToast, currentUserId, syncUrl }) => {
  // Where we are comes from the address: /connections, then a vendor, then one of its platforms, and ?tab= for the tab
  const params = useParams();
  const vendor = vendorBySlug(params.vendor);
  const platform = platformFor(vendor, params.platform);
  const [query, setQuery] = useSearchParams();
  const tabAsked = query.get('tab');
  const activeTab: ControlPlaneTab = (tabAsked === 'datasets' && !platform?.signInOnly) || ((tabAsked === 'operations' || tabAsked === 'server-monitor') && !vendor) ? tabAsked : 'connections';
  const setActiveTab = (tab: ControlPlaneTab) => setQuery(tab === 'connections' ? {} : { tab });
  const showTabs = !vendor || !!platform;

  // Shared connection registry & catalog
  const [connections, setConnections] = useState<PlatformConnection[]>([]);
  const [accounts, setAccounts] = useState<AccountOption[]>([]);
  const [catalog, setCatalog] = useState<ConnectorDatasetDefinition[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadFailed, setLoadFailed] = useState(false);
  const [search, setSearch] = useState('');
  const [view, setView] = useState<ConnectionsView>(() => loadView(currentUserId));
  const changeView = (v: ConnectionsView) => {
    setView(v);
    saveView(currentUserId, v);
  };

  // Tab 1: Connections & Credentials + Force Test state
  const [testingId, setTestingId] = useState<string | null>(null);
  const [testingAll, setTestingAll] = useState(false);
  const [bulkTestResult, setBulkTestResult] = useState<BulkTestResponse | null>(null);
  const [lastSingleTest, setLastSingleTest] = useState<ConnectorTestResponse | null>(null);

  // The add or edit form: null when closed
  const [form, setForm] = useState<{ editing: PlatformConnection | null } | null>(null);

  // Snow Atlas connections have a step-by-step permission test.
  // The admin console only confirms the connection works: ORBIT scores the data the engine stores
  const [atlasSteps, setAtlasSteps] = useState<Record<string, TestOutcome>>({});
  const [openStepsId, setOpenStepsId] = useState<string | null>(null);
  // What a Snow Atlas test read, by connection id, and the one shown in the overlay
  const [atlasPreviews, setAtlasPreviews] = useState<Record<string, ConnectorTestPreview>>({});
  const [previewShown, setPreviewShown] = useState<{ title: string; preview: ConnectorTestPreview } | null>(null);
  const closePreview = useCallback(() => setPreviewShown(null), []);

  // Tab 2: Polling, Datasets & Table Mapping
  const [pickedConnectionId, setPickedConnectionId] = useState('');
  const [datasets, setDatasets] = useState<ConnectionDataset[]>([]);
  const [datasetsLoading, setDatasetsLoading] = useState(false);
  const [pollingConnection, setPollingConnection] = useState(false);
  const [pollingDatasetId, setPollingDatasetId] = useState<string | null>(null);
  const [lastPollBanner, setLastPollBanner] = useState<string | null>(null);
  const [allCustomers, setAllCustomers] = useState(false);
  const [hiddenPollRunId, setHiddenPollRunId] = useState<string | null>(null);

  // Dataset modal
  const [datasetModalOpen, setDatasetModalOpen] = useState(false);
  const [editingDataset, setEditingDataset] = useState<ConnectionDataset | null>(null);
  const [dsKey, setDsKey] = useState('');
  const [dsDisplayName, setDsDisplayName] = useState('');
  const [dsDirection, setDsDirection] = useState('Inbound');
  const [dsIntervalMinutes, setDsIntervalMinutes] = useState(60);
  const [dsEnabled, setDsEnabled] = useState(true);
  const [dsSelectedFields, setDsSelectedFields] = useState<string[]>([]);
  const [dsFilterConfigJson, setDsFilterConfigJson] = useState('{}');

  // Tab 3: Outbound Queue & Test Logs
  const [testLogs, setTestLogs] = useState<ConnectorTestLog[]>([]);
  const [outboundJobs, setOutboundJobs] = useState<OutboundSyncJob[]>([]);
  const [opsLoading, setOpsLoading] = useState(activeTab === 'operations');
  const [jobStatusFilter, setJobStatusFilter] = useState('All');
  const [logStatusFilter, setLogStatusFilter] = useState('All');
  const [logModeFilter, setLogModeFilter] = useState('All');
  const [processingOutbound, setProcessingOutbound] = useState(false);
  const [retryingJobId, setRetryingJobId] = useState<string | null>(null);

  const fetchConnections = useCallback(
    () =>
      Promise.all([
        adminApi.get<{
          connections: PlatformConnection[];
          accounts: AccountOption[];
        }>('/api/connections'),
        adminApi.get<{ datasets: ConnectorDatasetDefinition[] }>('/api/connections/catalog'),
      ])
        .then(([connRes, catRes]) => {
          setConnections(connRes.connections ?? []);
          setAccounts(connRes.accounts ?? []);
          setCatalog(catRes.datasets ?? []);
          setLoadFailed(false);
        })
        .catch((err) => {
          setLoadFailed(true);
          onToast(err instanceof ApiError ? err.message : 'Failed to load connections.', 'error');
        })
        .finally(() => setLoading(false)),
    [onToast]
  );
  const loadConnections = () => {
    setLoading(true);
    return fetchConnections();
  };

  const fetchDatasets = useCallback(
    (connId: string) =>
      adminApi
        .get<{ datasets: ConnectionDataset[] }>(connId === ALL ? '/api/connections/datasets' : `/api/connections/${connId}/datasets`)
        .then((res) => setDatasets(res.datasets ?? []))
        .catch((err) => onToast(err instanceof ApiError ? err.message : 'Failed to load connection datasets.', 'error'))
        .finally(() => setDatasetsLoading(false)),
    [onToast]
  );
  const loadDatasets = async (connId: string) => {
    if (!connId) {
      setDatasets([]);
      return;
    }
    setDatasetsLoading(true);
    await fetchDatasets(connId);
  };

  const fetchOperations = useCallback(() => {
    const jobQuery = jobStatusFilter !== 'All' ? `?status=${encodeURIComponent(jobStatusFilter)}&limit=50` : '?limit=50';
    const logParams = new URLSearchParams({ limit: '50' });
    if (logStatusFilter !== 'All') logParams.set('status', logStatusFilter);
    if (logModeFilter !== 'All') logParams.set('testMode', logModeFilter);

    return Promise.all([
      adminApi.get<{ logs: ConnectorTestLog[] }>(`/api/connections/test-logs?${logParams.toString()}`),
      adminApi.get<{ jobs: OutboundSyncJob[] }>(`/api/connections/outbound-jobs${jobQuery}`),
    ])
      .then(([logsRes, jobsRes]) => {
        setTestLogs(logsRes.logs ?? []);
        setOutboundJobs(jobsRes.jobs ?? []);
      })
      .catch((err) => onToast(err instanceof ApiError ? err.message : 'Failed to load test logs and outbound jobs.', 'error'))
      .finally(() => setOpsLoading(false));
  }, [jobStatusFilter, logModeFilter, logStatusFilter, onToast]);
  const loadOperations = () => {
    setOpsLoading(true);
    return fetchOperations();
  };

  // On a platform's page, only its connections can be picked
  const shown = useMemo(() => (platform ? connections.filter((c) => isPlatform(c, platform)) : connections), [connections, platform]);
  const selectedConnection = shown.find((c) => c.id === pickedConnectionId) ?? shown[0] ?? null;
  const selectedConnectionId = selectedConnection?.id ?? '';
  const datasetSource = allCustomers ? ALL : selectedConnectionId;
  const pollAll = usePollAllRun(activeTab === 'datasets' && allCustomers, (run) => {
    onToast(summaryOf(run), run.failed > 0 || run.status === 'failed' ? 'error' : 'info');
    void loadDatasets(ALL);
    void loadConnections();
  });

  useOnChange(activeTab === 'datasets' ? datasetSource : null, () => {
    if (activeTab !== 'datasets') return;
    if (datasetSource) setDatasetsLoading(true);
    else setDatasets([]);
  });
  useOnChange(activeTab === 'operations' ? fetchOperations : null, () => {
    if (activeTab === 'operations') setOpsLoading(true);
  });

  const reconnects = useReconnectCount();
  useEffect(() => {
    void fetchConnections();
  }, [fetchConnections, reconnects]);

  useEffect(() => {
    if (activeTab === 'datasets' && datasetSource) {
      void fetchDatasets(datasetSource);
    }
  }, [activeTab, datasetSource, fetchDatasets]);

  useEffect(() => {
    if (activeTab === 'operations') {
      void fetchOperations();
    }
  }, [activeTab, fetchOperations]);

  const handleSignIn = async (c: PlatformConnection) => {
    try {
      const res = await adminApi.post<{ authorizeUrl: string; state: string }>(`/api/connections/${c.id}/oauth/start`);
      sessionStorage.setItem(SIGN_IN_STORAGE_KEY, JSON.stringify({ connectionId: c.id, state: res.state }));
      window.location.assign(res.authorizeUrl);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Could not start the sign-in.', 'error');
    }
  };

  const handleForceTest = async (c: PlatformConnection) => {
    setTestingId(c.id);
    try {
      const res = await adminApi.post<ConnectorTestResponse>(`/api/connections/${c.id}/test`);
      setLastSingleTest(res);
      if (isStepTestPlatform(c.platformType)) {
        setAtlasSteps((t) => ({ ...t, [c.id]: { steps: (res.steps ?? []) as SnowAtlasStep[], succeeded: res.succeeded, message: res.message } }));
        setOpenStepsId(c.id);
        const preview = res.preview;
        if (preview) {
          setAtlasPreviews((p) => ({ ...p, [c.id]: preview }));
          setPreviewShown({ title: c.displayName, preview });
        }
      }
      onToast(
        res.succeeded
          ? `"${c.displayName}" works (${res.latencyMs} ms)`
          : `"${c.displayName}" didn't work: ${res.message}`,
        res.succeeded ? 'info' : 'error'
      );
      await loadConnections();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'The test failed.', 'error');
    } finally {
      setTestingId(null);
    }
  };

  const handleForceTestAll = async () => {
    setTestingAll(true);
    try {
      const res = await adminApi.post<BulkTestResponse>('/api/connections/test-all', {
        includeDisabled: false,
      });
      setBulkTestResult(res);
      onToast(
        `Force Test All complete: ${res.succeeded}/${res.total} succeeded, ${res.failed} failed, ${res.blocked} blocked.`,
        res.failed > 0 || res.blocked > 0 ? 'error' : 'info'
      );
      await loadConnections();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Force Test All failed.', 'error');
    } finally {
      setTestingAll(false);
    }
  };

  const handleResetCircuit = async (c: PlatformConnection) => {
    if (
      !(await confirmDialog({
        title: `Reset the circuit breaker for "${c.displayName}"?`,
        message: 'After repeated failures, calls to this system are stopped for a while. Resetting lets them start again now. If the system is still failing, they will be stopped again.',
        confirmLabel: 'Reset',
      }))
    )
      return;
    try {
      await adminApi.post(`/api/connections/${c.id}/reset-circuit`);
      onToast(`Reset circuit breaker for "${c.displayName}"`);
      await loadConnections();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Circuit reset failed.', 'error');
    }
  };

  const handleToggle = async (c: PlatformConnection) => {
    try {
      await adminApi.post(`/api/connections/${c.id}/toggle`);
      onToast(`Switched ${c.isEnabled ? 'off' : 'on'} "${c.displayName}"`);
      await loadConnections();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Toggle failed.', 'error');
    }
  };

  const handleDelete = async (c: PlatformConnection) => {
    if (
      !(await confirmDialog({
        title: `Archive connection "${c.displayName}"?`,
        message: 'It is switched off, removed from this list and no longer polled. The data already read and the saved sign-in are kept.',
        confirmLabel: 'Archive',
      }))
    )
      return;
    try {
      await adminApi.del(`/api/connections/${c.id}`);
      onToast(`Archived "${c.displayName}"`);
      await loadConnections();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Archive failed.', 'error');
    }
  };

  // Tab 2 helpers
  const platformCatalogEntries = useMemo(() => {
    if (!selectedConnection) return [];
    return catalog.filter(
      (d) => d.platformType.toLowerCase() === selectedConnection.platformType.toLowerCase()
    );
  }, [catalog, selectedConnection]);

  const activeCatalogDef = useMemo(() => {
    if (!selectedConnection || !dsKey) return null;
    return (
      catalog.find(
        (d) =>
          d.platformType.toLowerCase() === selectedConnection.platformType.toLowerCase() &&
          d.datasetKey.toLowerCase() === dsKey.toLowerCase()
      ) ?? null
    );
  }, [catalog, dsKey, selectedConnection]);

  const openCreateDataset = () => {
    if (!selectedConnection) return;
    const firstDef = platformCatalogEntries[0];
    setEditingDataset(null);
    setDsKey(firstDef?.datasetKey ?? 'records');
    setDsDisplayName(firstDef?.displayName ?? 'Custom Dataset');
    setDsDirection(readOnlyByDefault(firstDef?.direction));
    setDsIntervalMinutes(60);
    setDsEnabled(true);
    setDsSelectedFields(firstDef ? [...firstDef.defaultSelectedFields] : []);
    setDsFilterConfigJson('{}');
    setDatasetModalOpen(true);
  };

  const openEditDataset = (ds: ConnectionDataset) => {
    // The form reads the connection's catalog, so in the all-customers view it switches to the data set's connection
    setPickedConnectionId(ds.connectionId);
    setEditingDataset(ds);
    setDsKey(ds.datasetKey);
    setDsDisplayName(ds.displayName);
    setDsDirection(ds.direction);
    setDsIntervalMinutes(ds.pollingIntervalMinutes);
    setDsEnabled(ds.isEnabled);
    setDsSelectedFields([...(ds.selectedFields ?? [])]);
    setDsFilterConfigJson(ds.filterConfigJson || '{}');
    setDatasetModalOpen(true);
  };

  const handleSelectCatalogKey = (nextKey: string) => {
    setDsKey(nextKey);
    if (!selectedConnection) return;
    const def = catalog.find(
      (d) =>
        d.platformType.toLowerCase() === selectedConnection.platformType.toLowerCase() &&
        d.datasetKey.toLowerCase() === nextKey.toLowerCase()
    );
    if (def) {
      setDsDisplayName(def.displayName);
      setDsDirection(readOnlyByDefault(def.direction));
      setDsSelectedFields([...def.defaultSelectedFields]);
    }
  };

  const toggleField = (field: string) => {
    setDsSelectedFields((prev) =>
      prev.includes(field) ? prev.filter((f) => f !== field) : [...prev, field]
    );
  };

  const handleSaveDataset = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedConnection) return;
    try {
      if (editingDataset) {
        await adminApi.put(`/api/connections/datasets/${editingDataset.id}`, {
          displayName: dsDisplayName,
          pollingIntervalMinutes: Number(dsIntervalMinutes) || 60,
          isEnabled: dsEnabled,
          selectedFields: dsSelectedFields,
          filterConfigJson: dsFilterConfigJson,
        });
        onToast(`Updated dataset "${dsKey}"`);
      } else {
        await adminApi.post(`/api/connections/${selectedConnection.id}/datasets`, {
          datasetKey: dsKey,
          displayName: dsDisplayName,
          direction: dsDirection,
          pollingIntervalMinutes: Number(dsIntervalMinutes) || 60,
          isEnabled: dsEnabled,
          selectedFields: dsSelectedFields,
          filterConfigJson: dsFilterConfigJson,
        });
        onToast(`Added dataset "${dsKey}"`);
      }
      setDatasetModalOpen(false);
      await loadDatasets(datasetSource);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Failed to save dataset.', 'error');
    }
  };

  const handleToggleDataset = async (ds: ConnectionDataset) => {
    try {
      await adminApi.put(`/api/connections/datasets/${ds.id}`, {
        displayName: ds.displayName,
        pollingIntervalMinutes: ds.pollingIntervalMinutes,
        isEnabled: !ds.isEnabled,
        selectedFields: ds.selectedFields,
        filterConfigJson: ds.filterConfigJson,
      });
      onToast(`${ds.isEnabled ? 'Disabled' : 'Enabled'} dataset "${ds.datasetKey}"`);
      await loadDatasets(datasetSource);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Dataset update failed.', 'error');
    }
  };

  const handleDeleteDataset = async (ds: ConnectionDataset) => {
    if (!(await confirmDialog({ title: `Delete dataset "${ds.datasetKey}"?`, confirmLabel: 'Delete' }))) return;
    try {
      await adminApi.del(`/api/connections/datasets/${ds.id}`);
      onToast(`Deleted dataset "${ds.datasetKey}"`);
      await loadDatasets(datasetSource);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete dataset failed.', 'error');
    }
  };

  const handlePollDataset = async (ds: ConnectionDataset) => {
    setPollingDatasetId(ds.id);
    try {
      const res = await adminApi.post<DatasetPollResult>(`/api/connections/datasets/${ds.id}/poll`);
      setLastPollBanner(
        `${res.datasetKey}: ${res.status} — polled ${res.polledCount} record(s) (inserted ${res.insertedCount}, updated ${res.updatedCount}, projected ${res.canonicalProjectedCount}). ${res.message}`
      );
      onToast(
        res.succeeded ? `Polled "${ds.datasetKey}" (${res.polledCount} records)` : `Poll ${res.status}: ${res.message}`,
        res.succeeded ? 'info' : 'error'
      );
      await loadDatasets(datasetSource);
      await loadConnections();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Dataset poll failed.', 'error');
    } finally {
      setPollingDatasetId(null);
    }
  };

  const handlePollConnection = async () => {
    if (!selectedConnection) return;
    setPollingConnection(true);
    try {
      const res = await adminApi.post<ConnectionPollResponse>(`/api/connections/${selectedConnection.id}/poll`);
      setLastPollBanner(
        `${res.connectionName}: ${res.status} — ${res.totalPolledRecords} record(s) across ${res.datasets.length} dataset(s) (projected ${res.canonicalProjectedCount}). ${res.message}`
      );
      onToast(
        res.succeeded ? `Polled "${res.connectionName}"` : `Poll ${res.status}: ${res.message}`,
        res.succeeded ? 'info' : 'error'
      );
      await loadDatasets(datasetSource);
      await loadConnections();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Connection poll failed.', 'error');
    } finally {
      setPollingConnection(false);
    }
  };

  const handlePollAll = async (ids: string[]) => {
    if (!(await confirmDialog({ title: `Poll ${ids.length} data set(s) now?`, message: "They are read one at a time in the background, within each connection's rate limit.", confirmLabel: 'Poll' }))) return;
    try {
      const res = await pollAll.start(ids);
      setHiddenPollRunId(null);
      if (res.alreadyRunning) onToast('A poll-all run is already going; showing its progress.');
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Poll all failed.', 'error');
    }
  };

  // Tab 3 helpers
  const handleRetryJob = async (job: OutboundSyncJob) => {
    setRetryingJobId(job.id);
    try {
      await adminApi.post(`/api/connections/outbound-jobs/${job.id}/retry`);
      onToast(`Re-queued outbound job ${job.id.slice(0, 8)}`);
      await loadOperations();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Retry failed.', 'error');
    } finally {
      setRetryingJobId(null);
    }
  };

  const handleProcessOutbound = async () => {
    setProcessingOutbound(true);
    try {
      const res = await adminApi.post<OutboundProcessResponse>('/api/connections/outbound-jobs/process', {
        batchSize: 25,
      });
      onToast(
        `Processed ${res.claimedCount} job(s): ${res.succeededCount} succeeded, ${res.failedCount} failed, ${res.deadLetterCount} dead-letter.`,
        res.failedCount > 0 || res.deadLetterCount > 0 ? 'error' : 'info'
      );
      await loadOperations();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Outbound queue processing failed.', 'error');
    } finally {
      setProcessingOutbound(false);
    }
  };

  if (params.vendor && !vendor) return <Navigate to="/connections" replace />;
  if (vendor && params.platform && !platform) return <Navigate to={`/connections/${vendor.slug}`} replace />;

  const loadState = connections.length > 0 ? 'ready' : loading ? 'loading' : loadFailed ? 'failed' : 'ready';
  const byId = new Map(shown.map((c) => [c.id, c]));
  const shownDatasets = allCustomers ? datasets.filter((d) => byId.has(d.connectionId)) : datasets;
  const typeOf = new Map(connections.map((c) => [c.id, c.platformType.toLowerCase()]));
  const pollable = shownDatasets.filter((d) => d.isEnabled && !JOB_FED_TYPES.includes(typeOf.get(d.connectionId) ?? '') && !isRetired({ platformType: typeOf.get(d.connectionId) ?? '' })).map((d) => d.id);
  const datasetGroups: [Area | null, ConnectionDataset[]][] = allCustomers ? groupByArea(shownDatasets, (d) => byId.get(d.connectionId)) : [[null, datasets]];
  const datasetCols = allCustomers ? 9 : 8;
  const words = search.trim().toLowerCase();
  const rows =
    words && shown.length >= SEARCH_FROM
      ? shown.filter((c) => `${c.displayName} ${c.accountName ?? ''} ${c.baseUrl}`.toLowerCase().includes(words))
      : shown;

  return (
    <div>
      {vendor && <Trail vendor={vendor} platform={platform} />}
      <div className="page-header">
        <div>
          <h1>{platform?.name ?? vendor?.name ?? 'Connections'}</h1>
          <p>{platform?.about ?? (vendor ? 'Pick a platform to see its connections or add one.' : 'Pick a vendor to see its connections or add one.')}</p>
        </div>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <button type="button" className="btn" onClick={() => void loadConnections()} disabled={loading}>
            <RefreshCw size={14} />
            <span>Refresh</span>
          </button>
          {!vendor && (
            <button type="button" className="btn" onClick={() => void handleForceTestAll()} disabled={testingAll}>
              <Zap size={14} />
              <span>{testingAll ? 'Testing all…' : 'Test all'}</span>
            </button>
          )}
          {platform && (
            <button type="button" className="btn btn-primary" onClick={() => setForm({ editing: null })}>
              <Plus size={15} />
              <span>Add a connection</span>
            </button>
          )}
        </div>
      </div>

      {showTabs && (
        <Tabs
          label="Connections"
          active={activeTab}
          onChange={setActiveTab}
          tabs={[
            { id: 'connections', label: platform ? `Connections (${shown.length})` : 'Vendors' },
            ...(platform?.signInOnly ? [] : [{ id: 'datasets' as const, label: 'Data it reads' }]),
            ...(vendor
              ? []
              : [
                  { id: 'operations' as const, label: 'Outbound queue and test logs' },
                  { id: 'server-monitor' as const, label: 'Server monitor' },
                ]),
          ]}
        />
      )}

      <TabPanel tab={showTabs ? activeTab : null}>
      {vendor && !platform && <PlatformDoors vendor={vendor} connections={connections} state={loadState} />}

      {/* =================================================================== */}
      {/* TAB 1: CONNECTIONS & CREDENTIALS                                    */}
      {/* =================================================================== */}
      {activeTab === 'connections' && !vendor && (
        <>
          <ViewSwitch view={view} onChange={changeView} />
          {view === 'list' ? <ConnectionListView connections={connections} state={loadState} /> : <VendorDoors connections={connections} state={loadState} />}
          <RetiredConnections connections={connections} onToggle={(c) => void handleToggle(c)} onArchive={(c) => void handleDelete(c)} />
        </>
      )}

      {activeTab === 'connections' && (platform || !vendor) && (
        <div>
          {platform && lastSingleTest && lastSingleTest.platformType === platform.type && (
            <div className={`banner ${lastSingleTest.succeeded ? 'banner-info' : 'banner-error'}`}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12 }}>
                <div>
                  <strong>{lastSingleTest.connectionName}</strong>{' '}
                  <span className={`pill ${statusPillClass(lastSingleTest.status)}`}>{lastSingleTest.status}</span>{' '}
                  {lastSingleTest.httpStatusCode !== null && <span className="mono">HTTP {lastSingleTest.httpStatusCode}</span>}{' '}
                  <span className="mono">({lastSingleTest.latencyMs} ms)</span>: {lastSingleTest.message}
                </div>
                <button aria-label="Close" type="button" className="btn btn-sm" onClick={() => setLastSingleTest(null)}>
                  <X size={12} />
                </button>
              </div>
            </div>
          )}

          {!vendor && bulkTestResult && (
            <div
              className={`banner ${
                bulkTestResult.failed > 0 || bulkTestResult.blocked > 0 ? 'banner-warn' : 'banner-info'
              }`}
            >
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8 }}>
                <div>
                  <strong>Test all</strong> ({formatTimestamp(bulkTestResult.testedAt)}):{' '}
                  <span className="mono">
                    {bulkTestResult.succeeded}/{bulkTestResult.total} succeeded, {bulkTestResult.failed} failed,{' '}
                    {bulkTestResult.blocked} blocked
                  </span>
                </div>
                <button aria-label="Close" type="button" className="btn btn-sm" onClick={() => setBulkTestResult(null)}>
                  <X size={12} />
                </button>
              </div>
              {bulkTestResult.results.length > 0 && (
                <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8 }}>
                  {bulkTestResult.results.map((r) => (
                    <span key={r.connectionId} className={`pill ${statusPillClass(r.status)}`} title={r.message}>
                      {r.connectionName}: {r.status} ({r.latencyMs} ms)
                    </span>
                  ))}
                </div>
              )}
            </div>
          )}

          {platform && (
            <div className="card">
              {shown.length >= SEARCH_FROM && (
                <input
                  type="search"
                  className="conn-search"
                  aria-label={`Search ${platform.name} connections`}
                  placeholder="Search by name, customer or address"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              )}
              {rows.length === 0 ? (
                <p className="conn-empty">
                  {loadState === 'loading'
                    ? 'Loading…'
                    : loadState === 'failed'
                      ? "The connections didn't load. Use Refresh to try again."
                      : shown.length > 0
                        ? 'No connection matches that search.'
                        : `No ${platform.name} connections yet. Use Add a connection to set up the first one.`}
                </p>
              ) : (
                <div className="table-wrap">
                  <table>
                    <thead>
                      <tr>
                        <th>Connection</th>
                        <th>Customer</th>
                        <th>Status</th>
                        <th>Sign-in</th>
                        <th>Actions</th>
                      </tr>
                    </thead>
                    <tbody>
                      {rows.map((c) => {
                        const isAtlas = c.platformType === SNOW_ATLAS;
                        const isSlm = c.platformType === SNOW_SLM;
                        const hasSteps = isAtlas || isSlm;
                        const [stateText, statePill] = STATE_TEXT[connectionState(c)];
                        return (
                          <React.Fragment key={c.id}>
                            <tr>
                              <td>
                                <strong>{c.displayName}</strong>
                                {c.isSpeShared && (
                                  <span className="pill pill-info" style={{ marginLeft: 8 }}>
                                    SPE
                                  </span>
                                )}
                                <div className="conn-sub">
                                  {isAtlas ? `${regionLabel(regionFor(c.baseUrl))} · ${c.tenantOrSiteKey || 'no tenant'}` : c.baseUrl}
                                </div>
                              </td>
                              <td>{c.accountName || 'Shared'}</td>
                              <td>
                                <span className={`pill ${statePill}`}>{stateText}</span>
                                {c.lastTestedAt && <div className="conn-sub">Tested {formatTimestamp(c.lastTestedAt)}</div>}
                                {c.lastError && (
                                  <div className="conn-sub conn-error" title={c.lastError}>
                                    {c.lastError.length > 80 ? `${c.lastError.slice(0, 80)}…` : c.lastError}
                                  </div>
                                )}
                                {hasSteps && atlasSteps[c.id] && atlasSteps[c.id] !== 'waiting' && (
                                  <div style={{ marginTop: 4 }}>
                                    <button
                                      type="button"
                                      className="link-button"
                                      onClick={() => setOpenStepsId(openStepsId === c.id ? null : c.id)}
                                      aria-expanded={openStepsId === c.id}
                                    >
                                      <small>{openStepsId === c.id ? 'Hide test steps' : 'Show test steps'}</small>
                                    </button>
                                    {atlasPreviews[c.id] && (
                                      <>
                                        {' · '}
                                        <button
                                          type="button"
                                          className="link-button"
                                          onClick={() => setPreviewShown({ title: c.displayName, preview: atlasPreviews[c.id] })}
                                        >
                                          <small>What it read</small>
                                        </button>
                                      </>
                                    )}
                                  </div>
                                )}
                              </td>
                              <td>
                                {c.hasCredentials ? (
                                  <>
                                    <span className="pill pill-green">
                                      <KeyRound size={11} />
                                      Saved
                                    </span>
                                    <div className="conn-sub mono">
                                      {c.clientIdDisplay ?? ''} {c.secretHint ?? ''}
                                    </div>
                                  </>
                                ) : (
                                  <span className="pill pill-muted">{c.authMode === 'None' ? 'Not needed' : 'None saved'}</span>
                                )}
                              </td>
                              <td>
                                <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                                  {c.authMode === AUTHORIZATION_CODE_AUTH_MODE && (
                                    <button
                                      type="button"
                                      className="btn btn-sm"
                                      onClick={() => void handleSignIn(c)}
                                      title="Sign in to the platform as a user. Reads then run as that account."
                                    >
                                      <span>Sign in</span>
                                    </button>
                                  )}
                                  <button type="button" className="btn btn-sm" onClick={() => void handleForceTest(c)} disabled={testingId === c.id}>
                                    <Zap size={12} />
                                    <span>{testingId === c.id ? 'Testing…' : 'Test'}</span>
                                  </button>
                                  {(c.circuitState !== 'Closed' || c.consecutiveFailures > 0) && (
                                    <button
                                      type="button"
                                      className="btn btn-sm"
                                      onClick={() => void handleResetCircuit(c)}
                                      title="After repeated failures it stops trying for a while. This lets it try again now."
                                    >
                                      <RotateCcw size={12} />
                                      <span>Try again</span>
                                    </button>
                                  )}
                                  <button type="button" className="btn btn-sm" onClick={() => setForm({ editing: c })}>
                                    <Pencil size={12} />
                                    <span>Edit</span>
                                  </button>
                                  <button type="button" className="btn btn-sm" onClick={() => void handleToggle(c)}>
                                    {c.isEnabled ? 'Switch off' : 'Switch on'}
                                  </button>
                                  <button
                                    type="button"
                                    className="btn btn-sm btn-danger"
                                    onClick={() => void handleDelete(c)}
                                    aria-label={`Archive ${c.displayName}`}
                                    title="Archive"
                                  >
                                    <Archive size={13} />
                                  </button>
                                </div>
                              </td>
                            </tr>
                            {hasSteps && openStepsId === c.id && atlasSteps[c.id] && (
                              <tr className="atlas-detail-row">
                                <td colSpan={5}>
                                  <StepList
                                    outcome={atlasSteps[c.id]}
                                    waitingSteps={isSlm ? SLM_TEST_STEPS : undefined}
                                    verdictText={
                                      isSlm
                                        ? {
                                            ok: 'Everything the SLM health reading needs is there.',
                                            part: "It connects, but something optional couldn't be read.",
                                          }
                                        : undefined
                                    }
                                  />
                                </td>
                              </tr>
                            )}
                          </React.Fragment>
                        );
                      })}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          )}
          {platform?.type === 'ServiceNow' &&
            shown.map((c) => <AutomaticRaising key={c.id} connection={c} accounts={accounts} showName={shown.length > 1} />)}
        </div>
      )}

      {/* =================================================================== */}
      {/* TAB 2: POLLING, DATASETS & TABLE MAPPING                            */}
      {/* =================================================================== */}
      {activeTab === 'datasets' && (platform || !vendor) && (
        <div>
          <div className="card" style={{ marginBottom: 16 }}>
            <div className="card-header" style={{ marginBottom: 0 }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap', flex: 1 }}>
                <label className="check-line">
                  <input
                    type="checkbox"
                    checked={allCustomers}
                    onChange={(e) => {
                      setAllCustomers(e.target.checked);
                      setLastPollBanner(null);
                    }}
                  />
                  All customers
                </label>
                {!allCustomers && (
                  <div style={{ minWidth: 280, flex: '0 1 360px' }}>
                    <Combobox
                      aria-label="Select connection"
                      value={selectedConnectionId}
                      onChange={(e) => {
                        setPickedConnectionId(e.target.value);
                        setLastPollBanner(null);
                      }}
                    >
                      {shown.length === 0 && <option value="">No connections available</option>}
                      {shown.map((c) => (
                        <option key={c.id} value={c.id}>
                          {c.displayName} ({c.platformType})
                        </option>
                      ))}
                    </Combobox>
                  </div>
                )}
                {!allCustomers && selectedConnection && (
                  <span className={`pill ${statusPillClass(selectedConnection.circuitState)}`}>
                    Circuit: {selectedConnection.circuitState}
                  </span>
                )}
                <span className="label-row">Circuit breaker<HelpTip field="circuit" /></span>
                <span className="label-row">Data sets<HelpTip field="dataSets" /></span>
              </div>
              <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                {allCustomers ? (
                  <button type="button" className="btn" disabled={pollable.length === 0 || pollAll.active} onClick={() => void handlePollAll(pollable)}>
                    <Play size={13} />
                    <span>{pollAll.active ? 'Polling all…' : `Poll all now (${pollable.length})`}</span>
                  </button>
                ) : (
                  <>
                  <button
                    type="button"
                    className="btn"
                    disabled={!selectedConnection || pollingConnection}
                    onClick={() => void handlePollConnection()}
                  >
                    <Play size={13} />
                    <span>{pollingConnection ? 'Polling...' : 'Poll Connection Now'}</span>
                  </button>
                  <button
                    type="button"
                    className="btn btn-primary"
                    disabled={!selectedConnection}
                    onClick={openCreateDataset}
                  >
                    <Plus size={14} />
                    <span>Add Dataset</span>
                  </button>
                  </>
                )}
              </div>
            </div>
          </div>

          {allCustomers && pollAll.run && pollAll.run.id !== hiddenPollRunId && (
            <PollAllProgress
              run={pollAll.run}
              names={Object.fromEntries(datasets.map((d) => [d.id, d.displayName || d.datasetKey]))}
              onClose={() => setHiddenPollRunId(pollAll.run?.id ?? null)}
            />
          )}

          {lastPollBanner && (
            <div className="banner banner-info">
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12 }}>
                <span>{lastPollBanner}</span>
                <button aria-label="Close" type="button" className="btn btn-sm" onClick={() => setLastPollBanner(null)}>
                  <X size={12} />
                </button>
              </div>
            </div>
          )}

          <div className="card">
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Dataset</th>
                    {allCustomers && <th>Connection</th>}
                    <th>Direction</th>
                    <th>Canonical Target</th>
                    <th>Interval</th>
                    <th>Watermark</th>
                    <th>Last Poll</th>
                    <th>Status</th>
                    <th>Actions</th>
                  </tr>
                </thead>
                <tbody>
                  {datasetsLoading && (
                    <tr>
                      <td colSpan={datasetCols} style={{ color: 'var(--muted)' }}>
                        Loading datasets...
                      </td>
                    </tr>
                  )}
                  {!datasetsLoading && shownDatasets.length === 0 && (
                    <tr>
                      <td colSpan={datasetCols} style={{ color: 'var(--muted)' }}>
                        {allCustomers ? 'No datasets configured yet.' : 'No datasets configured for this connection yet.'}
                      </td>
                    </tr>
                  )}
                  {datasetGroups.map(([area, list]) => (
                    <React.Fragment key={area?.key ?? 'one'}>
                      {area && (
                        <tr className="group-row">
                          <th colSpan={datasetCols} scope="colgroup">
                            {area.name} <small>({list.length})</small>
                          </th>
                        </tr>
                      )}
                      {list.map((ds) => (
                        <tr key={ds.id}>
                          <td>
                            <strong>{ds.datasetKey}</strong>
                            <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>{ds.displayName}</div>
                            <div className="mono" style={{ fontSize: 11, color: 'var(--muted)', marginTop: 2 }}>
                              Fields ({ds.selectedFields.length}): {ds.selectedFields.slice(0, 5).join(', ')}
                              {ds.selectedFields.length > 5 ? ` +${ds.selectedFields.length - 5} more` : ''}
                            </div>
                          </td>
                          {allCustomers && (
                            <td>
                              {byId.get(ds.connectionId)?.displayName}
                              <div className="conn-sub">{byId.get(ds.connectionId)?.accountName || 'Shared'}</div>
                            </td>
                          )}
                          <td>
                            <span className="pill pill-info">{ds.direction}</span>
                          </td>
                          <td className="mono" style={{ fontSize: 12 }}>
                            {ds.targetSchema}.{ds.targetTable}
                          </td>
                          <td className="tabular">{ds.pollingIntervalMinutes} min</td>
                          <td className="mono" style={{ fontSize: 11.5 }}>
                            {ds.lastWatermark || '—'}
                          </td>
                          <td>
                            {ds.lastPollStatus ? (
                              <div>
                                <span className={`pill ${statusPillClass(ds.lastPollStatus)}`}>
                                  {ds.lastPollStatus} ({ds.lastRecordCount})
                                </span>
                                <div style={{ fontSize: 11, color: 'var(--muted)', marginTop: 3 }}>
                                  {formatTimestamp(ds.lastPolledAt)}
                                </div>
                              </div>
                            ) : (
                              <span style={{ color: 'var(--muted)', fontSize: 12 }}>Not polled</span>
                            )}
                            {ds.lastError && (
                              <div style={{ fontSize: 11, color: 'var(--red-fg)', marginTop: 2 }}>{ds.lastError}</div>
                            )}
                          </td>
                          <td>
                            <span className={`pill ${ds.isEnabled ? 'pill-green' : 'pill-red'}`}>
                              {ds.isEnabled ? 'Enabled' : 'Disabled'}
                            </span>
                          </td>
                          <td>
                            <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                              <button
                                type="button"
                                className="btn btn-sm"
                                disabled={pollingDatasetId === ds.id || !ds.isEnabled}
                                onClick={() => void handlePollDataset(ds)}
                              >
                                <Play size={12} />
                                <span>{pollingDatasetId === ds.id ? 'Polling...' : 'Poll Now'}</span>
                              </button>
                              <button type="button" className="btn btn-sm" onClick={() => openEditDataset(ds)} title="Edit">
                                <Pencil size={13} />
                              </button>
                              <button type="button" className="btn btn-sm" onClick={() => void handleToggleDataset(ds)}>
                                {ds.isEnabled ? 'Disable' : 'Enable'}
                              </button>
                              <button
                                type="button"
                                className="btn btn-sm btn-danger"
                                onClick={() => void handleDeleteDataset(ds)}
                                title="Delete"
                              >
                                <Trash2 size={13} />
                              </button>
                            </div>
                          </td>
                        </tr>
                      ))}
                    </React.Fragment>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}

      {/* =================================================================== */}
      {/* TAB 3: OUTBOUND QUEUE & TEST LOGS                                   */}
      {/* =================================================================== */}
      {activeTab === 'operations' && (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 18 }}>
          <ServiceNowCodes onSaved={() => void loadOperations()} />

          <div className="card">
            <div className="card-header">
              <div>
                <h2 className="card-title">Outbound to ServiceNow (not sent)</h2>
                <p style={{ fontSize: 12, color: 'var(--muted)', margin: 0 }}>
                  Sending is disabled. These are the requests Sync would make, kept for review. A new case with no
                  assignment group of its own gets the first one in the ServiceNow cases dataset filter.
                </p>
              </div>
              <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                <Combobox
                  aria-label="Filter outbound job status"
                  style={{ width: 'auto', minWidth: 140 }}
                  value={jobStatusFilter}
                  onChange={(e) => setJobStatusFilter(e.target.value)}
                >
                  {['All', 'Pending', 'Processing', 'Succeeded', 'Failed', 'DeadLetter', 'NotSent'].map((s) => (
                    <option key={s} value={s}>
                      {s}
                    </option>
                  ))}
                </Combobox>
                <button type="button" className="btn btn-sm" onClick={() => void loadOperations()} disabled={opsLoading}>
                  <RefreshCw size={13} />
                  <span>Refresh</span>
                </button>
                <button
                  type="button"
                  className="btn btn-sm btn-primary"
                  onClick={() => void handleProcessOutbound()}
                  disabled={processingOutbound}
                >
                  <Play size={13} />
                  <span>{processingOutbound ? 'Processing...' : 'Process Queue'}</span>
                </button>
              </div>
            </div>
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Connection</th>
                    <th>Source / Table</th>
                    <th>Operation / External ID</th>
                    <th>Status</th>
                    <th>Retries</th>
                    <th>Next Attempt / Processed</th>
                    <th>Last Error</th>
                    <th>Actions</th>
                  </tr>
                </thead>
                <tbody>
                  {opsLoading && (
                    <tr>
                      <td colSpan={8} style={{ color: 'var(--muted)' }}>
                        Loading outbound jobs...
                      </td>
                    </tr>
                  )}
                  {!opsLoading && outboundJobs.length === 0 && (
                    <tr>
                      <td colSpan={8} style={{ color: 'var(--muted)' }}>
                        No outbound sync jobs found for the selected filter.
                      </td>
                    </tr>
                  )}
                  {outboundJobs.map((j) => (
                    <tr key={j.id}>
                      <td>
                        <strong>{j.connectionName || j.connectionId.slice(0, 8)}</strong>
                        {j.platformType && (
                          <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>{j.platformType}</div>
                        )}
                      </td>
                      <td>
                        <span className="pill pill-muted">{appLabel(j.sourceApp)}</span>
                        <div className="mono" style={{ fontSize: 11.5, marginTop: 3 }}>
                          {j.entityTable}
                        </div>
                      </td>
                      <td>
                        <div>{j.operation}</div>
                        <div className="mono" style={{ fontSize: 11.5, color: 'var(--muted)' }}>
                          {j.externalId || 'Pending ID'}
                        </div>
                        <details>
                          <summary>Payload</summary>
                          <pre style={{ fontSize: 11.5, whiteSpace: 'pre-wrap', maxWidth: 360 }}>{j.payloadJson}</pre>
                        </details>
                        {j.status === 'NotSent' && j.operation === 'Create' && !payloadText(j.payloadJson, 'assignment_group') && (
                          <div style={{ fontSize: 11.5, color: 'var(--red-fg)', maxWidth: 360 }}>
                            No assignment group: none is configured on the ServiceNow cases dataset.
                          </div>
                        )}
                        {payloadText(j.payloadJson, 'raised_automatically') === 'true' && (
                          <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>Raised automatically by ORBIT</div>
                        )}
                        {payloadText(j.payloadJson, 'not_matched') && (
                          <div style={{ fontSize: 11.5, color: 'var(--red-fg)', maxWidth: 360 }}>
                            No single match in ServiceNow, so the name was kept: {payloadText(j.payloadJson, 'not_matched')}
                          </div>
                        )}
                        {!!j.unmapped?.length && (
                          <div style={{ fontSize: 11.5, color: 'var(--red-fg)', maxWidth: 360 }}>
                            No ServiceNow code: {j.unmapped.join(', ')}
                          </div>
                        )}
                      </td>
                      <td>
                        <span className={`pill ${statusPillClass(j.status)}`}>
                          {j.status === 'NotSent' ? 'Not sent: sending disabled' : j.status}
                        </span>
                      </td>
                      <td className="mono tabular">
                        {j.retryCount} / {j.maxRetries}
                      </td>
                      <td style={{ fontSize: 12 }}>
                        <div>{formatTimestamp(j.processedAt ?? j.nextAttemptAt)}</div>
                      </td>
                      <td style={{ fontSize: 12, color: j.lastError ? 'var(--red-fg)' : 'var(--muted)', maxWidth: 260 }}>
                        {j.lastError || '—'}
                      </td>
                      <td>
                        {(j.status === 'DeadLetter' || j.status === 'Failed') && (
                          <button
                            type="button"
                            className="btn btn-sm"
                            disabled={retryingJobId === j.id}
                            onClick={() => void handleRetryJob(j)}
                          >
                            <RotateCcw size={12} />
                            <span>{retryingJobId === j.id ? 'Retrying...' : 'Retry'}</span>
                          </button>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <h2 className="card-title">
                <Activity size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} />
                Connector Test Logs (platform.connector_test_logs)
              </h2>
              <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                <Combobox
                  aria-label="Filter test log mode"
                  style={{ width: 'auto', minWidth: 130 }}
                  value={logModeFilter}
                  onChange={(e) => setLogModeFilter(e.target.value)}
                >
                  {['All', 'Saved', 'Draft', 'ForceAll', 'Scheduled'].map((m) => (
                    <option key={m} value={m}>
                      Mode: {m}
                    </option>
                  ))}
                </Combobox>
                <Combobox
                  aria-label="Filter test log status"
                  style={{ width: 'auto', minWidth: 130 }}
                  value={logStatusFilter}
                  onChange={(e) => setLogStatusFilter(e.target.value)}
                >
                  {['All', 'Succeeded', 'Failed', 'Blocked'].map((s) => (
                    <option key={s} value={s}>
                      Status: {s}
                    </option>
                  ))}
                </Combobox>
                <button type="button" className="btn btn-sm" onClick={() => void loadOperations()} disabled={opsLoading}>
                  <RefreshCw size={13} />
                  <span>Refresh</span>
                </button>
              </div>
            </div>
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Tested At</th>
                    <th>Connection</th>
                    <th>Mode</th>
                    <th>Status</th>
                    <th>HTTP</th>
                    <th>Latency</th>
                    <th>Message</th>
                    <th>Triggered By</th>
                  </tr>
                </thead>
                <tbody>
                  {opsLoading && (
                    <tr>
                      <td colSpan={8} style={{ color: 'var(--muted)' }}>
                        Loading test logs...
                      </td>
                    </tr>
                  )}
                  {!opsLoading && testLogs.length === 0 && (
                    <tr>
                      <td colSpan={8} style={{ color: 'var(--muted)' }}>
                        No connector test logs recorded.
                      </td>
                    </tr>
                  )}
                  {testLogs.map((log) => (
                    <tr key={log.id}>
                      <td style={{ fontSize: 12, whiteSpace: 'nowrap' }}>{formatTimestamp(log.testedAt)}</td>
                      <td>
                        <strong>{log.connectionName || 'Draft / Unsaved'}</strong>
                        <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>{log.platformType}</div>
                      </td>
                      <td>
                        <span className="pill pill-info">{log.testMode}</span>
                      </td>
                      <td>
                        <span className={`pill ${statusPillClass(log.status)}`}>{log.status}</span>
                      </td>
                      <td className="mono tabular">{log.httpStatusCode ?? '—'}</td>
                      <td className="mono tabular">{log.latencyMs} ms</td>
                      <td style={{ fontSize: 12, maxWidth: 320 }}>{log.message || '—'}</td>
                      <td style={{ fontSize: 12, color: 'var(--text-secondary)' }}>{log.triggeredBy || '—'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}

      {activeTab === 'server-monitor' && <ServerMonitorCard syncUrl={syncUrl} />}
      </TabPanel>

      {previewShown && <ReadPreviewOverlay title={previewShown.title} preview={previewShown.preview} onClose={closePreview} />}

      {form && platform && (
        <ConnectionForm
          key={`${platform.type}:${form.editing?.id ?? 'new'}`}
          platform={platform}
          editing={form.editing}
          accounts={accounts}
          onToast={onToast}
          onPreview={(title, preview) => setPreviewShown({ title, preview })}
          onChanged={loadConnections}
          onClose={() => setForm(null)}
        />
      )}

      {/* =================================================================== */}
      {/* ADD / EDIT DATASET + FIELD PICKER + FIXED MAPPING PREVIEW  */}
      {/* =================================================================== */}
      {datasetModalOpen && selectedConnection && (
        <div className="modal-backdrop">
          <div className="modal modal-wide">
            <div className="modal-header">
              <h2>
                <Database size={16} style={{ verticalAlign: 'middle', marginRight: 8 }} />
                {editingDataset
                  ? `Edit Dataset: ${editingDataset.datasetKey}`
                  : `Add Dataset (${selectedConnection.displayName})`}
              </h2>
              <button aria-label="Close" type="button" className="btn btn-sm" onClick={() => setDatasetModalOpen(false)}>
                <X size={14} />
              </button>
            </div>
            <form onSubmit={(e) => void handleSaveDataset(e)}>
              <div className="form-grid">
                <div className="field">
                  <label>Dataset Key</label>
                  {editingDataset ? (
                    <input aria-label="Dataset Key" type="text" disabled value={dsKey} />
                  ) : platformCatalogEntries.length > 0 ? (
                    <Combobox aria-label="Dataset Key" value={dsKey} onChange={(e) => handleSelectCatalogKey(e.target.value)}>
                      {platformCatalogEntries.map((d) => (
                        <option key={d.datasetKey} value={d.datasetKey}>
                          {d.datasetKey} — {d.displayName}
                        </option>
                      ))}
                    </Combobox>
                  ) : (
                    <input aria-label="Dataset Key" type="text" required value={dsKey} onChange={(e) => setDsKey(e.target.value)} />
                  )}
                </div>
                <div className="field">
                  <label>Display Name</label>
                  <input aria-label="Display Name"
                    type="text"
                    required
                    value={dsDisplayName}
                    onChange={(e) => setDsDisplayName(e.target.value)}
                  />
                </div>
                <div className="field">
                  <div className="label-row"><label>Polling Interval (Minutes, 1–43200)</label><HelpTip field="pollInterval" /></div>
                  <input aria-label="Polling Interval (Minutes, 1–43200)"
                    type="number"
                    min={1}
                    max={43200}
                    required
                    value={dsIntervalMinutes}
                    onChange={(e) => setDsIntervalMinutes(Number(e.target.value) || 60)}
                  />
                </div>
                <div className="field">
                  <label>Direction</label>
                  {activeCatalogDef?.direction === 'Bidirectional' && !editingDataset ? (
                    <Combobox aria-label="Direction" value={dsDirection} onChange={(e) => setDsDirection(e.target.value)}>
                      <option value="Inbound">Inbound (read only)</option>
                      <option value="Bidirectional">Bidirectional (also writes back)</option>
                    </Combobox>
                  ) : (
                    <input aria-label="Direction" type="text" disabled value={editingDataset ? dsDirection : activeCatalogDef?.direction ?? dsDirection} />
                  )}
                </div>
              </div>

              <div style={{ marginTop: 12 }}>
                <label style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13 }}>
                  <input type="checkbox" checked={dsEnabled} onChange={(e) => setDsEnabled(e.target.checked)} />
                  Dataset Polling Enabled
                </label>
              </div>

              <div className="modal-section">
                <div className="modal-section-title">
                  <span>Selected Fields ({dsSelectedFields.length})</span>
                  {activeCatalogDef && (
                    <div style={{ display: 'flex', gap: 6 }}>
                      <button
                        type="button"
                        className="btn btn-sm"
                        onClick={() => setDsSelectedFields([...activeCatalogDef.availableFields])}
                      >
                        Select All
                      </button>
                      <button
                        type="button"
                        className="btn btn-sm"
                        onClick={() => setDsSelectedFields([...activeCatalogDef.defaultSelectedFields])}
                      >
                        Reset Defaults
                      </button>
                    </div>
                  )}
                </div>
                {activeCatalogDef ? (
                  <div className="field-picker-grid">
                    {activeCatalogDef.availableFields.map((field) => (
                      <label key={field} className="field-picker-item mono">
                        <input
                          type="checkbox"
                          checked={dsSelectedFields.includes(field)}
                          onChange={() => toggleField(field)}
                        />
                        <span>{field}</span>
                      </label>
                    ))}
                  </div>
                ) : (
                  <div className="field">
                    <label>Comma-separated fields</label>
                    <input aria-label="Comma-separated fields"
                      type="text"
                      className="mono"
                      value={dsSelectedFields.join(', ')}
                      onChange={(e) =>
                        setDsSelectedFields(
                          e.target.value
                            .split(',')
                            .map((s) => s.trim())
                            .filter(Boolean)
                        )
                      }
                    />
                  </div>
                )}
              </div>

              <div className="modal-section">
                <div className="field">
                  <label>Filter / Endpoint Config JSON</label>
                  <textarea aria-label="Filter / Endpoint Config JSON"
                    rows={2}
                    className="mono"
                    value={dsFilterConfigJson}
                    onChange={(e) => setDsFilterConfigJson(e.target.value)}
                  />
                </div>
              </div>

              <div className="modal-section">
                <div className="modal-section-title">
                  <span>Fixed Canonical Table Mapping (Read-Only)</span>
                  <span className="pill pill-muted mono">
                    {activeCatalogDef
                      ? `${activeCatalogDef.targetSchema}.${activeCatalogDef.targetTable}`
                      : 'shared.connector_records'}
                  </span>
                </div>
                {activeCatalogDef?.naturalKey && (
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)', marginBottom: 8 }}>
                    Natural / Upsert Key: <span className="mono">{activeCatalogDef.naturalKey}</span>
                  </div>
                )}
                {activeCatalogDef && activeCatalogDef.fixedColumnMappings.length > 0 ? (
                  <div className="mapping-preview">
                    <table>
                      <thead>
                        <tr>
                          <th>Source Field</th>
                          <th>Target Table</th>
                          <th>Target Column</th>
                          <th>Notes</th>
                        </tr>
                      </thead>
                      <tbody>
                        {activeCatalogDef.fixedColumnMappings.map((m, idx) => (
                          <tr key={`${m.sourceField}-${m.targetTable}-${m.targetColumn}-${idx}`}>
                            <td className="mono" style={{ fontSize: 12 }}>
                              {m.sourceField}
                            </td>
                            <td className="mono" style={{ fontSize: 12 }}>
                              {m.targetTable}
                            </td>
                            <td className="mono" style={{ fontSize: 12 }}>
                              {m.targetColumn}
                            </td>
                            <td style={{ fontSize: 11.5, color: 'var(--text-secondary)' }}>{m.notes || '—'}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                ) : (
                  <div style={{ fontSize: 12, color: 'var(--muted)' }}>
                    Records are staged in <span className="mono">shared.connector_records</span> (or live read-only
                    for Microsoft Graph).
                  </div>
                )}
              </div>

              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setDatasetModalOpen(false)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  {editingDataset ? 'Save Dataset' : 'Create Dataset'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
