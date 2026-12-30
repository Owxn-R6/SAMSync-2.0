import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  ApiError,
  deleteWithFallback,
  EtagCache,
  fetchWithFallback,
  isLocalDevHost,
  postWithFallback,
  putWithFallback,
} from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import {
  mockAccountProducts,
  mockAccounts,
  mockCases,
  mockContacts,
  mockDocuments,
  mockMappings,
  mockNotes,
  mockProjects,
  mockRenewals,
  mockServers,
  mockTasks,
  mockUsers,
} from '../data/mockData';
import {
  Account,
  AccountContact,
  AccountProduct,
  AccountRenewal,
  AppUser,
  ConsultancyProject,
  ConsultancyTask,
  MasterServer,
  SamDocument,
  ServiceNowAccountMapping,
  NEW_ACCOUNT_FROM_MAPPING,
  SupportCase,
  TimelineNote,
} from '../types';
import { SamSyncDataContext, type DataState, type SamSyncDataContextValue } from './SamSyncDataContext';

const STORAGE_KEY = 'samsync_workspace_data_v2';

// The regular load brings open cases and those closed this recently; older ones are fetched when a page asks.
const RECENT_CLOSED_DAYS = 90;

/** The fetched cases, plus any older closed ones already fetched on demand that this response leaves out. */
function keepOlderCases(fetched: SupportCase[], previous: SupportCase[], olderIds: Set<string>): SupportCase[] {
  const fetchedIds = new Set(fetched.map((c) => c.id));
  const kept = previous.filter((c) => olderIds.has(c.id) && !fetchedIds.has(c.id));
  return kept.length === 0 ? fetched : [...fetched, ...kept].sort((a, b) => b.openedAt.localeCompare(a.openedAt));
}

function ensureDocumentShape(doc: SamDocument): SamDocument {
  const rawSections = (doc.sections ?? {}) as Partial<SamDocument['sections']> & Record<string, boolean | undefined>;
  const smaccFallback = Boolean(
    rawSections.includeAdDiscovery || rawSections.includeQuarantine || rawSections.includeCloudMetering
  );

  return {
    ...doc,
    projectId: doc.projectId ?? '',
    projectName: doc.projectName ?? '',
    customFieldsJson: doc.customFieldsJson ?? '{}',
    generatedFileName: doc.generatedFileName ?? `${doc.accountName || 'Document'} - ${doc.format}.pdf`,
    orderReference: doc.orderReference ?? '',
    purchaseOrderNumber: doc.purchaseOrderNumber ?? '',
    scopeOfWorkName: doc.scopeOfWorkName ?? doc.projectName ?? '',
    detailsOfWork: doc.detailsOfWork ?? '',
    overviewInventoriedDevices: doc.overviewInventoriedDevices ?? 0,
    overviewLicensedDevices: doc.overviewLicensedDevices ?? 0,
    overviewRenewalDate: doc.overviewRenewalDate ?? '',
    overviewSupportCases12M: doc.overviewSupportCases12M ?? 0,
    projectTasks: doc.projectTasks ?? [],
    recommendations: doc.recommendations ?? [],
    currencies: doc.currencies ?? [],
    contactImports: doc.contactImports ?? [],
    agents: doc.agents ?? [],
    templateFields: doc.templateFields ?? {},
    sections: {
      includeCoverLogo: rawSections.includeCoverLogo ?? true,
      includeSignOff: rawSections.includeSignOff ?? false,
      includeCustomerOverview: rawSections.includeCustomerOverview ?? rawSections.includePlatformOverview ?? false,
      includeSnowServers: rawSections.includeSnowServers ?? rawSections.includeServerSpecs ?? false,
      includeSmaccSettings: rawSections.includeSmaccSettings ?? smaccFallback,
      includeAtlasPlatformSettings: rawSections.includeAtlasPlatformSettings ?? false,
      includeCurrencyManagement: rawSections.includeCurrencyManagement ?? false,
      includeSimConnectors: rawSections.includeSimConnectors ?? rawSections.includeConnectors ?? false,
      includeUsers: rawSections.includeUsers ?? false,
      includeSnowAgents: rawSections.includeSnowAgents ?? rawSections.includeAgents ?? false,
      includeAdditionalModules: rawSections.includeAdditionalModules ?? rawSections.includeOracleSettings ?? false,
      includeHealthcheckAdvice: rawSections.includeHealthcheckAdvice ?? rawSections.includeRecommendations ?? false,
      includePlatformUtilisation: rawSections.includePlatformUtilisation ?? rawSections.includeCompliance ?? false,
    },
    smaccSettings: doc.smaccSettings ?? {
      portalUrl: '',
      portalAuthMethod: 'SSO',
      adDeviceDiscovery: true,
      adUserDiscovery: true,
      adDiscoveryPeriodDays: 1,
      cloudAppMetering: true,
      complianceCleanupActive: true,
      complianceCleanupMonths: 12,
      deviceQuarantineActive: true,
      deviceQuarantineDays: 90,
      deviceQuarantineDeleteActive: true,
      deviceQuarantineDeleteDays: 180,
      userQuarantineActive: true,
      userQuarantineDays: 90,
      userQuarantineDeleteActive: true,
      userQuarantineDeleteDays: 180,
      quarantineAction: 'Archive',
    },
    atlasSettings: doc.atlasSettings ?? {
      portalAuthMethod: 'SSO',
      externalAccess: 'Disabled',
      saveIncompleteLicenses: false,
      licenseExternalIdUsed: true,
      allowlistFileExtensions: '',
      denylistFileExtensions: '',
      enableAtlassianIntegration: false,
      adDiscoveryPeriodDays: 1,
      deviceQuarantineDays: 90,
      deviceQuarantineDeleteAction: 'Archive',
      deviceQuarantineDeleteActive: true,
      daysBeforeRemovingInactiveDatacentres: 30,
      userQuarantineDays: 90,
      userQuarantineDeleteDays: 180,
      userQuarantineDeleteActive: true,
      historicSoftwareUsageMeteringMonths: 12,
    },
  };
}

