import React, { createContext, useContext, useEffect, useRef, useState } from 'react';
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

interface DataState {
  accounts: Account[];
  contacts: AccountContact[];
  accountProducts: AccountProduct[];
  renewals: AccountRenewal[];
  projects: ConsultancyProject[];
  tasks: ConsultancyTask[];
  documents: SamDocument[];
  servers: MasterServer[];
  cases: SupportCase[];
  mappings: ServiceNowAccountMapping[];
  users: AppUser[];
  notes: TimelineNote[];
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

interface SamSyncDataContextValue extends DataState {
  /** True until the first load from the API has finished. Never true in Local Demo Mode. */
  loading: boolean;
  /** 'load': live data never arrived. 'refresh': it did, but the latest update failed. */
  loadError: 'load' | 'refresh' | null;
  retryLoad: () => void;
  addAccount: (account: Account) => Promise<Account>;
  updateAccount: (account: Account) => Promise<void>;
  /** Retire (customer left, data kept for reporting) or reinstate an account. Admin, Lead and CJT. */
  setAccountRetired: (accountId: string, retired: boolean, reason?: string) => Promise<Account>;
  /** Delete an account and its contacts, products and renewals. Admins only. */
  deleteAccount: (accountId: string) => Promise<void>;
  upsertContact: (contact: AccountContact) => Promise<AccountContact>;
  addAccountProduct: (product: AccountProduct) => Promise<AccountProduct>;
  upsertRenewal: (renewal: AccountRenewal) => Promise<void>;
  addProject: (project: ConsultancyProject) => Promise<ConsultancyProject>;
  updateProject: (project: ConsultancyProject) => Promise<void>;
  upsertTask: (task: ConsultancyTask) => Promise<void>;
  deleteTask: (taskId: string) => Promise<void>;
  addDocument: (doc: SamDocument) => Promise<SamDocument>;
  updateDocument: (doc: SamDocument) => Promise<SamDocument>;
  deleteDocument: (docId: string) => Promise<void>;
  refreshDocuments: () => Promise<void>;
  patchLocalDocument: (docId: string, fields: Partial<SamDocument>) => void;
  documentError: string | null;
  clearDocumentError: () => void;
  /** Servers are only shown on a document's Snow Servers tab, so they're fetched when it opens. */
  loadServers: () => Promise<void>;
  addServer: (server: MasterServer) => Promise<MasterServer>;
  updateServer: (server: MasterServer) => Promise<MasterServer>;
  /** Fetch closed cases older than the regular load: one customer's, or everyone's when no account is given. */
  loadClosedCases: (accountId?: string) => Promise<void>;
  /** True once everyone's closed cases have been fetched. */
  allCasesLoaded: boolean;
  addCase: (supportCase: SupportCase) => Promise<SupportCase>;
  updateCase: (supportCase: SupportCase) => Promise<void>;
  deleteCase: (caseId: string) => Promise<void>;
  addMapping: (mapping: ServiceNowAccountMapping) => Promise<ServiceNowAccountMapping>;
  updateMapping: (mappingId: string, accountId: string) => Promise<void>;
  deleteMapping: (mappingId: string) => Promise<void>;
  addNote: (note: TimelineNote) => Promise<void>;
  deleteNote: (noteId: string) => Promise<void>;
  resetDemoData: () => void;
}

const BACKGROUND_REFRESH_MS = 2 * 60 * 1000;

const SamSyncDataContext = createContext<SamSyncDataContextValue | undefined>(undefined);

export const SamSyncDataProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const { role, authStatus } = useRole();
  const isDemo = authStatus === 'local_demo';
  const [data, setData] = useState<DataState>(() => (isDemo ? loadInitialData() : emptyData()));
  const [loading, setLoading] = useState(!isDemo);
  const [loadError, setLoadError] = useState<'load' | 'refresh' | null>(null);
  const loadRef = useRef<() => void>(() => {});
  const hasLoaded = useRef(false);
  const hasDocuments = useRef(false);
  const [documentError, setDocumentError] = useState<string | null>(null);
  const isFirstRender = useRef(true);
  const olderCaseIds = useRef(new Set<string>());
  const [allCasesLoaded, setAllCasesLoaded] = useState(false);

