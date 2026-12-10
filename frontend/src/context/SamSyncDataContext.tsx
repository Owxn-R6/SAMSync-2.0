import React, { createContext, useContext, useEffect, useRef, useState } from 'react';
import {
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
  SupportCase,
  TimelineNote,
} from '../types';

const STORAGE_KEY = 'samsync_workspace_data_v2';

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
  upsertContact: (contact: AccountContact) => void;
  addAccountProduct: (product: AccountProduct) => void;
  upsertRenewal: (renewal: AccountRenewal) => Promise<void>;
  addProject: (project: ConsultancyProject) => Promise<ConsultancyProject>;
  updateProject: (project: ConsultancyProject) => Promise<void>;
  upsertTask: (task: ConsultancyTask) => void;
  deleteTask: (taskId: string) => Promise<void>;
  addDocument: (doc: SamDocument) => Promise<SamDocument>;
  updateDocument: (doc: SamDocument) => void;
  deleteDocument: (docId: string) => Promise<void>;
  updateServer: (server: MasterServer) => void;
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

const SamSyncDataContext = createContext<SamSyncDataContextValue | undefined>(undefined);

export const SamSyncDataProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const { role, authStatus } = useRole();
  const [data, setData] = useState<DataState>(loadInitialData);
  const isFirstRender = useRef(true);

  useEffect(() => {
    if (authStatus !== 'authenticated' && !(authStatus === 'local_demo' && isLocalDevHost())) {
      return;
    }

    let cancelled = false;
    void Promise.all([
      fetchWithFallback<Account[]>('/accounts', role, data.accounts),
      fetchWithFallback<AccountRenewal[]>('/renewals', role, data.renewals),
      fetchWithFallback<ConsultancyProject[]>('/consultancy', role, data.projects),
      fetchWithFallback<ConsultancyTask[]>('/tasks', role, data.tasks),
      fetchWithFallback<SamDocument[]>('/documents', role, data.documents),
      fetchWithFallback<MasterServer[]>('/servers', role, data.servers),
      fetchWithFallback<SupportCase[]>('/cases', role, data.cases),
      fetchWithFallback<ServiceNowAccountMapping[]>('/mappings', role, data.mappings),
      fetchWithFallback<BugReport[]>('/bugs', role, data.bugs),
      fetchWithFallback<FeatureRequest[]>('/features', role, data.features),
      fetchWithFallback<AppUser[]>('/users', role, data.users),
      fetchWithFallback<TimelineNote[]>('/notes', role, data.notes),
    ])
      .then((results) => {
        if (cancelled) return;
        const [acc, ren, prj, tsk, doc, srv, cas, map, bug, ftr, usr, nte] = results;
        setData((prev) => ({
          ...prev,
          accounts: acc.fromApi ? acc.data : prev.accounts,
          renewals: ren.fromApi ? ren.data : prev.renewals,
          projects: prj.fromApi ? prj.data : prev.projects,
          tasks: tsk.fromApi ? tsk.data : prev.tasks,
          documents: doc.fromApi ? doc.data : prev.documents,
          servers: srv.fromApi ? srv.data : prev.servers,
          cases: cas.fromApi ? cas.data : prev.cases,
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

    return () => {
      cancelled = true;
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

  const upsertContact = (contact: AccountContact) => {
    setData((prev) => {
      const exists = prev.contacts.some((c) => c.id === contact.id);
      return {
        ...prev,
        contacts: exists
          ? prev.contacts.map((c) => (c.id === contact.id ? contact : c))
          : [contact, ...prev.contacts],
      };
    });
  };

  const addAccountProduct = (product: AccountProduct) => {
    setData((prev) => ({ ...prev, accountProducts: [product, ...prev.accountProducts] }));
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
    const res = await postWithFallback<SamDocument, SamDocument>(
      '/documents',
      role,
      doc,
      () => doc
    );
    const saved = { ...doc, ...res.data };
    setData((prev) => ({ ...prev, documents: [saved, ...prev.documents] }));
    return saved;
  };

  const updateDocument = (doc: SamDocument) => {
    setData((prev) => ({
      ...prev,
      documents: prev.documents.map((d) => (d.id === doc.id ? doc : d)),
    }));
    void putWithFallback<SamDocument, SamDocument>(
      `/documents/${encodeURIComponent(doc.id)}`,
      role,
      doc,
      () => doc
    )
      .then((res) => {
        if (!res.fromApi) return;
        setData((prev) => ({
          ...prev,
          documents: prev.documents.map((d) => (d.id === doc.id ? res.data : d)),
        }));
      })
      .catch(() => {});
  };

  const deleteDocument = async (docId: string) => {
    await deleteWithFallback<{ removed?: boolean }>(
      `/documents/${encodeURIComponent(docId)}`,
      role,
      () => ({ removed: true })
    );
    setData((prev) => ({ ...prev, documents: prev.documents.filter((d) => d.id !== docId) }));
  };

  const updateServer = (server: MasterServer) => {
    setData((prev) => ({
      ...prev,
      servers: prev.servers.map((s) => (s.id === server.id ? server : s)),
    }));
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
      mappedAccountName: acc?.name,
      status: acc ? 'Mapped' : 'Pending',
    };

    setData((prev) => ({
      ...prev,
      mappings: prev.mappings.map((m) => (m.id === mappingId ? optimistic : m)),
    }));

    void putWithFallback<ServiceNowAccountMapping, ServiceNowAccountMapping>(
      `/mappings/${encodeURIComponent(mappingId)}`,
      role,
      optimistic,
      () => optimistic
    )
      .then((res) => {
        if (!res.fromApi) return;
        setData((prev) => ({
          ...prev,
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
        updateServer,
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
