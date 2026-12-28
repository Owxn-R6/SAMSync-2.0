import { AutomationRule, RoleName } from '../types';

// KEEP IN STEP: backend/SamSyncOrbit.SharedData/Automation/RuleFilter.cs and RuleValidation.cs

export type FieldKind = 'text' | 'number' | 'bool';
export interface FieldDef {
  key: string;
  label: string;
  kind: FieldKind;
  options?: string[];
}

// shortcut: fixed option lists, read them from the lookup catalogue if admins add work types or statuses
export const WORK_TYPES = ['Healthcheck', 'Implementation', 'Migration', 'Upgrade', 'Scoping'];
const STATUSES = ['New', 'InProgress', 'Completed'];
export const ROLES: RoleName[] = ['Admin', 'Lead', 'Consultant', 'Support', 'CJT', 'ReadOnly'];

const customer: FieldDef = { key: 'customer', label: 'Customer name', kind: 'text' };

const RENEWAL_FIELDS: FieldDef[] = [
  customer,
  { key: 'daysOverdue', label: 'Days overdue', kind: 'number' },
  { key: 'licenseCount', label: 'Licence count', kind: 'number' },
  { key: 'billingSchedule', label: 'Billing schedule', kind: 'text' },
  { key: 'isNoticeServed', label: 'Notice served', kind: 'bool' },
];
const PROJECT_FIELDS: FieldDef[] = [
  customer,
  { key: 'workType', label: 'Work type', kind: 'text', options: WORK_TYPES },
  { key: 'status', label: 'Project status', kind: 'text', options: STATUSES },
  { key: 'isChargeable', label: 'Chargeable', kind: 'bool' },
  { key: 'isInvoiced', label: 'Invoiced', kind: 'bool' },
];
const ESCALATION_FIELDS: FieldDef[] = [
  customer,
  { key: 'kind', label: 'Item', kind: 'text', options: ['Case'] },
  { key: 'priority', label: 'Priority', kind: 'text' },
  { key: 'source', label: 'Platform', kind: 'text' },
  { key: 'owner', label: 'Owner name', kind: 'text' },
  { key: 'daysIdle', label: 'Days without a response', kind: 'number' },
];

// KEEP IN STEP: backend/SamSyncOrbit.SharedData/Automation/AppEvents.cs
const BANDS = ['green', 'amber', 'red'];
const owner: FieldDef = { key: 'owner', label: 'Owner name', kind: 'text' };
const CASE_EVENT_FIELDS: FieldDef[] = [
  customer,
  { key: 'caseNumber', label: 'Case number', kind: 'text' },
  { key: 'priority', label: 'Priority', kind: 'text' },
  { key: 'state', label: 'State', kind: 'text' },
  { key: 'category', label: 'Category', kind: 'text' },
  { key: 'source', label: 'Source', kind: 'text', options: ['ServiceNow', 'Flexera', 'Internal'] },
  { key: 'isHotCase', label: 'HOT case', kind: 'bool' },
  owner,
  { key: 'shortDescription', label: 'Short description', kind: 'text' },
];
const EVENT_RENEWAL_FIELDS: FieldDef[] = [
  customer,
  { key: 'licenseCount', label: 'Licence count', kind: 'number' },
  { key: 'billingSchedule', label: 'Billing schedule', kind: 'text' },
  { key: 'isNoticeServed', label: 'Notice served', kind: 'bool' },
  owner,
];

/** The app events a rule can start from, with the fields its conditions and {{field}} text can use. */
export const EVENTS: Record<string, { label: string; fields: FieldDef[] }> = {
  'case.created': { label: 'A case is created', fields: CASE_EVENT_FIELDS },
  'case.updated': { label: 'A case is updated', fields: [...CASE_EVENT_FIELDS, { key: 'changed', label: 'Fields changed', kind: 'text' }] },
  'case.closed': { label: 'A case is closed', fields: CASE_EVENT_FIELDS },
  'renewal.due': { label: 'A renewal is due (90, 60, 30, 14 and 7 days before)', fields: [...EVENT_RENEWAL_FIELDS, { key: 'daysLeft', label: 'Days left', kind: 'number' }] },
  'renewal.expired': { label: 'A renewal has expired', fields: [...EVENT_RENEWAL_FIELDS, { key: 'daysOverdue', label: 'Days overdue', kind: 'number' }] },
  'customer.hot': { label: 'A customer is flagged HOT', fields: [customer, { key: 'hotLevel', label: 'HOT level', kind: 'text' }, { key: 'customerType', label: 'Customer type', kind: 'text' }] },
  'document.signed': { label: 'A document is signed off', fields: [customer, { key: 'documentName', label: 'Document name', kind: 'text' }, { key: 'documentFormat', label: 'Document format', kind: 'text' }, owner] },
  'task.overdue': { label: 'A task is overdue', fields: [customer, { key: 'taskName', label: 'Task name', kind: 'text' }, { key: 'status', label: 'Task status', kind: 'text', options: STATUSES }, owner, { key: 'daysOverdue', label: 'Days overdue', kind: 'number' }] },
  'note.added': { label: 'A note is added', fields: [customer, { key: 'about', label: 'Note is on', kind: 'text', options: ['Account', 'Case'] }, { key: 'author', label: 'Author name', kind: 'text' }, { key: 'text', label: 'Note text', kind: 'text' }] },
  'orbit.health_changed': {
    label: "A customer's ORBIT band changes or score falls (record ID: the customer ID)",
    fields: [
      customer,
      { key: 'oldBand', label: 'ORBIT band before', kind: 'text', options: BANDS },
      { key: 'newBand', label: 'ORBIT band now', kind: 'text', options: BANDS },
      { key: 'bandChanged', label: 'Band changed', kind: 'bool' },
      { key: 'oldScore', label: 'ORBIT score before', kind: 'number' },
      { key: 'newScore', label: 'ORBIT score now', kind: 'number' },
      { key: 'scoreChange', label: 'Score change (negative is a fall)', kind: 'number' },
      { key: 'trend', label: "ORBIT's change since last week", kind: 'number' },
    ],
  },
};

