import React, { Suspense, lazy, useEffect, useMemo, useState } from 'react';
import { useOpenFromLink } from '../hooks/useOpenFromLink';
import { PageSkeleton } from '../components/PageSkeleton';
import { CopyButton } from '../components/CopyButton';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { AlertTriangle, Archive, ArchiveRestore, ArrowLeft, ExternalLink, Flame, Mail, RotateCcw, Save, Shield, Trash2 } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { DeleteAccountDialog, HotChangeDialog, RetireAccountDialog } from '../components/AccountLifecycleDialogs';
import { EmailDraftModal } from '../components/EmailDraftModal';
import { AccountPersonalData } from './account/PersonalData';
import { useRecordDraft } from '../components/useRecordDraft';
import { useRecordNotes, useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { hotLevelBadgeClass } from '../data/accountFieldOptions';
import { orbitAccountUrl, useOrbitSite } from '../components/orbitLink';
import { OrbitIndicatorsCard } from '../components/OrbitIndicatorsCard';
import { useOrbitIndicators } from '../components/orbitIndicators';
import { CustomerSummaryStrip } from '../components/CustomerSummaryStrip';
import { useAccountHealth } from '../components/accountHealth';
import { SnowAtlasCard } from '../components/SnowAtlasCard';
import { useSnowAtlas } from '../components/snowAtlas';
import { SnowSlmCard } from '../components/SnowSlmCard';
import { useSnowSlm } from '../components/snowSlm';
import { useTableControls } from '../components/useTableControls';
import { retiredSummary } from '../data/accountStatus';
import { Account, AccountContact, AccountProduct, AccountRenewal } from '../types';
import { localDate } from '../utils/localDate';
import { describeServerIssues, isServerAlerting, ragBadgeClass, serversForAccount, worstServerStatus } from '../utils/serverHealth';
import {
  ACCOUNT_TABS,
  AccountTab,
  accountContactColumns,
  accountDocColumns,
  accountProductColumns,
  accountProjectColumns,
} from './account/accountTables';
import { useAccountCases, useHotHistory, useProductCatalog, useSaveShortcut } from './account/accountHooks';
import { customerPlatforms } from '../data/productPlatforms';
import { newRenewal } from './account/renewalEditing';
import { newContact, newProduct } from './account/newRecords';
import { AccountSummaryTab } from './account/AccountSummaryTab';
import { MoreMenu, type MoreMenuItem } from './account/MoreMenu';

const AccountTimeline = lazy(() => import('../components/AccountTimeline').then((m) => ({ default: m.AccountTimeline })));
const AccountPlanCard = lazy(() => import('../components/AccountPlanCard').then((m) => ({ default: m.AccountPlanCard })));
const SavingsLedgerCard = lazy(() => import('../components/SavingsLedger').then((m) => ({ default: m.SavingsLedgerCard })));
const VendorAuditsCard = lazy(() => import('../components/VendorAudits').then((m) => ({ default: m.VendorAuditsCard })));
const AccountPlaybooksCard = lazy(() => import('../components/AccountPlaybooksCard').then((m) => ({ default: m.AccountPlaybooksCard })));
const AccountRenewalsTab = lazy(() => import('./account/AccountRenewalsTab').then((m) => ({ default: m.AccountRenewalsTab })));
const AccountProductsTab = lazy(() => import('./account/AccountProductsTab').then((m) => ({ default: m.AccountProductsTab })));
const AccountConsultancyTab = lazy(() => import('./account/AccountConsultancyTab').then((m) => ({ default: m.AccountConsultancyTab })));
const ContractHoursCard = lazy(() => import('../components/ContractHoursCard').then((m) => ({ default: m.ContractHoursCard })));
const AccountIntelligenceTab = lazy(() => import('./account/AccountIntelligenceTab').then((m) => ({ default: m.AccountIntelligenceTab })));
const AccountDocumentsTab = lazy(() => import('./account/AccountDocumentsTab').then((m) => ({ default: m.AccountDocumentsTab })));
const AccountCasesTab = lazy(() => import('./account/AccountCasesTab').then((m) => ({ default: m.AccountCasesTab })));
const AccountHotTab = lazy(() => import('./account/AccountHotTab').then((m) => ({ default: m.AccountHotTab })));
const RenewalDrawer = lazy(() => import('./account/RenewalDrawer').then((m) => ({ default: m.RenewalDrawer })));
const ContactDrawer = lazy(() => import('./account/ContactDrawer').then((m) => ({ default: m.ContactDrawer })));
const ProductDrawer = lazy(() => import('./account/ProductDrawer').then((m) => ({ default: m.ProductDrawer })));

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
    servers = [],
    loadClosedCases,
    loadServers,
    updateAccount,
    setAccountRetired,
    deleteAccount,
    upsertContact,
    removeContact,
    addAccountProduct,
    endAccountProduct,
    upsertRenewal,
  } = useSamSyncData();

  const sourceAccount = accounts.find((a) => a.id === id);
  // Notes for the summary, timeline, intelligence and renewal follow-ups
  useRecordNotes('Account', [id]);
  useRecordNotes('Renewal', renewals.filter((r) => r.accountId === id).map((r) => r.id));
  // The same customer in ORBIT. No button for the demo's made-up accounts, or when ORBIT's address isn't known
  const inOrbit = orbitAccountUrl(useOrbitSite(), id);
  // ORBIT's technical health and engagement for this customer, exactly as ORBIT saved them
  const orbitIndicators = useOrbitIndicators(sourceAccount ? id : undefined, role);
  const snowAtlas = useSnowAtlas(sourceAccount ? id : undefined, role);
  const snowSlm = useSnowSlm(sourceAccount ? id : undefined, role);
  const { draft, setDraft, dirty, setDirty, markSaved, changedElsewhere } = useRecordDraft(sourceAccount);
  useUnsavedWarning(dirty);
  const [savedNotice, setSavedNotice] = useState(false);
  // ?tab= opens any tab: the data quality page links to renewals, plan reminders to plan, and ORBIT's search bar to all of them
  const [searchParams, setSearchParams] = useSearchParams();
  const [tab, setTab] = useState<AccountTab>(() => {
    const asked = searchParams.get('tab');
    return ACCOUNT_TABS.find((t) => t === asked) ?? 'summary';
  });
  // Keeps the tab in the address, so a refresh or Back returns to it
  useEffect(() => {
    // A ?new= link is still opening its form, and takes itself out of the address when done
    if (searchParams.has('new') && can('accounts:write')) return;
    if ((searchParams.get('tab') ?? 'summary') === tab) return;
    const next = new URLSearchParams(searchParams);
    next.set('tab', tab);
    setSearchParams(next, { replace: true });
    // eslint-disable-next-line react-hooks/exhaustive-deps -- can and setSearchParams are new on every render
  }, [tab, searchParams]);
  // Retire (Admin, Lead, CJT) and delete (Admin) ask first in a dialog.
  const [lifecycleDialog, setLifecycleDialog] = useState<'retire' | 'delete' | null>(null);
  const [draftModalOpen, setDraftModalOpen] = useState(false);
  const [activityVersion, setActivityVersion] = useState(0);
  // Issue #601: personal data stays hidden until an Admin selects Data Privacy on this account.
  const [privacyAccountId, setPrivacyAccountId] = useState<string | null>(null);
  const showDataPrivacy = privacyAccountId === id;

  const [editingRenewal, setEditingRenewal] = useState<AccountRenewal | null>(null);
  const [editingContact, setEditingContact] = useState<AccountContact | null>(null);
  const [addingProduct, setAddingProduct] = useState<AccountProduct | null>(null);
  const { productCatalog, catalogError } = useProductCatalog(addingProduct !== null, role);

  const canWrite = can('accounts:write');
  const canRetire = can('accounts:retire');
  const canDelete = can('accounts:delete');

  // ?new=contact, renewal or product opens that form on its own tab
  useOpenFromLink(
    () => canWrite && !!sourceAccount && !!draft,
    ({ what }) => {
      if (!sourceAccount || !draft) return;
      if (what === 'contact') {
        setTab('summary');
        setEditingContact(newContact(sourceAccount.id));
      } else if (what === 'renewal') {
        setTab('renewals');
        setEditingRenewal(newRenewal(sourceAccount, draft, accountProducts));
      } else if (what === 'product') {
        setTab('products');
        setAddingProduct(newProduct(sourceAccount, draft.billingSchedule));
      }
    }
  );

  // Declared before the not-found return below so the hooks run in the same order on every render.
  const handleSave = async () => {
    if (!canWrite || !draft) return;
    try {
      // Managed service follows the SAM Intelligence product (db/163): send what's saved, not the copy this draft started from
      await updateAccount({ ...draft, isManagedService: sourceAccount!.isManagedService, managedServiceType: sourceAccount!.managedServiceType });
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to save customer.', 'error');
      return;
    }
    markSaved(draft);
    setSavedNotice(true);
    showToast(`Saved customer "${draft.name}"`);
  };
  useSaveShortcut(dirty && canWrite, () => void handleSave());

  const [hotDialog, setHotDialog] = useState<'on' | 'off' | null>(null);
  const hotKey = `${sourceAccount?.isHotCustomer}:${sourceAccount?.hotSince ?? ''}:${sourceAccount?.hotReason ?? ''}`;
  // Re-read after a save that changes HOT, the biggest signal; other changes show on the next visit
  const health = useAccountHealth(role, id ?? '', hotKey);
  const hotHistory = useHotHistory(id, role, hotKey);

  // Hooks stay above the early return below.
  const accountCases = useAccountCases(cases, id ?? '');
  const myCases = accountCases.myCases;
  // This tab counts and lists all of the customer's cases, including closed ones the regular load leaves out.
  useEffect(() => {
    if (tab === 'cases' && id) void loadClosedCases(id).catch(() => {});
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per visit to the tab, not on every context change
  }, [tab, id]);
  // For the server alerts at the top of the page
  useEffect(() => {
    void loadServers().catch(() => {});
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per customer opened, not on every context change
  }, [id]);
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
  const alertingServers = useMemo(() => {
    if (!sourceAccount) return [];
    return serversForAccount(servers, sourceAccount)
      .filter((s) => isServerAlerting(s))
      .map((s) => ({
        server: s,
        rag: worstServerStatus(s),
        issues: describeServerIssues(s),
      }));
  }, [servers, sourceAccount]);

  if (!sourceAccount || !draft) {
    return (
      <div className="card">
        <div className="card-body">
          <h3>Customer not found</h3>
          <Link className="btn" to="/accounts">
            <ArrowLeft size={14} /> Back to Customers
          </Link>
        </div>
      </div>
    );
  }

  const myProducts = accountProducts.filter((p) => p.accountId === sourceAccount.id);
  const myRenewals = renewals.filter((r) => r.accountId === sourceAccount.id);
  const myProjects = projects.filter((p) => p.accountId === sourceAccount.id);
  const myDocs = documents.filter((d) => d.accountId === sourceAccount.id);
  const draftContact =
    tabContacts.find((c) => c.id === draft.primaryContactId) ??
    tabContacts.find((c) => c.isLeadContact) ??
    tabContacts[0];

  const patch = (fields: Partial<Account>) => {
    setDraft((prev) => (prev ? { ...prev, ...fields } : prev));
    setDirty(true);
    setSavedNotice(false);
  };

  const handleDiscard = () => {
    setDraft({ ...sourceAccount });
    setDirty(false);
    setSavedNotice(false);
    showToast('Discarded unsaved customer changes', 'info');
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

  const startNewContact = () => setEditingContact(newContact(sourceAccount.id));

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

  const handleRemoveContact = async () => {
    if (!editingContact) return;
    const reason = window.prompt(`Remove ${editingContact.fullName} from this customer? Add a reason if you like.`, '');
    if (reason === null) return;
    try {
      await removeContact(editingContact.id, reason);
      showToast(`Removed contact "${editingContact.fullName}"`, 'info');
      setEditingContact(null);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to remove contact.', 'error');
    }
  };

  const startNewProduct = () => setAddingProduct(newProduct(sourceAccount, draft.billingSchedule));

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

  const handleEndProduct = async (product: AccountProduct) => {
    if (!window.confirm(`End ${product.productName}? It stays in the history. To change it, add a new one.`)) return;
    try {
      await endAccountProduct(product.id);
      showToast(`Ended "${product.productName}"`);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to end the product.', 'error');
    }
  };

  const handleRetire = async (reason: string) => {
    await setAccountRetired(sourceAccount.id, true, reason);
    setLifecycleDialog(null);
    showToast(`Retired customer "${sourceAccount.name}". Its data is kept for reporting.`);
  };

  const handleReinstate = async () => {
    try {
      await setAccountRetired(sourceAccount.id, false);
      showToast(`Reinstated customer "${sourceAccount.name}"`);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Unable to reinstate the customer.', 'error');
    }
  };

  const handleDelete = async () => {
    await deleteAccount(sourceAccount.id);
    setLifecycleDialog(null);
    showToast(`Deleted customer "${sourceAccount.name}"`);
    navigate('/accounts');
  };

  const moreItems: MoreMenuItem[] = [
    { label: 'Email draft', icon: <Mail size={14} aria-hidden="true" />, onClick: () => setDraftModalOpen(true) },
  ];
  if (canRetire) {
    moreItems.push(
      sourceAccount.isRetired
        ? {
            label: 'Reinstate',
            icon: <ArchiveRestore size={14} aria-hidden="true" />,
            onClick: () => void handleReinstate(),
            disabled: dirty,
            title: dirty ? 'Save or discard your changes first' : 'Bring this customer back into service',
          }
        : {
            label: 'Retire',
            icon: <Archive size={14} aria-hidden="true" />,
            onClick: () => setLifecycleDialog('retire'),
            disabled: dirty,
            title: dirty
              ? 'Save or discard your changes first'
              : "The customer has left the service. Keeps the customer's data for reporting.",
          }
    );
  }
  if (role === 'Admin') {
    moreItems.push({
      label: 'Data Privacy',
      icon: <Shield size={14} aria-hidden="true" />,
      onClick: () => setPrivacyAccountId((cur) => (cur === id ? null : (id ?? null))),
      checked: showDataPrivacy,
      title: 'Show or hide personal data and legal hold controls. Admins only.',
    });
  }
  if (canDelete) {
    moreItems.push({
      label: 'Delete',
      icon: <Trash2 size={14} aria-hidden="true" />,
      onClick: () => setLifecycleDialog('delete'),
      danger: true,
      title: 'Delete this customer. Admins only.',
    });
  }

  return (
    <div>
      {/* Sticky Power-Apps-Style Command Bar */}
      <div className="record-command-bar">
        <div className="breadcrumb-row">
          <Link className="breadcrumb-link" to="/accounts">
            <ArrowLeft size={15} /> Customers
          </Link>
          <span style={{ color: 'var(--muted)' }}>/</span>
          <h1 className="record-title">{draft.name}</h1>
          <CopyButton value={window.location.href} label="Copy link to this customer" />
          <span className="badge badge-blue">{draft.customerType}</span>
          {draft.isHotCustomer && (
            <span
              className={`badge ${hotLevelBadgeClass(draft.hotEscalationLevel)}`}
              title={draft.hotEscalationLevel ? `HOT escalation level: ${draft.hotEscalationLevel}` : undefined}
            >
              <Flame size={12} /> HOT
            </span>
          )}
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
          <MoreMenu items={moreItems} />
        </div>
      </div>

      <CustomerSummaryStrip
        account={sourceAccount}
        renewals={myRenewals}
        cases={myCases}
        projects={myProjects}
        health={health[sourceAccount.id]}
        showValue={can('consultancy:finance')}
        onOpen={setTab}
      />

      {sourceAccount.isRetired && (
        <div className="alert-info" role="status" style={{ marginBottom: 12 }}>
          <strong>{retiredSummary(sourceAccount)}.</strong> This customer has left the service. The customer's data is
          kept for reporting.
          {sourceAccount.retiredReason && <> Reason: {sourceAccount.retiredReason}</>}
        </div>
      )}

      {role === 'Admin' && showDataPrivacy && (
        <div id="account-personal-data-panel">
          <AccountPersonalData key={`personal-${sourceAccount.id}`} accountId={sourceAccount.id} />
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

      {alertingServers.length > 0 && (
        <div
          className="card"
          role="status"
          data-testid="account-server-alert-banner"
          style={{ marginBottom: 12 }}
        >
          <div className="card-header" style={{ padding: '10px 14px' }}>
            <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
              <AlertTriangle size={16} aria-hidden="true" />
              <strong>
                Hosted Server Health Alert ({alertingServers.length})
              </strong>
            </div>
            <Link className="btn btn-sm" to={`/estate-health?server=${encodeURIComponent(alertingServers[0].server.id)}`}>
              Open Estate Health
            </Link>
          </div>
          <div className="card-body" style={{ padding: '10px 14px', display: 'grid', gap: 8 }}>
            {alertingServers.map(({ server, rag, issues }) => (
              <div
                key={server.id}
                style={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', justifyContent: 'space-between', gap: 8 }}
              >
                <div style={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 6 }}>
                  <span className={`badge ${ragBadgeClass(rag)}`}>{rag}</span>
                  <strong>{server.serverName}</strong>
                  {server.hostingType === 'SPE' ? (
                    <span className="badge badge-blue">
                      Shared {server.speEnvironment ? `SPE ${server.speEnvironment}` : 'SPE'}
                    </span>
                  ) : (
                    <span className="badge badge-gray">Dedicated</span>
                  )}
                  <span style={{ fontSize: 13, color: 'var(--text-secondary)' }}>
                    {issues.length > 0 ? issues.join(' · ') : 'Health alert reported'}
                  </span>
                </div>
                <Link className="table-link" to={`/estate-health?server=${encodeURIComponent(server.id)}`}>
                  View server
                </Link>
              </div>
            ))}
          </div>
        </div>
      )}

      {/* ORBIT's technical health and engagement, on every tab */}
      <OrbitIndicatorsCard data={orbitIndicators} />

      {/* Record Tabs */}
      <div className="tabs">
        <button
          className={`tab-btn ${tab === 'summary' ? 'active' : ''}`}
          onClick={() => setTab('summary')}
        >
          Summary
        </button>
        <button
          className={`tab-btn ${tab === 'plan' ? 'active' : ''}`}
          onClick={() => setTab('plan')}
        >
          Plan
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
          className={`tab-btn ${tab === 'snowslm' ? 'active' : ''}`}
          onClick={() => setTab('snowslm')}
        >
          Snow SLM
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

      <Suspense fallback={<PageSkeleton />}>
        {tab === 'timeline' && (
          <AccountTimeline key={`${sourceAccount.id}-${activityVersion}`} accountId={sourceAccount.id} hotHistory={hotHistory} onOpenTab={setTab} />
        )}

        {tab === 'plan' && (
          <div style={{ display: 'grid', gap: 16 }}>
            <AccountPlanCard key={sourceAccount.id} accountId={sourceAccount.id} accountName={sourceAccount.name} />
            <SavingsLedgerCard key={`savings-${sourceAccount.id}`} accountId={sourceAccount.id} />
            <AccountPlaybooksCard key={`playbooks-${sourceAccount.id}`} accountId={sourceAccount.id} />
            <VendorAuditsCard key={`audits-${sourceAccount.id}`} accountId={sourceAccount.id} />
          </div>
        )}

        {tab === 'summary' && (
          <AccountSummaryTab
            account={sourceAccount}
            draft={draft}
            patch={patch}
            canWrite={canWrite}
            canBulkEdit={can('bulk:data')}
            contactTable={contactTable}
            activityVersion={activityVersion}
            onHotChange={setHotDialog}
            onOpenTab={setTab}
            onAddContact={startNewContact}
            onEditContact={(c) => setEditingContact({ ...c })}
          />
        )}

        {tab === 'renewals' && (
          <AccountRenewalsTab
            accountId={sourceAccount.id}
            renewals={myRenewals}
            products={myProducts}
            canWrite={canWrite}
            onNew={() => setEditingRenewal(newRenewal(sourceAccount, draft, myProducts))}
            onEdit={setEditingRenewal}
            onOpenTab={setTab}
          />
        )}

        {tab === 'products' && (
          <AccountProductsTab table={productTable} products={tabProducts} platforms={customerPlatforms(sourceAccount)} renewals={myRenewals} canWrite={canWrite} onNew={startNewProduct} onEnd={(x) => void handleEndProduct(x)} />
        )}

        {tab === 'consultancy' && (
          <div style={{ display: 'grid', gap: 16 }}>
            <ContractHoursCard key={`hours-${sourceAccount.id}`} accountId={sourceAccount.id} />
            <AccountConsultancyTab
              table={projectTable}
              newHref={can('consultancy:write') ? `/consultancy?new=1&account=${encodeURIComponent(sourceAccount.id)}` : undefined}
            />
          </div>
        )}

        {tab === 'intelligence' && (
          <AccountIntelligenceTab
            accountId={sourceAccount.id}
            draft={draft}
            patch={patch}
            canWrite={canWrite}
          />
        )}

        {/* Snow Atlas: the latest reading the automation engine stored */}
        {tab === 'snowatlas' && <SnowAtlasCard data={snowAtlas} />}

        {/* Snow License Manager (SLM / SPE): the latest reading the automation engine stored */}
        {tab === 'snowslm' && <SnowSlmCard data={snowSlm} />}

        {tab === 'documents' && (
          <AccountDocumentsTab
            table={docTable}
            newHref={can('documents:write') ? `/documents?new=1&account=${encodeURIComponent(sourceAccount.id)}` : undefined}
          />
        )}

        {tab === 'cases' && <AccountCasesTab cases={accountCases} accountId={sourceAccount.id} />}

        {tab === 'hot' && (draft.isHotCustomer || hotHistory.length > 0) && (
          <AccountHotTab account={sourceAccount} draft={draft} patch={patch} canWrite={canWrite} hotHistory={hotHistory} />
        )}
      </Suspense>

      <Suspense fallback={null}>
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

        {editingRenewal && (
          <RenewalDrawer
            renewal={editingRenewal}
            onChange={setEditingRenewal}
            products={myProducts}
            onSubmit={handleSaveRenewal}
            onClose={() => setEditingRenewal(null)}
          />
        )}

        {editingContact && (
          <ContactDrawer
            contact={editingContact}
            onChange={setEditingContact}
            canWrite={canWrite}
            onSubmit={handleSaveContact}
            onRemove={() => void handleRemoveContact()}
            onClose={() => setEditingContact(null)}
          />
        )}

        {addingProduct && (
          <ProductDrawer
            product={addingProduct}
            onChange={setAddingProduct}
            catalog={productCatalog}
            catalogError={catalogError}
            platforms={customerPlatforms(sourceAccount)}
            addedNames={myProducts.filter((x) => !x.endedAt).map((x) => x.productName)}
            onSubmit={handleSaveProduct}
            onClose={() => setAddingProduct(null)}
          />
        )}

        {draftModalOpen && (
          <EmailDraftModal
            accountId={sourceAccount.id}
            context={{
              customerName: draft.name,
              platform: draft.platform,
              contactName: draftContact?.fullName,
              date: localDate(),
            }}
            onSent={() => setActivityVersion((v) => v + 1)}
            onClose={() => setDraftModalOpen(false)}
          />
        )}
      </Suspense>
    </div>
  );
};
