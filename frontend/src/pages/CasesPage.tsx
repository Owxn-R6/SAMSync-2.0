import React, { useEffect, useState } from 'react';
import { useListState } from '../hooks/useListState';
import { Link } from 'react-router-dom';
import { Search, Ticket } from 'lucide-react';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { caseCategory, caseLastUpdated, caseRaisedVia, caseListColumns, caseNextAction, casePriorityTone, isClosedState, isUnmappedServiceNowCase } from '../data/caseColumns';
import { VendorRef } from '../components/VendorRef';
import { formatTableDate } from '../utils/tableControls';
import { SavedViews } from '../components/SavedViews';
import { ClosedCasesRow } from '../components/ClosedCasesRow';
import { SupportCase } from '../types';
import { MineToggle } from '../components/MineToggle';
import { isMyCase, useMe } from '../data/mine';
import { useShowVendorCases } from '../data/vendorCases';
import { useRole } from '../auth/RoleContext';
import { BulkCheckboxCell, BulkEditBar } from '../components/BulkEditBar';
import { CaseAssigneeCell, CaseStateCell } from '../components/CaseInline';
import { caseSync } from '../data/caseSync';
import { useDrill } from '../hooks/useDrill';

export const CasesPage: React.FC = () => {
  const { cases, loadClosedCases, allCasesLoaded } = useSamSyncData();
  const [search, setSearch] = useListState('cases.search', '');
  const [showClosed, setShowClosed] = useListState('cases.showClosed', false);
  const [showVendor, setShowVendor] = useShowVendorCases();

  const [mineOnly, setMineOnly] = useListState('cases.mineOnly', false);
  const { can, role, user } = useRole();
  const bulk = can('bulk:data');
  const canWrite = can('cases:write');
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const me = useMe();
  // Issue #693: one synced case in the selection is enough to lock a field its sync owns.
  const owned = cases.filter((c) => selected.has(c.id)).map(caseSync);
  const lockedFields = {
    state: owned.some((o) => o.state) ? (owned.some((o) => o.assignee) ? 'Managed in ServiceNow' : 'Managed by Flexera') : undefined,
    assignedUserId: owned.some((o) => o.assignee) ? 'Managed in ServiceNow' : undefined,
  };

  useEffect(() => {
    if (showClosed) void loadClosedCases().catch(() => {});
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per tick, not on every context change
  }, [showClosed]);

  // Every case the other filters let through, closed or not, so hidden closed cases can be counted.
  const matchingAny = cases.filter((c) => {
    const matchesText =
      c.caseNumber.toLowerCase().includes(search.toLowerCase()) ||
      c.accountName.toLowerCase().includes(search.toLowerCase()) ||
      c.shortDescription.toLowerCase().includes(search.toLowerCase());
    return matchesText && (!mineOnly || isMyCase(me, c));
  });
  const matching = showVendor ? matchingAny : matchingAny.filter((c) => !c.isVendorCase);
  const vendorHiddenShown = showVendor ? 0 : matchingAny.filter((c) => c.isVendorCase && (showClosed || c.isActive)).length;
  const filtered = matching.filter((c) => showClosed || c.isActive);
  const closedHidden = (unmapped: boolean) =>
    showClosed ? 0 : matching.filter((c) => !c.isActive && isUnmappedServiceNowCase(c) === unmapped).length;
  const mapped = filtered.filter((c) => !isUnmappedServiceNowCase(c));
  const notMapped = filtered.filter(isUnmappedServiceNowCase);
  const table = useTableControls(mapped, caseListColumns, null, 'cases', { viewKey: 'cases', userKey: user?.id ?? role });
  // Its own listKey, so the two tables don't overwrite each other's remembered sort and filters
  const notMappedTable = useTableControls(notMapped, table.columns, null, 'cases-unmapped');
  const hasFilters = search.trim() !== '' || showClosed || mineOnly || showVendor || table.isFiltered || notMappedTable.isFiltered;
  const clearFilters = () => {
    setSearch('');
    setShowClosed(false);
    setMineOnly(false);
    setShowVendor(false);
    table.restore({}, table.sort);
    notMappedTable.restore({}, notMappedTable.sort);
  };
  // Home's "Open support cases": open, mapped, not vendor
  useDrill((mine) => {
    setSearch('');
    setShowClosed(false);
    setShowVendor(false, false);
    setMineOnly(mine);
    table.restore({}, table.sort);
  });
  const mappedTotal = cases.filter((c) => !isUnmappedServiceNowCase(c)).length;
  const showClosedRow = (unmapped: boolean) => (
    <ClosedCasesRow recentOnly={!allCasesLoaded} count={closedHidden(unmapped)} colSpan={table.columns.length + (bulk ? 1 : 0)} onShow={() => setShowClosed(true)} />
  );

  const caseCell = (key: string, c: SupportCase): React.ReactNode => {
    switch (key) {
      case 'caseNumber':
        return (
          <td key={key}>
            <Link to={`/cases/${c.id}`} className="table-link">
              {c.caseNumber}
            </Link>
            {c.isVendorCase && (
              <span className="badge badge-amber" style={{ marginLeft: 6 }} title="Vendor case">
                Vendor
              </span>
            )}
          </td>
        );
      case 'customer':
        return (
          <td key={key} className="cell-name">
            {isUnmappedServiceNowCase(c) ? <span style={{ color: 'var(--muted)' }}>Not mapped</span> : c.accountName}
          </td>
        );
      case 'customerRef':
        return (
          <td key={key}>
            {(c.customerReference?.trim() || c.isVendorCase || !!c.linkedCaseIds?.length) && <VendorRef supportCase={c} cases={cases} />}
          </td>
        );
      case 'contact':
        return <td key={key}>{c.contactName}</td>;
      case 'description':
        return <td key={key}>{c.shortDescription}</td>;
      case 'assigned':
        return (
          <td key={key}>
            <CaseAssigneeCell supportCase={c} canWrite={canWrite} />
          </td>
        );
      case 'state':
        return (
          <td key={key}>
            <CaseStateCell supportCase={c} canWrite={canWrite} />
            {!c.isActive && !isClosedState(c.state) && (
              <span className="badge badge-gray" style={{ marginLeft: 6 }}>
                Closed
              </span>
            )}
          </td>
        );
      case 'priority':
        return (
          <td key={key}>
            <span className={`badge badge-${casePriorityTone(c.priority)}`}>{c.priority}</span>
          </td>
        );
      case 'raisedVia':
        return <td key={key}>{caseRaisedVia(c)}</td>;
      case 'category':
        return <td key={key}>{caseCategory(c)}</td>;
      case 'nextAction':
        return <td key={key} className="ai-next-action" title={caseNextAction(c)}>{caseNextAction(c)}</td>;
      case 'created':
        return <td key={key}>{formatTableDate(c.openedAt)}</td>;
      case 'updated':
        return <td key={key} title={caseLastUpdated(c)}>{formatTableDate(caseLastUpdated(c))}</td>;
      default:
        return <td key={key} />;
    }
  };

  const caseRow = (c: SupportCase) => (
    <tr key={c.id}>
      {table.columns.map((col) => caseCell(col.key, c))}
      {bulk && <BulkCheckboxCell id={c.id} label={c.caseNumber} selected={selected} onSelect={setSelected} />}
    </tr>
  );

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Cases</h1>
          <p className="page-desc">
            Select any case to inspect details, priority, and assigned support ownership.
          </p>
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
                  aria-label="Search cases by number, customer, or description"
                  placeholder="Search cases"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>
              <label htmlFor="show-closed-cases" style={{ display: 'flex', alignItems: 'center', gap: 8, fontWeight: 600 }}>
                <input
                  id="show-closed-cases"
                  type="checkbox"
                  checked={showClosed}
                  onChange={(e) => setShowClosed(e.target.checked)}
                />
                Show closed cases
              </label>
              <MineToggle id="show-vendor-cases" label="Show vendor cases" checked={showVendor} onChange={setShowVendor} />
              <FiltersToggle table={table} />
              <MineToggle id="my-cases" label="Mine" checked={mineOnly} onChange={setMineOnly} />
              <SavedViews
                page="cases"
                current={{ search, showClosed, showVendor, mineOnly, columns: table.filters, sort: table.sort }}
                onApply={(v) => {
                  setSearch(v.search);
                  setShowClosed(v.showClosed ?? false);
                  // Views saved before #419 have vendorFilter instead; only "ours" hid vendor cases.
                  setShowVendor(v.showVendor ?? (v as { vendorFilter?: string }).vendorFilter !== 'ours');
                  setMineOnly(v.mineOnly ?? false);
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
              Showing {table.rows.length} of {mappedTotal} case(s)
              {vendorHiddenShown > 0 && (
                <>
                  {' · '}
                  <button type="button" className="btn btn-ghost btn-sm" onClick={() => setShowVendor(true)}>
                    {vendorHiddenShown} vendor case{vendorHiddenShown === 1 ? '' : 's'} hidden: show
                  </button>
                </>
              )}
            </span>
          </div>

          {canWrite && filtered.some((c) => caseSync(c).state) && (
            <p className="page-desc" style={{ margin: '0 0 8px' }}>
              State and assignee of ServiceNow cases, and state of Flexera cases, come from those systems, so they can't be edited here.
            </p>
          )}

          {bulk && (
            <BulkEditBar recordType="cases" noun="cases" shownIds={table.rows.map((c) => c.id)} selected={selected} onSelect={setSelected} locked={lockedFields} />
          )}
          {mapped.length === 0 && closedHidden(false) === 0 ? (
            <div className="empty-state">
              <Ticket size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
              <p>{cases.length === 0 ? 'No open support cases.' : 'No support cases match your current filter.'}</p>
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
                  {table.rows.map(caseRow)}
                  {showClosedRow(false)}
                </tbody>
              </table>
            </div>
          )}

          {notMapped.length + closedHidden(true) > 0 && (
            <details className="not-mapped-cases" style={{ marginTop: 20 }}>
              <summary style={{ cursor: 'pointer', fontWeight: 600 }}>
                Not mapped ({notMapped.length + closedHidden(true)}): ServiceNow cases whose customer isn't mapped yet
              </summary>
              <p className="page-desc" style={{ margin: '8px 0' }}>
                Map the ServiceNow account on <Link to="/mappings">ServiceNow account mappings</Link> and its cases move
                into the list above.
              </p>
              <div className="table-wrap">
                <table className="data-table">
                  <SortFilterHead table={{ ...notMappedTable, showFilters: table.showFilters || notMappedTable.isFiltered }} trailingCells={bulk ? 1 : 0} />
                  <tbody>
                    {notMappedTable.rows.map(caseRow)}
                    {showClosedRow(true)}
                  </tbody>
                </table>
              </div>
            </details>
          )}
        </div>
      </div>
    </div>
  );
};
