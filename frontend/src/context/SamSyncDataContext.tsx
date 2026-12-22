import React, { createContext, useContext, useEffect, useRef, useState } from 'react';
import {
  ApiError,
  deleteWithFallback,
  fetchWithFallback,
  isLocalDevHost,
  postWithFallback,
  putWithFallback,
} from '../api/client';
import { useRole } from '../auth/RoleContext';
import {
  mockAccountProducts,
  mockAccounts,
  mockBugs,
  mockCases,
  mockContacts,
  mockDocuments,
  mockFeatures,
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
  BugReport,
  ConsultancyProject,
  ConsultancyTask,
  FeatureRequest,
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
  bugs: BugReport[];
  features: FeatureRequest[];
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
          bugs: parsed.bugs ?? mockBugs,
          features: parsed.features ?? mockFeatures,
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
    bugs: mockBugs,
    features: mockFeatures,
    users: mockUsers,
    notes: mockNotes,
  };
}

interface SamSyncDataContextValue extends DataState {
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
  upsertTask: (task: ConsultancyTask) => void;
  deleteTask: (taskId: string) => Promise<void>;
  addDocument: (doc: SamDocument) => Promise<SamDocument>;
  updateDocument: (doc: SamDocument) => Promise<SamDocument>;
  deleteDocument: (docId: string) => Promise<void>;
  refreshDocuments: () => Promise<void>;
  patchLocalDocument: (docId: string, fields: Partial<SamDocument>) => void;
  documentError: string | null;
  clearDocumentError: () => void;
  addServer: (server: MasterServer) => Promise<MasterServer>;
  updateServer: (server: MasterServer) => Promise<MasterServer>;
  /** Fetch closed cases older than the regular load: one customer's, or everyone's when no account is given. */
  loadClosedCases: (accountId?: string) => Promise<void>;
  /** True once everyone's closed cases have been fetched. */
  allCasesLoaded: boolean;
  addCase: (supportCase: SupportCase) => Promise<SupportCase>;
  updateCase: (supportCase: SupportCase) => void;
  deleteCase: (caseId: string) => Promise<void>;
  addMapping: (mapping: ServiceNowAccountMapping) => Promise<ServiceNowAccountMapping>;
  updateMapping: (mappingId: string, accountId: string) => void;
  deleteMapping: (mappingId: string) => Promise<void>;
  addBug: (bug: BugReport) => Promise<void>;
  addFeature: (feature: FeatureRequest) => Promise<void>;
  addNote: (note: TimelineNote) => Promise<void>;
  deleteNote: (noteId: string) => void;
  resetDemoData: () => void;
}

const BACKGROUND_REFRESH_MS = 2 * 60 * 1000;

const SamSyncDataContext = createContext<SamSyncDataContextValue | undefined>(undefined);