  useEffect(() => {
    if (authStatus !== 'authenticated' && !(authStatus === 'local_demo' && isLocalDevHost())) {
      return;
    }

    let cancelled = false;
    // Lives as long as this sign-in: another user or role starts with nothing
    const etags: EtagCache = new Map();
    // background: a refresh while the app is open. Documents are left alone then, so it can't overwrite unsaved editor changes.
    const load = (background: boolean) =>
      void Promise.allSettled([
        fetchWithFallback<Account[]>('/accounts', role, data.accounts, etags),
        fetchWithFallback<AccountRenewal[]>('/renewals', role, data.renewals, etags),
        fetchWithFallback<AccountContact[]>('/contacts', role, data.contacts, etags),
        fetchWithFallback<AccountProduct[]>('/account-products', role, data.accountProducts, etags),
        fetchWithFallback<ConsultancyProject[]>('/consultancy', role, data.projects, etags),
        fetchWithFallback<ConsultancyTask[]>('/tasks', role, data.tasks, etags),
        // Ignored by a background refresh once they've arrived, so not downloaded then
        background && hasDocuments.current
          ? Promise.resolve({ data: data.documents, fromApi: true })
          : fetchWithFallback<SamDocument[]>('/documents', role, data.documents, etags),
        fetchWithFallback<SupportCase[]>(`/cases?closedSinceDays=${RECENT_CLOSED_DAYS}`, role, data.cases, etags),
        fetchWithFallback<ServiceNowAccountMapping[]>('/mappings', role, data.mappings, etags),
        fetchWithFallback<AppUser[]>('/users', role, data.users, etags),
        fetchWithFallback<TimelineNote[]>('/notes', role, data.notes, etags),
      ])
        .then((settled) => {
          if (cancelled) return;
          // One failed request no longer discards the others
          const ok = <T,>(r: PromiseSettledResult<{ data: T; fromApi: boolean }>, prev: T): T =>
            r.status === 'fulfilled' && r.value.fromApi ? r.value.data : prev;
          const [acc, ren, con, apr, prj, tsk, doc, cas, map, usr, nte] = settled;
          const failed = !isDemo && settled.some((r) => r.status === 'rejected' || !r.value.fromApi);
          const takeDocuments =
            (!background || !hasDocuments.current) && doc.status === 'fulfilled' && doc.value.fromApi;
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
              cas.status === 'fulfilled' && cas.value.fromApi
                ? keepOlderCases(cas.value.data, prev.cases, olderCaseIds.current)
                : prev.cases,
            mappings: ok(map, prev.mappings),
            users: ok(usr, prev.users),
            notes: ok(nte, prev.notes),
          }));
          setLoadError(failed ? (hasLoaded.current ? 'refresh' : 'load') : null);
          setLoading(false);
        });

    loadRef.current = () => {
      if (!hasLoaded.current) setLoading(true);
      load(true);
    };
    load(false);
    // Pick up changes made elsewhere (the ServiceNow sync, other users) without a hard refresh: when the tab comes back
    // into view, and every couple of minutes while it's showing.
    const refreshIfShowing = () => {
      if (document.visibilityState === 'visible') load(true);
    };
    document.addEventListener('visibilitychange', refreshIfShowing);
    const timer = window.setInterval(refreshIfShowing, BACKGROUND_REFRESH_MS);

    return () => {
      cancelled = true;
      document.removeEventListener('visibilitychange', refreshIfShowing);
      window.clearInterval(timer);
    };
  }, [role, authStatus]);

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
    return saved;
  };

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
  };

  const addProject = async (project: ConsultancyProject): Promise<ConsultancyProject> => {
    const res = await postWithFallback<ConsultancyProject, ConsultancyProject>(
      '/consultancy',
      role,
      project,
      () => project
    );
    const saved: ConsultancyProject = {
      ...project,
      ...res.data,
      ownerName: res.data.ownerName || project.ownerName,
    };
    setData((prev) => ({ ...prev, projects: [saved, ...prev.projects] }));
    return saved;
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
  };

  const deleteTask = async (taskId: string) => {
    await deleteWithFallback<{ removed?: boolean }>(
      `/tasks/${encodeURIComponent(taskId)}`,
      role,
      () => ({ removed: true })
    );
    setData((prev) => ({ ...prev, tasks: prev.tasks.filter((t) => t.id !== taskId) }));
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
    const res = await postWithFallback<SupportCase, SupportCase>(
      '/cases',
      role,
      supportCase,
      () => supportCase
    );
    const saved = { ...supportCase, ...res.data };
    setData((prev) => ({ ...prev, cases: [saved, ...prev.cases] }));
    return saved;
  };

  const updateCase = async (supportCase: SupportCase) => {
    const res = await putWithFallback<SupportCase, SupportCase>(
      `/cases/${encodeURIComponent(supportCase.id)}`,
      role,
      supportCase,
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
        addAccount,
        updateAccount,
        setAccountRetired,
        deleteAccount,
        upsertContact,
        addAccountProduct,
        upsertRenewal,
        addProject,
        updateProject,
        upsertTask,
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
        loadClosedCases,
        allCasesLoaded,
        addCase,
        updateCase,
        deleteCase,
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

export function useSamSyncData(): SamSyncDataContextValue {
  const ctx = useContext(SamSyncDataContext);
  if (!ctx) throw new Error('useSamSyncData must be used within SamSyncDataProvider');
  return ctx;
}
