import { HelpTip } from '../components/HelpTip';
import React, { useEffect, useMemo, useRef, useState } from 'react';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';
import { Link, useParams, useSearchParams } from 'react-router-dom';
import { useSaveShortcut } from '../hooks/useSaveShortcut';
import { TaskAssigneePicker, TaskBookedDate, TaskFlags, TaskStatusPicker, TaskTimeTaken } from '../components/TaskStatusPicker';
import { TaskBulkBar, TaskSelectAll } from '../components/TaskBulk';
import { BulkCheckboxCell } from '../components/BulkEditBar';
import { ArrowLeft, CheckSquare, FileDown, FileText, PhoneCall, Plus, RotateCcw, Save, Ticket } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { CommentThread } from '../components/CommentThread';
import { PersonPicker } from '../components/PersonPicker';
import { SowCard, type SowDetail } from '../components/SowCard';
import { apiJson } from '../api/client';
import { doesWork, NOBODY_FOR_CJT, personOptions } from '../data/people';
import { inTaskOrder } from '../data/taskOrder';
import { editableProject } from '../data/projectFlags';
import { LeaverFlag, ProjectTimeSummary } from '../components/ProjectFlags';
import { TechnicalPrerequisitesModal } from '../components/TechnicalPrerequisitesModal';
import { useRecordDraft } from '../components/useRecordDraft';
import { NewCaseDialog } from '../components/NewCaseDialog';
import { LogActivityDialog } from '../components/LogActivityDialog';
import { useRecordNotes, useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { ConsultancyProject, ConsultancyTask, SamDocument } from '../types';
import { SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { TableColumn } from '../utils/tableControls';
import { Combobox } from '../components/Combobox';
import { formatDate } from '../utils/localDate';

const projectTaskColumns: TableColumn<ConsultancyTask>[] = [
  { key: 'task', label: 'Task Name', value: (t) => t.taskName },
  { key: 'status', label: 'Status', value: (t) => t.status },
  { key: 'booked', label: 'Booked Date', value: (t) => t.bookedDate, type: 'date' },
  { key: 'hours', label: 'Planned', value: (t) => t.estimatedHours, type: 'number' },
  { key: 'taken', label: 'Time taken', value: (t) => t.actualHours, type: 'number' },
  { key: 'assigned', label: 'Assigned To', value: (t) => t.assignedTo },
];

const tabs = ['general', 'sow', 'tasks', 'documents'] as const;

const projectDocColumns: TableColumn<SamDocument>[] = [
  { key: 'name', label: 'Document Name', value: (d) => d.documentName },
  { key: 'format', label: 'Format', value: (d) => d.format },
  { key: 'status', label: 'Status', value: (d) => d.status },
  { key: 'date', label: 'Date', value: (d) => d.documentDate, type: 'date' },
];

export const ConsultancyDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const { can, role } = useRole();
  const { showToast } = useToast();
  const {
    accounts,
    projects,
    tasks,
    documents,
    users,
    notes,
    updateProject,
    upsertTask,
    addNote,
    deleteNote,
    cases,
    loadClosedCases,
    allCasesLoaded,
  } = useSamSyncData();

  const source = projects.find((p) => p.id === id);
  useRecordNotes('Project', [id]);
  // Without what the server works out, so a task's time doesn't read as "Changed elsewhere"
  const editable = useMemo(() => source && editableProject(source), [source]);
  const { draft, setDraft, dirty, setDirty, markSaved, changedElsewhere } = useRecordDraft(editable);
  useUnsavedWarning(dirty);
  const [savedNotice, setSavedNotice] = useState(false);
  // The tab lives in the address, so a link or a reload comes back to it
  const [params, setParams] = useSearchParams();
  const tab = tabs.find((t) => t === params.get('tab')) ?? 'general';
  const setTab = (next: (typeof tabs)[number]) =>
    setParams((prev) => {
      prev.set('tab', next);
      return prev;
    }, { replace: true });
  const [newTaskName, setNewTaskName] = useState('');
  const [selectedTasks, setSelectedTasks] = useState<Set<string>>(new Set());
  const [prereqOpen, setPrereqOpen] = useState(false);
  const [caseFor, setCaseFor] = useState<{ task?: ConsultancyTask }>();
  const [logging, setLogging] = useState(false);
  // The project's cases include old closed ones, which the regular load leaves out
  useEffect(() => {
    if (!allCasesLoaded) void loadClosedCases().catch(() => {});
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per project
  }, [id]);


  const activeDraft = draft && source && draft.id === source.id ? draft : source;
  const canWrite = can('consultancy:write');
  // The API's TasksWrite policy is narrower than ConsultancyWrite (no CJT)
  const canWriteTasks = can('tasks:write');

  const handleSave = async () => {
    if (!canWrite || !activeDraft) return;
    const acc = accounts.find((a) => a.id === activeDraft.accountId);
    try {
      await updateProject({ ...activeDraft, accountName: acc?.name ?? activeDraft.accountName });
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to save project.', 'error');
      return;
    }
    markSaved(activeDraft);
    setSavedNotice(true);
    showToast(`Saved project "${activeDraft.projectName}"`);
  };

  useSaveShortcut(dirty && canWrite && !!source, () => void handleSave());

  // Hooks stay above the early return below.
  // The hours box isn't controlled: React would wipe it half way through typing "22.". This puts Discard and reloads back in.
  const hoursBox = useRef<HTMLInputElement>(null);
  const hours = activeDraft?.estimatedHours;
  useEffect(() => {
    const box = hoursBox.current;
    if (box && hours !== undefined && Number(box.value) !== hours) box.value = String(hours);
  }, [hours]);
  const projectId = source?.id;
  const myTasks = useMemo(() => inTaskOrder(tasks.filter((t) => t.projectId === projectId)), [tasks, projectId]);
  const myDocs = useMemo(() => documents.filter((d) => d.projectId === projectId), [documents, projectId]);
  const taskTable = useTableControls(myTasks, projectTaskColumns);
  const docTable = useTableControls(myDocs, projectDocColumns);
  // A project that starts with its SOW takes no other tasks until there is one, unless somebody chose to go ahead
  const noSow = !!source?.sowRequired && source.sowState === 'None';
  const [overriddenId, setOverriddenId] = useState('');
  useEffect(() => {
    if (tab !== 'tasks' || !noSow || !projectId) return;
    // Only the SOW itself says whether it was overridden
    void apiJson<SowDetail>(`/consultancy/${encodeURIComponent(projectId)}/sow`, role)
      .then((d) => setOverriddenId(d?.override ? projectId : ''))
      .catch(() => {});
  }, [tab, noSow, projectId, role]);

  if (!source || !activeDraft) {
    return (
      <div className="card">
        <div className="card-body">
          <h3>Consultancy Project not found</h3>
          <Link className="btn" to="/consultancy">
            <ArrowLeft size={14} /> Back to Consultancy
          </Link>
        </div>
      </div>
    );
  }

  const showFinance = can('consultancy:finance');
  const projectAccount = accounts.find((a) => a.id === activeDraft.accountId);
  const myNotes = notes.filter((n) => n.entityType === 'Project' && n.entityId === source.id);

  const canRaise = can('cases:fromProject');
  const myCases = cases.filter((c) => c.consultancyProjectId === source.id);

  const patch = (fields: Partial<ConsultancyProject>) => {
    setDraft((prev) => {
      const base = prev && prev.id === source.id ? prev : source;
      return { ...base, ...fields };
    });
    setDirty(true);
    setSavedNotice(false);
  };

  const handleDiscard = () => {
    setDraft({ ...source });
    setDirty(false);
    setSavedNotice(false);
    showToast('Discarded unsaved project changes', 'info');
  };

  const saveTask = async (task: ConsultancyTask): Promise<boolean> => {
    try {
      await upsertTask(task);
      return true;
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to save task.', 'error');
      return false;
    }
  };

  const handleAddTask = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!newTaskName.trim() || !canWriteTasks) return;
    // Only the consultant, and only if their team does project tasks
    const owner = users.find((u) => u.id === activeDraft.consultantUserId);
    const allowed = !owner || doesWork(owner, 'projectTasks');
    const task: ConsultancyTask = {
      id: `tsk-${Date.now()}`,
      projectId: source.id,
      projectName: activeDraft.projectName,
      taskName: newTaskName.trim(),
      status: 'New',
      estimatedHours: 4,
      bookedDate: '',
      assignedTo: allowed ? activeDraft.consultant : '',
      assignedUserId: allowed ? activeDraft.consultantUserId : undefined,
    };
    const sent = newTaskName;
    if (await saveTask(task)) setNewTaskName((now) => (now === sent ? '' : now));
  };

  // Saved on leaving the box, not on each key. A value that can't be saved is put back.
  const saveHours = async (task: ConsultancyTask, input: HTMLInputElement) => {
    const before = String(task.estimatedHours);
    const text = input.value;
    if (!input.validity.badInput && text === before) return;
    const bad = input.validity.badInput || !/^\d{1,4}(\.[05]0?)?$/.test(text) || Number(text) > 1000;
    if (bad) showToast('Hours must be from 0 to 1000, in halves.', 'error');
    else if (await saveTask({ ...task, estimatedHours: Number(text) })) return;
    input.value = before;
  };

  const blurOnEnter = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'Enter') e.currentTarget.blur();
  };

  return (
    <div>
      <div className="record-command-bar">
        <div className="breadcrumb-row">
          <Link className="breadcrumb-link" to="/consultancy">
            <ArrowLeft size={15} /> Consultancy
          </Link>
          <span style={{ color: 'var(--muted)' }}>/</span>
          <h1 style={{ fontSize: 15, margin: 0 }}>{activeDraft.projectName}</h1>
          <span className="badge badge-blue">{activeDraft.status}</span>
          {dirty && <span className="badge badge-amber">Unsaved Changes</span>}
          {changedElsewhere && (
            <span className="badge badge-red" role="status" title="Someone else or a sync updated this record. Saving will overwrite their change; Discard shows it.">
              Changed elsewhere
            </span>
          )}
          {savedNotice && !dirty && <span className="badge badge-green">Saved</span>}
        </div>

        <div style={{ display: 'flex', gap: 8 }}>
          {canRaise && (
            <button type="button" className="btn" disabled={dirty} title={dirty ? 'Save the project first.' : undefined} onClick={() => setCaseFor({})}>
              <Ticket size={14} /> Create case
            </button>
          )}
          {can('accounts:write') && (
            <button type="button" className="btn" onClick={() => setLogging(true)}>
              <PhoneCall size={14} /> Log activity
            </button>
          )}
          <button type="button" className="btn" onClick={() => setPrereqOpen(true)}>
            <FileDown size={14} /> Technical prerequisites (PDF)
          </button>
          <button className="btn" disabled={!dirty} onClick={handleDiscard}>
            <RotateCcw size={14} /> Discard
          </button>
          <button className="btn btn-primary" disabled={!canWrite || !dirty} onClick={handleSave}>
            <Save size={14} /> Save
          </button>
        </div>
      </div>

      <div className="tabs">
        <button
          className={`tab-btn ${tab === 'general' ? 'active' : ''}`}
          onClick={() => setTab('general')}
        >
          General
        </button>
        <button className={`tab-btn ${tab === 'sow' ? 'active' : ''}`} onClick={() => setTab('sow')}>
          SOW
        </button>
        <button
          className={`tab-btn ${tab === 'tasks' ? 'active' : ''}`}
          onClick={() => setTab('tasks')}
        >
          Tasks ({myTasks.length})
        </button>
        <button
          className={`tab-btn ${tab === 'documents' ? 'active' : ''}`}
          onClick={() => setTab('documents')}
        >
          Documents ({myDocs.length})
        </button>
      </div>

      <ProjectTimeSummary project={source} />

      {tab === 'general' && (
        <div className="split-2col">
          {/* Left Column: Project Details + Timeline */}
          <div>
            <div className="card">
              <div className="card-header">
                <h3>Project Details</h3>
              </div>
              <div className="card-body">
                <div className="form-grid">
                  <div className="form-group">
                    <label htmlFor="prj-customer">Customer</label>
                    <Combobox id="prj-customer"
                      className="select"
                      disabled={!canWrite}
                      value={activeDraft.accountId}
                      onChange={(e) => patch({ accountId: e.target.value })}
                    >
                      {accounts.map((a) => (
                        <option key={a.id} value={a.id}>
                          {a.name}
                        </option>
                      ))}
                    </Combobox>
                  </div>
                  <div className="form-group">
                    <label htmlFor="prj-project-name">Project Name *</label>
                    <input id="prj-project-name"
                      className="input"
                      disabled={!canWrite}
                      value={activeDraft.projectName}
                      onChange={(e) => patch({ projectName: e.target.value })}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="prj-consultancy-type">Consultancy Type</label>
                    <Combobox id="prj-consultancy-type"
                      className="select"
                      disabled={!canWrite}
                      value={activeDraft.workType}
                      onChange={(e) =>
                        patch({ workType: e.target.value as ConsultancyProject['workType'] })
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
                    <div className="label-row"><label htmlFor="prj-consultancy-status">Consultancy Status</label><HelpTip field="projectStatus" /></div>
                    <Combobox id="prj-consultancy-status"
                      className="select"
                      disabled={!canWrite}
                      value={activeDraft.status}
                      onChange={(e) =>
                        patch({ status: e.target.value as ConsultancyProject['status'] })
                      }
                    >
                      <option value="New">New</option>
                      <option value="In Progress">In Progress</option>
                      <option value="Awaiting Sign-Off">Awaiting Sign-Off</option>
                      <option value="Completed">Completed</option>
                    </Combobox>
                  </div>
                  <div className="form-group full">
                    <label htmlFor="prj-project-description">Project Description</label>
                    <textarea id="prj-project-description"
                      className="textarea"
                      rows={3}
                      disabled={!canWrite}
                      value={activeDraft.description}
                      onChange={(e) => patch({ description: e.target.value })}
                    />
                  </div>
                  <div className="form-group">
                    <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <input
                        type="checkbox"
                        disabled={!canWrite}
                        checked={activeDraft.chargeable}
                        onChange={(e) => patch({ chargeable: e.target.checked })}
                      />
                      Chargeable
                    </label>
                  </div>
                </div>
              </div>
            </div>

            <div className="card">
              <div className="card-header">
                <h3>Cases ({myCases.length})</h3>
              </div>
              <div className="card-body">
                {myCases.length === 0 && <span style={{ color: 'var(--muted)' }}>No cases from this project yet.</span>}
                {myCases.map((c) => (
                  <div key={c.id}>
                    <Link to={`/cases/${c.id}`} className="table-link">
                      {c.caseNumber}
                    </Link>{' '}
                    <span style={{ color: 'var(--muted)' }}>{[c.shortDescription, c.priority, c.state].join(' · ')}</span>
                  </div>
                ))}
              </div>
            </div>

            <div className="card">
              <div className="card-header">
                <h3>Notes ({myNotes.length})</h3>
              </div>
              <div className="card-body">
                <CommentThread
                  entityType="Project"
                  entityId={source.id}
                  notes={myNotes}
                  onAddNote={addNote}
                  onDeleteNote={deleteNote}
                  canWrite={canWrite}
                />
              </div>
            </div>
          </div>

          {/* Right Column: Consultant Details + Conditional Order Details */}
          <div>
            <div className="card">
              <div className="card-header">
                <h3>Consultant Details</h3>
              </div>
              <div className="card-body">
                <div className="form-grid">
                  <div className="form-group">
                    <label htmlFor="prj-consultant">Consultant</label>
                    <PersonPicker kind="projects" id="prj-consultant"
                      disabled={!canWrite}
                      userId={activeDraft.consultantUserId}
                      name={activeDraft.consultant}
                      onChange={(consultantUserId, consultant) => patch({ consultantUserId, consultant })}
                    />
                    {activeDraft.consultantUserId === source.consultantUserId && <div><LeaverFlag project={source} who="consultant" /></div>}
                  </div>
                  <div className="form-group">
                    <div className="label-row"><label htmlFor="prj-cjt">CJT</label><HelpTip field="projectCjt" /></div>
                    <PersonPicker kind="projectCjt" id="prj-cjt" required emptyLabel="Needs a CJT"
                      disabled={!canWrite}
                      userId={activeDraft.cjtUserId}
                      name={activeDraft.cjt}
                      onChange={(cjtUserId, cjt) => patch({ cjtUserId, cjt })}
                    />
                    {activeDraft.cjtUserId === source.cjtUserId && <div><LeaverFlag project={source} who="cjt" /></div>}
                    {personOptions(users, 'projectCjt', activeDraft.cjtUserId, activeDraft.cjt).length === 0 && <span>{NOBODY_FOR_CJT}</span>}
                  </div>
                  <div className="form-group">
                    <div className="label-row"><label htmlFor="prj-total-time-required-hours">Total Time Required (Hours)</label><HelpTip field="projectHours" /></div>
                    {source.sowRequired && source.time ? (
                      // The SOW's planned time is the budget
                      <input id="prj-total-time-required-hours" className="input" readOnly value={source.time.budget} />
                    ) : (
                    <input id="prj-total-time-required-hours"
                      className="input"
                      type="number"
                      min={0}
                      max={1000}
                      step={0.5}
                      disabled={!canWrite}
                      ref={hoursBox}
                      defaultValue={activeDraft.estimatedHours}
                      onChange={(e) => {
                        if (!e.target.validity.badInput) patch({ estimatedHours: Number(e.target.value) });
                      }}
                    />
                    )}
                  </div>
                  <div className="form-group">
                    <div className="label-row"><label htmlFor="prj-project-booked-date">Project Booked Date</label><HelpTip field="bookedDate" /></div>
                    <input id="prj-project-booked-date"
                      className="input"
                      type="date"
                      disabled={!canWrite}
                      value={activeDraft.bookedDate}
                      onChange={(e) => patch({ bookedDate: e.target.value })}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="prj-due-date">Finishes</label>
                    <input id="prj-due-date"
                      className="input"
                      type="date"
                      disabled={!canWrite}
                      value={activeDraft.dueDate ?? ''}
                      onChange={(e) => patch({ dueDate: e.target.value })}
                    />
                  </div>
                  <div className="form-group full">
                    <label htmlFor="prj-waiting-on">Waiting On</label>
                    <input id="prj-waiting-on"
                      className="input"
                      maxLength={200}
                      placeholder="Leave empty if nothing is holding it up. The customer may see this"
                      disabled={!canWrite}
                      value={activeDraft.waitingOn ?? ''}
                      onChange={(e) => patch({ waitingOn: e.target.value })}
                    />
                  </div>
                </div>
              </div>
            </div>

            {activeDraft.chargeable ? (
              <div className="card">
                <div className="card-header">
                  <h3>Order Details</h3>
                </div>
                <div className="card-body">
                  <div className="form-grid">
                    <div className="form-group">
                      <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                        <input
                          type="checkbox"
                          disabled={!canWrite}
                          checked={activeDraft.invoiced}
                          onChange={(e) => patch({ invoiced: e.target.checked })}
                        />
                        Invoiced
                      </label>
                    </div>
                    <div className="form-group">
                      <label htmlFor="prj-order-reference-oref">Order Reference (OREF)</label>
                      <input id="prj-order-reference-oref"
                        className="input"
                        disabled={!canWrite}
                        value={activeDraft.orderReference}
                        onChange={(e) => patch({ orderReference: e.target.value })}
                      />
                    </div>
                    <div className="form-group">
                      <label htmlFor="prj-po-ref">PO Ref</label>
                      <input id="prj-po-ref"
                        className="input"
                        disabled={!canWrite}
                        value={activeDraft.purchaseOrderReference}
                        onChange={(e) => patch({ purchaseOrderReference: e.target.value })}
                      />
                    </div>
                    <div className="form-group">
                      <label htmlFor="prj-sow-name">SOW Name</label>
                      <input id="prj-sow-name"
                        className="input"
                        disabled={!canWrite}
                        value={activeDraft.statementOfWorkName}
                        onChange={(e) => patch({ statementOfWorkName: e.target.value })}
                      />
                    </div>
                    {showFinance && (
                      <>
                        <div className="form-group">
                          <label htmlFor="prj-revenue">Revenue (£)</label>
                          <input id="prj-revenue"
                            className="input"
                            type="number"
                            disabled={!canWrite}
                            value={activeDraft.revenue}
                            onChange={(e) => patch({ revenue: Number(e.target.value) })}
                          />
                        </div>
                        <div className="form-group">
                          <label htmlFor="prj-gross-profit">Gross Profit (£)</label>
                          <input id="prj-gross-profit"
                            className="input"
                            type="number"
                            disabled={!canWrite}
                            value={activeDraft.grossProfit}
                            onChange={(e) => patch({ grossProfit: Number(e.target.value) })}
                          />
                        </div>
                      </>
                    )}
                  </div>
                </div>
              </div>
            ) : (
              <div className="alert-info">
                Order Details hidden because <code>chargeable === false</code>.
              </div>
            )}
          </div>
        </div>
      )}

      {tab === 'sow' && <SowCard key={source.id} projectId={source.id} />}

      {tab === 'tasks' && (
        <div className="card">
          <div className="card-header">
            <h3>Consultancy Tasks</h3>
          </div>
          <div className="card-body">
            {noSow && overriddenId !== source.id ? (
              <p style={{ marginTop: 0 }}>
                Add the statement of work before adding other tasks.{' '}
                <button type="button" className="btn" onClick={() => setTab('sow')}>Go to the SOW</button>
              </p>
            ) : canWriteTasks && (
              <form onSubmit={handleAddTask} style={{ display: 'flex', gap: 10, marginBottom: 14 }}>
                <input aria-label="New consultancy task"
                  className="input"
                  style={{ maxWidth: 360 }}
                  placeholder="Add new consultancy task..."
                  value={newTaskName}
                  onChange={(e) => setNewTaskName(e.target.value)}
                />
                <button type="submit" className="btn btn-primary">
                  <Plus size={14} /> Add Task
                </button>
              </form>
            )}
            {myTasks.length === 0 ? (
              <div className="empty-state">
                <CheckSquare size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
                <p>No tasks for this project yet.</p>
              </div>
            ) : (
              <>
              <div className="label-row">Status, booked date and hours<HelpTip field="taskFields" /></div>
              {canWriteTasks && <TaskSelectAll shownIds={taskTable.rows.map((t) => t.id)} selected={selectedTasks} onSelect={setSelectedTasks} />}
              <div className="table-wrap">
                <table className="data-table">
                  <SortFilterHead table={taskTable} trailingCells={(canRaise ? 1 : 0) + (canWriteTasks ? 1 : 0)} />
                  <tbody>
                    {taskTable.rows.map((t) => (
                      <tr key={t.id}>
                        <td style={{ fontWeight: 600 }}>{t.taskName}<TaskFlags task={t} /></td>
                        <td>
                          <TaskStatusPicker task={t} />
                        </td>
                        <td>
                          <TaskBookedDate task={t} />
                        </td>
                        <td>
                          {t.planFixed ? (
                            <span title="The planned time is fixed once work starts. Enter the time taken instead.">{t.estimatedHours} h</span>
                          ) : (
                            <input aria-label={`Planned hours of ${t.taskName}`}
                              key={t.estimatedHours}
                              className="input"
                              style={{ width: 80 }}
                              type="number"
                              min={0}
                              max={1000}
                              step={0.5}
                              disabled={!canWriteTasks}
                              defaultValue={t.estimatedHours}
                              onBlur={(e) => void saveHours(t, e.currentTarget)}
                              onKeyDown={blurOnEnter}
                            />
                          )}
                        </td>
                        <td>
                          <TaskTimeTaken task={t} />
                        </td>
                        <td>
                          <TaskAssigneePicker task={t} />
                        </td>
                        {canRaise && (
                          <td>
                            <button type="button" className="btn" disabled={dirty} title={dirty ? 'Save the project first.' : undefined}
                              aria-label={`Create case from ${t.taskName}`} onClick={() => setCaseFor({ task: t })}>
                              Create case
                            </button>
                          </td>
                        )}
                        {canWriteTasks && <BulkCheckboxCell id={t.id} label={t.taskName} selected={selectedTasks} onSelect={setSelectedTasks} />}
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              {canWriteTasks && <TaskBulkBar shownIds={taskTable.rows.map((t) => t.id)} selected={selectedTasks} onSelect={setSelectedTasks} />}
              </>
            )}
          </div>
        </div>
      )}

      {tab === 'documents' && (
        <div className="card">
          <div className="card-header">
            <h3>Linked Documents</h3>
            {can('documents:write') && (
              <Link className="btn" to={`/documents?new=1&account=${encodeURIComponent(activeDraft.accountId)}`}>
                <Plus size={14} /> New document
              </Link>
            )}
          </div>
          <div className="card-body">
            {myDocs.length === 0 ? (
              <div className="empty-state">
                <FileText size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
                <p>No documents linked to this project yet.</p>
              </div>
            ) : (
              <div className="table-wrap">
                <table className="data-table">
                  <SortFilterHead table={docTable} />
                  <tbody>
                    {docTable.rows.map((d) => (
                      <tr key={d.id}>
                        <td style={{ fontWeight: 600, color: 'var(--accent-secondary)' }}>
                          <Link to={`/documents/${d.id}`} className="table-link">
                            {d.documentName}
                          </Link>
                        </td>
                        <td>{d.format}</td>
                        <td>
                          <span className={`badge ${d.status === 'Final' ? 'badge-green' : 'badge-amber'}`}>
                            {d.status}
                          </span>
                        </td>
                        <td>{formatDate(d.documentDate)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </div>
      )}
      {caseFor && <NewCaseDialog project={source} task={caseFor.task} onClose={() => setCaseFor(undefined)} />}
      {logging && <LogActivityDialog accountId={source.accountId} link={{ consultancyProjectId: source.id }} onClose={() => setLogging(false)} />}
      {prereqOpen && (
        <TechnicalPrerequisitesModal
          projectId={source.id}
          projectName={activeDraft.projectName}
          customerName={projectAccount?.name ?? activeDraft.accountName}
          orderReference={activeDraft.orderReference}
          sowName={activeDraft.statementOfWorkName}
          accountPlatform={projectAccount?.platform}
          onClose={() => setPrereqOpen(false)}
        />
      )}
    </div>
  );
};