export const SamSyncDataProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const { role, authStatus } = useRole();
  const [data, setData] = useState<DataState>(loadInitialData);
  const [documentError, setDocumentError] = useState<string | null>(null);
  const isFirstRender = useRef(true);
  const olderCaseIds = useRef(new Set<string>());
  const [allCasesLoaded, setAllCasesLoaded] = useState(false);

  useEffect(() => {
    if (authStatus !== 'authenticated' && !(authStatus === 'local_demo' && isLocalDevHost())) {
      return;
    }

    let cancelled = false;
    // background: a refresh while the app is open. Documents are left alone then, so it can't overwrite unsaved editor changes.
    const load = (background: boolean) =>
      void Promise.all([
        fetchWithFallback<Account[]>('/accounts', role, data.accounts),
        fetchWithFallback<AccountRenewal[]>('/renewals', role, data.renewals),
        fetchWithFallback<AccountContact[]>('/contacts', role, data.contacts),
        fetchWithFallback<AccountProduct[]>('/account-products', role, data.accountProducts),
        fetchWithFallback<ConsultancyProject[]>('/consultancy', role, data.projects),
        fetchWithFallback<ConsultancyTask[]>('/tasks', role, data.tasks),
        fetchWithFallback<SamDocument[]>('/documents', role, data.documents),
        fetchWithFallback<MasterServer[]>('/servers', role, data.servers),
        fetchWithFallback<SupportCase[]>(`/cases?closedSinceDays=${RECENT_CLOSED_DAYS}`, role, data.cases),
        fetchWithFallback<ServiceNowAccountMapping[]>('/mappings', role, data.mappings),
        fetchWithFallback<BugReport[]>('/bugs', role, data.bugs),
        fetchWithFallback<FeatureRequest[]>('/features', role, data.features),
        fetchWithFallback<AppUser[]>('/users', role, data.users),
        fetchWithFallback<TimelineNote[]>('/notes', role, data.notes),
      ])
        .then((results) => {
          if (cancelled) return;
          const [acc, ren, con, apr, prj, tsk, doc, srv, cas, map, bug, ftr, usr, nte] = results;
          setData((prev) => ({
            ...prev,
            accounts: acc.fromApi ? acc.data : prev.accounts,
            renewals: ren.fromApi ? ren.data : prev.renewals,
            contacts: con.fromApi ? con.data : prev.contacts,
            accountProducts: apr.fromApi ? apr.data : prev.accountProducts,
            projects: prj.fromApi ? prj.data : prev.projects,
            tasks: tsk.fromApi ? tsk.data : prev.tasks,
            documents: doc.fromApi && !background ? doc.data.map(ensureDocumentShape) : prev.documents,
            servers: srv.fromApi ? srv.data : prev.servers,
            cases: cas.fromApi ? keepOlderCases(cas.data, prev.cases, olderCaseIds.current) : prev.cases,
            mappings: map.fromApi ? map.data : prev.mappings,
            bugs: bug.fromApi ? bug.data : prev.bugs,
            features: ftr.fromApi ? ftr.data : prev.features,
            users: usr.fromApi ? usr.data : prev.users,
            notes: nte.fromApi ? nte.data : prev.notes,
          }));
        })
        .catch(() => {
          // Keep cached/mock state in local offline dev mode
        });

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

  useEffect(() => {
    if (isFirstRender.current) {
      isFirstRender.current = false;
      return;
    }
    try {
      window.localStorage.setItem(STORAGE_KEY, JSON.stringify(data));
    } catch {
      // Ignore storage quota errors
    }
  }, [data]);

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

  const upsertTask = (task: ConsultancyTask) => {
    const exists = data.tasks.some((t) => t.id === task.id);
    setData((prev) => ({
      ...prev,
      tasks: exists
        ? prev.tasks.map((t) => (t.id === task.id ? task : t))
        : [task, ...prev.tasks],
    }));

    const req = exists
      ? putWithFallback<ConsultancyTask, ConsultancyTask>(
          `/tasks/${encodeURIComponent(task.id)}`,
          role,
          task,
          () => task
        )
      : postWithFallback<ConsultancyTask, ConsultancyTask>('/tasks', role, task, () => task);

    void req
      .then((res) => {
        if (!res.fromApi) return;
        setData((prev) => ({
          ...prev,
          tasks: exists
            ? prev.tasks.map((t) => (t.id === task.id ? res.data : t))
            : [res.data, ...prev.tasks.filter((t) => t.id !== task.id)],
        }));
      })
      .catch(() => {});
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

  const updateCase = (supportCase: SupportCase) => {
    setData((prev) => ({
      ...prev,
      cases: prev.cases.map((c) => (c.id === supportCase.id ? supportCase : c)),
    }));
    void putWithFallback<SupportCase, SupportCase>(
      `/cases/${encodeURIComponent(supportCase.id)}`,
      role,
      supportCase,
      () => supportCase
    )
      .then((res) => {
        if (!res.fromApi) return;
        setData((prev) => ({
          ...prev,
          cases: prev.cases.map((c) => (c.id === supportCase.id ? res.data : c)),
        }));
      })
      .catch(() => {});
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

  const updateMapping = (mappingId: string, accountId: string) => {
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

    setData((prev) => ({
      ...prev,
      mappings: prev.mappings.map((m) => (m.id === mappingId ? optimistic : m)),
    }));

    void putWithFallback<ServiceNowAccountMapping, ServiceNowAccountMapping>(
      `/mappings/${encodeURIComponent(mappingId)}`,
      role,
      { ...optimistic, createAccount },
      () => optimistic
    )
      .then(async (res) => {
        if (!res.fromApi) return;
        // A customer created from the mapping has to appear in the accounts list too.
        const accounts = createAccount ? await fetchWithFallback<Account[]>('/accounts', role, data.accounts) : null;
        setData((prev) => ({
          ...prev,
          accounts: accounts?.fromApi ? accounts.data : prev.accounts,
          mappings: prev.mappings.map((m) => (m.id === mappingId ? res.data : m)),
        }));
      })
      .catch(() => {});
  };

  const deleteMapping = async (mappingId: string) => {
    await deleteWithFallback<{ removed?: boolean }>(
      `/mappings/${encodeURIComponent(mappingId)}`,
      role,
      () => ({ removed: true })
    );
    setData((prev) => ({ ...prev, mappings: prev.mappings.filter((m) => m.id !== mappingId) }));
  };

  const addBug = async (bug: BugReport) => {
    const res = await postWithFallback<BugReport, BugReport>('/bugs', role, bug, () => bug);
    setData((prev) => ({ ...prev, bugs: [res.data, ...prev.bugs] }));
  };

  const addFeature = async (feature: FeatureRequest) => {
    const res = await postWithFallback<FeatureRequest, FeatureRequest>(
      '/features',
      role,
      feature,
      () => feature
    );
    setData((prev) => ({ ...prev, features: [res.data, ...prev.features] }));
  };

  const addNote = async (note: TimelineNote) => {
    const res = await postWithFallback<TimelineNote, TimelineNote>('/notes', role, note, () => note);
    setData((prev) => ({ ...prev, notes: [res.data, ...prev.notes] }));
  };

  const deleteNote = (noteId: string) => {
    setData((prev) => ({ ...prev, notes: prev.notes.filter((n) => n.id !== noteId) }));
    void deleteWithFallback<{ removed?: boolean }>(
      `/notes/${encodeURIComponent(noteId)}`,
      role,
      () => ({ removed: true })
    ).catch(() => {});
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
      bugs: mockBugs,
      features: mockFeatures,
      users: mockUsers,
      notes: mockNotes,
    };
    setData(fresh);
  };

  return (
    <SamSyncDataContext.Provider
      value={{
        ...data,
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
        addBug,
        addFeature,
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
