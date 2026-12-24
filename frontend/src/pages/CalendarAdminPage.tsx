import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import {
  CalendarCog,
  Check,
  Pencil,
  Play,
  Plus,
  RefreshCw,
  Search,
  Trash2,
  X,
} from 'lucide-react';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useOnChange } from '../components/useOnChange';
import { useToast } from '../context/ToastContext';
import {
  CalendarAnchorSource,
  CalendarCadenceType,
  CalendarRuleAccountSetting,
  CalendarRuleEventType,
  CalendarRuleWithAccounts,
  CalendarSyncResult,
  UpsertCalendarRulePayload,
} from '../types';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { TableColumn } from '../utils/tableControls';
import { Combobox } from '../components/Combobox';

function formatOffsetLabel(offsetDays: number, anchorSource: CalendarAnchorSource): string {
  const anchorLabel =
    anchorSource === 'RenewalDate'
      ? 'Renewal Date'
      : anchorSource === 'LicenseEndDate'
        ? 'License Expiry Date'
        : 'Manual Anchor';
  if (offsetDays === 0) return `On ${anchorLabel}`;
  if (offsetDays < 0) return `${Math.abs(offsetDays)} days before ${anchorLabel}`;
  return `${offsetDays} days after ${anchorLabel}`;
}

const ruleAccountColumns: TableColumn<CalendarRuleAccountSetting>[] = [
  { key: 'customer', label: 'Customer', value: (a) => a.accountName },
  { key: 'source', label: 'Source Anchor', value: (a) => a.sourceAnchorDate ?? null, type: 'date' },
  { key: 'next', label: 'Next Preplanned', value: (a) => (a.isOmitted ? null : a.nextScheduledDate ?? null), type: 'date' },
  { key: 'status', label: 'Status', value: (a) => (a.isOmitted ? 'Omitted' : a.missingAnchor ? 'Missing Anchor' : 'Active') },
  { key: 'override', label: 'Custom Anchor Override', value: (a) => a.customAnchorDate ?? null, type: 'date' },
  { key: 'omit', label: 'Omit', value: (a) => (a.isOmitted ? 'Omitted' : 'Included') },
];

