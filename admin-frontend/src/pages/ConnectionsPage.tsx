import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  Activity,
  Cable,
  Database,
  KeyRound,
  Pencil,
  Play,
  Plus,
  RefreshCw,
  RotateCcw,
  ShieldAlert,
  ShieldCheck,
  Trash2,
  X,
  Zap,
} from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import {
  AccountOption,
  BulkTestResponse,
  ConnectionDataset,
  ConnectionPollResponse,
  ConnectorCredentialsInput,
  ConnectorDatasetDefinition,
  ConnectorTestLog,
  ConnectorTestResponse,
  DatasetPollResult,
  OutboundProcessResponse,
  OutboundSyncJob,
  PlatformConnection,
} from '../types';
import { readOnlyByDefault } from './connectionDirection';
import {
  baseUrlFor,
  bandPill,
  clampTarget,
  DEFAULT_REPORTING_DAYS,
  DEFAULT_TARGET_PCT,
  DEMO_REGION,
  DEMO_TENANTS,
  demoDetails,
  PERMISSIONS,
  regionFor,
  regionLabel,
  REPORTING_DAYS,
  settingsFrom,
  settingsJson,
  SNOW_ATLAS_REGIONS,
  SnowAtlasCustomer,
  SnowAtlasListResponse,
  SnowAtlasStep,
  TECHNICAL_HEALTH,
  trendText,
} from './snowAtlas';
import { SnowAtlasHealthPanel, StepList, TestOutcome } from './SnowAtlasParts';

const SNOW_ATLAS = 'SnowAtlas';

interface ConnectionsPageProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

type ControlPlaneTab = 'connections' | 'datasets' | 'operations';