/** Actions that work on all records at once, so an event cannot start them. */
export const BATCH_ACTIONS = ['mark_expired_renewals', 'spawn_tasks', 'project_chaser', 'project_closer', 'sync_watermark'];

export const ACTIONS: Record<string, { label: string; fields?: FieldDef[] }> = {
  mark_expired_renewals: { label: 'Mark past-due renewals as expired', fields: RENEWAL_FIELDS },
  spawn_tasks: { label: 'Create checklist tasks for projects without any', fields: PROJECT_FIELDS },
  project_chaser: { label: 'Chase overdue and uninvoiced projects', fields: PROJECT_FIELDS },
  project_closer: { label: 'Log projects ready to close', fields: PROJECT_FIELDS },
  notify: { label: 'Send a notification' },
  sync_watermark: { label: 'Update a sync watermark' },
  create_task: { label: 'Create a task' },
  set_field: { label: 'Set a case field' },
  add_note: { label: 'Add a note' },
  escalate: { label: 'Escalate to the Leads' },
  flag_hot: { label: 'Make the customer HOT' },
  send_email: { label: 'Send an email' },
  call_webhook: { label: 'Call an outgoing webhook' },
  servicenow_case: { label: 'Raise or update a ServiceNow case (not sent)' },
  start_playbook: { label: 'Start a playbook on the customer' },
};

// KEEP IN STEP: RecordActions and CaseFields in backend/SamSyncOrbit.SharedData/Automation/RuleValidation.cs
/** Actions that change the record the rule fired for, so only an app event rule has them. */
export const RECORD_ACTIONS = ['create_task', 'set_field', 'add_note', 'escalate', 'flag_hot', 'servicenow_case', 'start_playbook'];
/** The case fields a rule may set; no options means a person. */
export const CASE_FIELDS: Record<string, { label: string; options?: string[] }> = {
  priority: { label: 'Priority', options: ['P1', 'P2', 'P3', 'P4'] },
  state: { label: 'State', options: ['Open', 'Awaiting Customer', 'Resolved', 'Closed'] },
  assignedUserId: { label: 'Assigned to' },
};
/** The rule's trigger hands it a record (an app event). */
export const hasRecord = (form: RuleForm) => form.triggerType === 'Event';
/** The actions the "Add an action" list offers for this rule. */
export const offeredActions = (form: RuleForm) =>
  Object.keys(ACTIONS).filter((type) => type !== 'sync_watermark'
    && (form.triggerType === 'Api' ? ['notify', 'send_email', 'call_webhook'].includes(type)
      // An event acts on one record, not on all records at once
      : hasRecord(form) ? !BATCH_ACTIONS.includes(type) : !RECORD_ACTIONS.includes(type)));

export const OPERATORS: Record<FieldKind, [string, string][]> = {
  text: [['eq', 'is'], ['ne', 'is not'], ['contains', 'contains']],
  number: [['gt', 'more than'], ['gte', 'at least'], ['lt', 'less than'], ['lte', 'at most'], ['eq', 'is'], ['ne', 'is not']],
  bool: [['eq', 'is']],
};

export interface Condition {
  field: string;
  operator: string;
  value: string | number | boolean;
}
export interface Group {
  op: 'and' | 'or';
  items: (Condition | Group)[];
}
export const isGroup = (node: Condition | Group): node is Group => 'items' in node;

