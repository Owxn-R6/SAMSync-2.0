import React, { useEffect, useMemo, useState } from 'react';
import { useListState } from '../hooks/useListState';
import { useDrill } from '../hooks/useDrill';
import { LeaverFlag, TimeFlag } from '../components/ProjectFlags';
import { mayRunOutOfTime, needsNewPerson } from '../data/projectFlags';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { TasksPage } from './TasksPage';
import { Briefcase, Plus, Search, X } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useOpenFromLink } from '../hooks/useOpenFromLink';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { ConsultancyProject } from '../types';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { TableColumn, withoutCustomerPrefix } from '../utils/tableControls';
import { SavedViews } from '../components/SavedViews';
import { MineToggle } from '../components/MineToggle';
import { isMyProject, useMe } from '../data/mine';
import { LitBar } from '../components/LitBar';
import { BulkCheckboxCell, BulkEditBar } from '../components/BulkEditBar';
import { formatDate, localDate } from '../utils/localDate';
import { Combobox } from '../components/Combobox';
import { HelpTip } from '../components/HelpTip';
import { PersonPicker } from '../components/PersonPicker';
import { defaultCjt, NOBODY_FOR_CJT, personOptions } from '../data/people';
import { fetchWithFallback } from '../api/client';
import { ProjectTemplate } from '../data/projectTemplates';


const projectColumns = (showFinance: boolean): TableColumn<ConsultancyProject>[] => [
  {
    key: 'projectName',
    label: 'Project',
    value: (p) => withoutCustomerPrefix(p.projectName, p.accountName),
    filterValue: (p) => p.projectName,
  },
  { key: 'accountName', label: 'Customer', value: (p) => p.accountName },
  { key: 'consultant', label: 'Consultant', value: (p) => p.consultant },
  { key: 'cjt', label: 'CJT', value: (p) => p.cjt || 'Needs a CJT' },
  { key: 'type', label: 'Type', value: (p) => p.workType, lowPriority: true },
  { key: 'status', label: 'Status', value: (p) => p.status },
  { key: 'bookedDate', label: 'Booked', value: (p) => p.bookedDate, type: 'date' },
  { key: 'invoiced', label: 'Invoiced', value: (p) => (p.chargeable ? (p.invoiced ? 'Invoiced' : 'Pending') : 'Non-Chargeable') },
  { key: 'oref', label: 'Order Ref (OREF)', value: (p) => p.orderReference },
  ...(showFinance ? [{ key: 'revenue', label: 'Revenue', value: (p: ConsultancyProject) => p.revenue, type: 'number' as const }] : []),
];

/** Projects and their tasks, as two tabs. The tab is in the address (?tab=tasks), so it can be linked to */
export const ConsultancyPage: React.FC = () => {
  const [params, setParams] = useSearchParams();
  const tasks = params.get('tab') === 'tasks';
  return (
    <div>
      <div className="tabs" role="tablist" aria-label="Consultancy views">
        <button type="button" role="tab" aria-selected={!tasks} className={`tab-btn ${tasks ? '' : 'active'}`} onClick={() => setParams({})}>
          Projects
        </button>
        <button type="button" role="tab" aria-selected={tasks} className={`tab-btn ${tasks ? 'active' : ''}`} onClick={() => setParams({ tab: 'tasks' })}>
          Tasks
        </button>
      </div>
      {tasks ? <TasksPage /> : <ProjectsTab />}
    </div>
  );
};