function loadInitialData(): DataState {
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY);
    if (raw) {
      const parsed = JSON.parse(raw) as Partial<DataState>;
      if (Array.isArray(parsed.accounts) && Array.isArray(parsed.projects)) {
        return {
          accounts: parsed.accounts,
          contacts: parsed.contacts ?? mockContacts,
          accountProducts: parsed.accountProducts ?? mockAccountProducts,
          renewals: parsed.renewals ?? mockRenewals,
          projects: parsed.projects,
          tasks: parsed.tasks ?? mockTasks,
          documents: parsed.documents ?? mockDocuments,
          servers: parsed.servers ?? mockServers,
          cases: parsed.cases ?? mockCases,
          mappings: parsed.mappings ?? mockMappings,
          users: parsed.users ?? mockUsers,
          notes: parsed.notes ?? mockNotes,
        };
      }
    }
  } catch {
    // Ignore invalid storage
  }
  return {
    accounts: mockAccounts,
    contacts: mockContacts,
    accountProducts: mockAccountProducts,
    renewals: mockRenewals,
    projects: mockProjects,
    tasks: mockTasks,
    documents: mockDocuments,
    servers: mockServers,
    cases: mockCases,
    mappings: mockMappings,
    users: mockUsers,
    notes: mockNotes,
  };
}

// A signed-in user starts with nothing: sample or cached records must never pass for live ones (issue #211)
const emptyData = (): DataState => ({
  accounts: [],
  contacts: [],
  accountProducts: [],
  renewals: [],
  projects: [],
  tasks: [],
  documents: [],
  servers: [],
  cases: [],
  mappings: [],
  users: [],
  notes: [],
});

const BACKGROUND_REFRESH_MS = 2 * 60 * 1000;
// Every list is revalidated this often anyway, for changes the change counters leave out (issue #181)
const FULL_REFRESH_MS = 10 * 60 * 1000;

