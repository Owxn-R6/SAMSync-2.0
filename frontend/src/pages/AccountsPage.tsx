import { customerPlatforms } from '../data/productPlatforms';
import React, { useEffect, useMemo, useState } from 'react';
import { useListState } from '../hooks/useListState';
import { Link, useNavigate } from 'react-router-dom';
import { Building2, Plus, Search, X } from 'lucide-react';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { TableColumn } from '../utils/tableControls';
import { useRole } from '../auth/RoleContext';
import { useOpenFromLink } from '../hooks/useOpenFromLink';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { MAX_HOT_TEXT_LENGTH } from '../data/hotCustomers';
import { useToast } from '../context/ToastContext';
import { BILLING_SCHEDULES, PLATFORMS, allPlatforms, locationAfterPlatformChange, locationsFor, platformSummary } from '../data/accountFieldOptions';
import { ACCOUNT_STATUS_FILTERS, AccountStatusFilter, matchesStatus, retiredSummary } from '../data/accountStatus';
import { Account } from '../types';
import { SavedViews } from '../components/SavedViews';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { NO_TOUCH_DAYS, noTouchSince } from '../data/activities';
import { MineToggle } from '../components/MineToggle';
import { isMyAccount, useMe } from '../data/mine';
import { HealthDot } from '../components/HealthDot';
import { BulkCheckboxCell, BulkEditBar } from '../components/BulkEditBar';
import { useAccountHealth } from '../components/accountHealth';
import { LitBar } from '../components/LitBar';
import { openCaseCounts } from '../data/openCaseCounts';
import { Combobox } from '../components/Combobox';
import { OverduePlanEntry, overdueQbrAccounts } from '../data/accountPlans';
import { formatDate } from '../utils/localDate';

const accountColumns = (openCases: Map<string, number>): TableColumn<Account>[] => [
  { key: 'name', label: 'Customer Name', value: (a) => a.name },
  // Every platform, so the column's filter matches any of them; the cell shows the main one and how many more
  { key: 'platform', label: 'Platform', value: (a) => allPlatforms(a).map((p) => p.platform).join(', ') },
  { key: 'location', label: 'Platform Location', value: (a) => a.platformLocation },
  { key: 'renewalDate', label: 'Renewal Date', value: (a) => a.renewalDate, type: 'date' },
  { key: 'itxm', label: 'ITXM Specialist', value: (a) => a.itxmSpecialist },
  { key: 'managed', label: 'Managed Service', value: (a) => a.isManagedService },
  { key: 'analyst', label: 'Analyst Aligned', value: (a) => a.intelligenceAnalyst },
  { key: 'owner', label: 'Support Owner', value: (a) => a.samSupportOwner },
  { key: 'openCases', label: 'Open Cases', value: (a) => openCases.get(a.id) ?? 0, type: 'number' },
  { key: 'hot', label: 'HOT', value: (a) => (a.isHotCustomer ? 'HOT' : '') },
];

