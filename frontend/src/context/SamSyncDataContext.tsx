import React, { createContext, useContext, useEffect, useRef, useState } from 'react';
import { postWithFallback, putWithFallback } from '../api/client';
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
  updateDocument: (doc: SamDocument) => void;
  updateServer: (server: MasterServer) => void;
  updateCase: (supportCase: SupportCase) => void;
  updateMapping: (mappingId: string, accountId: string) => void;
  addBug: (bug: BugReport) => Promise<void>;
  addFeature: (feature: FeatureRequest) => Promise<void>;
  addNote: (note: TimelineNote) => Promise<void>;
  deleteNote: (noteId: string) => void;
  resetDemoData: () => void;
}

const SamSyncDataContext = createContext<SamSyncDataContextValue | undefined>(undefined);

export const SamSyncDataProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const { role } = useRole();
  const [data, setData] = useState<DataState>(loadInitialData);
  const isFirstRender = useRef(true);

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
    setData((prev) => {
      const exists = prev.tasks.some((t) => t.id === task.id);
      return {
        ...prev,
        tasks: exists
          ? prev.tasks.map((t) => (t.id === task.id ? task : t))
          : [task, ...prev.tasks],
      };
    });
  };

  const updateDocument = (doc: SamDocument) => {
    setData((prev) => ({
      ...prev,
      documents: prev.documents.map((d) => (d.id === doc.id ? doc : d)),
    }));
  };

  const updateServer = (server: MasterServer) => {
    setData((prev) => ({
      ...prev,
      servers: prev.servers.map((s) => (s.id === server.id ? server : s)),
    }));
  };

  const updateCase = (supportCase: SupportCase) => {
    setData((prev) => ({
      ...prev,
      cases: prev.cases.map((c) => (c.id === supportCase.id ? supportCase : c)),
    }));
  };

  const updateMapping = (mappingId: string, accountId: string) => {
    setData((prev) => {
      const acc = prev.accounts.find((a) => a.id === accountId);
      return {
        ...prev,
        mappings: prev.mappings.map((m) =>
          m.id === mappingId
            ? {
                ...m,
                mappedAccountId: acc?.id,
                mappedAccountName: acc?.name,
                status: acc ? 'Mapped' : 'Pending',
              }
            : m
        ),
      };
    });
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
        updateDocument,
        updateServer,
        updateCase,
        updateMapping,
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
