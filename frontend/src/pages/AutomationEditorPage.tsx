import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import {
  ArrowDown,
  ArrowUp,
  Check,
  Clock,
  Copy,
  ExternalLink,
  GitBranch,
  Pencil,
  Play,
  Plus,
  RefreshCw,
  Trash2,
  Workflow,
  X,
  Zap,
} from 'lucide-react';
import { isLocalDevHost } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import {
  AutomationActionStep,
  AutomationActionType,
  AutomationJobRun,
  AutomationOverviewResponse,
  AutomationRule,
  RoleName,
  SaveAutomationRulePayload,
} from '../types';

const DEMO_AUTO_KEY = 'samsync_demo_automation_v1';

const ALL_ROLES: RoleName[] = ['Admin', 'Lead', 'Consultant', 'Support', 'CJT', 'ReadOnly'];

const INTERVAL_PRESETS: { label: string; minutes: number }[] = [
  { label: 'Every 15 mins', minutes: 15 },
  { label: 'Every hour', minutes: 60 },
  { label: 'Every 6 hours', minutes: 360 },
  { label: 'Daily (24h)', minutes: 1440 },
];

const ACTION_OPTIONS: { type: AutomationActionType; label: string; desc: string }[] = [
  { type: 'notify', label: 'Send Notification', desc: 'Push an in-app Bell alert to Whole Platform or specific Roles' },
  { type: 'mark_expired_renewals', label: 'Expire Past-Due Renewals', desc: 'Mark expired renewals & update account next-renewal rollups' },
  { type: 'spawn_tasks', label: 'Spawn Consultancy Tasks', desc: 'Create checklist tasks by work type for projects without tasks' },
  { type: 'project_chaser', label: 'Run Consultancy Chaser', desc: 'Scan overdue booked & uninvoiced projects and alert owners' },
  { type: 'project_closer', label: 'Audit Closure Readiness', desc: 'Check completed + invoiced projects ready for closure' },
  { type: 'sync_watermark', label: 'Update Sync Watermark', desc: 'Record integration checkpoint timestamp in Dev sandbox' },
];

type AutoTab = 'rules' | 'runs' | 'watermarks' | 'visual';

interface InternalEndpointSpec {
  id: string;
  label: string;
  method: 'GET' | 'POST';
  url: string;
  bodyHint?: string;
  purpose: string;
}

const ACA_INTERNAL_DOMAIN = 'internal.icysmoke-4960490a.uksouth.azurecontainerapps.io';

const N8N_INTERNAL_ENDPOINTS: InternalEndpointSpec[] = [
  {
    id: 'notify-send',
    label: 'Push In-App Notification',
    method: 'POST',
    url: `https://ca-notify-engine-dev.${ACA_INTERNAL_DOMAIN}/api/notifications/send`,
    bodyHint: '{ "title": "...", "message": "...", "audience": "roles", "recipientRoles": ["Admin", "Lead"], "deepLinkUrl": "/renewals" }',
    purpose: 'Delivers a live SSE Bell notification inside SAMSync (add X-Internal-Key header when set).',
  },
  {
    id: 'auto-trigger-job',
    label: 'Trigger Automation Job',
    method: 'POST',
    url: `https://ca-auto-engine-dev.${ACA_INTERNAL_DOMAIN}/api/jobs/trigger/{jobName}`,
    bodyHint: 'jobName values: renewal-alert, task-generator, project-chaser, or project-closure-audit',
    purpose: 'Executes a scheduled SAMSync automation job on demand from an n8n HTTP Request node.',
  },
  {
    id: 'auto-runs',
    label: 'Read Job Runs & Watermarks',
    method: 'GET',
    url: `https://ca-auto-engine-dev.${ACA_INTERNAL_DOMAIN}/api/jobs/runs`,
    purpose: 'Fetches the latest 40 job runs and integration sync watermark timestamps.',
  },
  {
    id: 'api-health',
    label: 'Core API Health Probe',
    method: 'GET',
    url: `https://ca-samsync-api-dev.${ACA_INTERNAL_DOMAIN}/api/health`,
    purpose: 'Checks API & PostgreSQL Dev connectivity before downstream steps run.',
  },
];

const N8N_STARTER_BLUEPRINTS: {
  id: string;
  title: string;
  trigger: string;
  nodes: string[];
  description: string;
}[] = [
  {
    id: 'bp-renewal-bell',
    title: 'Daily Renewal Escalation Digest',
    trigger: 'Schedule (08:30 UK Mon-Fri)',
    nodes: ['Schedule', 'HTTP POST renewal-alert', 'IF updates > 0', 'HTTP POST notifications/send'],
    description: 'Evaluates expiring accounts early each morning and pushes a direct Bell notification to Leads and Admins.',
  },
  {
    id: 'bp-consultancy-seeder',
    title: 'Consultancy Task Auto-Seeder',
    trigger: 'Webhook / Schedule (Every 30m)',
    nodes: ['Trigger', 'HTTP POST task-generator', 'HTTP POST notifications/send'],
    description: 'Ensures newly booked consultancy projects receive checklist tasks and notifies the assigned delivery channel.',
  },
  {
    id: 'bp-chaser-audit',
    title: 'End-of-Day Chaser & Closure Audit',
    trigger: 'Schedule (17:30 UK Mon-Fri)',
    nodes: ['Schedule', 'HTTP POST project-chaser', 'HTTP POST project-closure-audit', 'Ops Digest Push'],
    description: 'Chains overdue project chasing with closure readiness auditing and posts a daily wrap-up to Admins.',
  },
];

const ROLE_DEV_USER: Record<RoleName, string> = {
  Admin: 'Alex Morgan (Dev Admin)',
  Lead: 'Samira Patel (Dev Lead)',
  Consultant: 'Jordan Reed (Dev Consultant)',
  Support: 'Casey Brooks (Dev Support)',
  CJT: 'Taylor Green (Dev CJT)',
  ReadOnly: 'Riley Quinn (Read-Only)',
};