export const AccountsPage: React.FC = () => {
  const { can, role, user } = useRole();
  const { accounts, renewals, cases, addAccount } = useSamSyncData();
  const openCases = useMemo(() => openCaseCounts(cases), [cases]);
  const health = useAccountHealth(role);
  const { showToast } = useToast();
  const bulk = can('bulk:data');
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const navigate = useNavigate();

  const [search, setSearch] = useListState('accounts.search', '');
  const [platformFilter, setPlatformFilter] = useListState('accounts.platformFilter', 'All');
  // Retired customers (left the service, data kept for reporting) are hidden unless asked for.
  const [statusFilter, setStatusFilter] = useListState<AccountStatusFilter>('accounts.statusFilter', 'active');

  // Account id to latest activity date. Null until loaded, so the filter can't call every account untouched.
  const [lastTouch, setLastTouch] = useState<Record<string, string> | null>(null);
  const [noTouchDays, setNoTouchDays] = useListState('accounts.noTouchDays', 0);
  const reconnects = useReconnectCount();
  useEffect(() => {
    apiJson<Record<string, string>>('/activities/last-touch', role)
      .then(setLastTouch)
      .catch(() => setLastTouch(null));
  }, [role, reconnects]);
  // Issue #179: accounts whose QBR is overdue. Null until loaded, so the filter is off rather than empty
  const [qbrOverdue, setQbrOverdue] = useState<Set<string> | null>(null);
  const [overdueQbrOnly, setOverdueQbrOnly] = useListState('accounts.overdueQbrOnly', false);
  useEffect(() => {
    apiJson<OverduePlanEntry[]>('/account-plans/overdue', role)
      .then((rows) => setQbrOverdue(overdueQbrAccounts(rows)))
      .catch(() => setQbrOverdue(null));
  }, [role, reconnects]);
  // Health is ORBIT's score. It sorts by number, so ascending puts Red first; the filter matches the words, e.g. "red" or "not scored"
  const columns = useMemo<TableColumn<Account>[]>(
    () => [
      ...accountColumns(openCases),
      { key: 'lastTouch', label: 'Last Touch', value: (a) => lastTouch?.[a.id], type: 'date' },
      {
        key: 'health',
        label: 'Health',
        type: 'number',
        value: (a) => health[a.id]?.score ?? undefined,
        filterValue: (a) => (health[a.id] ? (health[a.id].rag ? `${health[a.id].rag} ${health[a.id].score}` : 'Not scored') : ''),
      },
    ],
    [openCases, lastTouch, health]
  );
  const [mineOnly, setMineOnly] = useListState('accounts.mineOnly', false);
  const me = useMe();

  const [showCreate, setShowCreate] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState('');

  const [newName, setNewName] = useState('');
  const [newType, setNewType] = useState<Account['customerType']>('Platform');
  const [newPlatform, setNewPlatform] = useState<string>(PLATFORMS[0]);
  const [newLocation, setNewLocation] = useState<string>(locationsFor(PLATFORMS[0])[0] ?? '');
  // Starts empty: a new account has no device count until someone fills it in (issue #435)
  const [newDevices, setNewDevices] = useState('');
  const [newHot, setNewHot] = useState(false);
  const [newHotReason, setNewHotReason] = useState('');

  useEffect(() => {
    if (!showCreate) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setShowCreate(false);
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [showCreate]);

  // /accounts?new=1#Name opens the form with the name filled in
  useOpenFromLink(
    () => can('accounts:write'),
    ({ name }) => {
      setNewName(name);
      setSubmitError('');
      setShowCreate(true);
    }
  );

  const platforms = ['All', ...Array.from(new Set(accounts.flatMap(customerPlatforms)))];

  const hasFilters =
    search.trim() !== '' || platformFilter !== 'All' || statusFilter !== 'active' || noTouchDays !== 0 || mineOnly || overdueQbrOnly;
  const activeAccounts = accounts.filter((a) => !a.isRetired);
  const retiredCount = accounts.length - activeAccounts.length;
  const clearFilters = () => {
    setSearch('');
    setPlatformFilter('All');
    setStatusFilter('active');
    setNoTouchDays(0);
    setMineOnly(false);
    setOverdueQbrOnly(false);
  };

  const filtered = accounts
    .filter((a) => {
      const matchesSearch =
        a.name.toLowerCase().includes(search.toLowerCase()) ||
        (a.serviceNowId ?? '').toLowerCase().includes(search.toLowerCase());
      const matchesPlatform = platformFilter === 'All' || customerPlatforms(a).includes(platformFilter);
      const matchesTouch = !noTouchDays || !lastTouch || noTouchSince(lastTouch[a.id], noTouchDays);
      const matchesMine = !mineOnly || isMyAccount(me, a);
      const matchesQbr = !overdueQbrOnly || !qbrOverdue || qbrOverdue.has(a.id);
      return matchesSearch && matchesPlatform && matchesStatus(a, statusFilter) && matchesTouch && matchesMine && matchesQbr;
    });

  const table = useTableControls(filtered, columns, { key: 'name', direction: 'asc' }, 'accounts', { viewKey: 'accounts', userKey: user?.id ?? role });

  const accountCell = (key: string, acc: Account): React.ReactNode => {
    switch (key) {
      case 'name':
        return (
          <td key={key} className="cell-name">
            <Link to={`/accounts/${acc.id}`} className="table-link">
              {acc.name}
            </Link>
            {acc.isRetired && (
              <span className="badge badge-gray" style={{ marginLeft: 6 }} title={retiredSummary(acc)}>
                Retired
              </span>
            )}
          </td>
        );
      case 'platform':
        return (
          <td key={key} title={customerPlatforms(acc).join(', ')}>
            {platformSummary(acc)}
          </td>
        );
      case 'location':
        return <td key={key}>{acc.platformLocation}</td>;
      case 'renewalDate':
        return <td key={key} className="mono-id">{formatDate(acc.renewalDate)}</td>;
      case 'itxm':
        return <td key={key}>{acc.itxmSpecialist}</td>;
      case 'managed':
        return (
          <td key={key} style={{ color: acc.isManagedService ? 'var(--text)' : 'var(--muted)' }}>
            {acc.isManagedService ? 'Yes' : '—'}
          </td>
        );
      case 'analyst':
        return <td key={key}>{acc.intelligenceAnalyst}</td>;
      case 'owner':
        return <td key={key}>{acc.samSupportOwner}</td>;
      case 'openCases':
        return (
          <td key={key}>
            {openCases.get(acc.id) ? (
              <Link to={`/accounts/${acc.id}`} className="table-link">
                {openCases.get(acc.id)}
              </Link>
            ) : (
              <span style={{ color: 'var(--muted)' }}>0</span>
            )}
          </td>
        );
      case 'hot':
        return (
          <td key={key}>
            {acc.isHotCustomer ? (
              <span className="status-inline">
                <span className="status-dot dot-red" aria-hidden="true" />
                <span>HOT</span>
              </span>
            ) : (
              <span style={{ color: 'var(--muted)' }}>—</span>
            )}
          </td>
        );
      case 'lastTouch':
        return <td key={key} className="mono-id">{formatDate(lastTouch?.[acc.id])}</td>;
      case 'health':
        return (
          <td key={key}>
            {health[acc.id] ? (
              <HealthDot health={health[acc.id]} />
            ) : (
              <span style={{ color: 'var(--muted)' }}>—</span>
            )}
          </td>
        );
      default:
        return <td key={key} />;
    }
  };

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!newName.trim() || submitting || (newHot && !newHotReason.trim())) return;

    setSubmitting(true);
    setSubmitError('');
    try {
      const id = `acc-${Date.now()}`;
      const payload: Account = {
        id,
        name: newName.trim(),
        customerType: newType,
        platform: newPlatform,
        platformLocation: locationAfterPlatformChange(newPlatform, newLocation),
        isManagedService: false, // set by adding the SAM Intelligence product
        managedServiceType: undefined,
        deviceCount: newDevices.trim() === '' ? null : Math.max(0, Number(newDevices) || 0),
        isHotCustomer: newHot,
        hotReason: newHot ? newHotReason.trim() : undefined,
        hotEscalationLevel: undefined,
        // A new account starts with its people empty; they're set on the account once it exists.
        samSupportOwner: '',
        intelligenceAnalyst: '',
        l3Escalation: '',
        itxmSpecialist: '',
        accountManager: '',
        billingSchedule: BILLING_SCHEDULES[0],
        vendors: '',
        includeAmsInReports: false,
        enableTier2Uploads: false,
        archiveMachines: false,
        saasReporting: false,
      };

      const created = await addAccount(payload);
      setNewName('');
      setNewDevices('');
      setNewHot(false);
      setNewHotReason('');
      setShowCreate(false);
      showToast(`Created customer "${created.name}"`);
      navigate(`/accounts/${created.id}`);
    } catch (err) {
      setSubmitError(err instanceof Error ? err.message : 'Unable to create customer.');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Customers</h1>
          <p className="page-desc">
            Select a customer to manage summary details, timeline, renewals, products, and documents
          </p>
        </div>
        <button
          type="button"
          className="btn btn-primary"
          disabled={!can('accounts:write')}
          title={can('accounts:write') ? 'Create a new customer' : 'Read-only for current role'}
          onClick={() => {
            setSubmitError('');
            setShowCreate(true);
          }}
        >
          <Plus size={16} strokeWidth={1.5} aria-hidden="true" />
          <span>New customer</span>
        </button>
      </div>

      <div className="kpi-grid kpi-compact">
        <div className="kpi-card">
          <div className="kpi-label">Active Customers</div>
          <div className="kpi-value">{activeAccounts.length}</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Managed Service</div>
          <div className="kpi-value">{activeAccounts.filter((a) => a.isManagedService).length}</div>
          <LitBar value={activeAccounts.filter((a) => a.isManagedService).length} total={activeAccounts.length} />
          <div className="kpi-sub">Of {activeAccounts.length} active</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">HOT Customers</div>
          <div className="kpi-value">{activeAccounts.filter((a) => a.isHotCustomer).length}</div>
          <LitBar value={activeAccounts.filter((a) => a.isHotCustomer).length} total={activeAccounts.length} />
          <div className="kpi-sub">Of {activeAccounts.length} active</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Tracked Renewals</div>
          <div className="kpi-value">{renewals.length}</div>
        </div>
      </div>

      <div className="card">
        <div className="card-body">
          <div className="toolbar">
            <div className="toolbar-left">
              <div className="search-box">
                <Search size={16} strokeWidth={1.5} aria-hidden="true" />
                <input
                  className="input"
                  aria-label="Search customers by name or ServiceNow ID"
                  placeholder="Search customers"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>
              <Combobox
                className="select"
                aria-label="Filter customers by platform"
                value={platformFilter}
                onChange={(e) => setPlatformFilter(e.target.value)}
              >
                {platforms.map((p) => (
                  <option key={p} value={p}>
                    Platform: {p}
                  </option>
                ))}
              </Combobox>
              <Combobox
                className="select"
                aria-label="Filter customers by status"
                value={statusFilter}
                onChange={(e) => setStatusFilter(e.target.value as AccountStatusFilter)}
              >
                {ACCOUNT_STATUS_FILTERS.map((f) => (
                  <option key={f.value} value={f.value}>
                    Status: {f.label}
                    {f.value === 'retired' ? ` (${retiredCount})` : ''}
                  </option>
                ))}
              </Combobox>
              <Combobox
                className="select"
                aria-label="Filter customers by last touch"
                disabled={!lastTouch}
                value={noTouchDays}
                onChange={(e) => setNoTouchDays(Number(e.target.value))}
              >
                <option value={0}>Last touch: Any</option>
                {NO_TOUCH_DAYS.map((d) => (
                  <option key={d} value={d}>
                    No touch in {d} days
                  </option>
                ))}
              </Combobox>
              <FiltersToggle table={table} />
              <MineToggle id="my-accounts" label="My customers" checked={mineOnly} onChange={setMineOnly} />
              {qbrOverdue && <MineToggle id="overdue-qbr" label="Overdue QBR" checked={overdueQbrOnly} onChange={setOverdueQbrOnly} />}
              <SavedViews
                page="accounts"
                current={{ search, platformFilter, statusFilter, noTouchDays, mineOnly, overdueQbrOnly, columns: table.filters, sort: table.sort }}
                onApply={(v) => {
                  setSearch(v.search);
                  setPlatformFilter(v.platformFilter);
                  setStatusFilter(v.statusFilter);
                  setNoTouchDays(v.noTouchDays ?? 0);
                  setMineOnly(v.mineOnly ?? false);
                  setOverdueQbrOnly(v.overdueQbrOnly ?? false);
                  table.restore(v.columns, v.sort);
                }}
              />
              {hasFilters && (
                <button
                  type="button"
                  className="btn"
                  onClick={clearFilters}
                >
                  Clear filters
                </button>
              )}
            </div>
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
              Showing {table.rows.length} of {accounts.length} customers
            </span>
          </div>

          {bulk && (
            <BulkEditBar recordType="accounts" noun="customers" shownIds={table.rows.map((a) => a.id)} selected={selected} onSelect={setSelected} />
          )}
          {filtered.length === 0 ? (
            <div className="empty-state">
              <Building2 size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
              <p>{accounts.length === 0 ? 'No customers yet.' : 'No customers match your current search or filters.'}</p>
              {hasFilters && (
                <button
                  type="button"
                  className="btn"
                  onClick={clearFilters}
                >
                  Clear filters
                </button>
              )}
            </div>
          ) : (
            <div className="table-wrap">
              <table className="data-table">
                <SortFilterHead table={table} trailingCells={bulk ? 1 : 0} />
                <tbody>
                  {table.rows.map((acc) => (
                    <tr key={acc.id}>
                      {table.columns.map((c) => accountCell(c.key, acc))}
                      {bulk && <BulkCheckboxCell id={acc.id} label={acc.name} selected={selected} onSelect={setSelected} />}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      </div>

      {showCreate && (
        <div className="overlay-center" data-dismiss onClick={() => setShowCreate(false)}>
          <div
            className="modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="create-account-title"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="modal-header">
              <h3 id="create-account-title">New Customer</h3>
              <button
                type="button"
                className="btn-icon"
                aria-label="Close modal"
                onClick={() => setShowCreate(false)}
              >
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleCreate}>
              <div className="modal-body">
                {submitError && (
                  <div className="alert-error" role="alert">
                    {submitError}
                  </div>
                )}
                <div className="form-grid">
                  <div className="form-group full">
                    <label htmlFor="new-acc-name">Customer Name *</label>
                    <input
                      id="new-acc-name"
                      className="input"
                      required
                      value={newName}
                      onChange={(e) => setNewName(e.target.value)}
                      placeholder="e.g. Acme Financial Services"
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-acc-type">Customer Type</label>
                    <Combobox
                      id="new-acc-type"
                      className="select"
                      value={newType}
                      onChange={(e) => setNewType(e.target.value as Account['customerType'])}
                    >
                      <option value="Platform">Platform</option>
                      <option value="Intelligence">Intelligence</option>
                      <option value="Consultancy only">Consultancy only</option>
                    </Combobox>
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-acc-platform">Platform</label>
                    <Combobox
                      id="new-acc-platform"
                      className="select"
                      value={newPlatform}
                      onChange={(e) => {
                        setNewPlatform(e.target.value);
                        setNewLocation(locationsFor(e.target.value)[0] ?? '');
                      }}
                    >
                      {PLATFORMS.map((p) => (
                        <option key={p} value={p}>
                          {p}
                        </option>
                      ))}
                    </Combobox>
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-acc-location">Platform Location</label>
                    <Combobox
                      id="new-acc-location"
                      className="select"
                      disabled={locationsFor(newPlatform).length === 0}
                      value={newLocation}
                      onChange={(e) => setNewLocation(e.target.value)}
                    >
                      {locationsFor(newPlatform).length === 0 && <option value="">Not applicable</option>}
                      {locationsFor(newPlatform).map((l) => (
                        <option key={l} value={l}>
                          {l}
                        </option>
                      ))}
                    </Combobox>
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-acc-devices">Device Count</label>
                    <input
                      id="new-acc-devices"
                      className="input"
                      type="number"
                      min={0}
                      value={newDevices}
                      onChange={(e) => setNewDevices(e.target.value)}
                    />
                  </div>
                  <div className="form-group full">
                    <label htmlFor="new-acc-hot" style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <input
                        id="new-acc-hot"
                        type="checkbox"
                        checked={newHot}
                        onChange={(e) => setNewHot(e.target.checked)}
                      />
                      Flag as HOT Customer
                    </label>
                  </div>
                  {newHot && (
                    <div className="form-group full">
                      <label htmlFor="new-acc-hot-reason">Why is this customer HOT?</label>
                      <textarea
                        id="new-acc-hot-reason"
                        className="input"
                        rows={2}
                        required
                        maxLength={MAX_HOT_TEXT_LENGTH}
                        value={newHotReason}
                        onChange={(e) => setNewHotReason(e.target.value)}
                      />
                    </div>
                  )}
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setShowCreate(false)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary" disabled={submitting}>
                  {submitting ? 'Creating...' : 'Create & Open'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