export const newCondition = (def: FieldDef): Condition => ({
  field: def.key,
  operator: OPERATORS[def.kind][0][0],
  value: def.kind === 'bool' ? true : def.kind === 'number' ? 0 : (def.options?.[0] ?? ''),
});

export interface Action {
  type: string;
  [key: string]: unknown;
}

export interface Schedule {
  mode: 'interval' | 'daily' | 'weekly' | 'monthly' | 'cron';
  minutes: number;
  time: string;
  weekday: number;
  monthDay: number;
  cron: string;
}

export const WEEKDAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

const DEFAULT_SCHEDULE: Schedule = { mode: 'daily', minutes: 60, time: '09:00', weekday: 1, monthDay: 1, cron: '0 9 * * *' };

export function toCron(s: Schedule): string | null {
  if (s.mode === 'interval') return null;
  if (s.mode === 'cron') return s.cron.trim();
  const [h, m] = s.time.split(':').map(Number);
  const day = s.mode === 'monthly' ? s.monthDay : '*';
  const weekday = s.mode === 'weekly' ? s.weekday : '*';
  return `${m || 0} ${h || 0} ${day} * ${weekday}`;
}

export function fromCron(cron: string | null | undefined, minutes: number): Schedule {
  const base = { ...DEFAULT_SCHEDULE, minutes };
  if (!cron) return { ...base, mode: 'interval' };
  const match = /^(\d{1,2}) (\d{1,2}) (\*|\d{1,2}) \* (\*|[0-6])$/.exec(cron.trim());
  if (!match || (match[3] !== '*' && match[4] !== '*')) return { ...base, mode: 'cron', cron };
  const [, m, h, day, weekday] = match;
  const time = `${h.padStart(2, '0')}:${m.padStart(2, '0')}`;
  if (day !== '*') return { ...base, mode: 'monthly', time, monthDay: Number(day), cron };
  if (weekday !== '*') return { ...base, mode: 'weekly', time, weekday: Number(weekday), cron };
  return { ...base, mode: 'daily', time, cron };
}

export function describeSchedule(rule: AutomationRule): string {
  if (rule.triggerType === 'Api') return 'API call';
  if (rule.triggerType === 'Event') return EVENTS[rule.triggerEventType ?? '']?.label ?? 'App event';
  if (rule.triggerType === 'Manual') return 'Run by hand';
  if (rule.triggerType !== 'Schedule') return rule.triggerType;
  const s = fromCron(rule.scheduleCron, rule.scheduleIntervalMinutes);
  if (s.mode === 'interval') return `Every ${s.minutes}m`;
  if (s.mode === 'daily') return `Daily ${s.time}`;
  if (s.mode === 'weekly') return `${WEEKDAYS[s.weekday]}s ${s.time}`;
  if (s.mode === 'monthly') return `Day ${s.monthDay} monthly ${s.time}`;
  return `Cron ${s.cron}`;
}

export interface RuleForm {
  name: string;
  description: string;
  targetApp: string;
  jobKey: string;
  triggerType: string;
  /** The app event an Event rule starts from */
  triggerEventType: string | null;
  schedule: Schedule;
  /** Every condition except the filter groups */
  options: Record<string, unknown>;
  filter: Group | null;
  actions: Action[];
  isEnabled: boolean;
  maxRunsPerHour: number;
}

// KEEP IN STEP: PlatformAutomationRule.DefaultMaxRunsPerHour (SharedEntities.cs)
export const DEFAULT_MAX_RUNS_PER_HOUR = 60;

export const blankForm = (): RuleForm => ({
  name: '',
  description: '',
  targetApp: 'samsync',
  jobKey: 'custom.rule',
  triggerType: 'Schedule',
  triggerEventType: null,
  schedule: DEFAULT_SCHEDULE,
  options: {},
  filter: null,
  actions: [],
  // Off until the person has test run it
  isEnabled: false,
  maxRunsPerHour: DEFAULT_MAX_RUNS_PER_HOUR,
});

/** Throws when the JSON is not the shape a rule needs. */
export function parseJson(conditionsJson: string, actionsJson: string) {
  const conditions: unknown = JSON.parse(conditionsJson || '{}');
  const actions: unknown = JSON.parse(actionsJson || '[]');
  if (!conditions || typeof conditions !== 'object' || Array.isArray(conditions)) throw new Error('Conditions must be a JSON object.');
  if (!Array.isArray(actions) || actions.some((a) => !a || typeof a !== 'object')) throw new Error('Actions must be a JSON list of objects.');
  const { filter, ...options } = conditions as Record<string, unknown>;
  const node = filter as Condition | Group | undefined;
  return {
    options,
    filter: node ? (isGroup(node) ? node : { op: 'and' as const, items: [node] }) : null,
    actions: actions as Action[],
  };
}