const DEMO_OVERVIEW: AutomationOverviewResponse = {
  engineConfigured: false,
  rules: [
    {
      id: 'demo-rule-1',
      name: 'Renewal Expiry & Account Rollup',
      description: 'Marks past-due active renewals as expired, recalculates account next-renewal dates, and alerts Leads/Admins.',
      targetApp: 'samsync',
      jobKey: 'renewals.expiry_check',
      triggerType: 'Schedule',
      scheduleIntervalMinutes: 60,
      conditionsJson: '{"includeAccountRollup":true}',
      actionsJson: JSON.stringify([
        { type: 'mark_expired_renewals', label: 'Expire past-due renewals & sync account rollups' },
        { type: 'notify', label: 'Notify Admins & Leads', audience: 'roles', roles: ['Admin', 'Lead'], deepLinkUrl: '/accounts' },
      ]),
      isEnabled: true,
      isBuiltIn: true,
      lastRunAt: new Date(Date.now() - 25 * 60_000).toISOString(),
      lastRunStatus: 'Succeeded',
      createdAt: new Date(Date.now() - 86_400_000).toISOString(),
      updatedAt: new Date(Date.now() - 25 * 60_000).toISOString(),
    },
    {
      id: 'demo-rule-2',
      name: 'Consultancy Task Auto-Spawner',
      description: 'Creates standard checklist tasks by work type for projects without tasks.',
      targetApp: 'samsync',
      jobKey: 'consultancy.task_spawner',
      triggerType: 'Schedule',
      scheduleIntervalMinutes: 15,
      conditionsJson: '{"onlyMissingTasks":true}',
      actionsJson: JSON.stringify([
        { type: 'spawn_tasks', label: 'Spawn checklist tasks by work type' },
      ]),
      isEnabled: true,
      isBuiltIn: true,
      lastRunAt: new Date(Date.now() - 10 * 60_000).toISOString(),
      lastRunStatus: 'Succeeded',
      createdAt: new Date(Date.now() - 86_400_000).toISOString(),
      updatedAt: new Date(Date.now() - 10 * 60_000).toISOString(),
    },
  ],
  runs: [
    {
      id: 'demo-run-1',
      jobName: 'renewals.expiry_check',
      targetApp: 'samsync',
      triggerSource: 'Schedule',
      status: 'Succeeded',
      startedAt: new Date(Date.now() - 25 * 60_000).toISOString(),
      finishedAt: new Date(Date.now() - 25 * 60_000 + 850).toISOString(),
      summaryJson: '{"checkedDate":"2026-12-09","markedExpiredCount":0,"accountProfilesUpdated":0}',
    },
  ],
  watermarks: [
    {
      id: 'demo-wm-1',
      integrationName: 'servicenow.cases',
      status: 'Idle',
      lastAttemptAt: new Date(Date.now() - 15 * 60_000).toISOString(),
      lastSuccessfulSyncAt: new Date(Date.now() - 15 * 60_000).toISOString(),
      retrievedRecordCount: 0,
      upsertedRecordCount: 0,
      updatedAt: new Date(Date.now() - 15 * 60_000).toISOString(),
    },
  ],
};

function buildHeaders(role: RoleName, contentType?: string): Record<string, string> {
  const headers: Record<string, string> = {};
  if (contentType) headers['Content-Type'] = contentType;
  if (isLocalDevHost()) {
    headers['X-Dev-Role'] = role;
    headers['X-Dev-User'] = ROLE_DEV_USER[role];
  }
  return headers;
}

function loadDemoOverview(): AutomationOverviewResponse {
  try {
    const raw = window.localStorage.getItem(DEMO_AUTO_KEY);
    if (raw) return JSON.parse(raw) as AutomationOverviewResponse;
  } catch {
    // Ignore storage errors
  }
  return DEMO_OVERVIEW;
}

function saveDemoOverview(data: AutomationOverviewResponse): void {
  try {
    window.localStorage.setItem(DEMO_AUTO_KEY, JSON.stringify(data));
  } catch {
    // Ignore storage errors
  }
}

function parseActions(json: string): AutomationActionStep[] {
  try {
    const parsed = JSON.parse(json || '[]') as unknown;
    return Array.isArray(parsed) ? (parsed as AutomationActionStep[]) : [];
  } catch {
    return [];
  }
}

function parseConditions(json: string): {
  workType: string;
  onlyChargeable: boolean;
  includeAccountRollup: boolean;
} {
  try {
    const parsed = JSON.parse(json || '{}') as Record<string, unknown>;
    return {
      workType: typeof parsed.workType === 'string' ? parsed.workType : '',
      onlyChargeable: parsed.onlyChargeable !== false,
      includeAccountRollup: parsed.includeAccountRollup !== false,
    };
  } catch {
    return { workType: '', onlyChargeable: true, includeAccountRollup: true };
  }
}

function formatDateTime(iso?: string | null): string {
  if (!iso) return 'Never';
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleString();
}

function formatInterval(minutes: number): string {
  if (minutes < 60) return `Every ${minutes}m`;
  if (minutes === 60) return 'Hourly';
  if (minutes < 1440) return `Every ${Math.round(minutes / 60)}h`;
  return `Every ${Math.round(minutes / 1440)}d`;
}