export const CalendarAdminPage: React.FC = () => {
  const { role, can } = useRole();
  const { showToast } = useToast();
  const canManage = can('calendar:manage');

  const [rules, setRules] = useState<CalendarRuleWithAccounts[]>([]);
  const [selectedRuleId, setSelectedRuleId] = useState<string | null>(null);
  const [fetching, setLoading] = useState(true);
  const loading = canManage && fetching;
  const [error, setError] = useState('');
  const [syncingId, setSyncingId] = useState<string | null>(null);
  const [savingAccountId, setSavingAccountId] = useState<string | null>(null);
  const [accountSearch, setAccountSearch] = useState('');

  // Inline custom anchor drafts per accountId
  const [anchorDrafts, setAnchorDrafts] = useState<Record<string, string>>({});

  // Create / Edit Rule modal
  const [showRuleModal, setShowRuleModal] = useState(false);
  const [editingRuleId, setEditingRuleId] = useState<string | null>(null);
  const [savingRule, setSavingRule] = useState(false);
  const [formName, setFormName] = useState('');
  const [formEventType, setFormEventType] = useState<CalendarRuleEventType>('Healthcheck');
  const [formCadence, setFormCadence] = useState<CalendarCadenceType>('Annual');
  const [formCustomDays, setFormCustomDays] = useState(90);
  const [formAnchor, setFormAnchor] = useState<CalendarAnchorSource>('RenewalDate');
  const [formOffsetDays, setFormOffsetDays] = useState(-60);
  const [formHorizon, setFormHorizon] = useState(24);
  const [formDescription, setFormDescription] = useState('');
  const [formIsActive, setFormIsActive] = useState(true);

  const fetchRules = useCallback(() => {
    if (!canManage) return Promise.resolve();
    return apiJson<CalendarRuleWithAccounts[]>('/calendar/rules', role)
      .then((data) => {
        setRules(data);
        setSelectedRuleId((prev) =>
          prev && data.some((r) => r.rule.id === prev) ? prev : data[0]?.rule.id ?? null
        );
      })
      .catch((err) => setError(err instanceof Error ? err.message : 'Failed to load preplanning rules.'))
      .finally(() => setLoading(false));
  }, [canManage, role]);

  const reconnects = useReconnectCount();
  const startLoading = () => {
    setLoading(true);
    setError('');
  };
  const loadRules = () => {
    startLoading();
    return fetchRules();
  };
  useOnChange(fetchRules, startLoading);

  useEffect(() => {
    void fetchRules();
  }, [fetchRules, reconnects]);

  const selectedRuleWrap = useMemo(
    () => rules.find((r) => r.rule.id === selectedRuleId) ?? null,
    [rules, selectedRuleId]
  );

  useOnChange(selectedRuleWrap, () => {
    if (!selectedRuleWrap) return;
    const nextDrafts: Record<string, string> = {};
    for (const acc of selectedRuleWrap.accounts) {
      nextDrafts[acc.accountId] = acc.customAnchorDate ?? '';
    }
    setAnchorDrafts(nextDrafts);
  });

  const filteredAccounts = useMemo(() => {
    if (!selectedRuleWrap) return [];
    const q = accountSearch.trim().toLowerCase();
    if (!q) return selectedRuleWrap.accounts;
    return selectedRuleWrap.accounts.filter(
      (a) =>
        a.accountName.toLowerCase().includes(q) ||
        a.customerType.toLowerCase().includes(q)
    );
  }, [selectedRuleWrap, accountSearch]);

  const openCreateModal = () => {
    setEditingRuleId(null);
    setFormName('');
    setFormEventType('Healthcheck');
    setFormCadence('Annual');
    setFormCustomDays(90);
    setFormAnchor('RenewalDate');
    setFormOffsetDays(-60);
    setFormHorizon(24);
    setFormDescription('');
    setFormIsActive(true);
    setShowRuleModal(true);
  };

  const openEditModal = (wrap: CalendarRuleWithAccounts) => {
    const r = wrap.rule;
    setEditingRuleId(r.id);
    setFormName(r.name);
    setFormEventType(r.eventType);
    setFormCadence(r.cadenceType);
    setFormCustomDays(r.customIntervalDays ?? 90);
    setFormAnchor(r.anchorSource);
    setFormOffsetDays(r.offsetDays);
    setFormHorizon(r.horizonMonths);
    setFormDescription(r.description);
    setFormIsActive(r.isActive);
    setShowRuleModal(true);
  };

  const handleSaveRule = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!formName.trim() || savingRule) return;

    setSavingRule(true);
    try {
      const payload: UpsertCalendarRulePayload = {
        name: formName.trim(),
        eventType: formEventType,
        cadenceType: formCadence,
        customIntervalDays: formCadence === 'CustomDays' ? formCustomDays : null,
        anchorSource: formAnchor,
        offsetDays: Number(formOffsetDays) || 0,
        horizonMonths: Number(formHorizon) || 24,
        description: formDescription.trim(),
        isActive: formIsActive,
        autoGenerate: true,
      };

      const saved = editingRuleId
        ? await apiJson<CalendarRuleWithAccounts>(`/calendar/rules/${editingRuleId}`, role, {
            method: 'PUT',
            body: payload,
          })
        : await apiJson<CalendarRuleWithAccounts>('/calendar/rules', role, {
            method: 'POST',
            body: payload,
          });

      showToast(
        editingRuleId
          ? `Updated "${saved.rule.name}" and synced customer schedules.`
          : `Created "${saved.rule.name}" and generated preplanned events.`,
        'success'
      );
      setShowRuleModal(false);
      setSelectedRuleId(saved.rule.id);
      await loadRules();
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to save rule.', 'error');
    } finally {
      setSavingRule(false);
    }
  };

  const handleDeleteRule = async (id: string, name: string) => {
    try {
      await apiJson<void>(`/calendar/rules/${id}`, role, { method: 'DELETE' });
      showToast(`Deleted rule "${name}".`, 'success');
      await loadRules();
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to delete rule.', 'error');
    }
  };

  const handleSyncRule = async (id: string, name: string) => {
    setSyncingId(id);
    try {
      const res = await apiJson<CalendarSyncResult>(`/calendar/rules/${id}/generate`, role, {
        method: 'POST',
      });
      showToast(
        `Synced "${name}": ${res.generatedCount} events across ${res.activeAccountsCount} customer(s) (${res.omittedAccountsCount} omitted, ${res.missingAnchorCount} missing anchor).`,
        'success'
      );
      await loadRules();
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to sync rule.', 'error');
    } finally {
      setSyncingId(null);
    }
  };

  const handleToggleRuleActive = async (wrap: CalendarRuleWithAccounts) => {
    const r = wrap.rule;
    try {
      await apiJson<CalendarRuleWithAccounts>(`/calendar/rules/${r.id}`, role, {
        method: 'PUT',
        body: {
          name: r.name,
          eventType: r.eventType,
          cadenceType: r.cadenceType,
          customIntervalDays: r.customIntervalDays,
          anchorSource: r.anchorSource,
          offsetDays: r.offsetDays,
          horizonMonths: r.horizonMonths,
          description: r.description,
          isActive: !r.isActive,
          autoGenerate: true,
        } satisfies UpsertCalendarRulePayload,
      });
      showToast(`${r.name} ${!r.isActive ? 'enabled' : 'paused'}.`, 'success');
      await loadRules();
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to toggle rule.', 'error');
    }
  };

  const updateAccountSetting = async (
    acc: CalendarRuleAccountSetting,
    nextOmitted: boolean,
    nextCustomAnchor: string | null
  ) => {
    if (!selectedRuleWrap) return;
    setSavingAccountId(acc.accountId);
    try {
      await apiJson<CalendarRuleAccountSetting>(
        `/calendar/rules/${selectedRuleWrap.rule.id}/accounts/${acc.accountId}`,
        role,
        {
          method: 'PUT',
          body: {
            isOmitted: nextOmitted,
            customAnchorDate: nextCustomAnchor && nextCustomAnchor.trim() ? nextCustomAnchor.trim() : null,
            staggerOffsetDays: acc.staggerOffsetDays,
            regenerate: true,
          },
        }
      );
      showToast(
        nextOmitted
          ? `Omitted ${acc.accountName} from "${selectedRuleWrap.rule.name}".`
          : `Updated schedule for ${acc.accountName}.`,
        'success'
      );
      await loadRules();
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to update customer setting.', 'error');
    } finally {
      setSavingAccountId(null);
    }
  };

  const ruleAccountTable = useTableControls(filteredAccounts, ruleAccountColumns, null, 'preplanning');

  if (!canManage) {
    return (
      <div className="page-stack">
        <div className="card">
          <div className="card-body">
            <h2>Access Restricted</h2>
            <p style={{ color: 'var(--muted)' }}>
              Calendar Preplanning Administration requires <strong>Admin</strong> or <strong>Lead</strong> privileges.
            </p>
            <Link to="/calendar" className="btn btn-primary">
              Back to Calendar
            </Link>
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className="page-stack">
      <div className="page-header">
        <div className="page-header-text">
          <h1>
            <CalendarCog size={20} strokeWidth={1.75} style={{ verticalAlign: '-3px', marginRight: 8 }} />
            Calendar Preplanning Administration
          </h1>
          <p className="page-subtitle">
            Define recurring customer events (annual healthchecks, quarterly QBRs), stagger dates around renewal/expiry dates, and omit specific customers.
          </p>
        </div>
        <div className="header-actions">
          <button type="button" className="btn btn-primary" onClick={openCreateModal}>
            <Plus size={15} />
            New Preplanning Rule
          </button>
        </div>
      </div>

      {error && (
        <div className="alert-error" role="alert">
          {error}
        </div>
      )}

      {loading && rules.length === 0 ? (
        <div className="card">
          <div className="card-body" style={{ textAlign: 'center', padding: 40, color: 'var(--muted)' }}>
            Loading preplanning rules...
          </div>
        </div>
      ) : (
        <div className="cal-admin-layout">
          {/* Rules List */}
          <div className="card">
            <div className="card-header">
              <h2>Preplanning Rules ({rules.length})</h2>
              <button
                type="button"
                className="btn btn-ghost btn-sm"
                aria-label="Refresh rules"
                onClick={() => void loadRules()}
                disabled={loading}
              >
                <RefreshCw size={14} className={loading ? 'spin' : ''} />
              </button>
            </div>
            <div className="card-body cal-rules-list">
              {rules.map((wrap) => {
                const r = wrap.rule;
                const isSelected = r.id === selectedRuleId;
                const activeCustomers = wrap.accounts.filter((a) => !a.isOmitted && !a.missingAnchor).length;
                const omittedCustomers = wrap.accounts.filter((a) => a.isOmitted).length;

                return (
                  <div
                    key={r.id}
                    className={`cal-rule-card ${isSelected ? 'selected' : ''}`}
                    onClick={() => setSelectedRuleId(r.id)}
                  >
                    <div className="cal-rule-card-head">
                      <div>
                        <strong>{r.name}</strong>
                        <div className="cal-rule-badges">
                          <span className="badge badge-blue">{r.eventType}</span>
                          <span className="badge badge-gray">{r.cadenceType}</span>
                          <span className={`badge ${r.isActive ? 'badge-green' : 'badge-amber'}`}>
                            {r.isActive ? 'Active' : 'Paused'}
                          </span>
                        </div>
                      </div>
                    </div>

                    <div className="cal-rule-meta">
                      <span>{formatOffsetLabel(r.offsetDays, r.anchorSource)}</span>
                      <span>
                        {activeCustomers} scheduled · {omittedCustomers} omitted · {r.horizonMonths}m horizon
                      </span>
                    </div>

                    <div className="cal-rule-actions" onClick={(e) => e.stopPropagation()}>
                      <button
                        type="button"
                        className="btn btn-ghost btn-sm"
                        onClick={() => void handleSyncRule(r.id, r.name)}
                        disabled={syncingId === r.id}
                      >
                        <Play size={13} />
                        {syncingId === r.id ? 'Syncing...' : 'Sync Now'}
                      </button>
                      <button
                        type="button"
                        className="btn btn-ghost btn-sm"
                        onClick={() => void handleToggleRuleActive(wrap)}
                      >
                        {r.isActive ? 'Pause' : 'Enable'}
                      </button>
                      <button
                        type="button"
                        className="btn btn-ghost btn-sm"
                        aria-label={`Edit ${r.name}`}
                        onClick={() => openEditModal(wrap)}
                      >
                        <Pencil size={13} />
                      </button>
                      <button
                        type="button"
                        className="btn btn-ghost btn-sm"
                        aria-label={`Delete ${r.name}`}
                        onClick={() => void handleDeleteRule(r.id, r.name)}
                      >
                        <Trash2 size={13} />
                      </button>
                    </div>
                  </div>
                );
              })}
            </div>
          </div>

          {/* Selected Rule Customer Matrix */}
          <div className="card">
            <div className="card-header" style={{ flexWrap: 'wrap', gap: 12 }}>
              <div>
                <h2>
                  {selectedRuleWrap
                    ? `Customer Schedule & Omissions — ${selectedRuleWrap.rule.name}`
                    : 'Select a Rule'}
                </h2>
                {selectedRuleWrap && (
                  <p style={{ margin: '4px 0 0', fontSize: 12.5, color: 'var(--muted)' }}>
                    {formatOffsetLabel(selectedRuleWrap.rule.offsetDays, selectedRuleWrap.rule.anchorSource)}. Omit customers or set custom anchor dates where needed.
                  </p>
                )}
              </div>
              <FiltersToggle table={ruleAccountTable} />
              <div className="search-input-wrap" style={{ minWidth: 220 }}>
                <Search size={14} aria-hidden="true" />
                <input aria-label="Search accounts"
                  className="input"
                  value={accountSearch}
                  onChange={(e) => setAccountSearch(e.target.value)}
                  placeholder="Filter customers..."
                />
              </div>
            </div>

            {selectedRuleWrap ? (
              <div className="table-wrap">
                <table className="data-table">
                  <SortFilterHead table={ruleAccountTable} />
                  <tbody>
                    {ruleAccountTable.rows.map((acc) => {
                      const busy = savingAccountId === acc.accountId;
                      const draftVal = anchorDrafts[acc.accountId] ?? '';
                      return (
                        <tr key={acc.accountId} style={{ opacity: acc.isOmitted ? 0.68 : 1 }}>
                          <td className="cell-name">
                            <Link to={`/accounts/${acc.accountId}`} className="table-link">
                              {acc.accountName}
                            </Link>
                            <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>{acc.customerType}</div>
                          </td>
                          <td className="mono-id">
                            {acc.sourceAnchorDate ?? '—'}
                            {acc.sourceAnchorKind && (
                              <div style={{ fontSize: 11, color: 'var(--muted)' }}>{acc.sourceAnchorKind}</div>
                            )}
                          </td>
                          <td className="mono-id">
                            {acc.isOmitted ? 'Omitted' : acc.nextScheduledDate ?? '—'}
                            {acc.plannedCount > 0 && !acc.isOmitted && (
                              <div style={{ fontSize: 11, color: 'var(--muted)' }}>
                                {acc.plannedCount} occurrence(s)
                              </div>
                            )}
                          </td>
                          <td>
                            {acc.isOmitted ? (
                              <span className="badge badge-gray">Omitted</span>
                            ) : acc.missingAnchor ? (
                              <span className="badge badge-amber">Missing Anchor</span>
                            ) : (
                              <span className="badge badge-green">Active</span>
                            )}
                          </td>
                          <td>
                            <div className="cal-inline-anchor-edit">
                              <input
                                type="date"
                                className="input"
                                aria-label={`Custom anchor date for ${acc.accountName}`}
                                value={draftVal}
                                disabled={busy}
                                onChange={(e) =>
                                  setAnchorDrafts((prev) => ({
                                    ...prev,
                                    [acc.accountId]: e.target.value,
                                  }))
                                }
                              />
                              <button
                                type="button"
                                className="btn btn-ghost btn-sm"
                                title="Save custom anchor date"
                                disabled={busy}
                                onClick={() =>
                                  void updateAccountSetting(acc, acc.isOmitted, draftVal || null)
                                }
                              >
                                <Check size={14} />
                              </button>
                            </div>
                          </td>
                          <td>
                            <button
                              type="button"
                              className={`btn btn-sm ${acc.isOmitted ? 'btn-primary' : 'btn-ghost'}`}
                              disabled={busy}
                              onClick={() =>
                                void updateAccountSetting(
                                  acc,
                                  !acc.isOmitted,
                                  acc.customAnchorDate ?? null
                                )
                              }
                            >
                              {acc.isOmitted ? 'Include' : 'Omit'}
                            </button>
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            ) : (
              <div className="card-body" style={{ color: 'var(--muted)' }}>
                Create or select a preplanning rule to manage customer schedules and omissions.
              </div>
            )}
          </div>
        </div>
      )}

      {/* Create / Edit Rule Modal */}
      {showRuleModal && (
        <div className="overlay-center" data-dismiss onClick={() => setShowRuleModal(false)}>
          <div
            className="modal"
            role="dialog"
            aria-modal="true"
            aria-label={editingRuleId ? 'Edit preplanning rule' : 'Create preplanning rule'}
            onClick={(e) => e.stopPropagation()}
          >
            <div className="modal-header">
              <h3>{editingRuleId ? 'Edit Preplanning Rule' : 'New Preplanning Rule'}</h3>
              <button
                type="button"
                className="btn-icon"
                aria-label="Close modal"
                onClick={() => setShowRuleModal(false)}
              >
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleSaveRule}>
              <div className="modal-body">
                <div className="form-grid">
                  <div className="form-group full">
                    <label htmlFor="rule-name">Rule Name *</label>
                    <input
                      id="rule-name"
                      className="input"
                      value={formName}
                      onChange={(e) => setFormName(e.target.value)}
                      placeholder="e.g. Annual Healthcheck Pre-Planning"
                      required
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="rule-type">Event Type</label>
                    <Combobox
                      id="rule-type"
                      className="select"
                      value={formEventType}
                      onChange={(e) => setFormEventType(e.target.value as CalendarRuleEventType)}
                    >
                      <option value="Healthcheck">Healthcheck</option>
                      <option value="QBR">QBR</option>
                      <option value="Reminder">Reminder</option>
                      <option value="Consultancy">Consultancy</option>
                      <option value="Custom">Custom</option>
                    </Combobox>
                  </div>
                  <div className="form-group">
                    <label htmlFor="rule-cadence">Cadence</label>
                    <Combobox
                      id="rule-cadence"
                      className="select"
                      value={formCadence}
                      onChange={(e) => setFormCadence(e.target.value as CalendarCadenceType)}
                    >
                      <option value="Annual">Annual (Yearly)</option>
                      <option value="SemiAnnual">Semi-Annual (6m)</option>
                      <option value="Quarterly">Quarterly (3m)</option>
                      <option value="CustomDays">Custom Interval (Days)</option>
                    </Combobox>
                  </div>
                  {formCadence === 'CustomDays' && (
                    <div className="form-group">
                      <label htmlFor="rule-custom-days">Interval (Days)</label>
                      <input
                        id="rule-custom-days"
                        type="number"
                        min={1}
                        max={1825}
                        className="input"
                        value={formCustomDays}
                        onChange={(e) => setFormCustomDays(Number(e.target.value))}
                        required
                      />
                    </div>
                  )}
                  <div className="form-group">
                    <label htmlFor="rule-anchor">Stagger Anchor Reference</label>
                    <Combobox
                      id="rule-anchor"
                      className="select"
                      value={formAnchor}
                      onChange={(e) => setFormAnchor(e.target.value as CalendarAnchorSource)}
                    >
                      <option value="RenewalDate">Account Renewal Date</option>
                      <option value="LicenseEndDate">License Expiry Date</option>
                      <option value="Manual">Manual Per-Customer Date</option>
                    </Combobox>
                  </div>
                  <div className="form-group">
                    <label htmlFor="rule-offset">Offset Days (- before, + after)</label>
                    <input
                      id="rule-offset"
                      type="number"
                      className="input"
                      value={formOffsetDays}
                      onChange={(e) => setFormOffsetDays(Number(e.target.value))}
                    />
                    <span style={{ fontSize: 11.5, color: 'var(--muted)', marginTop: 4 }}>
                      {formatOffsetLabel(formOffsetDays, formAnchor)}
                    </span>
                  </div>
                  <div className="form-group">
                    <label htmlFor="rule-horizon">Planning Horizon (Months)</label>
                    <input
                      id="rule-horizon"
                      type="number"
                      min={1}
                      max={60}
                      className="input"
                      value={formHorizon}
                      onChange={(e) => setFormHorizon(Number(e.target.value))}
                    />
                  </div>
                  <div className="form-group full">
                    <label htmlFor="rule-desc">Description / Guidance</label>
                    <textarea
                      id="rule-desc"
                      className="textarea"
                      rows={2}
                      value={formDescription}
                      onChange={(e) => setFormDescription(e.target.value)}
                    />
                  </div>
                  <div className="form-group full">
                    <label style={{ display: 'flex', alignItems: 'center', gap: 8, cursor: 'pointer' }}>
                      <input
                        type="checkbox"
                        checked={formIsActive}
                        onChange={(e) => setFormIsActive(e.target.checked)}
                      />
                      <span>Rule active (automatically generates events across non-omitted customers)</span>
                    </label>
                  </div>
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn btn-ghost" onClick={() => setShowRuleModal(false)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary" disabled={savingRule}>
                  {savingRule ? 'Saving & Generating...' : editingRuleId ? 'Save & Sync' : 'Create & Generate'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