export const SamSyncDataProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const { role, authStatus } = useRole();
  const isDemo = authStatus === 'local_demo';
  const [data, setData] = useState<DataState>(() => (isDemo ? loadInitialData() : emptyData()));
  const [loading, setLoading] = useState(!isDemo);
  const [loadError, setLoadError] = useState<'load' | 'refresh' | null>(null);
  const loadRef = useRef<(only?: Set<string>) => void>(() => {});
  const hasLoaded = useRef(false);
  const hasDocuments = useRef(false);
  const [documentError, setDocumentError] = useState<string | null>(null);
  const isFirstRender = useRef(true);
  const olderCaseIds = useRef(new Set<string>());
  const [allCasesLoaded, setAllCasesLoaded] = useState(false);
  const [notesEpoch, setNotesEpoch] = useState(0);

  useEffect(() => {
    if (authStatus !== 'authenticated' && !(authStatus === 'local_demo' && isLocalDevHost())) {
      return;
    }

    let cancelled = false;
    // Lives as long as this sign-in: another user or role starts with nothing
    const etags: EtagCache = new Map();
    // Fallbacks are empty: only answers from the API are taken below
    // background: a refresh while the app is open. Documents are left alone then, so it can't overwrite unsaved editor changes.
    // only: the lists to fetch (keys of /api/data-versions); every list when left out. Resolves true if a request failed.
    const load = (background: boolean, only?: Set<string>) => {
      const get = <T,>(key: string, path: string) =>
        only && !only.has(key) ? Promise.resolve(null) : fetchWithFallback<T>(path, role, [] as T, etags);
      return Promise.allSettled([
        get<Account[]>('accounts', '/accounts'),
        get<AccountRenewal[]>('renewals', '/renewals'),
        get<AccountContact[]>('contacts', '/contacts'),
        get<AccountProduct[]>('account-products', '/account-products'),
        get<ConsultancyProject[]>('consultancy', '/consultancy'),
        get<ConsultancyTask[]>('tasks', '/tasks'),
        // Ignored by a background refresh once they've arrived, so not downloaded then
        background && hasDocuments.current ? Promise.resolve(null) : get<SamDocument[]>('documents', '/documents'),
        get<SupportCase[]>('cases', `/cases?closedSinceDays=${RECENT_CLOSED_DAYS}`),
        get<ServiceNowAccountMapping[]>('mappings', '/mappings'),
        get<AppUser[]>('users', '/users'),
      ]).then((settled) => {
        if (cancelled) return false;
        // One failed request no longer discards the others; a list not fetched (null) keeps what's there
        const ok = <T,>(r: PromiseSettledResult<{ data: T; fromApi: boolean } | null>, prev: T): T =>
          r.status === 'fulfilled' && r.value?.fromApi ? r.value.data : prev;
        const [acc, ren, con, apr, prj, tsk, doc, cas, map, usr] = settled;
        const failed =
          !isDemo && settled.some((r) => r.status === 'rejected' || (r.value !== null && !r.value.fromApi));
        const takeDocuments = doc.status === 'fulfilled' && Boolean(doc.value?.fromApi);
        if (takeDocuments) hasDocuments.current = true;
        if (!failed) hasLoaded.current = true;
        setData((prev) => ({
          ...prev,
          accounts: ok(acc, prev.accounts),
          renewals: ok(ren, prev.renewals),
          contacts: ok(con, prev.contacts),
          accountProducts: ok(apr, prev.accountProducts),
          projects: ok(prj, prev.projects),
          tasks: ok(tsk, prev.tasks),
          documents: takeDocuments ? ok(doc, prev.documents).map(ensureDocumentShape) : prev.documents,
          cases:
            cas.status === 'fulfilled' && cas.value?.fromApi
              ? keepOlderCases(cas.value.data, prev.cases, olderCaseIds.current)
              : prev.cases,
          mappings: ok(map, prev.mappings),
          users: ok(usr, prev.users),
        }));
        setLoadError(failed ? (hasLoaded.current ? 'refresh' : 'load') : null);
        setLoading(false);
        // Notes are loaded per record by the pages showing them (useRecordNotes): have them reload theirs
        if (background && (!only || only.has('notes'))) setNotesEpoch((e) => e + 1);
        return failed;
      });
    };

    // Issue #181: a background refresh first asks which lists changed (one small query) and fetches only those.
    // Null when the API can't tell (older API, in-memory data, an error): then every list is revalidated as before.
    let seen: Record<string, number> | null = null;
    let fullAt = Date.now();
    const readVersions = () =>
      fetchWithFallback<{ lists: Record<string, number> | null } | null>('/data-versions', role, null)
        .then((r) => (r.fromApi ? r.data?.lists ?? null : null))
        .catch(() => null);
    const refresh = async () => {
      const next = await readVersions();
      if (cancelled) return;
      const prev = seen;
      seen = next;
      let only: Set<string> | undefined;
      if (next && prev && Date.now() - fullAt < FULL_REFRESH_MS) {
        only = new Set(Object.keys(next).filter((k) => next[k] !== prev[k]));
        if (only.size === 0) return;
      } else {
        fullAt = Date.now();
      }
      // A list that failed to load must not count as seen, or it would wait for the next full refresh
      if (await load(true, only)) seen = null;
    };

    loadRef.current = (only) => {
      if (!hasLoaded.current) setLoading(true);
      if (!only) fullAt = Date.now();
      void load(true, only);
    };
    void readVersions().then((v) => {
      if (!cancelled) seen = v;
    });
    void load(false);
    // Pick up changes made elsewhere (the ServiceNow sync, other users) without a hard refresh: when the tab comes back
    // into view, and every couple of minutes while it's showing.
    const refreshIfShowing = () => {
      if (document.visibilityState === 'visible') void refresh();
    };
    document.addEventListener('visibilitychange', refreshIfShowing);
    const timer = window.setInterval(refreshIfShowing, BACKGROUND_REFRESH_MS);

    return () => {
      cancelled = true;
      document.removeEventListener('visibilitychange', refreshIfShowing);
      window.clearInterval(timer);
    };
  }, [role, authStatus, isDemo]);

  const reconnects = useReconnectCount();
  useEffect(() => {
    if (reconnects) loadRef.current();
  }, [reconnects]);

  useEffect(() => {
    if (isFirstRender.current) {
      isFirstRender.current = false;
      return;
    }
    // Only sample data is kept in the browser, never a signed-in user's (issue #213)
    if (!isDemo) return;
    try {
      window.localStorage.setItem(STORAGE_KEY, JSON.stringify(data));
    } catch {
      // Ignore storage quota errors
    }
  }, [data, isDemo]);

  const addAccount = async (account: Account): Promise<Account> => {
    const res = await postWithFallback<Account, Account>('/accounts', role, account, () => account);
    const saved: Account = { ...account, ...res.data };
    setData((prev) => ({ ...prev, accounts: [saved, ...prev.accounts] }));
    return saved;
  };

  const updateAccount = async (account: Account) => {
    const res = await putWithFallback<Account, Account>(
      `/accounts/${account.id}`,
      role,
      account,
      () => account
    );
    setData((prev) => ({
      ...prev,
      accounts: prev.accounts.map((a) => (a.id === res.data.id ? res.data : a)),
    }));
  };

  const setAccountRetired = async (accountId: string, retired: boolean, reason?: string): Promise<Account> => {
    const current = data.accounts.find((a) => a.id === accountId);
    const local = (): Account => ({
      ...(current as Account),
      isRetired: retired,
      retiredAt: retired ? new Date().toISOString() : null,
      retiredBy: retired ? 'You' : null,
      retiredReason: retired ? reason?.trim() || null : null,
    });
    const id = encodeURIComponent(accountId);
    const res = await postWithFallback<{ reason?: string }, Account>(
      retired ? `/accounts/${id}/retire` : `/accounts/${id}/reinstate`,
      role,
      retired ? { reason } : {},
      local
    );
    const saved = res.data;
    setData((prev) => ({
      ...prev,
      accounts: prev.accounts.map((a) => (a.id === accountId ? { ...a, ...saved } : a)),
    }));
    return saved;
  };

  const deleteAccount = async (accountId: string) => {
    await deleteWithFallback<{ removed?: boolean }>(
      `/accounts/${encodeURIComponent(accountId)}`,
      role,
      () => ({ removed: true })
    );
    // The API takes the account's own contacts, products and renewals with it.
    setData((prev) => ({
      ...prev,
      accounts: prev.accounts.filter((a) => a.id !== accountId),
      contacts: prev.contacts.filter((c) => c.accountId !== accountId),
      accountProducts: prev.accountProducts.filter((p) => p.accountId !== accountId),
      renewals: prev.renewals.filter((r) => r.accountId !== accountId),
    }));
  };

  // Issue #180: archived on the server (CJT may: archiving is retiring); an optional reason goes to the audit log
  const removeContact = async (contactId: string, reason: string) => {
    await postWithFallback<{ reason: string }, { archived: boolean }>(`/contacts/${encodeURIComponent(contactId)}/archive`, role, { reason: reason.trim() }, () => ({ archived: true }));
    setData((prev) => ({ ...prev, contacts: prev.contacts.filter((c) => c.id !== contactId) }));
  };

  const upsertContact = async (contact: AccountContact): Promise<AccountContact> => {
    const exists = data.contacts.some((c) => c.id === contact.id);
    const res = exists
      ? await putWithFallback<AccountContact, AccountContact>(
          `/contacts/${encodeURIComponent(contact.id)}`,
          role,
          contact,
          () => contact
        )
      : await postWithFallback<AccountContact, AccountContact>('/contacts', role, contact, () => contact);
    const saved: AccountContact = { ...contact, ...res.data };
    setData((prev) => {
      const list = exists
        ? prev.contacts.map((c) => (c.id === contact.id ? saved : c))
        : [saved, ...prev.contacts];
      // The API keeps one lead contact per account, so mirror that locally.
      return {
        ...prev,
        contacts: saved.isLeadContact
          ? list.map((c) =>
              c.id !== saved.id && c.accountId === saved.accountId ? { ...c, isLeadContact: false } : c
            )
          : list,
      };
    });
    // Main and Backup are worked out by the API from every contact on the account, so read them again after a change
    void fetchWithFallback<AccountContact[]>('/contacts', role, []).then((r) => {
      if (r.fromApi) setData((prev) => ({ ...prev, contacts: r.data }));
    });
    return saved;
  };

  const addAccountProduct = async (product: AccountProduct): Promise<AccountProduct> => {
    const res = await postWithFallback<AccountProduct, AccountProduct>(
      '/account-products',
      role,
      product,
      () => product
    );
    const saved: AccountProduct = { ...product, ...res.data };
    setData((prev) => ({ ...prev, accountProducts: [saved, ...prev.accountProducts] }));
    reloadManagedService();
    return saved;
  };

  const endAccountProduct = async (id: string) => {
    const res = await postWithFallback<object, AccountProduct>(
      `/account-products/${encodeURIComponent(id)}/end`,
      role,
      {},
      () => ({ ...data.accountProducts.find((p) => p.id === id)!, endedAt: new Date().toISOString() })
    );
    setData((prev) => ({ ...prev, accountProducts: prev.accountProducts.map((p) => (p.id === id ? res.data : p)) }));
    reloadManagedService();
  };

  // The database works the managed service tick out from products and renewals (db/163), so read the customers again
  const reloadManagedService = () =>
    void fetchWithFallback<Account[]>('/accounts', role, []).then((r) => {
      if (r.fromApi) setData((prev) => ({ ...prev, accounts: r.data }));
    });

  const upsertRenewal = async (renewal: AccountRenewal) => {
    const exists = data.renewals.some((r) => r.id === renewal.id);
    const saved = exists
      ? (
          await putWithFallback<AccountRenewal, AccountRenewal>(
            `/renewals/${renewal.id}`,
            role,
            renewal,
            () => renewal
          )
        ).data
      : (
          await postWithFallback<AccountRenewal, AccountRenewal>(
            '/renewals',
            role,
            renewal,
            () => renewal
          )
        ).data;

    setData((prev) => ({
      ...prev,
      renewals: exists
        ? prev.renewals.map((r) => (r.id === saved.id ? saved : r))
        : [saved, ...prev.renewals],
      accountProducts: prev.accountProducts.map((p) => {
        if (p.accountId !== saved.accountId) return p;
        if (saved.applicableProductIds.includes(p.id)) {
          return { ...p, renewalId: saved.id };
        }
        if (p.renewalId === saved.id) {
          return { ...p, renewalId: undefined };
        }
        return p;
      }),
    }));
    reloadManagedService();
  };

  const addProject = async (project: ConsultancyProject): Promise<ConsultancyProject> => {
    const res = await postWithFallback<ConsultancyProject, ConsultancyProject>(
      '/consultancy',
      role,
      project,
      () => project
    );
    const saved: ConsultancyProject = { ...project, ...res.data };
    setData((prev) => ({ ...prev, projects: [saved, ...prev.projects] }));
    // The server makes the project's first task with it
    refreshWork();
    return saved;
  };

  const refreshWork = () => loadRef.current(new Set(['consultancy', 'tasks']));

  const confirmTask = async (taskId: string) => {
    const res = await postWithFallback<object, ConsultancyTask>(`/tasks/${encodeURIComponent(taskId)}/confirm`, role, {}, () => ({
      ...data.tasks.find((t) => t.id === taskId)!,
      outOfDate: false,
    }));
    setData((prev) => ({ ...prev, tasks: prev.tasks.map((t) => (t.id === taskId ? res.data : t)) }));
  };

  const updateProject = async (project: ConsultancyProject) => {
    const res = await putWithFallback<ConsultancyProject, ConsultancyProject>(
      `/consultancy/${project.id}`,
      role,
      project,
      () => project
    );
    setData((prev) => ({
      ...prev,
      projects: prev.projects.map((p) => (p.id === res.data.id ? res.data : p)),
    }));
  };

  // These saves update the screen only once the server has accepted them, and reject if it doesn't (issue #212)
  const upsertTask = async (task: ConsultancyTask) => {
    const exists = data.tasks.some((t) => t.id === task.id);
    const res = exists
      ? await putWithFallback<ConsultancyTask, ConsultancyTask>(
          `/tasks/${encodeURIComponent(task.id)}`,
          role,
          task,
          () => task
        )
      : await postWithFallback<ConsultancyTask, ConsultancyTask>('/tasks', role, task, () => task);
    setData((prev) => ({
      ...prev,
      tasks: exists
        ? prev.tasks.map((t) => (t.id === task.id ? res.data : t))
        : [res.data, ...prev.tasks],
    }));
    // The project's time is worked out by the server
    refreshWork();
  };

  const bulkUpdateTasks: SamSyncDataContextValue['bulkUpdateTasks'] = async (ids, changes) => {
    const res = await postWithFallback<object, ConsultancyTask[]>('/tasks/bulk', role, { ids, ...changes }, () =>
      data.tasks.filter((t) => ids.includes(t.id)).map((t) => ({
        ...t,
        ...changes,
        assignedTo: data.users.find((u) => u.id === changes.assignedUserId)?.fullName ?? t.assignedTo,
      }))
    );
    setData((prev) => ({ ...prev, tasks: prev.tasks.map((t) => res.data.find((u) => u.id === t.id) ?? t) }));
    refreshWork();
  };

  const deleteTask = async (taskId: string) => {
    await deleteWithFallback<{ removed?: boolean }>(
      `/tasks/${encodeURIComponent(taskId)}`,
      role,
      () => ({ removed: true })
    );
    setData((prev) => ({ ...prev, tasks: prev.tasks.filter((t) => t.id !== taskId) }));
    refreshWork();
  };

  const addDocument = async (doc: SamDocument): Promise<SamDocument> => {
    setDocumentError(null);
    const res = await postWithFallback<SamDocument, SamDocument>(
      '/documents',
      role,
      doc,
      () => doc
    );
    const saved = ensureDocumentShape({ ...doc, ...res.data });
    setData((prev) => ({ ...prev, documents: [saved, ...prev.documents] }));
    return saved;
  };

  const updateDocument = async (doc: SamDocument): Promise<SamDocument> => {
    setDocumentError(null);
    try {
      const res = await putWithFallback<SamDocument, SamDocument>(
        `/documents/${encodeURIComponent(doc.id)}`,
        role,
        doc,
        () => {
          const existing = data.documents.find((d) => d.id === doc.id);
          if (existing?.frozenSnapshotId) {
            throw new ApiError(
              'Document is frozen at a Final snapshot. Create a new revision before editing.',
              409
            );
          }
          return doc;
        }
      );
      const saved = ensureDocumentShape({ ...doc, ...res.data });
      setData((prev) => ({
        ...prev,
        documents: prev.documents.map((d) => (d.id === doc.id ? saved : d)),
      }));
      return saved;
    } catch (err) {
      const msg = err instanceof Error ? err.message : 'Failed to update document.';
      setDocumentError(msg);
      throw err;
    }
  };

  const deleteDocument = async (docId: string) => {
    setDocumentError(null);
    try {
      await deleteWithFallback<{ removed?: boolean }>(
        `/documents/${encodeURIComponent(docId)}`,
        role,
        () => {
          const existing = data.documents.find((d) => d.id === docId);
          if (existing?.frozenSnapshotId) {
            throw new ApiError(
              'Document is frozen at a Final snapshot and cannot be deleted.',
              409
            );
          }
          return { removed: true };
        }
      );
      setData((prev) => ({ ...prev, documents: prev.documents.filter((d) => d.id !== docId) }));
    } catch (err) {
      const msg = err instanceof Error ? err.message : 'Failed to delete document.';
      setDocumentError(msg);
      throw err;
    }
  };

  const refreshDocuments = async () => {
    const res = await fetchWithFallback<SamDocument[]>('/documents', role, data.documents);
    if (res.fromApi) {
      setData((prev) => ({
        ...prev,
        documents: res.data.map((serverDoc) => {
          const existing = prev.documents.find((d) => d.id === serverDoc.id);
          return ensureDocumentShape(existing ? { ...existing, ...serverDoc } : serverDoc);
        }),
      }));
    }
  };

  const patchLocalDocument = (docId: string, fields: Partial<SamDocument>) => {
    setData((prev) => ({
      ...prev,
      documents: prev.documents.map((d) => (d.id === docId ? { ...d, ...fields } : d)),
    }));
  };

  const clearDocumentError = () => setDocumentError(null);

  const loadServers = async () => {
    const res = await fetchWithFallback<MasterServer[]>('/servers', role, data.servers);
    if (res.fromApi) setData((prev) => ({ ...prev, servers: res.data }));
  };

  const addServer = async (server: MasterServer): Promise<MasterServer> => {
    const res = await postWithFallback<MasterServer, MasterServer>(
      '/servers',
      role,
      server,
      () => ({ ...server, id: server.id || `srv-${Date.now()}` })
    );
    const saved: MasterServer = { ...server, ...res.data };
    setData((prev) => ({ ...prev, servers: [saved, ...prev.servers] }));
    return saved;
  };

  const updateServer = async (server: MasterServer): Promise<MasterServer> => {
    const res = await putWithFallback<MasterServer, MasterServer>(
      `/servers/${encodeURIComponent(server.id)}`,
      role,
      server,
      () => server
    );
    const saved: MasterServer = { ...server, ...res.data };
    setData((prev) => ({
      ...prev,
      servers: prev.servers.map((s) => (s.id === saved.id ? saved : s)),
    }));
    return saved;
  };

  const deleteServer = async (serverId: string) => {
    await deleteWithFallback<void>(`/servers/${encodeURIComponent(serverId)}`, role, () => undefined);
    setData((prev) => ({ ...prev, servers: prev.servers.filter((s) => s.id !== serverId) }));
  };

  const loadClosedCases = async (accountId?: string) => {
    const path = accountId ? `/cases?accountId=${encodeURIComponent(accountId)}` : '/cases';
    const res = await fetchWithFallback<SupportCase[]>(path, role, []);
    if (!res.fromApi) return;
    res.data.filter((c) => !c.isActive).forEach((c) => olderCaseIds.current.add(c.id));
    setData((prev) => ({
      ...prev,
      // A customer's response only speaks for that customer, so everyone else's cases stay as they were.
      cases: accountId
        ? [...res.data, ...prev.cases.filter((c) => c.accountId !== accountId)].sort((a, b) =>
            b.openedAt.localeCompare(a.openedAt)
          )
        : res.data,
    }));
    if (!accountId) setAllCasesLoaded(true);
  };

  const addCase = async (supportCase: SupportCase): Promise<SupportCase> => {
    const projectId = supportCase.consultancyProjectId;
    const res = await postWithFallback<SupportCase, SupportCase>(
      projectId ? `/consultancy/${encodeURIComponent(projectId)}/cases` : '/cases',
      role,
      supportCase,
      () => supportCase
    );
    const saved = { ...supportCase, ...res.data };
    setData((prev) => ({ ...prev, cases: [saved, ...prev.cases] }));
    return saved;
  };

  const updateCase = async (supportCase: SupportCase) => {
    // Issue #703: lets the server keep what a sync changed since this copy was loaded
    const before = data.cases.find((c) => c.id === supportCase.id);
    const loaded = before && { state: before.state, isActive: before.isActive, assignedUserId: before.assignedUserId };
    const res = await putWithFallback<SupportCase & { loaded?: object }, SupportCase>(
      `/cases/${encodeURIComponent(supportCase.id)}`,
      role,
      { ...supportCase, loaded },
      () => supportCase
    );
    setData((prev) => ({
      ...prev,
      cases: prev.cases.map((c) => (c.id === supportCase.id ? res.data : c)),
    }));
  };

  const deleteCase = async (caseId: string) => {
    await deleteWithFallback<{ removed?: boolean }>(
      `/cases/${encodeURIComponent(caseId)}`,
      role,
      () => ({ removed: true })
    );
    setData((prev) => ({ ...prev, cases: prev.cases.filter((c) => c.id !== caseId) }));
  };

  const setCaseLink = async (caseId: string, otherId: string, linked: boolean) => {
    const path = `/cases/${encodeURIComponent(caseId)}/links/${encodeURIComponent(otherId)}`;
    const local = () => ({ linked });
    await (linked ? postWithFallback(path, role, {}, local) : deleteWithFallback(path, role, local));
    const relink = (c: SupportCase, other: string) => ({
      ...c,
      linkedCaseIds: [...(c.linkedCaseIds ?? []).filter((x) => x !== other), ...(linked ? [other] : [])],
    });
    setData((prev) => ({
      ...prev,
      cases: prev.cases.map((c) => (c.id === caseId ? relink(c, otherId) : c.id === otherId ? relink(c, caseId) : c)),
    }));
  };

  const addMapping = async (
    mapping: ServiceNowAccountMapping
  ): Promise<ServiceNowAccountMapping> => {
    const res = await postWithFallback<ServiceNowAccountMapping, ServiceNowAccountMapping>(
      '/mappings',
      role,
      mapping,
      () => mapping
    );
    const saved = { ...mapping, ...res.data };
    setData((prev) => ({ ...prev, mappings: [saved, ...prev.mappings] }));
    return saved;
  };

  const updateMapping = async (mappingId: string, accountId: string) => {
    const existing = data.mappings.find((m) => m.id === mappingId);
    const createAccount = accountId === NEW_ACCOUNT_FROM_MAPPING;
    const acc = data.accounts.find((a) => a.id === accountId);
    const optimistic: ServiceNowAccountMapping = {
      ...(existing ?? {
        id: mappingId,
        serviceNowAccountName: '',
        serviceNowId: '',
        firstSeen: '',
        lastSeen: '',
      }),
      mappedAccountId: acc?.id,
      mappedAccountName: createAccount ? existing?.serviceNowAccountName : acc?.name,
      status: acc || createAccount ? 'Mapped' : 'Pending',
    };

    const res = await putWithFallback<ServiceNowAccountMapping, ServiceNowAccountMapping>(
      `/mappings/${encodeURIComponent(mappingId)}`,
      role,
      { ...optimistic, createAccount },
      () => optimistic
    );
    // A customer created from the mapping has to appear in the accounts list too. The mapping is saved
    // either way, so a failed reload isn't a failed save.
    const accounts =
      createAccount && res.fromApi
        ? await fetchWithFallback<Account[]>('/accounts', role, data.accounts).catch(() => null)
        : null;
    setData((prev) => ({
      ...prev,
      accounts: accounts?.fromApi ? accounts.data : prev.accounts,
      mappings: prev.mappings.map((m) => (m.id === mappingId ? res.data : m)),
    }));
  };

  const deleteMapping = async (mappingId: string) => {
    await deleteWithFallback<{ removed?: boolean }>(
      `/mappings/${encodeURIComponent(mappingId)}`,
      role,
      () => ({ removed: true })
    );
    setData((prev) => ({ ...prev, mappings: prev.mappings.filter((m) => m.id !== mappingId) }));
  };

  // Issue #181: replaces what's held for these records with the API's answer
  const loadNotes = useCallback(
    async (entityType: string, entityIds: string[]) => {
      const ids = new Set(entityIds);
      try {
        const parts = await Promise.all(
          // The API takes up to 200 records a request
          Array.from({ length: Math.ceil(entityIds.length / 200) }, (_, i) => {
            const query = entityIds.slice(i * 200, i * 200 + 200).map((id) => `&entityId=${encodeURIComponent(id)}`).join('');
            return fetchWithFallback<TimelineNote[]>(`/notes?entityType=${encodeURIComponent(entityType)}${query}`, role, []);
          })
        );
        if (parts.some((p) => !p.fromApi)) return;
        setData((prev) => ({
          ...prev,
          notes: [
            ...parts.flatMap((p) => p.data),
            ...prev.notes.filter((n) => !(n.entityType === entityType && ids.has(n.entityId))),
          ],
        }));
      } catch {
        if (hasLoaded.current) setLoadError('refresh');
      }
    },
    [role]
  );

  const addNote = async (note: TimelineNote) => {
    const res = await postWithFallback<TimelineNote, TimelineNote>('/notes', role, note, () => note);
    setData((prev) => ({ ...prev, notes: [res.data, ...prev.notes] }));
  };

  const deleteNote = async (noteId: string) => {
    await deleteWithFallback<{ removed?: boolean }>(
      `/notes/${encodeURIComponent(noteId)}`,
      role,
      () => ({ removed: true })
    );
    setData((prev) => ({ ...prev, notes: prev.notes.filter((n) => n.id !== noteId) }));
  };

  const resetDemoData = () => {
    const fresh: DataState = {
      accounts: mockAccounts,
      contacts: mockContacts,
      accountProducts: mockAccountProducts,
      renewals: mockRenewals,
      projects: mockProjects,
      tasks: mockTasks,
      documents: mockDocuments,
      servers: mockServers,
      cases: mockCases,
      mappings: mockMappings,
      users: mockUsers,
      notes: mockNotes,
    };
    setData(fresh);
  };

  return (
    <SamSyncDataContext.Provider
      value={{
        ...data,
        loading,
        loadError,
        retryLoad: () => loadRef.current(),
        loadNotes,
        notesEpoch,
        addAccount,
        updateAccount,
        setAccountRetired,
        deleteAccount,
        upsertContact,
        removeContact,
        addAccountProduct,
        endAccountProduct,
        upsertRenewal,
        addProject,
        updateProject,
        upsertTask,
        bulkUpdateTasks,
        confirmTask,
        refreshWork,
        deleteTask,
        addDocument,
        updateDocument,
        deleteDocument,
        refreshDocuments,
        patchLocalDocument,
        documentError,
        clearDocumentError,
        loadServers,
        addServer,
        updateServer,
        deleteServer,
        loadClosedCases,
        allCasesLoaded,
        addCase,
        updateCase,
        deleteCase,
        setCaseLink,
        addMapping,
        updateMapping,
        deleteMapping,
        addNote,
        deleteNote,
        resetDemoData,
      }}
    >
      {children}
    </SamSyncDataContext.Provider>
  );
};
