import React, { useEffect, useMemo, useState } from 'react';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import {
  Archive,
  ArchiveRestore,
  ArrowLeft,
  CalendarClock,
  ExternalLink,
  Flame,
  Pencil,
  Plus,
  RotateCcw,
  Save,
  Trash2,
  UserPlus,
  X,
} from 'lucide-react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { DeleteAccountDialog, HotChangeDialog, RetireAccountDialog } from '../components/AccountLifecycleDialogs';
import { HotHistoryTable } from '../components/HotHistoryTable';
import { AccountTimeline } from '../components/AccountTimeline';
import { useRecordDraft } from '../components/useRecordDraft';
import { daysBetween, MAX_HOT_TEXT_LENGTH } from '../data/hotCustomers';
import { CommentThread } from '../components/CommentThread';
import { ActivitiesCard } from '../components/ActivitiesCard';
import { PeopleListsDialog } from '../components/PeopleListsDialog';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import {
  BILLING_SCHEDULES,
  CatalogProduct,
  HOT_LEVELS,
  groupCatalogBySet,
  MANAGED_SERVICE_TYPES,
  PLATFORMS,
  hotLevelBadgeClass,
  locationAfterPlatformChange,
  locationsFor,
  selectOptions,
} from '../data/accountFieldOptions';
import { orbitAccountUrl, useOrbitSite } from '../components/orbitLink';
import { OrbitIndicatorsCard } from '../components/OrbitIndicatorsCard';
import { useOrbitIndicators } from '../components/orbitIndicators';
import { AccountHealthBadge } from '../components/AccountHealthBadge';
import { useAccountHealth } from '../components/accountHealth';
import { SnowAtlasCard } from '../components/SnowAtlasCard';
import { useSnowAtlas } from '../components/snowAtlas';
import { casesForAccount } from '../data/accountCases';
import { VendorRef } from '../components/VendorRef';
import { accountCaseColumns, caseLastUpdated, caseNextAction, casePriorityTone } from '../data/caseColumns';
import { ClosedCasesRow } from '../components/ClosedCasesRow';
import { SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { formatTableDate } from '../utils/tableControls';
import { retiredSummary } from '../data/accountStatus';
import {
  Account,
  AccountContact,
  AccountProduct,
  AccountRenewal,
  ConsultancyProject,
  HotCustomerPeriod,
  RENEWAL_OUTCOMES,
  RenewalOutcome,
  SamDocument,
} from '../types';
import { TableColumn } from '../utils/tableControls';
import { localDate } from '../utils/localDate';

type AccountTab =
  | 'summary'
  | 'renewals'
  | 'products'
  | 'consultancy'
  | 'intelligence'
  | 'snowatlas'
  | 'documents'
  | 'cases'
  | 'hot'
  | 'timeline';

const accountContactColumns: TableColumn<AccountContact>[] = [
  { key: 'name', label: 'Name', value: (c) => `${c.fullName} ${c.email ?? ''}` },
  { key: 'role', label: 'Role', value: (c) => c.accountPermission },
  { key: 'flag', label: 'Flag', value: (c) => (c.flagOnHealthcheck ? '90d+' : 'Active') },
];

const OUTCOME_BADGE: Record<RenewalOutcome, string> = {
  Open: 'badge-blue',
  Renewed: 'badge-green',
  'At risk': 'badge-amber',
  Lost: 'badge-red',
  Deferred: 'badge-gray',
};

const linkedRenewal = (renewals: AccountRenewal[], p: AccountProduct) =>
  renewals.find((r) => r.id === p.renewalId || r.applicableProductIds.includes(p.id));

const accountProductColumns = (renewals: AccountRenewal[]): TableColumn<AccountProduct>[] => [
  { key: 'product', label: 'Product', value: (p) => p.productName },
  { key: 'set', label: 'Product Set', value: (p) => p.productSet },
  { key: 'oref', label: 'Order Reference', value: (p) => p.orderReference },
  {
    key: 'renewal',
    label: 'Covered By Renewal',
    value: (p) => {
      const r = linkedRenewal(renewals, p);
      return r ? `${r.startDate} ${r.endDate} ${r.expired ? 'Expired' : 'Active'}` : 'Unlinked';
    },
  },
  {
    key: 'licenses',
    label: 'Allocated Licenses',
    type: 'number',
    value: (p) => {
      const r = linkedRenewal(renewals, p);
      return r ? r.productAllocations.find((a) => a.productId === p.id)?.licenseCount ?? r.licenseCount : null;
    },
  },
  {
    key: 'tests',
    label: 'Portal / Agg Test',
    value: (p) => `Portal: ${p.passedPortalTest ? 'Yes' : 'No'} Agg: ${p.passedAggregationTest ? 'Yes' : 'No'}`,
  },
];

const accountProjectColumns: TableColumn<ConsultancyProject>[] = [
  { key: 'name', label: 'Project Name', value: (p) => p.projectName },
  { key: 'type', label: 'Type', value: (p) => p.workType },
  { key: 'consultant', label: 'Consultant', value: (p) => p.consultant },
  { key: 'status', label: 'Status', value: (p) => p.status },
  { key: 'booked', label: 'Booked', value: (p) => p.bookedDate, type: 'date' },
  { key: 'chargeable', label: 'Chargeable', value: (p) => (p.chargeable ? 'Yes' : 'No') },
];

const accountDocColumns: TableColumn<SamDocument>[] = [
  { key: 'name', label: 'Document Name', value: (d) => d.documentName },
  { key: 'format', label: 'Format', value: (d) => d.format },
  { key: 'project', label: 'Project', value: (d) => d.projectName },
  { key: 'consultant', label: 'Consultant', value: (d) => d.consultant },
  { key: 'status', label: 'Status', value: (d) => d.status },
  { key: 'date', label: 'Date', value: (d) => d.documentDate, type: 'date' },
];

export const AccountDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const { can, role } = useRole();
  const { showToast } = useToast();
  const {
    accounts,
    contacts,
    accountProducts,
    renewals,
    projects,
    documents,
    cases,
    loadClosedCases,
    notes,
    users,
    updateAccount,
    setAccountRetired,
    deleteAccount,
    upsertContact,
    addAccountProduct,
    upsertRenewal,
    addNote,
    deleteNote,
  } = useSamSyncData();

  const sourceAccount = accounts.find((a) => a.id === id);
  // The same customer in ORBIT. No button for the demo's made-up accounts, or when ORBIT's address isn't known
  const inOrbit = orbitAccountUrl(useOrbitSite(), id);
  // ORBIT's technical health and engagement for this customer, exactly as ORBIT saved them
  const orbitIndicators = useOrbitIndicators(sourceAccount ? id : undefined, role);
  const snowAtlas = useSnowAtlas(sourceAccount ? id : undefined, role);
  const { draft, setDraft, dirty, setDirty, markSaved, changedElsewhere } = useRecordDraft(sourceAccount);
  useUnsavedWarning(dirty);
  const [savedNotice, setSavedNotice] = useState(false);
  // ?tab=renewals is how the data quality page links straight to a renewal
  const [searchParams] = useSearchParams();
  const [tab, setTab] = useState<AccountTab>(searchParams.get('tab') === 'renewals' ? 'renewals' : 'summary');
  // Retire (Admin, Lead, CJT) and delete (Admin) ask first in a dialog.
  const [lifecycleDialog, setLifecycleDialog] = useState<'retire' | 'delete' | null>(null);

  const [editingRenewal, setEditingRenewal] = useState<AccountRenewal | null>(null);
  const [editingContact, setEditingContact] = useState<AccountContact | null>(null);
  const [addingProduct, setAddingProduct] = useState<AccountProduct | null>(null);
  const [productCatalog, setProductCatalog] = useState<CatalogProduct[]>([]);
  const [catalogError, setCatalogError] = useState('');
  const [analystNames, setAnalystNames] = useState<string[]>([]);
  const [itxmNames, setItxmNames] = useState<string[]>([]);
  const [managingLists, setManagingLists] = useState(false);
  const [peopleListsVersion, setPeopleListsVersion] = useState(0);


  const canWrite = can('accounts:write');
  const canRetire = can('accounts:retire');
  const canDelete = can('accounts:delete');

  // Declared before the not-found return below so the hooks run in the same order on every render.
  const handleSave = async () => {
    if (!canWrite || !draft) return;
    try {
      await updateAccount(draft);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to save account.', 'error');
      return;
    }
    markSaved(draft);
    setSavedNotice(true);
    showToast(`Saved account "${draft.name}"`);
  };

  // This customer's HOT spells, reloaded when they go on or off HOT or their HOT details change
  const [hotHistory, setHotHistory] = useState<HotCustomerPeriod[]>([]);
  const [hotDialog, setHotDialog] = useState<'on' | 'off' | null>(null);
  const hotKey = `${sourceAccount?.isHotCustomer}:${sourceAccount?.hotSince ?? ''}:${sourceAccount?.hotReason ?? ''}`;
  // Re-read after a save that changes HOT, the biggest signal; other changes show on the next visit
  const health = useAccountHealth(role, id ?? '', hotKey);
  useEffect(() => {
    if (!id) return;
    let cancelled = false;
    void fetchWithFallback<HotCustomerPeriod[]>('/accounts/hot-history', role, [])
      .then((res) => !cancelled && setHotHistory(res.data.filter((h) => h.accountId === id)))
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [id, role, hotKey]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's' && dirty && canWrite) {
        e.preventDefault();
        void handleSave();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  });

  // SAM Support, Analyst Aligned and L3 Escalation pick from the Intelligence Analyst list; ITXM
  // Specialist from the ITXM Specialist list. Admins and Leads edit the lists (PeopleListsDialog).
  useEffect(() => {
    let cancelled = false;
    Promise.all([
      fetchWithFallback<{ id: string; name: string }[]>('/account-field-lists/intelligence-analysts', role, []),
      fetchWithFallback<{ id: string; name: string }[]>('/account-field-lists/itxm-specialists', role, []),
    ])
      .then(([analysts, itxm]) => {
        if (cancelled) return;
        setAnalystNames(analysts.data.map((i) => i.name));
        setItxmNames(itxm.data.map((i) => i.name));
      })
      .catch(() => {
        // Leave the dropdowns with just the saved values; saving still works for unchanged fields.
      });
    return () => {
      cancelled = true;
    };
  }, [role, peopleListsVersion]);

  // The Product Name dropdown's choices come from the API, loaded the first time the drawer opens.
  const needCatalog = addingProduct !== null && productCatalog.length === 0;
  useEffect(() => {
    if (!needCatalog) return;
    let cancelled = false;
    fetchWithFallback<CatalogProduct[]>('/account-products/catalog', role, [])
      .then((res) => {
        if (cancelled) return;
        setProductCatalog(res.data);
        setCatalogError(res.data.length === 0 ? 'The product list could not be loaded.' : '');
      })
      .catch(() => {
        if (!cancelled) setCatalogError('The product list could not be loaded.');
      });
    return () => {
      cancelled = true;
    };
  }, [needCatalog, role]);

  // Hooks stay above the early return below.
  const myCases = useMemo(() => casesForAccount(cases, id ?? ''), [cases, id]);
  const [showClosedCases, setShowClosedCases] = useState(false);
  const shownCases = useMemo(() => (showClosedCases ? myCases : myCases.filter((c) => c.isActive)), [myCases, showClosedCases]);
  const caseTable = useTableControls(shownCases, accountCaseColumns);
  // This tab counts and lists all of the customer's cases, including closed ones the regular load leaves out.
  useEffect(() => {
    if (tab === 'cases' && id) void loadClosedCases(id).catch(() => {});
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per visit to the tab, not on every context change
  }, [tab, id]);
  const tabContacts = useMemo(() => contacts.filter((c) => c.accountId === id), [contacts, id]);
  const tabProducts = useMemo(() => accountProducts.filter((p) => p.accountId === id), [accountProducts, id]);
  const tabRenewals = useMemo(() => renewals.filter((r) => r.accountId === id), [renewals, id]);
  const tabProjects = useMemo(() => projects.filter((p) => p.accountId === id), [projects, id]);
  const tabDocs = useMemo(() => documents.filter((d) => d.accountId === id), [documents, id]);
  const productColumns = useMemo(() => accountProductColumns(tabRenewals), [tabRenewals]);
  const contactTable = useTableControls(tabContacts, accountContactColumns);
  const productTable = useTableControls(tabProducts, productColumns);
  const projectTable = useTableControls(tabProjects, accountProjectColumns);
  const docTable = useTableControls(tabDocs, accountDocColumns);

  if (!sourceAccount || !draft) {
    return (
      <div className="card">
        <div className="card-body">
          <h3>Account not found</h3>
          <Link className="btn" to="/accounts">
            <ArrowLeft size={14} /> Back to Accounts
          </Link>
        </div>
      </div>
    );
  }

  const accountContacts = contacts.filter((c) => c.accountId === sourceAccount.id);
  // Main and Backup come from the API (ContactRoles.cs, the same rule ORBIT uses). Sample data without them falls back to the lead
  const mainContact =
    accountContacts.find((c) => c.contactRole === 'Main') ??
    (accountContacts.some((c) => c.contactRole) ? undefined : accountContacts.find((c) => c.id === draft.primaryContactId) ?? accountContacts.find((c) => c.isLeadContact));
  const backupContact = accountContacts.find((c) => c.contactRole === 'Backup');
  const myProducts = accountProducts.filter((p) => p.accountId === sourceAccount.id);
  const myRenewals = renewals.filter((r) => r.accountId === sourceAccount.id);
  const myProjects = projects.filter((p) => p.accountId === sourceAccount.id);
  const myDocs = documents.filter((d) => d.accountId === sourceAccount.id);
  const myNotes = notes.filter((n) => n.entityType === 'Account' && n.entityId === sourceAccount.id);

  const patch = (fields: Partial<Account>) => {
    setDraft((prev) => (prev ? { ...prev, ...fields } : prev));
    setDirty(true);
    setSavedNotice(false);
  };

  const handleDiscard = () => {
    setDraft({ ...sourceAccount });
    setDirty(false);
    setSavedNotice(false);
    showToast('Discarded unsaved account changes', 'info');
  };

  const startNewRenewal = () => {
    const today = localDate();
    setEditingRenewal({
      id: `ren-${Date.now()}`,
      accountId: sourceAccount.id,
      accountName: sourceAccount.name,
      billingSchedule: (BILLING_SCHEDULES as readonly string[]).includes(draft.billingSchedule)
        ? draft.billingSchedule
        : BILLING_SCHEDULES[0],
      dealLength: '1 Year',
      startDate: today,
      endDate: today,
      licenseCount: draft.deviceCount,
      expired: false,
      noticeServed: false,
      note: '',
      applicableProductIds: [],
      productAllocations: [],
      ownerUserId: '',
      nextAction: '',
      nextActionDue: '',
      outcome: 'Open',
    });
  };

  const toggleProductAllocation = (productId: string) => {
    if (!editingRenewal) return;
    const isIncluded = editingRenewal.applicableProductIds.includes(productId);
    const nextIds = isIncluded
      ? editingRenewal.applicableProductIds.filter((pid) => pid !== productId)
      : [...editingRenewal.applicableProductIds, productId];
    const nextAllocations = isIncluded
      ? editingRenewal.productAllocations.filter((a) => a.productId !== productId)
      : [
          ...editingRenewal.productAllocations,
          { productId, licenseCount: editingRenewal.licenseCount || 0 },
        ];
    setEditingRenewal({
      ...editingRenewal,
      applicableProductIds: nextIds,
      productAllocations: nextAllocations,
    });
  };

  const updateProductAllocationCount = (productId: string, count: number) => {
    if (!editingRenewal) return;
    setEditingRenewal({
      ...editingRenewal,
      productAllocations: editingRenewal.productAllocations.map((a) =>
        a.productId === productId ? { ...a, licenseCount: count } : a
      ),
    });
  };

  const handleSaveRenewal = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingRenewal) return;
    try {
      await upsertRenewal(editingRenewal);
      setEditingRenewal(null);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to save renewal.', 'error');
    }
  };

  const startNewContact = () => {
    const today = localDate();
    setEditingContact({
      id: `cnt-${Date.now()}`,
      accountId: sourceAccount.id,
      fullName: '',
      email: '',
      applicationUsername: '',
      applicationRole: 'User',
      accountPermission: 'User',
      inviteDate: today,
      lastActivityDate: today,
      flagOnHealthcheck: false,
      isLeadContact: false,
    });
  };

  const handleSaveContact = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingContact || !editingContact.fullName.trim()) return;
    try {
      const saved = await upsertContact(editingContact);
      if (saved.isLeadContact) {
        patch({ primaryContactId: saved.id });
      }
      showToast(`Saved contact "${saved.fullName}"`);
      setEditingContact(null);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to save contact.', 'error');
    }
  };

  const startNewProduct = () => {
    setAddingProduct({
      id: `ap-${Date.now()}`,
      accountId: sourceAccount.id,
      accountName: sourceAccount.name,
      productName: '',
      productSet: '',
      productVendor: '',
      orderReference: '',
      schedule: draft.billingSchedule || 'Annual',
      passedAggregationTest: true,
      passedPortalTest: true,
      testingNote: '',
    });
  };

  const handleSaveProduct = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!addingProduct || !addingProduct.productName.trim()) return;
    try {
      const saved = await addAccountProduct(addingProduct);
      showToast(`Added product "${saved.productName}"`);
      setAddingProduct(null);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to add product.', 'error');
    }
  };

  const handleRetire = async (reason: string) => {
    await setAccountRetired(sourceAccount.id, true, reason);
    setLifecycleDialog(null);
    showToast(`Retired account "${sourceAccount.name}". Its data is kept for reporting.`);
  };

  const handleReinstate = async () => {
    try {
      await setAccountRetired(sourceAccount.id, false);
      showToast(`Reinstated account "${sourceAccount.name}"`);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Unable to reinstate the account.', 'error');
    }
  };

  const handleDelete = async () => {
    await deleteAccount(sourceAccount.id);
    setLifecycleDialog(null);
    showToast(`Deleted account "${sourceAccount.name}"`);
    navigate('/accounts');
  };

  return (
    <div>
      {/* Sticky Power-Apps-Style Command Bar */}
      <div className="record-command-bar">
        <div className="breadcrumb-row">
          <Link className="breadcrumb-link" to="/accounts">
            <ArrowLeft size={15} /> Accounts
          </Link>
          <span style={{ color: 'var(--muted)' }}>/</span>
          <strong style={{ fontSize: 15 }}>{draft.name}</strong>
          <span className="badge badge-blue">{draft.customerType}</span>
          {draft.isHotCustomer && (
            <span
              className={`badge ${hotLevelBadgeClass(draft.hotEscalationLevel)}`}
              title={draft.hotEscalationLevel ? `HOT escalation level: ${draft.hotEscalationLevel}` : undefined}
            >
              <Flame size={12} /> HOT
            </span>
          )}
          {id && <AccountHealthBadge health={health[id]} />}
          {sourceAccount.isRetired && (
            <span className="badge badge-gray" title={retiredSummary(sourceAccount)}>
              <Archive size={12} /> Retired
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

        <div style={{ display: 'flex', gap: 8 }}>
          {inOrbit && (
            <a className="btn" href={inOrbit} target="_blank" rel="noopener noreferrer" title="Opens this customer in ORBIT, in a new tab">
              <ExternalLink size={14} /> Open in ORBIT
            </a>
          )}
          {canRetire &&
            (sourceAccount.isRetired ? (
              <button
                className="btn"
                disabled={dirty}
                onClick={handleReinstate}
                title={dirty ? 'Save or discard your changes first' : 'Bring this customer back into service'}
              >
                <ArchiveRestore size={14} /> Reinstate
              </button>
            ) : (
              <button
                className="btn"
                disabled={dirty}
                onClick={() => setLifecycleDialog('retire')}
                title={
                  dirty
                    ? 'Save or discard your changes first'
                    : "The customer has left the service. Keeps the account's data for reporting."
                }
              >
                <Archive size={14} /> Retire
              </button>
            ))}
          {canDelete && (
            <button
              className="btn btn-danger"
              onClick={() => setLifecycleDialog('delete')}
              title="Delete this account. Admins only."
            >
              <Trash2 size={14} /> Delete
            </button>
          )}
          <button className="btn" disabled={!dirty} onClick={handleDiscard}>
            <RotateCcw size={14} /> Discard
          </button>
          <button
            className="btn btn-primary"
            disabled={!canWrite || !dirty}
            onClick={handleSave}
          >
            <Save size={14} /> Save
          </button>
        </div>
      </div>

      {sourceAccount.isRetired && (
        <div className="alert-info" role="status" style={{ marginBottom: 12 }}>
          <strong>{retiredSummary(sourceAccount)}.</strong> This customer has left the service. The account's data is
          kept for reporting.
          {sourceAccount.retiredReason && <> Reason: {sourceAccount.retiredReason}</>}
        </div>
      )}

      {lifecycleDialog === 'retire' && (
        <RetireAccountDialog
          accountName={sourceAccount.name}
          onConfirm={handleRetire}
          onClose={() => setLifecycleDialog(null)}
        />
      )}
      {lifecycleDialog === 'delete' && (
        <DeleteAccountDialog
          accountName={sourceAccount.name}
          onConfirm={handleDelete}
          onClose={() => setLifecycleDialog(null)}
        />
      )}

      {/* ORBIT's technical health and engagement, on every tab */}
      <OrbitIndicatorsCard data={orbitIndicators} orbitUrl={inOrbit} />

      {/* Record Tabs */}
      <div className="tabs">
        <button
          className={`tab-btn ${tab === 'summary' ? 'active' : ''}`}
          onClick={() => setTab('summary')}
        >
          Summary
        </button>
        <button
          className={`tab-btn ${tab === 'renewals' ? 'active' : ''}`}
          onClick={() => setTab('renewals')}
        >
          Renewals ({myRenewals.length})
        </button>
        <button
          className={`tab-btn ${tab === 'products' ? 'active' : ''}`}
          onClick={() => setTab('products')}
        >
          Products ({myProducts.length})
        </button>
        <button
          className={`tab-btn ${tab === 'consultancy' ? 'active' : ''}`}
          onClick={() => setTab('consultancy')}
        >
          Consultancy ({myProjects.length})
        </button>
        <button
          className={`tab-btn ${tab === 'intelligence' ? 'active' : ''}`}
          onClick={() => setTab('intelligence')}
        >
          Intelligence
        </button>
        <button
          className={`tab-btn ${tab === 'snowatlas' ? 'active' : ''}`}
          onClick={() => setTab('snowatlas')}
        >
          Snow Atlas
        </button>
        <button
          className={`tab-btn ${tab === 'documents' ? 'active' : ''}`}
          onClick={() => setTab('documents')}
        >
          Documents ({myDocs.length})
        </button>
        <button
          className={`tab-btn ${tab === 'cases' ? 'active' : ''}`}
          onClick={() => setTab('cases')}
        >
          Cases ({myCases.length})
        </button>
        {(draft.isHotCustomer || hotHistory.length > 0) && (
          <button
            className={`tab-btn ${tab === 'hot' ? 'active' : ''}`}
            onClick={() => setTab('hot')}
          >
            HOT
          </button>
        )}
        <button
          className={`tab-btn ${tab === 'timeline' ? 'active' : ''}`}
          onClick={() => setTab('timeline')}
        >
          Timeline
        </button>
      </div>

      {tab === 'timeline' && (
        <AccountTimeline key={sourceAccount.id} accountId={sourceAccount.id} hotHistory={hotHistory} onOpenTab={setTab} />
      )}

      {/* TAB 1: 3-Column Account Summary matching SAMSync_1.0.mp4 */}
      {tab === 'summary' && (
        <div className="summary-3col">
          {/* Column 1: Account Information */}
          <div className="card">
            <div className="card-header">
              <h3>Account Information</h3>
            </div>
            <div className="card-body">
              <div className="form-grid">
                <div className="form-group full">
                  <label>Account Name *</label>
                  <input
                    className="input"
                    disabled={!canWrite}
                    value={draft.name}
                    onChange={(e) => patch({ name: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label>Customer Type</label>
                  <select
                    className="select"
                    disabled={!canWrite}
                    value={draft.customerType}
                    onChange={(e) =>
                      patch({ customerType: e.target.value as Account['customerType'] })
                    }
                  >
                    <option value="Platform">Platform</option>
                    <option value="Intelligence">Intelligence</option>
                    <option value="Consultancy only">Consultancy only</option>
                  </select>
                </div>
                <div className="form-group">
                  <label htmlFor="acc-platform">Platform</label>
                  <select
                    id="acc-platform"
                    className="select"
                    disabled={!canWrite}
                    value={draft.platform}
                    onChange={(e) =>
                      patch({
                        platform: e.target.value,
                        platformLocation: locationAfterPlatformChange(e.target.value, draft.platformLocation),
                      })
                    }
                  >
                    <option value="">Select a platform</option>
                    {selectOptions(PLATFORMS, draft.platform).map((o) => (
                      <option key={o.value} value={o.value}>
                        {o.label}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="form-group">
                  <label htmlFor="acc-platform-location">Platform Location</label>
                  <select
                    id="acc-platform-location"
                    className="select"
                    disabled={!canWrite || locationsFor(draft.platform).length === 0}
                    value={draft.platformLocation}
                    onChange={(e) => patch({ platformLocation: e.target.value })}
                  >
                    <option value="">
                      {locationsFor(draft.platform).length === 0 ? 'Not applicable' : 'Select a location'}
                    </option>
                    {selectOptions(locationsFor(draft.platform), draft.platformLocation).map((o) => (
                      <option key={o.value} value={o.value}>
                        {o.label}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="form-group">
                  <label>Account Manager</label>
                  <input
                    className="input"
                    disabled={!canWrite}
                    value={draft.accountManager}
                    onChange={(e) => patch({ accountManager: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label htmlFor="acc-itxm">ITXM Specialist</label>
                  <select
                    id="acc-itxm"
                    className="select"
                    disabled={!canWrite}
                    value={draft.itxmSpecialist}
                    onChange={(e) => patch({ itxmSpecialist: e.target.value })}
                  >
                    <option value="">Not assigned</option>
                    {selectOptions(itxmNames, draft.itxmSpecialist, 'not on the list').map((o) => (
                      <option key={o.value} value={o.value}>
                        {o.label}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="form-group">
                  <label>Renewal Date</label>
                  <input
                    className="input"
                    type="date"
                    disabled={!canWrite}
                    value={draft.renewalDate ?? ''}
                    onChange={(e) => patch({ renewalDate: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label>Device Count</label>
                  <input
                    className="input"
                    type="number"
                    disabled={!canWrite}
                    value={draft.deviceCount}
                    onChange={(e) => patch({ deviceCount: Number(e.target.value) })}
                  />
                </div>
                <div className="form-group">
                  <label>ServiceNow ID</label>
                  <input
                    className="input"
                    disabled={!canWrite}
                    value={draft.serviceNowId ?? ''}
                    onChange={(e) => patch({ serviceNowId: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                    <input
                      type="checkbox"
                      disabled={!canWrite}
                      checked={draft.isManagedService}
                      onChange={(e) => patch({ isManagedService: e.target.checked })}
                    />
                    Is Managed Service
                  </label>
                </div>
                <div className="form-group">
                  <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                    <input
                      type="checkbox"
                      disabled={!canWrite}
                      checked={draft.isHotCustomer}
                      onChange={(e) => {
                        // Going HOT asks why; coming off HOT asks how it was resolved. Undo a change not yet saved without asking.
                        if (e.target.checked === sourceAccount.isHotCustomer) patch({ isHotCustomer: e.target.checked, hotReason: sourceAccount.hotReason, hotResolution: undefined });
                        else setHotDialog(e.target.checked ? 'on' : 'off');
                      }}
                    />
                    Is HOT Customer
                  </label>
                </div>
              </div>
            </div>
          </div>

          {/* Column 2: Activities, then Timeline & Attachments */}
          <div>
          <ActivitiesCard key={sourceAccount.id} accountId={sourceAccount.id} canWrite={canWrite} />
          <div className="card">
            <div className="card-header">
              <h3>Timeline ({myNotes.length})</h3>
            </div>
            <div className="card-body">
              <CommentThread
                entityType="Account"
                entityId={sourceAccount.id}
                notes={myNotes}
                onAddNote={addNote}
                onDeleteNote={deleteNote}
                canWrite={canWrite}
              />
            </div>
          </div>
          </div>

          {/* Column 3: Primary Contact + Contacts Subgrid */}
          <div>
            <div className="card">
              <div className="card-header">
                <h3>Main and backup contacts</h3>
              </div>
              <div className="card-body">
                {mainContact ? (
                  <div style={{ display: 'grid', gap: 12 }}>
                    {[
                      { c: mainContact, label: 'Main', badge: 'badge-blue' },
                      ...(backupContact ? [{ c: backupContact, label: 'Backup', badge: 'badge-gray' }] : []),
                    ].map(({ c, label, badge }) => (
                      <div key={c.id} style={{ display: 'flex', alignItems: 'flex-start', gap: 10 }}>
                        <span className={`badge ${badge}`} style={{ minWidth: 58, textAlign: 'center' }}>
                          {label}
                        </span>
                        <div style={{ minWidth: 0 }}>
                          <div style={{ fontWeight: 700, fontSize: 15 }}>{c.fullName}</div>
                          <div style={{ fontSize: 12.5, color: 'var(--muted)' }}>
                            {[c.applicationRole, c.email].filter(Boolean).join(' · ')}
                          </div>
                        </div>
                      </div>
                    ))}
                    <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>
                      Main is ServiceNow&apos;s primary contact, or the lead contact if ServiceNow has none. Backup is the
                      contact updated most recently after them.
                    </div>
                  </div>
                ) : (
                  <span style={{ color: 'var(--muted)' }}>No main contact yet. Tick a lead contact, or bring contacts in from ServiceNow.</span>
                )}
              </div>
            </div>

            <div className="card">
              <div className="card-header">
                <h3>Contacts ({accountContacts.length})</h3>
                {canWrite && (
                  <button
                    className="btn"
                    style={{ padding: '4px 9px', fontSize: 12 }}
                    onClick={startNewContact}
                  >
                    <UserPlus size={13} /> Add
                  </button>
                )}
              </div>
              <div className="card-body" style={{ padding: 0 }}>
                <table className="data-table">
                  <SortFilterHead table={contactTable} />
                  <tbody>
                    {contactTable.rows.map((c) => (
                      <tr
                        key={c.id}
                        className="clickable"
                        onClick={() => setEditingContact({ ...c })}
                      >
                        <td>
                          <div style={{ fontWeight: 600 }}>
                            {c.fullName}
                            {c.contactRole && (
                              <span className={`badge ${c.contactRole === 'Main' ? 'badge-blue' : 'badge-gray'}`} style={{ marginLeft: 6 }}>
                                {c.contactRole}
                              </span>
                            )}
                          </div>
                          <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>{c.email}</div>
                        </td>
                        <td>{c.accountPermission}</td>
                        <td>
                          {c.flagOnHealthcheck ? (
                            <span className="badge badge-amber">90d+</span>
                          ) : (
                            <span className="badge badge-green">Active</span>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* TAB 2: Renewals (Many-to-Many with Products & per-product licenses) */}
      {tab === 'renewals' && (
        <div className="card">
          <div className="card-header">
            <h3>Account Renewals &amp; Per-Product License Allocations</h3>
            {canWrite && (
              <button className="btn btn-primary" onClick={startNewRenewal}>
                <Plus size={14} /> New Account Renewal
              </button>
            )}
          </div>
          <div className="card-body">
            {myRenewals.length === 0 ? (
              <div className="alert-info">
                <CalendarClock size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} />
                No renewals recorded for this account yet.
              </div>
            ) : (
              <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
                {myRenewals.map((ren) => (
                  <div
                    key={ren.id}
                    className="card"
                    style={{
                      marginBottom: 0,
                      borderColor: ren.expired ? 'rgba(220, 38, 38, 0.45)' : 'var(--border)',
                    }}
                  >
                    <div className="card-body">
                      <div
                        style={{
                          display: 'flex',
                          justifyContent: 'space-between',
                          alignItems: 'center',
                          flexWrap: 'wrap',
                          gap: 8,
                          marginBottom: 8,
                        }}
                      >
                        <div>
                          <strong style={{ fontSize: 15 }}>
                            {ren.dealLength} ({ren.billingSchedule})
                          </strong>{' '}
                          &bull; {ren.startDate} &rarr; {ren.endDate}
                        </div>
                        <div style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
                          <span className="badge badge-blue">
                            {ren.licenseCount.toLocaleString()} Total Licenses
                          </span>
                          <span className={`badge ${ren.expired ? 'badge-red' : 'badge-green'}`}>
                            {ren.expired ? 'Expired' : 'Active'}
                          </span>
                          {ren.noticeServed && <span className="badge badge-amber">Notice Served</span>}
                          {canWrite && (
                            <button
                              className="btn"
                              style={{ padding: '4px 9px', fontSize: 12 }}
                              onClick={() => setEditingRenewal({ ...ren })}
                            >
                              <Pencil size={12} /> Edit
                            </button>
                          )}
                        </div>
                      </div>
                      {ren.note && (
                        <div style={{ fontSize: 12.5, color: 'var(--muted)', marginBottom: 8 }}>
                          {ren.note}
                        </div>
                      )}
                      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center', fontSize: 12.5, marginBottom: 8 }}>
                        <span className={`badge ${OUTCOME_BADGE[ren.outcome ?? 'Open']}`}>{ren.outcome ?? 'Open'}</span>
                        <span>Owner: {ren.ownerName || 'none'}</span>
                        {ren.nextAction && (
                          <span>
                            Next: {ren.nextAction}
                            {ren.nextActionDue && (
                              <>
                                {' '}by{' '}
                                <span className={ren.nextActionDue < localDate() ? 'badge badge-red' : 'mono-id'}>
                                  {ren.nextActionDue}
                                </span>
                              </>
                            )}
                          </span>
                        )}
                      </div>
                      <details style={{ marginBottom: 8 }}>
                        <summary style={{ cursor: 'pointer', fontSize: 12.5 }}>
                          Follow-ups ({notes.filter((n) => n.entityType === 'Renewal' && n.entityId === ren.id).length})
                        </summary>
                        <CommentThread
                          entityType="Renewal"
                          entityId={ren.id}
                          notes={notes.filter((n) => n.entityType === 'Renewal' && n.entityId === ren.id)}
                          onAddNote={addNote}
                          onDeleteNote={deleteNote}
                          canWrite={canWrite}
                        />
                      </details>
                      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                        {ren.applicableProductIds.length === 0 ? (
                          <span style={{ fontSize: 12, color: 'var(--muted)' }}>
                            No specific products linked to this renewal.
                          </span>
                        ) : (
                          ren.applicableProductIds.map((pid) => {
                            const prod = myProducts.find((p) => p.id === pid);
                            const alloc = ren.productAllocations.find((a) => a.productId === pid);
                            if (!prod) return null;
                            return (
                              <span key={pid} className="badge badge-blue">
                                {prod.productName} &bull;{' '}
                                {(alloc?.licenseCount ?? ren.licenseCount).toLocaleString()} lic
                              </span>
                            );
                          })
                        )}
                      </div>
                    </div>
                  </div>
                ))}
              </div>
            )}
          </div>
        </div>
      )}

      {/* TAB 3: Products (Linked to Renewals) */}
      {tab === 'products' && (
        <div className="card">
          <div className="card-header">
            <h3>Account Products &amp; Renewal Coverage</h3>
            {canWrite && (
              <button className="btn btn-primary" onClick={startNewProduct}>
                <Plus size={14} /> New Account Product
              </button>
            )}
          </div>
          <div className="card-body">
            <table className="data-table">
              <SortFilterHead table={productTable} />
              <tbody>
                {productTable.rows.map((p) => {
                  const linked = myRenewals.find(
                    (r) => r.id === p.renewalId || r.applicableProductIds.includes(p.id)
                  );
                  const alloc = linked?.productAllocations.find((a) => a.productId === p.id);
                  return (
                    <tr key={p.id}>
                      <td style={{ fontWeight: 600 }}>{p.productName}</td>
                      <td>{p.productSet}</td>
                      <td>{p.orderReference}</td>
                      <td>
                        {linked ? (
                          <span className={`badge ${linked.expired ? 'badge-red' : 'badge-green'}`}>
                            {linked.startDate} &rarr; {linked.endDate} ({linked.expired ? 'Expired' : 'Active'})
                          </span>
                        ) : (
                          <span className="badge badge-gray">Unlinked</span>
                        )}
                      </td>
                      <td>
                        {linked
                          ? (alloc?.licenseCount ?? linked.licenseCount).toLocaleString()
                          : '—'}
                      </td>
                      <td>
                        <span className={`badge ${p.passedPortalTest ? 'badge-green' : 'badge-amber'}`}>
                          Portal: {p.passedPortalTest ? 'Yes' : 'No'}
                        </span>{' '}
                        <span className={`badge ${p.passedAggregationTest ? 'badge-green' : 'badge-red'}`}>
                          Agg: {p.passedAggregationTest ? 'Yes' : 'No'}
                        </span>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* TAB 4: Consultancy Projects */}
      {tab === 'consultancy' && (
        <div className="card">
          <div className="card-header">
            <h3>Consultancy Projects</h3>
          </div>
          <div className="card-body">
            <table className="data-table">
              <SortFilterHead table={projectTable} />
              <tbody>
                {projectTable.rows.map((p) => (
                  <tr key={p.id}>
                    <td style={{ fontWeight: 600, color: 'var(--accent)' }}>
                      <Link to={`/consultancy/${p.id}`} className="table-link">
                        {p.projectName}
                      </Link>
                    </td>
                    <td>{p.workType}</td>
                    <td>{p.consultant}</td>
                    <td>
                      <span className="badge badge-blue">{p.status}</span>
                    </td>
                    <td>{p.bookedDate}</td>
                    <td>{p.chargeable ? 'Yes' : 'No'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* TAB 5: Intelligence Tab matching SAMSync_1.0.mp4 */}
      {tab === 'intelligence' && (
        <div className="split-2col">
          <div className="card">
            <div className="card-header">
              <h3>Intelligence &amp; Managed Service Alignment</h3>
              {can('accounts:lists') && (
                <button type="button" className="btn btn-sm" onClick={() => setManagingLists(true)}>
                  Manage people lists
                </button>
              )}
            </div>
            <div className="card-body">
              <div className="form-grid">
                <div className="form-group">
                  <label htmlFor="acc-analyst">Analyst Aligned</label>
                  <select
                    id="acc-analyst"
                    className="select"
                    disabled={!canWrite}
                    value={draft.intelligenceAnalyst}
                    onChange={(e) => patch({ intelligenceAnalyst: e.target.value })}
                  >
                    <option value="">Not assigned</option>
                    {selectOptions(analystNames, draft.intelligenceAnalyst, 'not on the list').map((o) => (
                      <option key={o.value} value={o.value}>
                        {o.label}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="form-group">
                  <label htmlFor="acc-sam-support">SAM Support</label>
                  <select
                    id="acc-sam-support"
                    className="select"
                    disabled={!canWrite}
                    value={draft.samSupportOwner}
                    onChange={(e) => patch({ samSupportOwner: e.target.value })}
                  >
                    <option value="">Not assigned</option>
                    {selectOptions(analystNames, draft.samSupportOwner, 'not on the list').map((o) => (
                      <option key={o.value} value={o.value}>
                        {o.label}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="form-group">
                  <label htmlFor="acc-l3">L3 Escalation</label>
                  <select
                    id="acc-l3"
                    className="select"
                    disabled={!canWrite}
                    value={draft.l3Escalation}
                    onChange={(e) => patch({ l3Escalation: e.target.value })}
                  >
                    <option value="">Not assigned</option>
                    {selectOptions(analystNames, draft.l3Escalation, 'not on the list').map((o) => (
                      <option key={o.value} value={o.value}>
                        {o.label}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="form-group">
                  <label htmlFor="acc-managed-service-type">Managed Service Type</label>
                  <select
                    id="acc-managed-service-type"
                    className="select"
                    disabled={!canWrite}
                    value={draft.managedServiceType ?? ''}
                    onChange={(e) => patch({ managedServiceType: e.target.value || undefined })}
                  >
                    <option value="">Select a type</option>
                    {selectOptions(MANAGED_SERVICE_TYPES, draft.managedServiceType).map((o) => (
                      <option key={o.value} value={o.value}>
                        {o.label}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="form-group full">
                  <label>Vendors</label>
                  <textarea
                    className="textarea"
                    rows={3}
                    disabled={!canWrite}
                    value={draft.vendors}
                    onChange={(e) => patch({ vendors: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                    <input
                      type="checkbox"
                      disabled={!canWrite}
                      checked={draft.includeAmsInReports}
                      onChange={(e) => patch({ includeAmsInReports: e.target.checked })}
                    />
                    AMs in Reports
                  </label>
                </div>
                <div className="form-group">
                  <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                    <input
                      type="checkbox"
                      disabled={!canWrite}
                      checked={draft.enableTier2Uploads}
                      onChange={(e) => patch({ enableTier2Uploads: e.target.checked })}
                    />
                    Tier 2 Uploads
                  </label>
                </div>
                <div className="form-group">
                  <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                    <input
                      type="checkbox"
                      disabled={!canWrite}
                      checked={draft.archiveMachines}
                      onChange={(e) => patch({ archiveMachines: e.target.checked })}
                    />
                    Archive Machines
                  </label>
                </div>
                <div className="form-group">
                  <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                    <input
                      type="checkbox"
                      disabled={!canWrite}
                      checked={draft.saasReporting}
                      onChange={(e) => patch({ saasReporting: e.target.checked })}
                    />
                    SaaS Reporting
                  </label>
                </div>
              </div>
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <h3>Intelligence Timeline Notes</h3>
            </div>
            <div className="card-body">
              <CommentThread
                entityType="Account"
                entityId={sourceAccount.id}
                notes={myNotes}
                onAddNote={addNote}
                onDeleteNote={deleteNote}
                canWrite={canWrite}
              />
            </div>
          </div>
        </div>
      )}

      {/* Snow Atlas: the latest reading the automation engine stored */}
      {tab === 'snowatlas' && <SnowAtlasCard data={snowAtlas} />}

      {/* TAB 6: Documents */}
      {tab === 'documents' && (
        <div className="card">
          <div className="card-header">
            <h3>Healthchecks &amp; Buildsheets</h3>
          </div>
          <div className="card-body">
            <table className="data-table">
              <SortFilterHead table={docTable} />
              <tbody>
                {docTable.rows.map((d) => (
                  <tr key={d.id}>
                    <td style={{ fontWeight: 600, color: 'var(--accent)' }}>
                      <Link to={`/documents/${d.id}`} className="table-link">
                        {d.documentName}
                      </Link>
                    </td>
                    <td>{d.format}</td>
                    <td>{d.projectName}</td>
                    <td>{d.consultant}</td>
                    <td>
                      <span className={`badge ${d.status === 'Final' ? 'badge-green' : 'badge-amber'}`}>
                        {d.status}
                      </span>
                    </td>
                    <td>{d.documentDate}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {tab === 'cases' && (
        <div className="card">
          <div className="card-header">
            <h3>Cases</h3>
            {showClosedCases && myCases.some((c) => !c.isActive) && (
              <button type="button" className="btn" onClick={() => setShowClosedCases(false)}>
                Hide closed cases
              </button>
            )}
          </div>
          <div className="card-body">
            {myCases.length === 0 ? (
              <p className="page-desc">No cases for this customer yet.</p>
            ) : (
              <table className="data-table">
                <SortFilterHead table={caseTable} />
                <tbody>
                  {caseTable.rows.map((c) => (
                    <tr key={c.id}>
                      <td style={{ fontWeight: 600, color: 'var(--accent)' }}>
                        <Link to={`/cases/${c.id}`} className="table-link">
                          {c.caseNumber}
                        </Link>
                        {c.isVendorCase && (
                          <span className="badge badge-amber" style={{ marginLeft: 6 }} title="Vendor case">
                            Vendor
                          </span>
                        )}
                      </td>
                      <td>
                        <VendorRef supportCase={c} cases={cases} />
                      </td>
                      <td>{c.shortDescription}</td>
                      <td>{c.contactName}</td>
                      <td>{c.assignedUser}</td>
                      <td>{c.state}</td>
                      <td>
                        <span className={`badge badge-${casePriorityTone(c.priority)}`}>{c.priority}</span>
                      </td>
                      <td className="ai-next-action" title={caseNextAction(c)}>{caseNextAction(c)}</td>
                      <td>{formatTableDate(c.openedAt)}</td>
                      <td title={caseLastUpdated(c)}>{formatTableDate(caseLastUpdated(c))}</td>
                    </tr>
                  ))}
                  <ClosedCasesRow
                    count={showClosedCases ? 0 : myCases.length - shownCases.length}
                    colSpan={accountCaseColumns.length}
                    onShow={() => setShowClosedCases(true)}
                  />
                </tbody>
              </table>
            )}
          </div>
        </div>
      )}

      {/* TAB 7: HOT: why the customer is HOT now, and every time they have been */}
      {tab === 'hot' && (draft.isHotCustomer || hotHistory.length > 0) && (
        <div className="card">
          <div className="card-header">
            <h3>HOT</h3>
            <Link to="/hot" className="table-link" style={{ fontSize: 13 }}>
              All HOT customers
            </Link>
          </div>
          <div className="card-body">
            {draft.isHotCustomer ? (
              <div className="form-grid">
                <div className="form-group">
                  <label htmlFor="acc-hot-level">HOT Escalation Level</label>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                    <select
                      id="acc-hot-level"
                      className="select"
                      disabled={!canWrite}
                      value={draft.hotEscalationLevel ?? ''}
                      onChange={(e) => patch({ hotEscalationLevel: e.target.value || undefined })}
                    >
                      <option value="">Select a level</option>
                      {selectOptions(HOT_LEVELS, draft.hotEscalationLevel).map((o) => (
                        <option key={o.value} value={o.value}>
                          {o.label}
                        </option>
                      ))}
                    </select>
                    {draft.hotEscalationLevel && (
                      <span className={`badge ${hotLevelBadgeClass(draft.hotEscalationLevel)}`} data-testid="hot-level-badge">
                        {draft.hotEscalationLevel}
                      </span>
                    )}
                  </div>
                </div>
                <div className="form-group">
                  <label htmlFor="acc-hot-since">HOT Since</label>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                    <input
                      id="acc-hot-since"
                      type="date"
                      className="input"
                      disabled={!canWrite || !sourceAccount.isHotCustomer}
                      max={localDate()}
                      value={draft.hotSince?.slice(0, 10) ?? ''}
                      onChange={(e) => e.target.value && patch({ hotSince: e.target.value })}
                    />
                    <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
                      {!sourceAccount.isHotCustomer
                        ? 'Set when saved'
                        : daysBetween(draft.hotSince, null) === null
                          ? 'Not recorded'
                          : `${daysBetween(draft.hotSince, null)} days`}
                    </span>
                  </div>
                </div>
                <div className="form-group full">
                  <label htmlFor="acc-hot-reason">Why is this customer HOT?</label>
                  <textarea
                    id="acc-hot-reason"
                    className="input"
                    rows={2}
                    disabled={!canWrite}
                    maxLength={MAX_HOT_TEXT_LENGTH}
                    value={draft.hotReason ?? ''}
                    onChange={(e) => patch({ hotReason: e.target.value })}
                    placeholder="No reason recorded"
                  />
                </div>
              </div>
            ) : (
              <p className="page-desc" style={{ marginTop: 0 }}>
                Not HOT now. Earlier HOT spells are below.
              </p>
            )}
            <h4>HOT history</h4>
            <HotHistoryTable history={hotHistory} />
          </div>
        </div>
      )}

      {hotDialog && (
        <HotChangeDialog
          accountName={draft.name}
          mode={hotDialog}
          onClose={() => setHotDialog(null)}
          onConfirm={(text) => {
            patch(hotDialog === 'on' ? { isHotCustomer: true, hotReason: text } : { isHotCustomer: false, hotResolution: text });
            setHotDialog(null);
          }}
        />
      )}

      {managingLists && (
        <PeopleListsDialog
          role={role}
          onClose={() => setManagingLists(false)}
          onChanged={() => setPeopleListsVersion((v) => v + 1)}
        />
      )}

      {/* Slide-over Drawer: Add / Edit Renewal */}
      {editingRenewal && (
        <div className="overlay" onClick={() => setEditingRenewal(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <h3>
                {renewals.some((r) => r.id === editingRenewal.id)
                  ? 'Edit Account Renewal'
                  : 'New Account Renewal'}
              </h3>
              <button className="btn-icon" onClick={() => setEditingRenewal(null)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleSaveRenewal} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
              <div className="drawer-body">
                <div className="form-grid" style={{ marginBottom: 14 }}>
                  <div className="form-group">
                    <label>Deal Length</label>
                    <select
                      className="select"
                      value={editingRenewal.dealLength}
                      onChange={(e) =>
                        setEditingRenewal({ ...editingRenewal, dealLength: e.target.value })
                      }
                    >
                      <option value="1 Year">1 Year</option>
                      <option value="2 Year">2 Year</option>
                      <option value="3 Year">3 Year</option>
                      <option value="4 Year">4 Year</option>
                      <option value="5 Year">5 Year</option>
                    </select>
                  </div>
                  <div className="form-group">
                    <label htmlFor="ren-billing-schedule">Billing Schedule</label>
                    <select
                      id="ren-billing-schedule"
                      className="select"
                      value={editingRenewal.billingSchedule}
                      onChange={(e) =>
                        setEditingRenewal({ ...editingRenewal, billingSchedule: e.target.value })
                      }
                    >
                      {selectOptions(BILLING_SCHEDULES, editingRenewal.billingSchedule).map((o) => (
                        <option key={o.value} value={o.value}>
                          {o.label}
                        </option>
                      ))}
                    </select>
                  </div>
                  <div className="form-group">
                    <label>Start Date</label>
                    <input
                      className="input"
                      type="date"
                      required
                      value={editingRenewal.startDate}
                      onChange={(e) =>
                        setEditingRenewal({ ...editingRenewal, startDate: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label>End Date</label>
                    <input
                      className="input"
                      type="date"
                      required
                      value={editingRenewal.endDate}
                      onChange={(e) =>
                        setEditingRenewal({ ...editingRenewal, endDate: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label>Total License Count</label>
                    <input
                      className="input"
                      type="number"
                      required
                      value={editingRenewal.licenseCount}
                      onChange={(e) =>
                        setEditingRenewal({
                          ...editingRenewal,
                          licenseCount: Number(e.target.value),
                        })
                      }
                    />
                  </div>
                  <div className="form-group" style={{ justifyContent: 'flex-end' }}>
                    <div style={{ display: 'flex', gap: 14 }}>
                      <label style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                        <input
                          type="checkbox"
                          checked={editingRenewal.noticeServed}
                          onChange={(e) =>
                            setEditingRenewal({
                              ...editingRenewal,
                              noticeServed: e.target.checked,
                            })
                          }
                        />
                        Notice Served
                      </label>
                      <label style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                        <input
                          type="checkbox"
                          checked={editingRenewal.expired}
                          onChange={(e) =>
                            setEditingRenewal({ ...editingRenewal, expired: e.target.checked })
                          }
                        />
                        Expired
                      </label>
                    </div>
                  </div>
                  <div className="form-group full">
                    <label>Notes</label>
                    <input
                      className="input"
                      value={editingRenewal.note}
                      onChange={(e) =>
                        setEditingRenewal({ ...editingRenewal, note: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="renewal-owner">Owner</label>
                    <select
                      id="renewal-owner"
                      className="input"
                      value={editingRenewal.ownerUserId ?? ''}
                      onChange={(e) => setEditingRenewal({ ...editingRenewal, ownerUserId: e.target.value })}
                    >
                      <option value="">No owner</option>
                      {users.map((u) => (
                        <option key={u.id} value={u.id}>
                          {u.fullName}
                        </option>
                      ))}
                    </select>
                  </div>
                  <div className="form-group">
                    <label htmlFor="renewal-outcome">Outcome</label>
                    <select
                      id="renewal-outcome"
                      className="input"
                      value={editingRenewal.outcome ?? 'Open'}
                      onChange={(e) => setEditingRenewal({ ...editingRenewal, outcome: e.target.value as RenewalOutcome })}
                    >
                      {RENEWAL_OUTCOMES.map((o) => (
                        <option key={o}>{o}</option>
                      ))}
                    </select>
                  </div>
                  <div className="form-group">
                    <label htmlFor="renewal-next-action">Next action</label>
                    <input
                      id="renewal-next-action"
                      className="input"
                      maxLength={500}
                      value={editingRenewal.nextAction ?? ''}
                      onChange={(e) => setEditingRenewal({ ...editingRenewal, nextAction: e.target.value })}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="renewal-next-action-due">Next action due</label>
                    <input
                      id="renewal-next-action-due"
                      type="date"
                      className="input"
                      value={editingRenewal.nextActionDue ?? ''}
                      onChange={(e) => setEditingRenewal({ ...editingRenewal, nextActionDue: e.target.value })}
                    />
                  </div>
                </div>

                <h4 style={{ margin: '12px 0 8px' }}>Applicable Products &amp; License Allocation</h4>
                {myProducts.length === 0 ? (
                  <p className="page-desc">Add products on the Products tab first to link them.</p>
                ) : (
                  <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
                    {myProducts.map((prod) => {
                      const checked = editingRenewal.applicableProductIds.includes(prod.id);
                      const alloc = editingRenewal.productAllocations.find(
                        (a) => a.productId === prod.id
                      );
                      return (
                        <div key={prod.id} className="toggle-item">
                          <label style={{ display: 'flex', alignItems: 'center', gap: 8, cursor: 'pointer' }}>
                            <input
                              type="checkbox"
                              checked={checked}
                              onChange={() => toggleProductAllocation(prod.id)}
                            />
                            <span style={{ fontWeight: 600 }}>{prod.productName}</span>
                          </label>
                          {checked && (
                            <input
                              className="input"
                              style={{ width: 120 }}
                              type="number"
                              value={alloc?.licenseCount ?? editingRenewal.licenseCount}
                              onChange={(e) =>
                                updateProductAllocationCount(prod.id, Number(e.target.value))
                              }
                              title="Licenses covered for this product"
                            />
                          )}
                        </div>
                      );
                    })}
                  </div>
                )}
              </div>

              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setEditingRenewal(null)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  <Save size={14} /> Save Renewal
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Slide-over Drawer: Add / Edit Contact */}
      {editingContact && (
        <div className="overlay" onClick={() => setEditingContact(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <h3>{contacts.some((c) => c.id === editingContact.id) ? 'Edit Contact' : 'New Contact'}</h3>
              <button className="btn-icon" onClick={() => setEditingContact(null)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleSaveContact} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
              <div className="drawer-body">
                <div className="form-grid">
                  <div className="form-group">
                    <label>Full Name *</label>
                    <input
                      className="input"
                      required
                      disabled={!canWrite}
                      value={editingContact.fullName}
                      onChange={(e) =>
                        setEditingContact({ ...editingContact, fullName: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label>Email</label>
                    <input
                      className="input"
                      disabled={!canWrite}
                      value={editingContact.email}
                      onChange={(e) =>
                        setEditingContact({ ...editingContact, email: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label>Application Username</label>
                    <input
                      className="input"
                      disabled={!canWrite}
                      value={editingContact.applicationUsername}
                      onChange={(e) =>
                        setEditingContact({
                          ...editingContact,
                          applicationUsername: e.target.value,
                        })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label>Account Permission</label>
                    <select
                      className="select"
                      disabled={!canWrite}
                      value={editingContact.accountPermission}
                      onChange={(e) =>
                        setEditingContact({
                          ...editingContact,
                          accountPermission: e.target.value as AccountContact['accountPermission'],
                        })
                      }
                    >
                      <option value="Viewer">Viewer</option>
                      <option value="Viewer with reports">Viewer with reports</option>
                      <option value="User">User</option>
                      <option value="Administrator">Administrator</option>
                      <option value="System Administrator">System Administrator</option>
                      <option value="Licensing Administrator">Licensing Administrator</option>
                    </select>
                  </div>
                  <div className="form-group">
                    <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <input
                        type="checkbox"
                        disabled={!canWrite}
                        checked={editingContact.isLeadContact}
                        onChange={(e) =>
                          setEditingContact({ ...editingContact, isLeadContact: e.target.checked })
                        }
                      />
                      Lead contact (Main when ServiceNow has no primary contact)
                    </label>
                  </div>
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setEditingContact(null)}>
                  Cancel
                </button>
                {canWrite && (
                  <button type="submit" className="btn btn-primary">
                    <Save size={14} /> Save Contact
                  </button>
                )}
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Slide-over Drawer: Add Product */}
      {addingProduct && (
        <div className="overlay" onClick={() => setAddingProduct(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <h3>Add Account Product</h3>
              <button className="btn-icon" onClick={() => setAddingProduct(null)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleSaveProduct} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
              <div className="drawer-body">
                <div className="form-grid">
                  <div className="form-group full">
                    <label htmlFor="ap-product-name">Product Name *</label>
                    <select
                      id="ap-product-name"
                      className="select"
                      required
                      value={addingProduct.productName}
                      onChange={(e) => {
                        const match = productCatalog.find((p) => p.productName === e.target.value);
                        setAddingProduct({
                          ...addingProduct,
                          productName: e.target.value,
                          productSet: match?.productSet ?? '',
                          productVendor: match?.productVendor ?? '',
                        });
                      }}
                    >
                      <option value="">
                        {productCatalog.length === 0 && !catalogError ? 'Loading products…' : 'Select a product'}
                      </option>
                      {groupCatalogBySet(productCatalog).map(([set, products]) => (
                        <optgroup key={set} label={set}>
                          {products.map((p) => (
                            <option key={p.productName} value={p.productName}>
                              {p.productName}
                            </option>
                          ))}
                        </optgroup>
                      ))}
                    </select>
                    {catalogError && <span style={{ color: 'var(--red-fg)', fontSize: 12 }}>{catalogError}</span>}
                  </div>
                  <div className="form-group">
                    <label htmlFor="ap-product-set">Product Set</label>
                    <input
                      id="ap-product-set"
                      className="input"
                      readOnly
                      disabled
                      placeholder="Set by the product"
                      value={addingProduct.productSet}
                    />
                  </div>
                  <div className="form-group">
                    <label>Order Reference</label>
                    <input
                      className="input"
                      value={addingProduct.orderReference}
                      onChange={(e) =>
                        setAddingProduct({ ...addingProduct, orderReference: e.target.value })
                      }
                    />
                  </div>
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setAddingProduct(null)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  <Save size={14} /> Add Product
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