export const formFromRule = (rule: AutomationRule): RuleForm => ({
  name: rule.name,
  description: rule.description ?? '',
  targetApp: rule.targetApp,
  jobKey: rule.jobKey,
  triggerType: rule.triggerType,
  triggerEventType: rule.triggerEventType ?? null,
  schedule: fromCron(rule.scheduleCron, rule.scheduleIntervalMinutes),
  ...parseJson(rule.conditionsJson, rule.actionsJson),
  isEnabled: rule.isEnabled,
  maxRunsPerHour: rule.maxRunsPerHour ?? DEFAULT_MAX_RUNS_PER_HOUR,
});

export const conditionsOf = (form: RuleForm) => ({ ...form.options, ...(form.filter?.items.length ? { filter: form.filter } : {}) });

export const toPayload = (form: RuleForm) => ({
  name: form.name,
  description: form.description,
  targetApp: form.targetApp,
  jobKey: form.jobKey,
  triggerType: form.triggerType,
  scheduleIntervalMinutes: form.schedule.minutes,
  scheduleCron: form.triggerType === 'Schedule' ? toCron(form.schedule) : null,
  triggerEventType: form.triggerType === 'Event' ? form.triggerEventType : null,
  conditionsJson: JSON.stringify(conditionsOf(form)),
  actionsJson: JSON.stringify(form.actions),
  isEnabled: form.isEnabled,
  maxRunsPerHour: form.maxRunsPerHour,
});

// KEEP IN STEP: backend/SamSyncOrbit.SharedData/Automation/InboundPayload.cs
/** The single values of a sample payload, as "payload.a.b" fields; lists and nulls are left out. */
export function payloadFields(sample: unknown, prefix = 'payload'): FieldDef[] {
  if (!sample || typeof sample !== 'object' || Array.isArray(sample)) return [];
  return Object.entries(sample).flatMap(([name, value]): FieldDef[] => {
    const key = `${prefix}.${name}`;
    if (typeof value === 'string') return [{ key, label: key, kind: 'text' }];
    if (typeof value === 'number') return [{ key, label: key, kind: 'number' }];
    if (typeof value === 'boolean') return [{ key, label: key, kind: 'bool' }];
    return payloadFields(value, key);
  });
}

/** The pasted sample as an object, undefined when the box is empty; throws when it is not a JSON object. */
export function parseSample(text: string): Record<string, unknown> | undefined {
  if (!text.trim()) return undefined;
  const value: unknown = JSON.parse(text);
  if (!value || typeof value !== 'object' || Array.isArray(value)) throw new Error('not an object');
  return value as Record<string, unknown>;
}

/** The fields every record-based action of the rule understands; none means the rule cannot be filtered. */
export function filterFields(form: RuleForm, isBuiltIn: boolean): FieldDef[] {
  if (form.triggerType === 'Api') return payloadFields(form.options.sample);
  if (form.triggerType === 'Event') return EVENTS[form.triggerEventType ?? '']?.fields ?? [];
  if (isBuiltIn && form.jobKey === 'escalations.check') return ESCALATION_FIELDS;
  const sets = form.actions.flatMap((a) => {
    const fields = ACTIONS[a.type]?.fields;
    return fields ? [fields] : [];
  });
  return sets.length ? sets[0].filter((f) => sets.every((s) => s.some((x) => x.key === f.key))) : [];
}

const notify = (title: string, message: string, roles: RoleName[]): Action => ({ type: 'notify', audience: 'roles', roles, title, message });

export const TEMPLATES: { name: string; form: Partial<RuleForm> }[] = [
  {
    name: 'Expire past-due renewals each morning',
    form: { schedule: { ...DEFAULT_SCHEDULE, time: '06:00' }, actions: [{ type: 'mark_expired_renewals' }] },
  },
  {
    name: 'Create tasks for new upgrade projects',
    form: {
      schedule: { ...DEFAULT_SCHEDULE, mode: 'interval', minutes: 15 },
      actions: [{ type: 'spawn_tasks' }],
      filter: { op: 'and', items: [{ field: 'workType', operator: 'eq', value: 'Upgrade' }] },
    },
  },
  {
    name: 'Monday invoice chaser',
    form: { schedule: { ...DEFAULT_SCHEDULE, mode: 'weekly' }, actions: [{ type: 'project_chaser' }], options: { onlyChargeable: true } },
  },
  {
    name: 'Monthly closure check',
    form: { schedule: { ...DEFAULT_SCHEDULE, mode: 'monthly' }, actions: [{ type: 'project_closer' }] },
  },
  {
    name: 'Weekly reminder to the team',
    form: {
      schedule: { ...DEFAULT_SCHEDULE, mode: 'weekly' },
      actions: [notify('Weekly reminder', 'Please bring your customer records up to date.', ['Lead', 'Consultant'])],
    },
  },
];