function formatTimestamp(iso: string | null | undefined): string {
  if (!iso) return '—';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return d.toLocaleString();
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

export const ConnectionsPage: React.FC<ConnectionsPageProps> = ({ onToast }) => {
  const [activeTab, setActiveTab] = useState<ControlPlaneTab>('connections');

  // Shared connection registry & catalog
  const [connections, setConnections] = useState<PlatformConnection[]>([]);
  const [accounts, setAccounts] = useState<AccountOption[]>([]);
  const [platformTypes, setPlatformTypes] = useState<string[]>([]);
  const [authModes, setAuthModes] = useState<string[]>([]);
  const [catalog, setCatalog] = useState<ConnectorDatasetDefinition[]>([]);
  const [loading, setLoading] = useState(true);

  // Tab 1: Connections & Credentials + Force Test state
  const [testingId, setTestingId] = useState<string | null>(null);
  const [testingAll, setTestingAll] = useState(false);
  const [bulkTestResult, setBulkTestResult] = useState<BulkTestResponse | null>(null);
  const [lastSingleTest, setLastSingleTest] = useState<ConnectorTestResponse | null>(null);

  // Add/Edit Connection modal
  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<PlatformConnection | null>(null);
  const [accountId, setAccountId] = useState('');
  const [platformType, setPlatformType] = useState('SnowAtlas');
  const [displayName, setDisplayName] = useState('');
  const [baseUrl, setBaseUrl] = useState('');
  const [tenantOrSiteKey, setTenantOrSiteKey] = useState('');
  const [authMode, setAuthMode] = useState('OAuthClientCredentials');
  const [keyVaultSecretRef, setKeyVaultSecretRef] = useState('');
  const [rateLimitRpm, setRateLimitRpm] = useState(60);
  const [metadataJson, setMetadataJson] = useState('{}');
  const [isSpeShared, setIsSpeShared] = useState(false);
  const [isEnabled, setIsEnabled] = useState(true);

  // Write-only credential inputs
  const [credClientId, setCredClientId] = useState('');
  const [credClientSecret, setCredClientSecret] = useState('');
  const [credApiKey, setCredApiKey] = useState('');
  const [credUsername, setCredUsername] = useState('');
  const [credPassword, setCredPassword] = useState('');
  const [credBearerToken, setCredBearerToken] = useState('');
  const [credTokenUrl, setCredTokenUrl] = useState('');
  const [credScope, setCredScope] = useState('');
  const [testingDraft, setTestingDraft] = useState(false);
  const [draftTestResult, setDraftTestResult] = useState<ConnectorTestResponse | null>(null);

  // Snow Atlas connections: region instead of a typed address, ORBIT's target and reporting window,
  // the step-by-step test and the health reading under each row
  const [atlasRegion, setAtlasRegion] = useState<string>(SNOW_ATLAS_REGIONS[0][0]);
  const [atlasTargetPct, setAtlasTargetPct] = useState(DEFAULT_TARGET_PCT);
  const [atlasReportingDays, setAtlasReportingDays] = useState<number>(DEFAULT_REPORTING_DAYS);
  const [atlasHealth, setAtlasHealth] = useState<Record<string, SnowAtlasCustomer>>({});
  const [atlasSteps, setAtlasSteps] = useState<Record<string, TestOutcome>>({});
  const [openHealthId, setOpenHealthId] = useState<string | null>(null);
  const [readingId, setReadingId] = useState<string | null>(null);
  const isAtlas = platformType === SNOW_ATLAS;

  // Tab 2: Polling, Datasets & Table Mapping
  const [selectedConnectionId, setSelectedConnectionId] = useState('');
  const [datasets, setDatasets] = useState<ConnectionDataset[]>([]);
  const [datasetsLoading, setDatasetsLoading] = useState(false);
  const [pollingConnection, setPollingConnection] = useState(false);
  const [pollingDatasetId, setPollingDatasetId] = useState<string | null>(null);
  const [lastPollBanner, setLastPollBanner] = useState<string | null>(null);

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
  const [opsLoading, setOpsLoading] = useState(false);
  const [jobStatusFilter, setJobStatusFilter] = useState('All');
  const [logStatusFilter, setLogStatusFilter] = useState('All');
  const [logModeFilter, setLogModeFilter] = useState('All');
  const [processingOutbound, setProcessingOutbound] = useState(false);
  const [retryingJobId, setRetryingJobId] = useState<string | null>(null);

  const loadConnections = useCallback(async () => {
    setLoading(true);
    try {
      const [connRes, catRes] = await Promise.all([
        adminApi.get<{
          connections: PlatformConnection[];
          accounts: AccountOption[];
          platformTypes: string[];
          authModes: string[];
        }>('/api/connections'),
        adminApi.get<{ datasets: ConnectorDatasetDefinition[] }>('/api/connections/catalog'),
      ]);
      // The health readings are extra: the connections still show if this fails
      const atlas = await adminApi.get<SnowAtlasListResponse>('/api/snow-atlas').catch(() => null);
      setAtlasHealth(Object.fromEntries((atlas?.customers ?? []).map((c) => [c.connectionId, c])));
      setConnections(connRes.connections ?? []);
      setAccounts(connRes.accounts ?? []);
      setPlatformTypes(connRes.platformTypes ?? []);
      setAuthModes(connRes.authModes ?? []);
      setCatalog(catRes.datasets ?? []);
      setSelectedConnectionId((prev) => {
        if (prev && (connRes.connections ?? []).some((c) => c.id === prev)) {
          return prev;
        }
        return connRes.connections?.[0]?.id ?? '';
      });
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Failed to load connections.', 'error');
    } finally {
      setLoading(false);
    }
  }, [onToast]);

  const loadDatasets = useCallback(async (connId: string) => {
    if (!connId) {
      setDatasets([]);
      return;
    }
    setDatasetsLoading(true);
    try {
      const res = await adminApi.get<{ datasets: ConnectionDataset[] }>(`/api/connections/${connId}/datasets`);
      setDatasets(res.datasets ?? []);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Failed to load connection datasets.', 'error');
    } finally {
      setDatasetsLoading(false);
    }
  }, [onToast]);

  const loadOperations = useCallback(async () => {
    setOpsLoading(true);
    try {
      const jobQuery = jobStatusFilter !== 'All' ? `?status=${encodeURIComponent(jobStatusFilter)}&limit=50` : '?limit=50';
      const logParams = new URLSearchParams({ limit: '50' });
      if (logStatusFilter !== 'All') logParams.set('status', logStatusFilter);
      if (logModeFilter !== 'All') logParams.set('testMode', logModeFilter);

      const [logsRes, jobsRes] = await Promise.all([
        adminApi.get<{ logs: ConnectorTestLog[] }>(`/api/connections/test-logs?${logParams.toString()}`),
        adminApi.get<{ jobs: OutboundSyncJob[] }>(`/api/connections/outbound-jobs${jobQuery}`),
      ]);
      setTestLogs(logsRes.logs ?? []);
      setOutboundJobs(jobsRes.jobs ?? []);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Failed to load test logs and outbound jobs.', 'error');
    } finally {
      setOpsLoading(false);
    }
  }, [jobStatusFilter, logModeFilter, logStatusFilter, onToast]);

  useEffect(() => {
    void loadConnections();
  }, [loadConnections]);

  useEffect(() => {
    if (activeTab === 'datasets' && selectedConnectionId) {
      void loadDatasets(selectedConnectionId);
    }
  }, [activeTab, selectedConnectionId, loadDatasets]);

  useEffect(() => {
    if (activeTab === 'operations') {
      void loadOperations();
    }
  }, [activeTab, loadOperations]);

  const resetCredentialInputs = () => {
    setCredClientId('');
    setCredClientSecret('');
    setCredApiKey('');
    setCredUsername('');
    setCredPassword('');
    setCredBearerToken('');
    setCredTokenUrl('');
    setCredScope('');
  };

  const buildCredentialsInput = (): ConnectorCredentialsInput | null => {
    const creds: ConnectorCredentialsInput = {};
    if (credClientId.trim()) creds.clientId = credClientId.trim();
    if (credClientSecret.trim()) creds.clientSecret = credClientSecret.trim();
    if (credApiKey.trim()) creds.apiKey = credApiKey.trim();
    if (credUsername.trim()) creds.username = credUsername.trim();
    if (credPassword.trim()) creds.password = credPassword.trim();
    if (credBearerToken.trim()) creds.bearerToken = credBearerToken.trim();
    if (credTokenUrl.trim()) creds.tokenUrl = credTokenUrl.trim();
    if (credScope.trim()) creds.scope = credScope.trim();
    return Object.keys(creds).length > 0 ? creds : null;
  };

  const openCreate = () => {
    setEditing(null);
    setAccountId('');
    setPlatformType(platformTypes[0] ?? 'SnowAtlas');
    setDisplayName('');
    setBaseUrl('');
    setTenantOrSiteKey('');
    setAuthMode(authModes[0] ?? 'OAuthClientCredentials');
    setKeyVaultSecretRef('');
    setRateLimitRpm(60);
    setMetadataJson('{}');
    setIsSpeShared(false);
    setIsEnabled(true);
    resetCredentialInputs();
    setDraftTestResult(null);
    setAtlasRegion(SNOW_ATLAS_REGIONS[0][0]);
    setAtlasTargetPct(DEFAULT_TARGET_PCT);
    setAtlasReportingDays(DEFAULT_REPORTING_DAYS);
    setModalOpen(true);
  };

  const openEdit = (c: PlatformConnection) => {
    setEditing(c);
    setAccountId(c.accountId ?? '');
    setPlatformType(c.platformType);
    setDisplayName(c.displayName);
    setBaseUrl(c.baseUrl);
    setTenantOrSiteKey(c.tenantOrSiteKey);
    setAuthMode(c.authMode);
    setKeyVaultSecretRef(c.keyVaultSecretRef);
    setRateLimitRpm(c.rateLimitRpm || 60);
    setMetadataJson(c.metadataJson || '{}');
    setIsSpeShared(c.isSpeShared);
    setIsEnabled(c.isEnabled);
    resetCredentialInputs();
    setDraftTestResult(null);
    const settings = settingsFrom(c.metadataJson);
    setAtlasRegion(regionFor(c.baseUrl) ?? SNOW_ATLAS_REGIONS[0][0]);
    setAtlasTargetPct(settings.targetPct);
    setAtlasReportingDays(settings.reportingDays);
    setModalOpen(true);
  };

  // A Snow Atlas connection's address, sign-in and settings come from the region and the two settings boxes
  const effective = () =>
    isAtlas
      ? {
          baseUrl: baseUrlFor(atlasRegion),
          authMode: 'OAuthClientCredentials',
          metadataJson: settingsJson(atlasTargetPct, atlasReportingDays),
        }
      : { baseUrl, authMode, metadataJson };

  const fillDemo = (key: string) => {
    const d = demoDetails(key);
    setAtlasRegion(DEMO_REGION);
    setTenantOrSiteKey(d.tenantId);
    setCredClientId(d.clientId);
    setCredClientSecret(d.clientSecret);
    if (!displayName.trim()) setDisplayName(`Snow Atlas (${key}, made up)`);
  };

  // Reads a Snow Atlas connection's health now, adding its daily technical_health dataset first if it has none
  const readAtlasNow = async (connectionId: string, quiet = false) => {
    setReadingId(connectionId);
    try {
      let datasetId = atlasHealth[connectionId]?.dataset?.id;
      if (!datasetId) {
        const ds = await adminApi.post<{ id: string }>(`/api/connections/${connectionId}/datasets`, {
          datasetKey: TECHNICAL_HEALTH,
          displayName: 'Technical health',
          direction: 'Inbound',
          pollingIntervalMinutes: 1440,
          isEnabled: true,
        });
        datasetId = ds.id;
      }
      const r = await adminApi.post<DatasetPollResult>(`/api/connections/datasets/${datasetId}/poll`);
      if (!quiet || !r.succeeded) {
        onToast(r.succeeded ? 'Read their Snow Atlas and scored it.' : r.message || 'Snow Atlas could not be read.', r.succeeded ? 'info' : 'error');
      }
      setOpenHealthId(connectionId);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Snow Atlas could not be read.', 'error');
    } finally {
      setReadingId(null);
      await loadConnections();
    }
  };

  const handleSave = async (e: React.FormEvent) => {
    e.preventDefault();
    try {
      const credentials = buildCredentialsInput();
      const eff = effective();
      const payload = {
        accountId: accountId || null,
        platformType,
        displayName,
        baseUrl: eff.baseUrl,
        tenantOrSiteKey: tenantOrSiteKey.trim(),
        authMode: eff.authMode,
        keyVaultSecretRef,
        isSpeShared,
        isEnabled,
        rateLimitRpm: Number(rateLimitRpm) || 60,
        metadataJson: eff.metadataJson,
        credentials,
      };
      let savedId = editing?.id;
      if (editing) {
        await adminApi.put(`/api/connections/${editing.id}`, payload);
        onToast(`Updated "${displayName}"`);
      } else {
        const created = await adminApi.post<{ id: string }>('/api/connections', payload);
        savedId = created.id;
        onToast(`Created "${displayName}"`);
      }
      setModalOpen(false);
      // Saving a Snow Atlas connection reads its health straight away, as ORBIT does
      if (isAtlas && savedId && isEnabled) {
        await readAtlasNow(savedId, true);
      } else {
        await loadConnections();
      }
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Save failed.', 'error');
    }
  };

  const handleClearCredentials = async () => {
    if (!editing) return;
    if (!window.confirm(`Clear stored credentials for "${editing.displayName}"?`)) return;
    try {
      const updated = await adminApi.del<PlatformConnection>(`/api/connections/${editing.id}/credentials`);
      setEditing(updated);
      resetCredentialInputs();
      onToast(`Cleared credentials for "${editing.displayName}"`);
      await loadConnections();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Failed to clear credentials.', 'error');
    }
  };

  const handleTestDraft = async () => {
    if (!isAtlas && !baseUrl.trim()) {
      onToast('Enter a Base URL before running Test Draft.', 'error');
      return;
    }
    setTestingDraft(true);
    setDraftTestResult(null);
    try {
      const eff = effective();
      const res = await adminApi.post<ConnectorTestResponse>('/api/connections/test-draft', {
        connectionId: editing?.id ?? null,
        platformType,
        baseUrl: eff.baseUrl,
        authMode: eff.authMode,
        tenantOrSiteKey: tenantOrSiteKey.trim(),
        metadataJson: eff.metadataJson,
        credentials: buildCredentialsInput(),
      });
      setDraftTestResult(res);
      onToast(
        res.succeeded
          ? `Draft check succeeded (${res.latencyMs} ms)`
          : `Draft check ${res.status}: ${res.message}`,
        res.succeeded ? 'info' : 'error'
      );
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Draft test failed.', 'error');
    } finally {
      setTestingDraft(false);
    }
  };

  const handleForceTest = async (c: PlatformConnection) => {
    setTestingId(c.id);
    try {
      const res = await adminApi.post<ConnectorTestResponse>(`/api/connections/${c.id}/test`);
      setLastSingleTest(res);
      if (c.platformType === SNOW_ATLAS) {
        setAtlasSteps((t) => ({ ...t, [c.id]: { steps: (res.steps ?? []) as SnowAtlasStep[], succeeded: res.succeeded, message: res.message } }));
        setOpenHealthId(c.id);
      }
      onToast(
        res.succeeded
          ? `Force Test succeeded for "${c.displayName}" (${res.latencyMs} ms)`
          : `Force Test ${res.status} for "${c.displayName}": ${res.message}`,
        res.succeeded ? 'info' : 'error'
      );
      await loadConnections();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Force Test failed.', 'error');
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
      onToast(`${c.isEnabled ? 'Disabled' : 'Enabled'} "${c.displayName}"`);
      await loadConnections();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Toggle failed.', 'error');
    }
  };

  const handleDelete = async (c: PlatformConnection) => {
    if (!window.confirm(`Delete connection "${c.displayName}"?`)) return;
    try {
      await adminApi.del(`/api/connections/${c.id}`);
      onToast(`Deleted "${c.displayName}"`);
      await loadConnections();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete failed.', 'error');
    }
  };

  // Tab 2 helpers
  const selectedConnection = useMemo(
    () => connections.find((c) => c.id === selectedConnectionId) ?? null,
    [connections, selectedConnectionId]
  );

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
      await loadDatasets(selectedConnection.id);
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
      if (selectedConnectionId) await loadDatasets(selectedConnectionId);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Dataset update failed.', 'error');
    }
  };

  const handleDeleteDataset = async (ds: ConnectionDataset) => {
    if (!window.confirm(`Delete dataset "${ds.datasetKey}"?`)) return;
    try {
      await adminApi.del(`/api/connections/datasets/${ds.id}`);
      onToast(`Deleted dataset "${ds.datasetKey}"`);
      if (selectedConnectionId) await loadDatasets(selectedConnectionId);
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
      if (selectedConnectionId) await loadDatasets(selectedConnectionId);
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
      await loadDatasets(selectedConnection.id);
      await loadConnections();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Connection poll failed.', 'error');
    } finally {
      setPollingConnection(false);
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

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Connector Control Plane</h1>
          <p>
            Manage platform connections, write-only vaulted credentials, Force Test alive validation,
            dataset polling, and outbound sync queues.
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <button type="button" className="btn" onClick={() => void loadConnections()} disabled={loading}>
            <RefreshCw size={14} />
            <span>Refresh</span>
          </button>
          <button type="button" className="btn" onClick={() => void handleForceTestAll()} disabled={testingAll}>
            <Zap size={14} />
            <span>{testingAll ? 'Testing All...' : 'Force Test All'}</span>
          </button>
          <button type="button" className="btn btn-primary" onClick={openCreate}>
            <Plus size={15} />
            <span>Add Connection</span>
          </button>
        </div>
      </div>

      <div className="tabs">
        <button
          type="button"
          className={`tab-btn ${activeTab === 'connections' ? 'active' : ''}`}
          onClick={() => setActiveTab('connections')}
        >
          Connections &amp; Credentials ({connections.length})
        </button>
        <button
          type="button"
          className={`tab-btn ${activeTab === 'datasets' ? 'active' : ''}`}
          onClick={() => setActiveTab('datasets')}
        >
          Polling, Datasets &amp; Table Mapping
        </button>
        <button
          type="button"
          className={`tab-btn ${activeTab === 'operations' ? 'active' : ''}`}
          onClick={() => setActiveTab('operations')}
        >
          Outbound Queue &amp; Test Logs
        </button>
      </div>

      {/* =================================================================== */}
      {/* TAB 1: CONNECTIONS & CREDENTIALS                                    */}
      {/* =================================================================== */}
      {activeTab === 'connections' && (
        <div>
          {lastSingleTest && (
            <div className={`banner ${lastSingleTest.succeeded ? 'banner-info' : 'banner-error'}`}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12 }}>
                <div>
                  <strong>{lastSingleTest.connectionName}</strong> ({lastSingleTest.platformType}) —{' '}
                  <span className={`pill ${statusPillClass(lastSingleTest.status)}`}>{lastSingleTest.status}</span>{' '}
                  {lastSingleTest.httpStatusCode !== null && <span className="mono">HTTP {lastSingleTest.httpStatusCode}</span>}{' '}
                  <span className="mono">({lastSingleTest.latencyMs} ms)</span>: {lastSingleTest.message}
                </div>
                <button type="button" className="btn btn-sm" onClick={() => setLastSingleTest(null)}>
                  <X size={12} />
                </button>
              </div>
            </div>
          )}

          {bulkTestResult && (
            <div
              className={`banner ${
                bulkTestResult.failed > 0 || bulkTestResult.blocked > 0 ? 'banner-warn' : 'banner-info'
              }`}
            >
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8 }}>
                <div>
                  <strong>Force Test All Summary</strong> ({formatTimestamp(bulkTestResult.testedAt)}):{' '}
                  <span className="mono">
                    {bulkTestResult.succeeded}/{bulkTestResult.total} succeeded, {bulkTestResult.failed} failed,{' '}
                    {bulkTestResult.blocked} blocked
                  </span>
                </div>
                <button type="button" className="btn btn-sm" onClick={() => setBulkTestResult(null)}>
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

          <div className="card">
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Connection</th>
                    <th>Platform</th>
                    <th>Account Scope</th>
                    <th>Circuit</th>
                    <th>Last Test</th>
                    <th>Credentials</th>
                    <th>Status</th>
                    <th>Actions</th>
                  </tr>
                </thead>
                <tbody>
                  {loading && (
                    <tr>
                      <td colSpan={8} style={{ color: 'var(--muted)' }}>
                        Loading connections...
                      </td>
                    </tr>
                  )}
                  {!loading && connections.length === 0 && (
                    <tr>
                      <td colSpan={8} style={{ color: 'var(--muted)' }}>
                        No platform connections registered.
                      </td>
                    </tr>
                  )}
                  {connections.map((c) => {
                    const atlas = c.platformType === SNOW_ATLAS ? atlasHealth[c.id] : undefined;
                    const score = atlas?.health?.summary.score;
                    return (
                    <React.Fragment key={c.id}>
                    <tr>
                      <td>
                        <div>
                          <strong>{c.displayName}</strong>
                          {c.isSpeShared && (
                            <span className="pill pill-info" style={{ marginLeft: 8 }}>
                              SPE Shared
                            </span>
                          )}
                        </div>
                        <div className="mono" style={{ fontSize: 11.5, color: 'var(--muted)', marginTop: 2 }}>
                          {c.baseUrl}
                        </div>
                      </td>
                      <td>
                        <span className="pill pill-muted">{c.platformType}</span>
                        <div style={{ fontSize: 11.5, color: 'var(--text-secondary)', marginTop: 3 }}>
                          {c.platformType === SNOW_ATLAS
                            ? `${regionLabel(regionFor(c.baseUrl))} · ${c.tenantOrSiteKey || 'no tenant'}`
                            : `${c.authMode} · ${c.rateLimitRpm} RPM`}
                        </div>
                        {c.platformType === SNOW_ATLAS && (
                          <div style={{ marginTop: 4 }}>
                            <button
                              type="button"
                              className="link-button"
                              onClick={() => setOpenHealthId(openHealthId === c.id ? null : c.id)}
                              aria-expanded={openHealthId === c.id}
                            >
                              {typeof score === 'number' ? (
                                <>
                                  <span className={`pill ${bandPill(atlas?.health?.summary.band)}`}>Health {score}</span>{' '}
                                  <small>{trendText(atlas?.health?.summary.trend)}</small>
                                </>
                              ) : (
                                <span className="pill pill-muted">{atlas?.health ? 'Not enough to score' : 'Health: not read'}</span>
                              )}
                            </button>
                          </div>
                        )}
                      </td>
                      <td>{c.accountName || 'Global / Shared'}</td>
                      <td>
                        <span className={`pill ${statusPillClass(c.circuitState)}`}>
                          {c.circuitState === 'Open' ? <ShieldAlert size={11} /> : <ShieldCheck size={11} />}
                          {c.circuitState}
                          {c.consecutiveFailures > 0 ? ` (${c.consecutiveFailures})` : ''}
                        </span>
                        {c.lastError && (
                          <div
                            style={{ fontSize: 11, color: 'var(--red-fg)', marginTop: 3, maxWidth: 200 }}
                            title={c.lastError}
                          >
                            {c.lastError.length > 48 ? `${c.lastError.slice(0, 48)}…` : c.lastError}
                          </div>
                        )}
                      </td>
                      <td>
                        {c.lastTestStatus ? (
                          <div>
                            <span className={`pill ${statusPillClass(c.lastTestStatus)}`}>{c.lastTestStatus}</span>
                            <div style={{ fontSize: 11, color: 'var(--muted)', marginTop: 3 }}>
                              {formatTimestamp(c.lastTestedAt)}
                            </div>
                          </div>
                        ) : (
                          <span style={{ color: 'var(--muted)', fontSize: 12 }}>Never tested</span>
                        )}
                      </td>
                      <td>
                        {c.hasCredentials ? (
                          <div>
                            <span className="pill pill-green">
                              <KeyRound size={11} />
                              Vaulted
                            </span>
                            <div className="mono" style={{ fontSize: 11, color: 'var(--text-secondary)', marginTop: 3 }}>
                              {c.clientIdDisplay ? `${c.clientIdDisplay} ` : ''}
                              {c.secretHint ?? ''}
                            </div>
                          </div>
                        ) : (
                          <span className="pill pill-muted">No Credentials</span>
                        )}
                      </td>
                      <td>
                        <span className={`pill ${c.isEnabled ? 'pill-green' : 'pill-red'}`}>
                          {c.isEnabled ? 'Enabled' : 'Disabled'}
                        </span>
                      </td>
                      <td>
                        <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                          <button
                            type="button"
                            className="btn btn-sm"
                            onClick={() => void handleForceTest(c)}
                            disabled={testingId === c.id}
                            title="Force Test alive check"
                          >
                            <Zap size={12} />
                            <span>{testingId === c.id ? 'Testing...' : 'Force Test'}</span>
                          </button>
                          {(c.circuitState !== 'Closed' || c.consecutiveFailures > 0) && (
                            <button
                              type="button"
                              className="btn btn-sm"
                              onClick={() => void handleResetCircuit(c)}
                              title="Reset Circuit Breaker"
                            >
                              <RotateCcw size={12} />
                              <span>Reset Circuit</span>
                            </button>
                          )}
                          {c.platformType === SNOW_ATLAS && (
                            <button
                              type="button"
                              className="btn btn-sm"
                              onClick={() => void readAtlasNow(c.id)}
                              disabled={readingId === c.id || !c.hasCredentials || !c.isEnabled}
                              title="Read their Snow Atlas health now"
                            >
                              <Play size={12} />
                              <span>{readingId === c.id ? 'Reading...' : 'Read now'}</span>
                            </button>
                          )}
                          <button type="button" className="btn btn-sm" onClick={() => openEdit(c)} title="Edit">
                            <Pencil size={13} />
                          </button>
                          <button type="button" className="btn btn-sm" onClick={() => void handleToggle(c)}>
                            {c.isEnabled ? 'Disable' : 'Enable'}
                          </button>
                          <button
                            type="button"
                            className="btn btn-sm btn-danger"
                            onClick={() => void handleDelete(c)}
                            title="Delete"
                          >
                            <Trash2 size={13} />
                          </button>
                        </div>
                      </td>
                    </tr>
                    {c.platformType === SNOW_ATLAS && openHealthId === c.id && (
                      <tr className="atlas-detail-row">
                        <td colSpan={8}>
                          <SnowAtlasHealthPanel customer={atlas} outcome={atlasSteps[c.id] ?? null} />
                        </td>
                      </tr>
                    )}
                    </React.Fragment>
                    );
                  })}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}

      {/* =================================================================== */}
      {/* TAB 2: POLLING, DATASETS & TABLE MAPPING                            */}
      {/* =================================================================== */}
      {activeTab === 'datasets' && (
        <div>
          <div className="card" style={{ marginBottom: 16 }}>
            <div className="card-header" style={{ marginBottom: 0 }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap', flex: 1 }}>
                <div style={{ minWidth: 280, flex: '0 1 360px' }}>
                  <select
                    aria-label="Select connection"
                    value={selectedConnectionId}
                    onChange={(e) => {
                      setSelectedConnectionId(e.target.value);
                      setLastPollBanner(null);
                    }}
                  >
                    {connections.length === 0 && <option value="">No connections available</option>}
                    {connections.map((c) => (
                      <option key={c.id} value={c.id}>
                        {c.displayName} ({c.platformType})
                      </option>
                    ))}
                  </select>
                </div>
                {selectedConnection && (
                  <span className={`pill ${statusPillClass(selectedConnection.circuitState)}`}>
                    Circuit: {selectedConnection.circuitState}
                  </span>
                )}
              </div>
              <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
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
              </div>
            </div>
          </div>

          {lastPollBanner && (
            <div className="banner banner-info">
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12 }}>
                <span>{lastPollBanner}</span>
                <button type="button" className="btn btn-sm" onClick={() => setLastPollBanner(null)}>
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
                      <td colSpan={8} style={{ color: 'var(--muted)' }}>
                        Loading datasets...
                      </td>
                    </tr>
                  )}
                  {!datasetsLoading && datasets.length === 0 && (
                    <tr>
                      <td colSpan={8} style={{ color: 'var(--muted)' }}>
                        No datasets configured for this connection yet.
                      </td>
                    </tr>
                  )}
                  {datasets.map((ds) => (
                    <tr key={ds.id}>
                      <td>
                        <strong>{ds.datasetKey}</strong>
                        <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>{ds.displayName}</div>
                        <div className="mono" style={{ fontSize: 11, color: 'var(--muted)', marginTop: 2 }}>
                          Fields ({ds.selectedFields.length}): {ds.selectedFields.slice(0, 5).join(', ')}
                          {ds.selectedFields.length > 5 ? ` +${ds.selectedFields.length - 5} more` : ''}
                        </div>
                      </td>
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
          <div className="card">
            <div className="card-header">
              <h2 className="card-title">Outbound Sync Job Queue (platform.outbound_sync_jobs)</h2>
              <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                <select
                  aria-label="Filter outbound job status"
                  style={{ width: 'auto', minWidth: 140 }}
                  value={jobStatusFilter}
                  onChange={(e) => setJobStatusFilter(e.target.value)}
                >
                  {['All', 'Pending', 'Processing', 'Succeeded', 'Failed', 'DeadLetter'].map((s) => (
                    <option key={s} value={s}>
                      {s}
                    </option>
                  ))}
                </select>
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
                        <span className="pill pill-muted">{j.sourceApp}</span>
                        <div className="mono" style={{ fontSize: 11.5, marginTop: 3 }}>
                          {j.entityTable}
                        </div>
                      </td>
                      <td>
                        <div>{j.operation}</div>
                        <div className="mono" style={{ fontSize: 11.5, color: 'var(--muted)' }}>
                          {j.externalId || 'Pending ID'}
                        </div>
                      </td>
                      <td>
                        <span className={`pill ${statusPillClass(j.status)}`}>{j.status}</span>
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
                <select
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
                </select>
                <select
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
                </select>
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

      {/* =================================================================== */}
      {/* MODAL 1: ADD / EDIT CONNECTION + WRITE-ONLY CREDENTIALS + DRAFT TEST */}
      {/* =================================================================== */}
      {modalOpen && (
        <div className="modal-backdrop">
          <div className="modal modal-wide">
            <div className="modal-header">
              <h2>
                <Cable size={16} style={{ verticalAlign: 'middle', marginRight: 8 }} />
                {editing ? `Edit ${editing.displayName}` : 'Add Platform Connection'}
              </h2>
              <button type="button" className="btn btn-sm" onClick={() => setModalOpen(false)}>
                <X size={14} />
              </button>
            </div>
            <form onSubmit={(e) => void handleSave(e)}>
              <div className="form-grid">
                <div className="field">
                  <label>Connection Name</label>
                  <input
                    type="text"
                    required
                    value={displayName}
                    onChange={(e) => setDisplayName(e.target.value)}
                  />
                </div>
                <div className="field">
                  <label>Platform Type</label>
                  <select value={platformType} onChange={(e) => setPlatformType(e.target.value)}>
                    {platformTypes.map((t) => (
                      <option key={t} value={t}>
                        {t}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="field">
                  <label>Customer Account (optional)</label>
                  <select value={accountId} onChange={(e) => setAccountId(e.target.value)}>
                    <option value="">Global / Shared Platform</option>
                    {accounts.map((a) => (
                      <option key={a.id} value={a.id}>
                        {a.name}
                        {a.code ? ` (${a.code})` : ''}
                      </option>
                    ))}
                  </select>
                </div>
                {isAtlas ? (
                  <>
                    <div className="field">
                      <label htmlFor="atlas-region">Snow Atlas region</label>
                      <select id="atlas-region" value={atlasRegion} onChange={(e) => setAtlasRegion(e.target.value)}>
                        {SNOW_ATLAS_REGIONS.map(([r, n]) => (
                          <option key={r} value={r}>
                            {n} · {r}.snowsoftware.io
                          </option>
                        ))}
                        <option value={DEMO_REGION}>Made-up Snow Atlas (demo data)</option>
                      </select>
                    </div>
                    <div className="field">
                      <label htmlFor="atlas-tenant">Tenant ID</label>
                      <input
                        id="atlas-tenant"
                        type="text"
                        required
                        autoComplete="off"
                        spellCheck={false}
                        value={tenantOrSiteKey}
                        onChange={(e) => setTenantOrSiteKey(e.target.value)}
                        placeholder="From Snow Atlas › Settings › Tenant"
                      />
                    </div>
                    <div className="field">
                      <label htmlFor="atlas-target">Check-in target (% of devices reporting)</label>
                      <input
                        id="atlas-target"
                        type="number"
                        min={1}
                        max={100}
                        value={atlasTargetPct}
                        onChange={(e) => setAtlasTargetPct(clampTarget(Number(e.target.value)))}
                      />
                    </div>
                    <div className="field">
                      <label htmlFor="atlas-days">Reporting window</label>
                      <select id="atlas-days" value={atlasReportingDays} onChange={(e) => setAtlasReportingDays(Number(e.target.value))}>
                        {REPORTING_DAYS.map((d) => (
                          <option key={d} value={d}>
                            {d} days
                          </option>
                        ))}
                      </select>
                    </div>
                  </>
                ) : (
                <>
                <div className="field">
                  <label>Auth Mode</label>
                  <select value={authMode} onChange={(e) => setAuthMode(e.target.value)}>
                    {authModes.map((m) => (
                      <option key={m} value={m}>
                        {m}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="field" style={{ gridColumn: '1 / -1' }}>
                  <label>Base URL (HTTPS required for live calls)</label>
                  <input
                    type="url"
                    required
                    value={baseUrl}
                    onChange={(e) => setBaseUrl(e.target.value)}
                    placeholder="https://eu.snowsoftware.io/api"
                  />
                </div>
                <div className="field">
                  <label>Tenant / Site Key</label>
                  <input
                    type="text"
                    value={tenantOrSiteKey}
                    onChange={(e) => setTenantOrSiteKey(e.target.value)}
                  />
                </div>
                <div className="field">
                  <label>Key Vault Secret Ref (optional, alphanumeric + hyphens)</label>
                  <input
                    type="text"
                    value={keyVaultSecretRef}
                    onChange={(e) => setKeyVaultSecretRef(e.target.value)}
                    placeholder="kv-snowatlas-tenant-secret"
                  />
                </div>
                <div className="field">
                  <label>Rate Limit (Requests / Minute)</label>
                  <input
                    type="number"
                    min={1}
                    max={6000}
                    value={rateLimitRpm}
                    onChange={(e) => setRateLimitRpm(Number(e.target.value) || 60)}
                  />
                </div>
                <div className="field">
                  <label>Connector Metadata JSON</label>
                  <input
                    type="text"
                    className="mono"
                    value={metadataJson}
                    onChange={(e) => setMetadataJson(e.target.value)}
                    placeholder="{}"
                  />
                </div>
                </>
                )}
              </div>

              {isAtlas && (
                <>
                  <p className="atlas-hint">
                    In the customer's Snow Atlas: <strong>Settings › Application registrations › New</strong>, give it the read
                    permissions below, then put its client ID and secret in the credentials. Read only: counts and statuses are kept,
                    never device names or users. It's read once a day, and straight away when you save.
                  </p>
                  <details className="atlas-more">
                    <summary>Read permissions it needs</summary>
                    <div className="atlas-perms">
                      {PERMISSIONS.map(([perm, what]) => (
                        <div key={perm}>
                          <code>{perm}</code> <small>{what}</small>
                        </div>
                      ))}
                    </div>
                  </details>
                  {atlasRegion === DEMO_REGION && (
                    <div className="atlas-demo">
                      <small>Fill in a made-up customer:</small>
                      {DEMO_TENANTS.map((k) => (
                        <button key={k} type="button" className="btn btn-sm" onClick={() => fillDemo(k)}>
                          {k}
                        </button>
                      ))}
                    </div>
                  )}
                </>
              )}

              <div style={{ display: 'flex', gap: 18, marginTop: 12 }}>
                {!isAtlas && (
                  <label style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13 }}>
                    <input type="checkbox" checked={isSpeShared} onChange={(e) => setIsSpeShared(e.target.checked)} />
                    SPE Shared Tenant
                  </label>
                )}
                <label style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13 }}>
                  <input type="checkbox" checked={isEnabled} onChange={(e) => setIsEnabled(e.target.checked)} />
                  Enabled
                </label>
              </div>

              <div className="modal-section">
                <div className="modal-section-title">
                  <span>
                    <KeyRound size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} />
                    Write-Only Vault Credentials
                  </span>
                  {editing?.hasCredentials && (
                    <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <span className="pill pill-green">
                        Stored: {editing.clientIdDisplay || 'Configured'} {editing.secretHint ?? ''}
                      </span>
                      <button
                        type="button"
                        className="btn btn-sm btn-danger"
                        onClick={() => void handleClearCredentials()}
                      >
                        Clear Credentials
                      </button>
                    </div>
                  )}
                </div>
                {editing?.hasCredentials && (
                  <p style={{ fontSize: 12, color: 'var(--text-secondary)', margin: '0 0 10px' }}>
                    Stored secrets are write-only and never returned by the API. Leave all credential fields blank to
                    preserve existing stored credentials during metadata edits.
                  </p>
                )}

                <div className="form-grid">
                  <div className="field">
                    <label>Client ID</label>
                    <input
                      type="text"
                      autoComplete="off"
                      value={credClientId}
                      onChange={(e) => setCredClientId(e.target.value)}
                      placeholder={editing?.hasCredentials ? editing.clientIdDisplay || '(leave blank to keep)' : 'OAuth2 Client ID'}
                    />
                  </div>
                  <div className="field">
                    <label>Client Secret</label>
                    <input
                      type="password"
                      autoComplete="new-password"
                      value={credClientSecret}
                      onChange={(e) => setCredClientSecret(e.target.value)}
                      placeholder={editing?.hasCredentials ? '•••• (leave blank to keep)' : 'OAuth2 Client Secret'}
                    />
                  </div>
                  {!isAtlas && (
                  <>
                  <div className="field">
                    <label>API Key</label>
                    <input
                      type="password"
                      autoComplete="new-password"
                      value={credApiKey}
                      onChange={(e) => setCredApiKey(e.target.value)}
                      placeholder={editing?.hasCredentials ? '•••• (leave blank to keep)' : 'X-API-Key secret'}
                    />
                  </div>
                  <div className="field">
                    <label>Bearer Token</label>
                    <input
                      type="password"
                      autoComplete="new-password"
                      value={credBearerToken}
                      onChange={(e) => setCredBearerToken(e.target.value)}
                      placeholder={editing?.hasCredentials ? '•••• (leave blank to keep)' : 'Static / PAT Bearer token'}
                    />
                  </div>
                  <div className="field">
                    <label>Username</label>
                    <input
                      type="text"
                      autoComplete="off"
                      value={credUsername}
                      onChange={(e) => setCredUsername(e.target.value)}
                      placeholder={editing?.hasCredentials ? '(leave blank to keep)' : 'Basic Auth username'}
                    />
                  </div>
                  <div className="field">
                    <label>Password</label>
                    <input
                      type="password"
                      autoComplete="new-password"
                      value={credPassword}
                      onChange={(e) => setCredPassword(e.target.value)}
                      placeholder={editing?.hasCredentials ? '•••• (leave blank to keep)' : 'Basic Auth password'}
                    />
                  </div>
                  <div className="field">
                    <label>OAuth2 Token URL (optional)</label>
                    <input
                      type="url"
                      value={credTokenUrl}
                      onChange={(e) => setCredTokenUrl(e.target.value)}
                      placeholder="https://idp.example.com/oauth/token"
                    />
                  </div>
                  <div className="field">
                    <label>OAuth2 Scope (optional)</label>
                    <input
                      type="text"
                      value={credScope}
                      onChange={(e) => setCredScope(e.target.value)}
                      placeholder="read:devices write:cases"
                    />
                  </div>
                  </>
                  )}
                </div>
              </div>

              {isAtlas && draftTestResult?.steps && draftTestResult.steps.length > 0 && (
                <StepList
                  outcome={{ steps: draftTestResult.steps as SnowAtlasStep[], succeeded: draftTestResult.succeeded, message: draftTestResult.message }}
                />
              )}
              {draftTestResult && !(isAtlas && draftTestResult.steps && draftTestResult.steps.length > 0) && (
                <div
                  className={`banner ${draftTestResult.succeeded ? 'banner-info' : 'banner-error'}`}
                  style={{ marginTop: 14, marginBottom: 0 }}
                >
                  <strong>Test Draft ({draftTestResult.status}):</strong>{' '}
                  {draftTestResult.httpStatusCode !== null && <span className="mono">HTTP {draftTestResult.httpStatusCode} · </span>}
                  <span className="mono">{draftTestResult.latencyMs} ms</span> — {draftTestResult.message}
                  {draftTestResult.blockedBySsrf && (
                    <span className="pill pill-red" style={{ marginLeft: 8 }}>
                      SSRF Blocked
                    </span>
                  )}
                </div>
              )}

              <div className="modal-footer" style={{ justifyContent: 'space-between' }}>
                <button
                  type="button"
                  className="btn"
                  disabled={testingDraft}
                  onClick={() => void handleTestDraft()}
                >
                  <Zap size={13} />
                  <span>{testingDraft ? 'Testing Draft...' : 'Test Draft'}</span>
                </button>
                <div style={{ display: 'flex', gap: 8 }}>
                  <button type="button" className="btn" onClick={() => setModalOpen(false)}>
                    Cancel
                  </button>
                  <button type="submit" className="btn btn-primary">
                    {editing ? 'Save Connection' : 'Create Connection'}
                  </button>
                </div>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* =================================================================== */}
      {/* MODAL 2: ADD / EDIT DATASET + FIELD PICKER + FIXED MAPPING PREVIEW  */}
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
              <button type="button" className="btn btn-sm" onClick={() => setDatasetModalOpen(false)}>
                <X size={14} />
              </button>
            </div>
            <form onSubmit={(e) => void handleSaveDataset(e)}>
              <div className="form-grid">
                <div className="field">
                  <label>Dataset Key</label>
                  {editingDataset ? (
                    <input type="text" disabled value={dsKey} />
                  ) : platformCatalogEntries.length > 0 ? (
                    <select value={dsKey} onChange={(e) => handleSelectCatalogKey(e.target.value)}>
                      {platformCatalogEntries.map((d) => (
                        <option key={d.datasetKey} value={d.datasetKey}>
                          {d.datasetKey} — {d.displayName}
                        </option>
                      ))}
                    </select>
                  ) : (
                    <input type="text" required value={dsKey} onChange={(e) => setDsKey(e.target.value)} />
                  )}
                </div>
                <div className="field">
                  <label>Display Name</label>
                  <input
                    type="text"
                    required
                    value={dsDisplayName}
                    onChange={(e) => setDsDisplayName(e.target.value)}
                  />
                </div>
                <div className="field">
                  <label>Polling Interval (Minutes, 1–43200)</label>
                  <input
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
                    <select value={dsDirection} onChange={(e) => setDsDirection(e.target.value)}>
                      <option value="Inbound">Inbound (read only)</option>
                      <option value="Bidirectional">Bidirectional (also writes back)</option>
                    </select>
                  ) : (
                    <input type="text" disabled value={editingDataset ? dsDirection : activeCatalogDef?.direction ?? dsDirection} />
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
                    <input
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
                  <textarea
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