const ProjectsTab: React.FC = () => {
  const { can, currentUserName, role, user } = useRole();
  const { projects, accounts, users, addProject } = useSamSyncData();
  const { showToast } = useToast();
  const navigate = useNavigate();

  const [search, setSearch] = useListState('consultancy.search', '');
  const [statusFilter, setStatusFilter] = useListState('consultancy.statusFilter', 'All');

  const [mineOnly, setMineOnly] = useListState('consultancy.mineOnly', false);
  const [flag, setFlag] = useListState('consultancy.flag', '');
  const bulk = can('bulk:data');
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const me = useMe();

  const [showCreate, setShowCreate] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState('');

  const [name, setName] = useState('');
  const [accountId, setAccountId] = useState(accounts[0]?.id ?? 'acc-001');
  const [workType, setWorkType] = useState<ConsultancyProject['workType']>('Healthcheck');
  const [hours, setHours] = useState('16');
  const [pickedCjt, setPickedCjt] = useState('');
  const cjtUserId = pickedCjt || defaultCjt(users, user?.id);
  const [chargeable, setChargeable] = useState(true);
  const [orderReference, setOrderReference] = useState('');
  const [templates, setTemplates] = useState<ProjectTemplate[]>([]);
  const [templateId, setTemplateId] = useState('');

  useEffect(() => {
    if (!showCreate) return;
    let cancelled = false;
    void fetchWithFallback<ProjectTemplate[]>('/consultancy/templates', role, [])
      .then((res) => !cancelled && setTemplates(res.data))
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [showCreate, role]);

  useEffect(() => {
    if (!showCreate) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setShowCreate(false);
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [showCreate]);

  // /consultancy?new=1&account=ID opens the form for that customer. It waits for them to load, so it never opens for somebody else
  useOpenFromLink(
    (link) => can('consultancy:write') && (!link.accountId || accounts.some((a) => a.id === link.accountId)),
    (link) => {
      if (link.accountId) setAccountId(link.accountId);
      setSubmitError('');
      setShowCreate(true);
    }
  );

  const showFinance = can('consultancy:finance');
  const chargeableProjects = projects.filter((p) => p.chargeable);
  const pendingInvoice = chargeableProjects.filter((p) => !p.invoiced);
  const hasFilters = search.trim() !== '' || statusFilter !== 'All' || mineOnly || flag !== '';
  const clearFilters = () => {
    setSearch('');
    setStatusFilter('All');
    setMineOnly(false);
    setFlag('');
  };

  const filtered = projects
    .filter((p) => {
      const matchesText =
        p.projectName.toLowerCase().includes(search.toLowerCase()) ||
        p.accountName.toLowerCase().includes(search.toLowerCase()) ||
        p.consultant.toLowerCase().includes(search.toLowerCase()) ||
        (p.cjt ?? '').toLowerCase().includes(search.toLowerCase()) ||
        p.orderReference.toLowerCase().includes(search.toLowerCase());
      const matchesStatus =
        statusFilter === 'All' || (statusFilter === 'Active' ? p.status !== 'Completed' : p.status === statusFilter);
      const matchesFlag = flag === 'people' ? needsNewPerson(p) : flag === 'time' ? mayRunOutOfTime(p) : true;
      return matchesText && matchesStatus && matchesFlag && (!mineOnly || isMyProject(me, p));
    });


  const columns = useMemo(() => projectColumns(showFinance), [showFinance]);
  const table = useTableControls(filtered, columns, { key: 'bookedDate', direction: 'desc' }, 'consultancy', { viewKey: 'consultancy', userKey: user?.id ?? role });

  // Home's "Active projects"
  useDrill((mine) => {
    setSearch('');
    setStatusFilter('Active');
    setMineOnly(mine);
    setFlag('');
    table.restore({}, table.sort);
  });

  // /consultancy?flag=people and ?flag=time, from a notification: just the flagged projects
  const [params, setParams] = useSearchParams();
  const linked = params.get('flag');
  useEffect(() => {
    if (!linked) return;
    clearFilters();
    setFlag(linked === 'people' || linked === 'time' ? linked : '');
    table.restore({}, table.sort);
    const next = new URLSearchParams(params);
    next.delete('flag');
    setParams(next, { replace: true });
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per arrival by such a link
  }, [linked]);

  const projectCell = (key: string, p: ConsultancyProject): React.ReactNode => {
    switch (key) {
      case 'projectName':
        return (
          <td key={key} className="cell-name">
            <Link to={`/consultancy/${p.id}`} className="table-link" title={p.projectName}>
              {withoutCustomerPrefix(p.projectName, p.accountName)}
            </Link>
          </td>
        );
      case 'accountName':
        return <td key={key} className="cell-name">{p.accountName}</td>;
      case 'consultant':
        return <td key={key}>{p.consultant}<LeaverFlag project={p} who="consultant" /></td>;
      case 'cjt':
        return <td key={key}>{p.cjt || 'Needs a CJT'}<LeaverFlag project={p} who="cjt" /></td>;
      case 'type':
        return <td key={key}>{p.workType}</td>;
      case 'status':
        return (
          <td key={key}>
            <span className="badge badge-blue">{p.status}</span>
            <TimeFlag project={p} />
          </td>
        );
      case 'bookedDate':
        return <td key={key}>{formatDate(p.bookedDate)}</td>;
      case 'invoiced':
        return (
          <td key={key}>
            {p.chargeable ? (
              <span className={`badge ${p.invoiced ? 'badge-green' : 'badge-amber'}`}>
                {p.invoiced ? 'Invoiced' : 'Pending'}
              </span>
            ) : (
              <span className="badge badge-gray">Non-Chargeable</span>
            )}
          </td>
        );
      case 'oref':
        return <td key={key}>{p.orderReference || '—'}</td>;
      case 'revenue':
        return <td key={key}>£{p.revenue.toLocaleString()}</td>;
      default:
        return <td key={key} />;
    }
  };

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!name.trim() || submitting) return;
    if (!cjtUserId) {
      setSubmitError('Pick the CJT who manages this project.');
      return;
    }

    setSubmitting(true);
    setSubmitError('');
    try {
      const acc = accounts.find((a) => a.id === accountId) ?? accounts[0];
      const id = `prj-${Date.now()}`;
      const cleanName = currentUserName.replace(/\s*\([^)]*\)$/, '');
      const payload: ConsultancyProject = {
        id,
        projectName: name.trim(),
        accountId: acc.id,
        accountName: acc.name,
        consultant: cleanName,
        cjtUserId,
        cjt: users.find((u) => u.id === cjtUserId)?.fullName ?? '',
        status: 'New',
        workType,
        estimatedHours: Number(hours) || 0,
        chargeable,
        invoiced: false,
        revenue: 0,
        grossProfit: 0,
        orderReference: chargeable ? orderReference.trim() : '',
        purchaseOrderReference: '',
        statementOfWorkName: '',
        bookedDate: localDate(),
        description: '',
        taskTemplateId: templateId,
      };
      const created = await addProject(payload);
      setName('');
      setOrderReference('');
      setTemplateId('');
      setPickedCjt('');
      setShowCreate(false);
      showToast(`Created project "${created.projectName}"`);
      navigate(`/consultancy/${created.id}`);
    } catch (err) {
      setSubmitError(err instanceof Error ? err.message : 'Unable to create project.');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Consultancy</h1>
          <p className="page-desc">
            Select a project to manage General details, Timeline &amp; Attachments, Consultant &amp; Order Details, Tasks, and Documents.
          </p>
        </div>
        <button
          type="button"
          className="btn btn-primary"
          disabled={!can('consultancy:write')}
          title={can('consultancy:write') ? 'Create a new consultancy project' : 'Read-only for current role'}
          onClick={() => {
            setSubmitError('');
            setShowCreate(true);
          }}
        >
          <Plus size={15} aria-hidden="true" /> New Consultancy Project
        </button>
      </div>

      <div className="kpi-grid kpi-compact">
        <div className="kpi-card">
          <div className="kpi-label">Total Projects</div>
          <div className="kpi-value">{projects.length}</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Chargeable</div>
          <div className="kpi-value">{chargeableProjects.length}</div>
          <LitBar value={chargeableProjects.length} total={projects.length} />
          <div className="kpi-sub">Of {projects.length} projects</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Pending Invoice</div>
          <div className="kpi-value">{pendingInvoice.length}</div>
          <LitBar value={pendingInvoice.length} total={chargeableProjects.length} />
          <div className="kpi-sub">Of {chargeableProjects.length} chargeable</div>
        </div>
        {showFinance && (
          <div className="kpi-card">
            <div className="kpi-label">Pipeline Revenue</div>
            <div className="kpi-value">
              £{projects.reduce((s, p) => s + p.revenue, 0).toLocaleString()}
            </div>
          </div>
        )}
      </div>

      <div className="card">
        <div className="card-body">
          <div className="toolbar">
            <div className="toolbar-left">
              <div className="search-box">
                <Search size={16} strokeWidth={1.5} aria-hidden="true" />
                <input
                  className="input"
                  aria-label="Search consultancy projects"
                  placeholder="Search projects"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>
              <Combobox
                className="select"
                aria-label="Filter projects by status"
                value={statusFilter}
                onChange={(e) => setStatusFilter(e.target.value)}
              >
                <option value="All">Status: All</option>
                <option value="Active">Not completed</option>
                <option value="New">New</option>
                <option value="In Progress">In Progress</option>
                <option value="Awaiting Sign-Off">Awaiting Sign-Off</option>
                <option value="Completed">Completed</option>
              </Combobox>
              <Combobox
                className="select"
                aria-label="Filter projects by flag"
                value={flag}
                onChange={(e) => setFlag(e.target.value)}
              >
                <option value="">Flags: All</option>
                <option value="people">Needs a new person</option>
                <option value="time">May run out of time</option>
              </Combobox>
              <FiltersToggle table={table} />
              <MineToggle id="my-projects" label="Mine" checked={mineOnly} onChange={setMineOnly} />
              <SavedViews
                page="consultancy"
                current={{ search, statusFilter, mineOnly, flag, columns: table.filters, sort: table.sort }}
                onApply={(v) => {
                  setSearch(v.search);
                  setStatusFilter(v.statusFilter);
                  setMineOnly(v.mineOnly ?? false);
                  setFlag(v.flag ?? '');
                  table.restore(v.columns, v.sort);
                }}
              />
              {hasFilters && (
                <button type="button" className="btn" onClick={clearFilters}>
                  Clear filters
                </button>
              )}
            </div>
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
              Showing {table.rows.length} of {projects.length} projects
            </span>
          </div>

          {bulk && (
            <BulkEditBar recordType="consultancy" noun="projects" shownIds={table.rows.map((p) => p.id)} selected={selected} onSelect={setSelected} />
          )}
          {filtered.length === 0 ? (
            <div className="empty-state">
              <Briefcase size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
              <p>{projects.length === 0 ? 'No consultancy projects yet.' : 'No consultancy projects match your current filter.'}</p>
              {hasFilters && (
                <button type="button" className="btn" onClick={clearFilters}>
                  Clear filters
                </button>
              )}
            </div>
          ) : (
            <div className="table-wrap">
              <table className="data-table">
                <SortFilterHead table={table} trailingCells={bulk ? 1 : 0} />
                <tbody>
                  {table.rows.map((p) => (
                    <tr key={p.id}>
                      {table.columns.map((c) => projectCell(c.key, p))}
                      {bulk && <BulkCheckboxCell id={p.id} label={p.projectName} selected={selected} onSelect={setSelected} />}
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
            aria-labelledby="create-project-title"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="modal-header">
              <h3 id="create-project-title">New Consultancy Project</h3>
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
                <p style={{ marginTop: 0 }}>The project starts with its statement of work (SOW). Its other tasks are made from the SOW.</p>
                <div className="form-grid">
                  <div className="form-group full">
                    <label htmlFor="new-prj-name">Project Name *</label>
                    <input
                      id="new-prj-name"
                      className="input"
                      required
                      value={name}
                      onChange={(e) => setName(e.target.value)}
                      placeholder="e.g. Q1 SLM Healthcheck"
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-prj-customer">Customer</label>
                    <Combobox
                      id="new-prj-customer"
                      className="select"
                      value={accountId}
                      onChange={(e) => setAccountId(e.target.value)}
                    >
                      {accounts.map((a) => (
                        <option key={a.id} value={a.id}>
                          {a.name}
                        </option>
                      ))}
                    </Combobox>
                  </div>
                  <div className="form-group">
                    <div className="label-row"><label htmlFor="new-prj-cjt">CJT *</label><HelpTip field="projectCjt" /></div>
                    <PersonPicker kind="projectCjt" id="new-prj-cjt" required emptyLabel="Needs a CJT"
                      userId={cjtUserId}
                      onChange={setPickedCjt}
                    />
                    {personOptions(users, 'projectCjt').length === 0 && <span>{NOBODY_FOR_CJT}</span>}
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-prj-type">Work Type</label>
                    <Combobox
                      id="new-prj-type"
                      className="select"
                      value={workType}
                      onChange={(e) =>
                        setWorkType(e.target.value as ConsultancyProject['workType'])
                      }
                    >
                      <option value="Healthcheck">Healthcheck</option>
                      <option value="Implementation">Implementation</option>
                      <option value="Migration">Migration</option>
                      <option value="Scoping">Scoping</option>
                      <option value="Upgrade">Upgrade</option>
                    </Combobox>
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-prj-template">Task Template</label>
                    <Combobox
                      id="new-prj-template"
                      className="select"
                      value={templateId}
                      onChange={(e) => {
                        setTemplateId(e.target.value);
                        const total = templates.find((t) => t.id === e.target.value)?.tasks.reduce((sum, t) => sum + t.estimatedHours, 0) ?? 0;
                        if (total > 0) setHours(String(Math.round(total * 100) / 100));
                      }}
                    >
                      <option value="">No template</option>
                      {templates.map((t) => (
                        <option key={t.id} value={t.id}>
                          {t.name} ({t.tasks.length} tasks)
                        </option>
                      ))}
                    </Combobox>
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-prj-hours">Estimated Hours</label>
                    <input
                      id="new-prj-hours"
                      className="input"
                      type="number"
                      min={0}
                      max={1000}
                      step="any"
                      value={hours}
                      onChange={(e) => setHours(e.target.value)}
                    />
                  </div>
                  <div className="form-group" style={{ justifyContent: 'flex-end' }}>
                    <label htmlFor="new-prj-chargeable" style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <input
                        id="new-prj-chargeable"
                        type="checkbox"
                        checked={chargeable}
                        onChange={(e) => setChargeable(e.target.checked)}
                      />
                      Chargeable Project
                    </label>
                  </div>
                  {chargeable && (
                    <div className="form-group full">
                      <label htmlFor="new-prj-oref">Order Reference (optional)</label>
                      <input
                        id="new-prj-oref"
                        className="input"
                        value={orderReference}
                        onChange={(e) => setOrderReference(e.target.value)}
                        placeholder="e.g. ORD-91204"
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