export const AutomationEditorPage: React.FC = () => {
  const { role, can, isAuthenticatedMode } = useRole();
  const { showToast } = useToast();
  const canManage = can('automation:manage');

  const [searchParams, setSearchParams] = useSearchParams();
  const rawTab = searchParams.get('tab');
  const tab: AutoTab =
    rawTab === 'runs' || rawTab === 'watermarks' || rawTab === 'visual' ? rawTab : 'rules';
  const setTab = (next: AutoTab) => {
    if (next === 'rules') {
      setSearchParams({}, { replace: true });
    } else {
      setSearchParams({ tab: next }, { replace: true });
    }
  };
  const [copiedId, setCopiedId] = useState<string | null>(null);
  const [overview, setOverview] = useState<AutomationOverviewResponse>({
    engineConfigured: false,
    visualWorkflowUrl: null,
    rules: [],
    runs: [],
    watermarks: [],
  });
  const [loading, setLoading] = useState(true);
  const [usingDemoFallback, setUsingDemoFallback] = useState(false);
  const [busyId, setBusyId] = useState<string | null>(null);

  // Drawer Editor State
  const [drawerOpen, setDrawerOpen] = useState(false);
  const [editingRule, setEditingRule] = useState<AutomationRule | null>(null);
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [targetApp, setTargetApp] = useState<'samsync' | 'orbit' | 'platform'>('samsync');
  const [triggerType, setTriggerType] = useState<'Schedule' | 'Event' | 'Manual'>('Schedule');
  const [intervalMinutes, setIntervalMinutes] = useState(60);
  const [triggerEventType, setTriggerEventType] = useState('samsync.account.created');
  const [isEnabled, setIsEnabled] = useState(true);
  const [condWorkType, setCondWorkType] = useState('');
  const [condOnlyChargeable, setCondOnlyChargeable] = useState(true);
  const [condAccountRollup, setCondAccountRollup] = useState(true);
  const [actions, setActions] = useState<AutomationActionStep[]>([
    {
      type: 'notify',
      title: 'Automation Alert',
      message: 'Triggered from SAMSync Automation Editor.',
      audience: 'roles',
      roles: ['Admin', 'Lead'],
      deepLinkUrl: '/',
    },
  ]);
  const [saving, setSaving] = useState(false);
  const [formError, setFormError] = useState('');

  const loadOverview = useCallback(async () => {
    setLoading(true);
    try {
      const res = await fetch('/api/automation/overview', {
        credentials: 'include',
        headers: buildHeaders(role),
      });
      if (res.ok) {
        const data = (await res.json()) as AutomationOverviewResponse;
        setOverview(data);
        setUsingDemoFallback(false);
        return;
      }
      if (!isAuthenticatedMode && isLocalDevHost()) {
        setOverview(loadDemoOverview());
        setUsingDemoFallback(true);
      }
    } catch {
      if (!isAuthenticatedMode && isLocalDevHost()) {
        setOverview(loadDemoOverview());
        setUsingDemoFallback(true);
      }
    } finally {
      setLoading(false);
    }
  }, [role, isAuthenticatedMode]);

  useEffect(() => {
    if (canManage) {
      void loadOverview();
    }
  }, [canManage, loadOverview]);

  const kpis = useMemo(() => {
    const totalRules = overview.rules.length;
    const enabledRules = overview.rules.filter((r) => r.isEnabled).length;
    const succeededRuns = overview.runs.filter((r) => r.status === 'Succeeded').length;
    const failedRuns = overview.runs.filter((r) => r.status === 'Failed').length;
    return { totalRules, enabledRules, succeededRuns, failedRuns };
  }, [overview]);

  if (!canManage) {
    return (
      <div className="alert-info">
        <strong>Access Restricted:</strong> Only <code>Admin</code> and <code>Lead</code> roles can
        manage automation rules and scheduled jobs.
      </div>
    );
  }

  const openNewDrawer = () => {
    setEditingRule(null);
    setName('');
    setDescription('');
    setTargetApp('samsync');
    setTriggerType('Schedule');
    setIntervalMinutes(60);
    setTriggerEventType('samsync.account.created');
    setIsEnabled(true);
    setCondWorkType('');
    setCondOnlyChargeable(true);
    setCondAccountRollup(true);
    setActions([
      {
        type: 'notify',
        title: 'Scheduled Platform Check',
        message: 'Automated rule check completed in SAMSync 2.0.',
        audience: 'roles',
        roles: ['Admin', 'Lead'],
        deepLinkUrl: '/',
      },
    ]);
    setFormError('');
    setDrawerOpen(true);
  };

  const openEditDrawer = (rule: AutomationRule) => {
    setEditingRule(rule);
    setName(rule.name);
    setDescription(rule.description ?? '');
    setTargetApp(rule.targetApp);
    setTriggerType(rule.triggerType);
    setIntervalMinutes(rule.scheduleIntervalMinutes || 60);
    setTriggerEventType(rule.triggerEventType ?? 'samsync.account.created');
    setIsEnabled(rule.isEnabled);

    const cond = parseConditions(rule.conditionsJson);
    setCondWorkType(cond.workType);
    setCondOnlyChargeable(cond.onlyChargeable);
    setCondAccountRollup(cond.includeAccountRollup);

    const parsedActions = parseActions(rule.actionsJson);
    setActions(
      parsedActions.length > 0
        ? parsedActions
        : [{ type: 'notify', title: rule.name, message: 'Automation executed.', audience: 'roles', roles: ['Admin'] }]
    );
    setFormError('');
    setDrawerOpen(true);
  };

  const addActionStep = () => {
    setActions((prev) => [
      ...prev,
      {
        type: 'notify',
        title: name.trim() || 'Automation Notification',
        message: 'Action executed by SAMSync Automation Engine.',
        audience: 'roles',
        roles: ['Admin', 'Lead'],
        deepLinkUrl: '/',
      },
    ]);
  };

  const updateActionStep = (idx: number, patch: Partial<AutomationActionStep>) => {
    setActions((prev) => prev.map((step, i) => (i === idx ? { ...step, ...patch } : step)));
  };

  const moveActionStep = (idx: number, dir: -1 | 1) => {
    setActions((prev) => {
      const target = idx + dir;
      if (target < 0 || target >= prev.length) return prev;
      const copy = [...prev];
      const [item] = copy.splice(idx, 1);
      copy.splice(target, 0, item);
      return copy;
    });
  };

  const removeActionStep = (idx: number) => {
    setActions((prev) => prev.filter((_, i) => i !== idx));
  };

  const handleSaveRule = async (e: React.FormEvent) => {
    e.preventDefault();
    setFormError('');

    if (!name.trim()) {
      setFormError('Rule name is required.');
      return;
    }
    if (!editingRule?.isBuiltIn && actions.length === 0) {
      setFormError('Add at least one action step.');
      return;
    }

    const conditionsObj: Record<string, unknown> = {
      includeAccountRollup: condAccountRollup,
      onlyChargeable: condOnlyChargeable,
    };
    if (condWorkType.trim()) {
      conditionsObj.workType = condWorkType.trim();
    }

    const payload: SaveAutomationRulePayload = {
      name: name.trim(),
      description: description.trim() || null,
      targetApp,
      jobKey: editingRule?.jobKey ?? 'custom.rule',
      triggerType,
      scheduleIntervalMinutes: Math.max(1, Number(intervalMinutes) || 60),
      triggerEventType: triggerType === 'Event' ? triggerEventType.trim() : null,
      conditionsJson: JSON.stringify(conditionsObj),
      actionsJson: JSON.stringify(actions),
      isEnabled,
    };

    if (usingDemoFallback) {
      const now = new Date().toISOString();
      const nextRules = editingRule
        ? overview.rules.map((r) =>
            r.id === editingRule.id ? { ...r, ...payload, updatedAt: now } : r
          )
        : [
            {
              id: `demo-rule-${Date.now()}`,
              ...payload,
              jobKey: 'custom.rule',
              isBuiltIn: false,
              createdAt: now,
              updatedAt: now,
            },
            ...overview.rules,
          ];
      const nextOverview = { ...overview, rules: nextRules };
      setOverview(nextOverview);
      saveDemoOverview(nextOverview);
      setDrawerOpen(false);
      showToast(editingRule ? 'Automation rule updated (Demo)' : 'Automation rule created (Demo)');
      return;
    }

    setSaving(true);
    try {
      const url = editingRule
        ? `/api/automation/rules/${encodeURIComponent(editingRule.id)}`
        : '/api/automation/rules';
      const method = editingRule ? 'PUT' : 'POST';

      const res = await fetch(url, {
        method,
        credentials: 'include',
        headers: buildHeaders(role, 'application/json'),
        body: JSON.stringify(payload),
      });

      if (!res.ok) {
        const err = (await res.json().catch(() => ({ error: `HTTP ${res.status}` }))) as {
          error?: string;
        };
        setFormError(err.error || `Failed to save rule (HTTP ${res.status})`);
        return;
      }

      setDrawerOpen(false);
      showToast(editingRule ? 'Automation rule updated' : 'Automation rule created');
      await loadOverview();
    } catch {
      setFormError('Network error while saving automation rule.');
    } finally {
      setSaving(false);
    }
  };

  const handleToggleRule = async (rule: AutomationRule) => {
    if (usingDemoFallback) {
      const nextOverview = {
        ...overview,
        rules: overview.rules.map((r) =>
          r.id === rule.id ? { ...r, isEnabled: !r.isEnabled } : r
        ),
      };
      setOverview(nextOverview);
      saveDemoOverview(nextOverview);
      showToast(`${rule.name} ${rule.isEnabled ? 'paused' : 'enabled'} (Demo)`);
      return;
    }

    setBusyId(rule.id);
    try {
      const res = await fetch(`/api/automation/rules/${encodeURIComponent(rule.id)}/toggle`, {
        method: 'POST',
        credentials: 'include',
        headers: buildHeaders(role),
      });
      if (!res.ok) {
        showToast('Failed to toggle automation rule', 'error');
        return;
      }
      showToast(`${rule.name} ${rule.isEnabled ? 'paused' : 'enabled'}`);
      await loadOverview();
    } catch {
      showToast('Error contacting automation engine', 'error');
    } finally {
      setBusyId(null);
    }
  };

  const handleRunRule = async (rule: AutomationRule) => {
    if (usingDemoFallback) {
      const now = new Date().toISOString();
      const newRun: AutomationJobRun = {
        id: `demo-run-${Date.now()}`,
        jobName: rule.isBuiltIn ? rule.jobKey : `rule:${rule.name}`,
        targetApp: rule.targetApp,
        triggerSource: 'Manual',
        status: 'Succeeded',
        startedAt: now,
        finishedAt: now,
        summaryJson: JSON.stringify({ ruleName: rule.name, mode: 'Demo' }),
      };
      const nextOverview: AutomationOverviewResponse = {
        ...overview,
        rules: overview.rules.map((r) =>
          r.id === rule.id ? { ...r, lastRunAt: now, lastRunStatus: 'Succeeded' } : r
        ),
        runs: [newRun, ...overview.runs],
      };
      setOverview(nextOverview);
      saveDemoOverview(nextOverview);
      showToast(`Executed "${rule.name}" (Demo)`);
      return;
    }

    setBusyId(rule.id);
    try {
      const res = await fetch(`/api/automation/rules/${encodeURIComponent(rule.id)}/run`, {
        method: 'POST',
        credentials: 'include',
        headers: buildHeaders(role),
      });
      if (!res.ok) {
        const err = (await res.json().catch(() => ({ error: 'Execution failed' }))) as {
          error?: string;
        };
        showToast(err.error || 'Failed to run rule', 'error');
        return;
      }
      const data = (await res.json()) as { run?: AutomationJobRun };
      const status = data.run?.status ?? 'Succeeded';
      showToast(
        `"${rule.name}" finished (${status})`,
        status === 'Failed' ? 'error' : 'success'
      );
      await loadOverview();
    } catch {
      showToast('Error running automation rule', 'error');
    } finally {
      setBusyId(null);
    }
  };

  const handleDeleteRule = async (rule: AutomationRule) => {
    if (rule.isBuiltIn) return;
    if (!window.confirm(`Delete custom automation "${rule.name}"?`)) return;

    if (usingDemoFallback) {
      const nextOverview = {
        ...overview,
        rules: overview.rules.filter((r) => r.id !== rule.id),
      };
      setOverview(nextOverview);
      saveDemoOverview(nextOverview);
      showToast(`Deleted "${rule.name}"`, 'info');
      return;
    }

    setBusyId(rule.id);
    try {
      const res = await fetch(`/api/automation/rules/${encodeURIComponent(rule.id)}`, {
        method: 'DELETE',
        credentials: 'include',
        headers: buildHeaders(role),
      });
      if (!res.ok) {
        showToast('Unable to delete rule', 'error');
        return;
      }
      showToast(`Deleted "${rule.name}"`, 'info');
      await loadOverview();
    } catch {
      showToast('Error deleting rule', 'error');
    } finally {
      setBusyId(null);
    }
  };

  const handleTriggerJob = async (jobName: string) => {
    setBusyId(jobName);
    try {
      const res = await fetch(`/api/automation/jobs/trigger/${encodeURIComponent(jobName)}`, {
        method: 'POST',
        credentials: 'include',
        headers: buildHeaders(role),
      });
      if (!res.ok) {
        showToast(`Failed to trigger ${jobName}`, 'error');
        return;
      }
      showToast(`Triggered "${jobName}"`);
      await loadOverview();
    } catch {
      showToast('Error triggering job', 'error');
    } finally {
      setBusyId(null);
    }
  };

  const handleCopyEndpoint = async (spec: InternalEndpointSpec) => {
    try {
      await navigator.clipboard.writeText(spec.url);
      setCopiedId(spec.id);
      showToast(`Copied ${spec.label} URL`);
      window.setTimeout(() => {
        setCopiedId((prev) => (prev === spec.id ? null : prev));
      }, 1800);
    } catch {
      showToast('Clipboard access unavailable — select and copy the URL manually.', 'info');
    }
  };

  return (
    <div className="page-stack">
      <div className="page-header">
        <div>
          <h1>Automation Editor</h1>
          <p className="page-subtitle">
            Build scheduled or event-driven rules, run platform jobs on demand, monitor sync
            watermarks on <code>ca-auto-engine-dev</code>, or launch the visual n8n workflow canvas.
          </p>
        </div>
        <div className="header-actions">
          {overview.visualWorkflowUrl && (
            <a
              href={overview.visualWorkflowUrl}
              target="_blank"
              rel="noopener noreferrer"
              className="btn btn-ghost"
            >
              <ExternalLink size={15} strokeWidth={1.5} aria-hidden="true" />
              <span>Open n8n Canvas</span>
            </a>
          )}
          <button
            type="button"
            className="btn btn-ghost"
            onClick={() => void loadOverview()}
            disabled={loading}
          >
            <RefreshCw size={15} strokeWidth={1.5} aria-hidden="true" />
            <span>Refresh</span>
          </button>
          <button type="button" className="btn btn-primary" onClick={openNewDrawer}>
            <Plus size={15} strokeWidth={1.75} aria-hidden="true" />
            <span>New Automation</span>
          </button>
        </div>
      </div>

      {!overview.engineConfigured && !usingDemoFallback && !loading && (
        <div className="alert-info">
          <strong>Engine Proxy Notice:</strong> <code>AUTO_ENGINE_URL</code> is not configured on
          this API instance — showing read-only database records.
        </div>
      )}

      <div className="kpi-grid">
        <div className="kpi-card">
          <span className="kpi-label">Total Rules</span>
          <span className="kpi-value">{kpis.totalRules}</span>
          <span className="kpi-meta">{kpis.enabledRules} active</span>
        </div>
        <div className="kpi-card">
          <span className="kpi-label">Recent Runs</span>
          <span className="kpi-value">{overview.runs.length}</span>
          <span className="kpi-meta">{kpis.succeededRuns} succeeded</span>
        </div>
        <div className="kpi-card">
          <span className="kpi-label">Failed Runs</span>
          <span className="kpi-value">{kpis.failedRuns}</span>
          <span className="kpi-meta">Latest 40 executions</span>
        </div>
        <div className="kpi-card">
          <span className="kpi-label">Sync Watermarks</span>
          <span className="kpi-value">{overview.watermarks.length}</span>
          <span className="kpi-meta">
            {overview.engineConfigured ? 'Engine connected' : 'Local / DB mode'}
          </span>
        </div>
      </div>

      <div className="auto-tabs" role="tablist">
        <button
          type="button"
          role="tab"
          aria-selected={tab === 'rules'}
          className={`auto-tab ${tab === 'rules' ? 'active' : ''}`}
          onClick={() => setTab('rules')}
        >
          <Workflow size={15} strokeWidth={1.5} aria-hidden="true" />
          <span>Automation Rules ({overview.rules.length})</span>
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={tab === 'runs'}
          className={`auto-tab ${tab === 'runs' ? 'active' : ''}`}
          onClick={() => setTab('runs')}
        >
          <Clock size={15} strokeWidth={1.5} aria-hidden="true" />
          <span>Run History ({overview.runs.length})</span>
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={tab === 'watermarks'}
          className={`auto-tab ${tab === 'watermarks' ? 'active' : ''}`}
          onClick={() => setTab('watermarks')}
        >
          <Zap size={15} strokeWidth={1.5} aria-hidden="true" />
          <span>Sync Watermarks ({overview.watermarks.length})</span>
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={tab === 'visual'}
          className={`auto-tab ${tab === 'visual' ? 'active' : ''}`}
          onClick={() => setTab('visual')}
        >
          <GitBranch size={15} strokeWidth={1.5} aria-hidden="true" />
          <span>Visual Canvas (n8n)</span>
        </button>
      </div>

      {tab === 'rules' && (
        <div className="auto-rules-grid">
          {overview.rules.map((rule) => {
            const ruleActions = parseActions(rule.actionsJson);
            const isBusy = busyId === rule.id;
            return (
              <article key={rule.id} className="card auto-rule-card">
                <div className="auto-rule-head">
                  <div className="auto-rule-badges">
                    <span className={`badge ${rule.isBuiltIn ? 'badge-blue' : 'badge-gray'}`}>
                      {rule.isBuiltIn ? 'Built-in' : 'Custom'}
                    </span>
                    <span className="badge badge-gray">
                      {rule.triggerType === 'Schedule'
                        ? formatInterval(rule.scheduleIntervalMinutes)
                        : rule.triggerType}
                    </span>
                    {rule.lastRunStatus && (
                      <span
                        className={`badge ${
                          rule.lastRunStatus === 'Succeeded'
                            ? 'badge-green'
                            : rule.lastRunStatus === 'Failed'
                              ? 'badge-red'
                              : 'badge-amber'
                        }`}
                      >
                        {rule.lastRunStatus}
                      </span>
                    )}
                  </div>
                  <label className="auto-switch" title={rule.isEnabled ? 'Disable rule' : 'Enable rule'}>
                    <input
                      type="checkbox"
                      checked={rule.isEnabled}
                      disabled={isBusy}
                      onChange={() => void handleToggleRule(rule)}
                    />
                    <span>{rule.isEnabled ? 'Enabled' : 'Paused'}</span>
                  </label>
                </div>

                <h3 className="auto-rule-title">{rule.name}</h3>
                {rule.description && <p className="auto-rule-desc">{rule.description}</p>}

                <div className="auto-step-flow">
                  <span className="auto-step-chip">
                    Trigger:{' '}
                    {rule.triggerType === 'Schedule'
                      ? formatInterval(rule.scheduleIntervalMinutes)
                      : rule.triggerEventType || rule.triggerType}
                  </span>
                  {ruleActions.map((act, idx) => (
                    <span key={`${rule.id}-act-${idx}`} className="auto-step-chip">
                      {idx + 1}. {act.label || act.title || act.type}
                    </span>
                  ))}
                </div>

                <div className="auto-rule-foot">
                  <span className="auto-last-run">
                    Last run: <strong>{formatDateTime(rule.lastRunAt)}</strong>
                  </span>
                  <div className="auto-rule-actions">
                    <button
                      type="button"
                      className="btn btn-ghost btn-sm"
                      disabled={isBusy}
                      onClick={() => openEditDrawer(rule)}
                    >
                      <Pencil size={13} strokeWidth={1.5} aria-hidden="true" />
                      <span>Edit</span>
                    </button>
                    {!rule.isBuiltIn && (
                      <button
                        type="button"
                        className="btn btn-ghost btn-sm"
                        disabled={isBusy}
                        onClick={() => void handleDeleteRule(rule)}
                        title="Delete custom rule"
                      >
                        <Trash2 size={13} strokeWidth={1.5} aria-hidden="true" />
                      </button>
                    )}
                    <button
                      type="button"
                      className="btn btn-primary btn-sm"
                      disabled={isBusy}
                      onClick={() => void handleRunRule(rule)}
                    >
                      <Play size={13} strokeWidth={1.5} aria-hidden="true" />
                      <span>{isBusy ? 'Running...' : 'Run Now'}</span>
                    </button>
                  </div>
                </div>
              </article>
            );
          })}
        </div>
      )}

      {tab === 'runs' && (
        <div className="card">
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Job / Rule</th>
                  <th>Source</th>
                  <th>Status</th>
                  <th>Started</th>
                  <th>Summary</th>
                </tr>
              </thead>
              <tbody>
                {overview.runs.length === 0 ? (
                  <tr>
                    <td colSpan={5} style={{ textAlign: 'center', padding: 24 }}>
                      No automation runs recorded yet.
                    </td>
                  </tr>
                ) : (
                  overview.runs.map((run) => (
                    <tr key={run.id}>
                      <td>
                        <strong>{run.jobName}</strong>
                        <div style={{ fontSize: 12, color: 'var(--muted)' }}>{run.targetApp}</div>
                      </td>
                      <td>
                        <span className="badge badge-gray">{run.triggerSource}</span>
                      </td>
                      <td>
                        <span
                          className={`badge ${
                            run.status === 'Succeeded'
                              ? 'badge-green'
                              : run.status === 'Failed'
                                ? 'badge-red'
                                : 'badge-amber'
                          }`}
                        >
                          {run.status}
                        </span>
                      </td>
                      <td>{formatDateTime(run.startedAt)}</td>
                      <td>
                        <code className="auto-summary-code">{run.summaryJson}</code>
                      </td>
                    </tr>
                  ))
                )}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {tab === 'visual' && (
        <div className="auto-visual-stack">
          <div className="card auto-visual-hero">
            <div className="auto-visual-hero-head">
              <div className="auto-rule-badges">
                <span className={`badge ${overview.visualWorkflowUrl ? 'badge-green' : 'badge-amber'}`}>
                  {overview.visualWorkflowUrl ? 'Connected · VPN-Locked (149.13.201.77/32)' : 'Awaiting Provisioning'}
                </span>
                <span className="badge badge-gray">n8n Community Edition · PostgreSQL Backed</span>
              </div>
              {overview.visualWorkflowUrl ? (
                <a
                  href={overview.visualWorkflowUrl}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="btn btn-primary"
                >
                  <ExternalLink size={15} strokeWidth={1.5} aria-hidden="true" />
                  <span>Open Visual Workflow Canvas</span>
                </a>
              ) : (
                <button
                  type="button"
                  className="btn btn-ghost"
                  onClick={() => void loadOverview()}
                  disabled={loading}
                >
                  <RefreshCw size={15} strokeWidth={1.5} aria-hidden="true" />
                  <span>Check Connection</span>
                </button>
              )}
            </div>

            <h2 className="auto-visual-title">Drag-and-Drop Workflow Editor (n8n)</h2>
            <p className="auto-rule-desc">
              Design multi-step visual flows with schedules, conditional branches, HTTP nodes, and
              webhooks inside <code>ca-n8n-dev</code> backed by the isolated <code>n8n_dev</code>{' '}
              database. Opens in a dedicated tab so SSE live executions and n8n session cookies stay
              isolated from iframe restrictions.
            </p>

            {overview.visualWorkflowUrl ? (
              <div className="auto-visual-meta">
                <span>
                  Active Canvas URL: <code>{overview.visualWorkflowUrl}</code>
                </span>
                <span className="muted">
                  Scale-to-zero active in Dev — first wake after idle takes ~15-30 seconds.
                </span>
              </div>
            ) : (
              <div className="alert-info">
                <strong>One-time setup required:</strong> Run{' '}
                <code>powershell -NoProfile -ExecutionPolicy Bypass -File ".\SAMSync 2.0\infra\deploy-n8n-dev.ps1"</code>{' '}
                to create <code>ca-n8n-dev</code> with your PostgreSQL admin password and bind{' '}
                <code>VISUAL_WORKFLOW_URL</code>.
              </div>
            )}
          </div>

          <div className="card">
            <div className="card-header">
              <div>
                <h3>Internal Container App Endpoints for n8n HTTP Request Nodes</h3>
                <p className="card-subtitle">
                  Because <code>ca-n8n-dev</code> runs inside <code>cae-samsyncorbit-dev</code>,
                  flows can call internal SAMSync microservices directly without going through external
                  VPN IP restrictions.
                </p>
              </div>
            </div>
            <div className="auto-endpoint-list">
              {N8N_INTERNAL_ENDPOINTS.map((ep) => (
                <div key={ep.id} className="auto-endpoint-row">
                  <div className="auto-endpoint-main">
                    <div className="auto-endpoint-title">
                      <span className={`badge ${ep.method === 'POST' ? 'badge-blue' : 'badge-gray'}`}>
                        {ep.method}
                      </span>
                      <strong>{ep.label}</strong>
                    </div>
                    <code className="auto-endpoint-url">{ep.url}</code>
                    <p className="auto-endpoint-desc">{ep.purpose}</p>
                    {ep.bodyHint && (
                      <code className="auto-endpoint-hint">{ep.bodyHint}</code>
                    )}
                  </div>
                  <button
                    type="button"
                    className="btn btn-ghost btn-sm"
                    onClick={() => void handleCopyEndpoint(ep)}
                  >
                    {copiedId === ep.id ? (
                      <Check size={14} strokeWidth={1.75} aria-hidden="true" />
                    ) : (
                      <Copy size={14} strokeWidth={1.5} aria-hidden="true" />
                    )}
                    <span>{copiedId === ep.id ? 'Copied' : 'Copy URL'}</span>
                  </button>
                </div>
              ))}
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <div>
                <h3>Starter Blueprints</h3>
                <p className="card-subtitle">
                  Recommended visual flow patterns connecting n8n nodes to SAMSync Dev APIs.
                </p>
              </div>
            </div>
            <div className="auto-rules-grid">
              {N8N_STARTER_BLUEPRINTS.map((bp) => (
                <article key={bp.id} className="card auto-rule-card">
                  <div className="auto-rule-head">
                    <span className="badge badge-blue">Blueprint</span>
                    <span className="badge badge-gray">{bp.trigger}</span>
                  </div>
                  <h4 className="auto-rule-title">{bp.title}</h4>
                  <p className="auto-rule-desc">{bp.description}</p>
                  <div className="auto-step-flow">
                    {bp.nodes.map((node, idx) => (
                      <span key={`${bp.id}-n-${idx}`} className="auto-step-chip">
                        {idx + 1}. {node}
                      </span>
                    ))}
                  </div>
                </article>
              ))}
            </div>
          </div>
        </div>
      )}

      {tab === 'watermarks' && (
        <div className="card">
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Integration</th>
                  <th>Status</th>
                  <th>Last Attempt</th>
                  <th>Last Success</th>
                  <th>Counts</th>
                  <th>Action</th>
                </tr>
              </thead>
              <tbody>
                {overview.watermarks.length === 0 ? (
                  <tr>
                    <td colSpan={6} style={{ textAlign: 'center', padding: 24 }}>
                      No sync watermarks recorded yet. Run the ServiceNow sync rule to initialize.
                    </td>
                  </tr>
                ) : (
                  overview.watermarks.map((wm) => (
                    <tr key={wm.id}>
                      <td>
                        <strong>{wm.integrationName}</strong>
                      </td>
                      <td>
                        <span className="badge badge-green">{wm.status}</span>
                      </td>
                      <td>{formatDateTime(wm.lastAttemptAt)}</td>
                      <td>{formatDateTime(wm.lastSuccessfulSyncAt)}</td>
                      <td>
                        {wm.retrievedRecordCount} read / {wm.upsertedRecordCount} upserted
                      </td>
                      <td>
                        <button
                          type="button"
                          className="btn btn-ghost btn-sm"
                          disabled={busyId === wm.integrationName || usingDemoFallback}
                          onClick={() => void handleTriggerJob(wm.integrationName)}
                        >
                          <Play size={13} strokeWidth={1.5} aria-hidden="true" />
                          <span>Run Sync</span>
                        </button>
                      </td>
                    </tr>
                  ))
                )}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {tab === 'visual' && (
        <div className="auto-visual-stack">
          <div className="card auto-visual-hero">
            <div className="auto-visual-hero-head">
              <div className="auto-rule-badges">
                <span className={`badge ${overview.visualWorkflowUrl ? 'badge-green' : 'badge-amber'}`}>
                  {overview.visualWorkflowUrl ? 'Connected · VPN-Locked (149.13.201.77/32)' : 'Awaiting Provisioning'}
                </span>
                <span className="badge badge-gray">n8n Community Edition · PostgreSQL Backed</span>
              </div>
              {overview.visualWorkflowUrl ? (
                <a
                  href={overview.visualWorkflowUrl}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="btn btn-primary"
                >
                  <ExternalLink size={15} strokeWidth={1.5} aria-hidden="true" />
                  <span>Open Visual Workflow Canvas</span>
                </a>
              ) : (
                <button
                  type="button"
                  className="btn btn-ghost"
                  onClick={() => void loadOverview()}
                  disabled={loading}
                >
                  <RefreshCw size={15} strokeWidth={1.5} aria-hidden="true" />
                  <span>Check Connection</span>
                </button>
              )}
            </div>

            <h2 className="auto-visual-title">Drag-and-Drop Workflow Editor (n8n)</h2>
            <p className="auto-rule-desc">
              Design multi-step visual flows with schedules, conditional branches, HTTP nodes, and
              webhooks inside <code>ca-n8n-dev</code> backed by the isolated <code>n8n_dev</code>{' '}
              database. Opens in a dedicated tab so SSE live executions and n8n session cookies stay
              isolated from iframe restrictions.
            </p>

            {overview.visualWorkflowUrl ? (
              <div className="auto-visual-meta">
                <span>
                  Active Canvas URL: <code>{overview.visualWorkflowUrl}</code>
                </span>
                <span className="muted">
                  Scale-to-zero active in Dev — first wake after idle takes ~15-30 seconds.
                </span>
              </div>
            ) : (
              <div className="alert-info">
                <strong>One-time setup required:</strong> Run{' '}
                <code>powershell -NoProfile -ExecutionPolicy Bypass -File ".\SAMSync 2.0\infra\deploy-n8n-dev.ps1"</code>{' '}
                to create <code>ca-n8n-dev</code> with your PostgreSQL admin password and bind{' '}
                <code>VISUAL_WORKFLOW_URL</code>.
              </div>
            )}
          </div>

          <div className="card">
            <div className="card-header">
              <div>
                <h3>Internal Container App Endpoints for n8n HTTP Request Nodes</h3>
                <p className="card-subtitle">
                  Because <code>ca-n8n-dev</code> runs inside <code>cae-samsyncorbit-dev</code>,
                  flows can call internal SAMSync microservices directly without going through external
                  VPN IP restrictions.
                </p>
              </div>
            </div>
            <div className="auto-endpoint-list">
              {N8N_INTERNAL_ENDPOINTS.map((ep) => (
                <div key={ep.id} className="auto-endpoint-row">
                  <div className="auto-endpoint-main">
                    <div className="auto-endpoint-title">
                      <span className={`badge ${ep.method === 'POST' ? 'badge-blue' : 'badge-gray'}`}>
                        {ep.method}
                      </span>
                      <strong>{ep.label}</strong>
                    </div>
                    <code className="auto-endpoint-url">{ep.url}</code>
                    <p className="auto-endpoint-desc">{ep.purpose}</p>
                    {ep.bodyHint && (
                      <code className="auto-endpoint-hint">{ep.bodyHint}</code>
                    )}
                  </div>
                  <button
                    type="button"
                    className="btn btn-ghost btn-sm"
                    onClick={() => void handleCopyEndpoint(ep)}
                  >
                    {copiedId === ep.id ? (
                      <Check size={14} strokeWidth={1.75} aria-hidden="true" />
                    ) : (
                      <Copy size={14} strokeWidth={1.5} aria-hidden="true" />
                    )}
                    <span>{copiedId === ep.id ? 'Copied' : 'Copy URL'}</span>
                  </button>
                </div>
              ))}
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <div>
                <h3>Starter Blueprints</h3>
                <p className="card-subtitle">
                  Recommended visual flow patterns connecting n8n nodes to SAMSync Dev APIs.
                </p>
              </div>
            </div>
            <div className="auto-rules-grid">
              {N8N_STARTER_BLUEPRINTS.map((bp) => (
                <article key={bp.id} className="card auto-rule-card">
                  <div className="auto-rule-head">
                    <span className="badge badge-blue">Blueprint</span>
                    <span className="badge badge-gray">{bp.trigger}</span>
                  </div>
                  <h4 className="auto-rule-title">{bp.title}</h4>
                  <p className="auto-rule-desc">{bp.description}</p>
                  <div className="auto-step-flow">
                    {bp.nodes.map((node, idx) => (
                      <span key={`${bp.id}-n-${idx}`} className="auto-step-chip">
                        {idx + 1}. {node}
                      </span>
                    ))}
                  </div>
                </article>
              ))}
            </div>
          </div>
        </div>
      )}

      {drawerOpen && (
        <div className="drawer-backdrop" role="presentation" onClick={() => !saving && setDrawerOpen(false)}>
          <div
            className="drawer"
            role="dialog"
            aria-modal="true"
            aria-labelledby="auto-drawer-title"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="drawer-header">
              <h3 id="auto-drawer-title">
                {editingRule ? `Edit Automation: ${editingRule.name}` : 'Create Automation Rule'}
              </h3>
              <button
                type="button"
                className="btn-icon"
                onClick={() => !saving && setDrawerOpen(false)}
                aria-label="Close automation editor"
              >
                <X size={16} strokeWidth={1.5} aria-hidden="true" />
              </button>
            </div>

            <form onSubmit={(e) => void handleSaveRule(e)} style={{ display: 'flex', flexDirection: 'column', flex: 1, minHeight: 0 }}>
              <div className="drawer-body auto-drawer-body">
                {formError && (
                  <div className="notif-error-banner" role="alert">
                    {formError}
                  </div>
                )}

                <section className="auto-editor-section">
                  <h4>1. Trigger &amp; Identity</h4>
                  <label className="notif-field">
                    <span className="notif-field-label">Rule Name *</span>
                    <input
                      type="text"
                      required
                      maxLength={120}
                      value={name}
                      onChange={(e) => setName(e.target.value)}
                      placeholder="e.g., Weekly Renewal & Consultancy Check"
                      className="notif-input"
                    />
                  </label>
                  <label className="notif-field">
                    <span className="notif-field-label">Description</span>
                    <textarea
                      rows={2}
                      value={description}
                      onChange={(e) => setDescription(e.target.value)}
                      placeholder="Explain what this automation does..."
                      className="notif-input"
                    />
                  </label>

                  <div className="auto-grid-2">
                    <label className="notif-field">
                      <span className="notif-field-label">Target App</span>
                      <select
                        value={targetApp}
                        onChange={(e) => setTargetApp(e.target.value as 'samsync' | 'orbit' | 'platform')}
                        className="notif-input"
                      >
                        <option value="samsync">SAMSync 2.0</option>
                        <option value="platform">Shared Platform</option>
                        <option value="orbit">Orbit</option>
                      </select>
                    </label>
                    <label className="notif-field">
                      <span className="notif-field-label">Trigger Mode</span>
                      <select
                        value={triggerType}
                        onChange={(e) => setTriggerType(e.target.value as 'Schedule' | 'Event' | 'Manual')}
                        className="notif-input"
                      >
                        <option value="Schedule">Scheduled Interval</option>
                        <option value="Manual">Manual On-Demand Only</option>
                        <option value="Event">Domain Event Trigger</option>
                      </select>
                    </label>
                  </div>

                  {triggerType === 'Schedule' && (
                    <div className="notif-field">
                      <span className="notif-field-label">Run Frequency (minutes)</span>
                      <div className="auto-presets-row">
                        {INTERVAL_PRESETS.map((p) => (
                          <button
                            key={p.minutes}
                            type="button"
                            className={`notif-role-chip ${intervalMinutes === p.minutes ? 'active' : ''}`}
                            onClick={() => setIntervalMinutes(p.minutes)}
                          >
                            {p.label}
                          </button>
                        ))}
                        <input
                          type="number"
                          min={1}
                          max={43200}
                          value={intervalMinutes}
                          onChange={(e) => setIntervalMinutes(Number(e.target.value))}
                          className="notif-input"
                          style={{ width: 96 }}
                        />
                      </div>
                    </div>
                  )}

                  {triggerType === 'Event' && (
                    <label className="notif-field">
                      <span className="notif-field-label">Event Type</span>
                      <input
                        type="text"
                        value={triggerEventType}
                        onChange={(e) => setTriggerEventType(e.target.value)}
                        placeholder="samsync.account.created"
                        className="notif-input"
                      />
                    </label>
                  )}

                  <label className="notif-pref-row">
                    <input
                      type="checkbox"
                      checked={isEnabled}
                      onChange={(e) => setIsEnabled(e.target.checked)}
                    />
                    <span>Rule enabled immediately</span>
                  </label>
                </section>

                <section className="auto-editor-section">
                  <h4>2. Conditions &amp; Filters</h4>
                  <div className="auto-grid-2">
                    <label className="notif-field">
                      <span className="notif-field-label">Consultancy Work Type Filter (optional)</span>
                      <select
                        value={condWorkType}
                        onChange={(e) => setCondWorkType(e.target.value)}
                        className="notif-input"
                      >
                        <option value="">All Work Types</option>
                        <option value="Healthcheck">Healthcheck</option>
                        <option value="Implementation">Implementation</option>
                        <option value="Migration">Migration</option>
                        <option value="Upgrade">Upgrade</option>
                        <option value="Scoping">Scoping</option>
                      </select>
                    </label>
                    <div className="notif-field" style={{ justifyContent: 'center', paddingTop: 12 }}>
                      <label className="notif-pref-row">
                        <input
                          type="checkbox"
                          checked={condAccountRollup}
                          onChange={(e) => setCondAccountRollup(e.target.checked)}
                        />
                        <span>Sync account renewal rollups</span>
                      </label>
                      <label className="notif-pref-row">
                        <input
                          type="checkbox"
                          checked={condOnlyChargeable}
                          onChange={(e) => setCondOnlyChargeable(e.target.checked)}
                        />
                        <span>Chasers: chargeable projects only</span>
                      </label>
                    </div>
                  </div>
                </section>

                <section className="auto-editor-section">
                  <div className="auto-section-head">
                    <h4>3. Ordered Actions ({actions.length})</h4>
                    {!editingRule?.isBuiltIn && (
                      <button type="button" className="btn btn-ghost btn-sm" onClick={addActionStep}>
                        <Plus size={14} strokeWidth={1.5} aria-hidden="true" />
                        <span>Add Action</span>
                      </button>
                    )}
                  </div>

                  {editingRule?.isBuiltIn && (
                    <p className="auto-rule-desc" style={{ margin: 0 }}>
                      Built-in system actions are locked; you can adjust name, schedule, conditions,
                      and enabled state above.
                    </p>
                  )}

                  <div className="auto-actions-list">
                    {actions.map((step, idx) => (
                      <div key={`step-${idx}`} className="auto-action-card">
                        <div className="auto-action-top">
                          <span className="badge badge-blue">Step {idx + 1}</span>
                          {!editingRule?.isBuiltIn && (
                            <div className="auto-action-controls">
                              <button
                                type="button"
                                className="btn-icon"
                                disabled={idx === 0}
                                onClick={() => moveActionStep(idx, -1)}
                                title="Move up"
                              >
                                <ArrowUp size={13} strokeWidth={1.5} aria-hidden="true" />
                              </button>
                              <button
                                type="button"
                                className="btn-icon"
                                disabled={idx === actions.length - 1}
                                onClick={() => moveActionStep(idx, 1)}
                                title="Move down"
                              >
                                <ArrowDown size={13} strokeWidth={1.5} aria-hidden="true" />
                              </button>
                              <button
                                type="button"
                                className="btn-icon"
                                onClick={() => removeActionStep(idx)}
                                title="Remove step"
                              >
                                <Trash2 size={13} strokeWidth={1.5} aria-hidden="true" />
                              </button>
                            </div>
                          )}
                        </div>

                        <label className="notif-field">
                          <span className="notif-field-label">Action Type</span>
                          <select
                            disabled={Boolean(editingRule?.isBuiltIn)}
                            value={step.type}
                            onChange={(e) =>
                              updateActionStep(idx, {
                                type: e.target.value as AutomationActionType,
                              })
                            }
                            className="notif-input"
                          >
                            {ACTION_OPTIONS.map((opt) => (
                              <option key={opt.type} value={opt.type}>
                                {opt.label}
                              </option>
                            ))}
                          </select>
                        </label>

                        {step.type === 'notify' && !editingRule?.isBuiltIn && (
                          <div className="auto-notify-fields">
                            <div className="auto-grid-2">
                              <label className="notif-field">
                                <span className="notif-field-label">Notification Title</span>
                                <input
                                  type="text"
                                  value={step.title ?? ''}
                                  onChange={(e) => updateActionStep(idx, { title: e.target.value })}
                                  className="notif-input"
                                />
                              </label>
                              <label className="notif-field">
                                <span className="notif-field-label">Audience</span>
                                <select
                                  value={step.audience ?? 'roles'}
                                  onChange={(e) =>
                                    updateActionStep(idx, {
                                      audience: e.target.value as 'all' | 'roles',
                                    })
                                  }
                                  className="notif-input"
                                >
                                  <option value="roles">Specific Roles</option>
                                  <option value="all">Whole Platform</option>
                                </select>
                              </label>
                            </div>
                            <label className="notif-field">
                              <span className="notif-field-label">Message</span>
                              <input
                                type="text"
                                value={step.message ?? ''}
                                onChange={(e) => updateActionStep(idx, { message: e.target.value })}
                                className="notif-input"
                              />
                            </label>
                            {(step.audience ?? 'roles') === 'roles' && (
                              <div className="notif-roles-grid">
                                {ALL_ROLES.map((r) => {
                                  const selected = (step.roles ?? []).includes(r);
                                  return (
                                    <button
                                      key={r}
                                      type="button"
                                      className={`notif-role-chip ${selected ? 'active' : ''}`}
                                      onClick={() => {
                                        const current = step.roles ?? [];
                                        const next = selected
                                          ? current.filter((x) => x !== r)
                                          : [...current, r];
                                        updateActionStep(idx, { roles: next });
                                      }}
                                    >
                                      {r}
                                    </button>
                                  );
                                })}
                              </div>
                            )}
                          </div>
                        )}
                      </div>
                    ))}
                  </div>
                </section>
              </div>

              <div className="modal-footer">
                <button
                  type="button"
                  className="btn btn-ghost"
                  disabled={saving}
                  onClick={() => setDrawerOpen(false)}
                >
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary" disabled={saving}>
                  <span>{saving ? 'Saving...' : editingRule ? 'Save Changes' : 'Create Rule'}</span>
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
