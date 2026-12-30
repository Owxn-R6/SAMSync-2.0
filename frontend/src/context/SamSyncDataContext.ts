import { createContext, useContext, useEffect } from 'react';
import type { Account, AccountContact, AccountProduct, AccountRenewal, AppUser, ConsultancyProject, ConsultancyTask, MasterServer, SamDocument, ServiceNowAccountMapping, SupportCase, TimelineNote } from '../types';

export interface DataState {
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

export interface SamSyncDataContextValue extends DataState {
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
  removeContact: (contactId: string, reason: string) => Promise<void>;
  addAccountProduct: (product: AccountProduct) => Promise<AccountProduct>;
  endAccountProduct: (id: string) => Promise<void>;
  upsertRenewal: (renewal: AccountRenewal) => Promise<void>;
  addProject: (project: ConsultancyProject) => Promise<ConsultancyProject>;
  updateProject: (project: ConsultancyProject) => Promise<void>;
  upsertTask: (task: ConsultancyTask) => Promise<void>;
  /** Issue #664: the same change on many tasks, all or nothing. */
  bulkUpdateTasks: (ids: string[], changes: Partial<Pick<ConsultancyTask, 'status' | 'assignedUserId' | 'bookedDate'>>) => Promise<void>;
  /** Says a task flagged as out of date still applies. */
  confirmTask: (taskId: string) => Promise<void>;
  /** Fetches projects and tasks again, after something (the SOW) made the server create or change them. */
  refreshWork: () => void;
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
  deleteServer: (serverId: string) => Promise<void>;
  /** Fetch closed cases older than the regular load: one customer's, or everyone's when no account is given. */
  loadClosedCases: (accountId?: string) => Promise<void>;
  /** True once everyone's closed cases have been fetched. */
  allCasesLoaded: boolean;
  addCase: (supportCase: SupportCase) => Promise<SupportCase>;
  updateCase: (supportCase: SupportCase) => Promise<void>;
  deleteCase: (caseId: string) => Promise<void>;
  /** Issue #484: link a vendor case and a customer case by hand, or unlink them. Stays in Sync: nothing is sent. */
  setCaseLink: (caseId: string, otherId: string, linked: boolean) => Promise<void>;
  addMapping: (mapping: ServiceNowAccountMapping) => Promise<ServiceNowAccountMapping>;
  updateMapping: (mappingId: string, accountId: string) => Promise<void>;
  deleteMapping: (mappingId: string) => Promise<void>;
  /** Fetch the notes of these records (all of one entity type). Pages call useRecordNotes rather than this. */
  loadNotes: (entityType: string, entityIds: string[]) => Promise<void>;
  /** Goes up when notes may have changed elsewhere, so pages reload the notes they show. */
  notesEpoch: number;
  addNote: (note: TimelineNote) => Promise<void>;
  deleteNote: (noteId: string) => Promise<void>;
  resetDemoData: () => void;
}

export const SamSyncDataContext = createContext<SamSyncDataContextValue | undefined>(undefined);

export function useSamSyncData(): SamSyncDataContextValue {
  const ctx = useContext(SamSyncDataContext);
  if (!ctx) throw new Error('useSamSyncData must be used within SamSyncDataProvider');
  return ctx;
}

/**
 * Issue #181: notes are no longer loaded all at once. A page showing notes calls this with its records; they arrive in
 * `notes` and are fetched again whenever notes change elsewhere.
 */
export function useRecordNotes(entityType: string, entityIds: (string | undefined)[]): void {
  const { loadNotes, notesEpoch } = useSamSyncData();
  const key = entityIds.filter(Boolean).join('\n');
  useEffect(() => {
    if (key) void loadNotes(entityType, key.split('\n'));
  }, [loadNotes, entityType, key, notesEpoch]);
}
