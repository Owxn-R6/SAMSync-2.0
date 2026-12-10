import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  Check,
  Copy,
  KeyRound,
  Plus,
  RefreshCw,
  RotateCcw,
  Shield,
  Trash2,
  X,
} from 'lucide-react';
import { isLocalDevHost } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import {
  ApiClientSecretResult,
  ApiClientSummary,
  ApiPermissionLevel,
  ApiResourceDescriptor,
  RoleName,
  SaveApiClientPayload,
} from '../types';

const DEMO_API_CLIENTS_KEY = 'samsync_demo_api_clients_v1';

const DEFAULT_RESOURCES: ApiResourceDescriptor[] = [
  { key: 'accounts', label: 'Accounts', description: 'Customer CRM profiles & managed service details', supportsWrite: true, supportsDelete: true },
  { key: 'renewals', label: 'Renewals', description: 'Contract renewals & license schedules', supportsWrite: true, supportsDelete: true },
  { key: 'consultancy', label: 'Consultancy', description: 'Consultancy projects, PO/SOW refs, and delivery status', supportsWrite: true, supportsDelete: true },
  { key: 'tasks', label: 'Consultancy Tasks', description: 'Project tasks and effort tracking', supportsWrite: true, supportsDelete: true },
  { key: 'documents', label: 'Documents', description: 'Healthcheck and Buildsheet records', supportsWrite: true, supportsDelete: true },
  { key: 'servers', label: 'Servers', description: 'Master server telemetry & status (read-only)', supportsWrite: false, supportsDelete: false },
  { key: 'cases', label: 'Support Cases', description: 'Support cases and assignment state', supportsWrite: true, supportsDelete: true },
  { key: 'mappings', label: 'ServiceNow Mappings', description: 'ServiceNow account crosswalk mappings', supportsWrite: true, supportsDelete: true },
  { key: 'bugs', label: 'Bugs & Features', description: 'Bug reports and feature requests', supportsWrite: true, supportsDelete: true },
  { key: 'pages', label: 'Page Studio', description: 'Built-in page overrides and custom HTML pages', supportsWrite: true, supportsDelete: true },
  { key: 'notes', label: 'Timeline Notes', description: 'Entity activity notes & timeline items', supportsWrite: true, supportsDelete: true },
  { key: 'automation', label: 'Automation Engine', description: 'Automation rules, job triggers, and run logs', supportsWrite: true, supportsDelete: false },
  { key: 'notifications', label: 'Notifications', description: 'Dispatch in-app/platform notifications', supportsWrite: true, supportsDelete: false },
];

const PERMISSION_PRESETS: {
  id: string;
  label: string;
  permissions: Record<string, ApiPermissionLevel>;
}[] = [
  {
    id: 'readonly',
    label: 'Read-Only Reporting',
    permissions: {
      accounts: 'read',
      renewals: 'read',
      consultancy: 'read',
      tasks: 'read',
      documents: 'read',
      servers: 'read',
      cases: 'read',
      mappings: 'read',
      bugs: 'read',
      notes: 'read',
    },
  },
  {
    id: 'n8n',
    label: 'n8n Automation',
    permissions: {
      accounts: 'read',
      renewals: 'write',
      consultancy: 'read',
      tasks: 'write',
      cases: 'write',
      mappings: 'write',
      automation: 'write',
      notifications: 'write',
    },
  },
  {
    id: 'orbit',
    label: 'ORBIT Integration',
    permissions: {
      accounts: 'write',
      renewals: 'read',
      servers: 'read',
      mappings: 'write',
      notes: 'write',
      notifications: 'write',
    },
  },
  {
    id: 'full',
    label: 'Full Platform API',
    permissions: {
      accounts: 'admin',
      renewals: 'admin',
      consultancy: 'admin',
      tasks: 'admin',
      documents: 'admin',
      servers: 'read',
      cases: 'admin',
      mappings: 'admin',
      bugs: 'admin',
      pages: 'admin',
      notes: 'admin',
      automation: 'write',
      notifications: 'write',
    },
  },
];

function buildHeaders(role: RoleName, json = false): Record<string, string> {
  const headers: Record<string, string> = {};
  if (json) headers['Content-Type'] = 'application/json';
  if (isLocalDevHost()) {
    headers['X-Dev-Role'] = role;
    headers['X-Dev-User'] = `${role.toLowerCase()}@softcat.com`;
  }
  return headers;
}

function randomHex(bytesLen: number): string {
  const bytes = new Uint8Array(bytesLen);
  crypto.getRandomValues(bytes);
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
}

function expandDemoScopes(perms: Record<string, ApiPermissionLevel>): string[] {
  const scopes: string[] = [];
  for (const [key, lvl] of Object.entries(perms)) {
    if (lvl === 'read') scopes.push(`${key}:read`);
    if (lvl === 'write') scopes.push(`${key}:read`, `${key}:write`);
    if (lvl === 'admin') scopes.push(`${key}:read`, `${key}:write`, `${key}:delete`);
  }
  return scopes;
}

function loadDemoClients(): ApiClientSummary[] {
  try {
    const raw = window.localStorage.getItem(DEMO_API_CLIENTS_KEY);
    if (raw) {
      const parsed = JSON.parse(raw) as ApiClientSummary[];
      if (Array.isArray(parsed)) return parsed;
    }
  } catch {
    // Ignore storage errors
  }
  return [];
}

function saveDemoClients(items: ApiClientSummary[]): void {
  try {
    window.localStorage.setItem(DEMO_API_CLIENTS_KEY, JSON.stringify(items));
  } catch {
    // Ignore storage errors
  }
}

function formatDateTime(iso?: string | null): string {
  if (!iso) return 'Never';
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleString();
}

export const ApiInstancesPage: React.FC = () => {
  const { role, can, isAuthenticatedMode } = useRole();
  const { showToast } = useToast();
  const canManage = can('users:manage');

  const [clients, setClients] = useState<ApiClientSummary[]>([]);
  const [resources, setResources] = useState<ApiResourceDescriptor[]>(DEFAULT_RESOURCES);
  const [loading, setLoading] = useState(true);
  const [usingDemoFallback, setUsingDemoFallback] = useState(false);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [copiedKey, setCopiedKey] = useState<string | null>(null);

  // Create / Edit drawer state
  const [drawerOpen, setDrawerOpen] = useState(false);
  const [editingClient, setEditingClient] = useState<ApiClientSummary | null>(null);
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [isActive, setIsActive] = useState(true);
  const [expiresAtDate, setExpiresAtDate] = useState('');
  const [permissions, setPermissions] = useState<Record<string, ApiPermissionLevel>>({
    accounts: 'read',
    automation: 'write',
    notifications: 'write',
  });
  const [saving, setSaving] = useState(false);
  const [formError, setFormError] = useState('');

  // One-time secret reveal modal state
  const [revealedSecret, setRevealedSecret] = useState<ApiClientSecretResult | null>(null);

  const loadClients = useCallback(async () => {
    setLoading(true);
    try {
      const res = await fetch('/api/api-clients', {
        credentials: 'include',
        headers: buildHeaders(role),
      });
      if (res.ok) {
        const data = (await res.json()) as {
          clients: ApiClientSummary[];
          resources?: ApiResourceDescriptor[];
        };
        setClients(data.clients ?? []);
        if (Array.isArray(data.resources) && data.resources.length > 0) {
          setResources(data.resources);
        }
        setUsingDemoFallback(false);
        return;
      }
      if (!isAuthenticatedMode && isLocalDevHost()) {
        setClients(loadDemoClients());
        setUsingDemoFallback(true);
      }
    } catch {
      if (!isAuthenticatedMode && isLocalDevHost()) {
        setClients(loadDemoClients());
        setUsingDemoFallback(true);
      }
    } finally {
      setLoading(false);
    }
  }, [role, isAuthenticatedMode]);

  useEffect(() => {
    if (canManage) {
      void loadClients();
    }
  }, [canManage, loadClients]);

  const kpis = useMemo(() => {
    const active = clients.filter((c) => c.isActive).length;
    const totalScopes = clients.reduce((sum, c) => sum + c.scopes.length, 0);
    const usedRecently = clients.filter((c) => Boolean(c.lastUsedAt)).length;
    return { total: clients.length, active, totalScopes, usedRecently };
  }, [clients]);

  if (!canManage) {
    return (
      <div className="alert-info">
        <strong>Access Restricted:</strong> Only Platform <code>Admin</code> accounts can create
        or manage external API Instances and Client Secrets.
      </div>
    );
  }

  const copyText = async (key: string, value: string, label: string) => {
    try {
      await navigator.clipboard.writeText(value);
      setCopiedKey(key);
      showToast(`Copied ${label}`);
      window.setTimeout(() => setCopiedKey((prev) => (prev === key ? null : prev)), 1800);
    } catch {
      showToast('Clipboard access unavailable — copy manually.', 'info');
    }
  };

  const openCreateDrawer = () => {
    setEditingClient(null);
    setName('');
    setDescription('');
    setIsActive(true);
    setExpiresAtDate('');
    setPermissions({ accounts: 'read', automation: 'write', notifications: 'write' });
    setFormError('');
    setDrawerOpen(true);
  };

  const openEditDrawer = (client: ApiClientSummary) => {
    setEditingClient(client);
    setName(client.name);
    setDescription(client.description ?? '');
    setIsActive(client.isActive);
    setExpiresAtDate(client.expiresAt ? client.expiresAt.slice(0, 10) : '');
    setPermissions({ ...client.permissions });
    setFormError('');
    setDrawerOpen(true);
  };

  const setResourcePermission = (resourceKey: string, level: ApiPermissionLevel) => {
    setPermissions((prev) => {
      const next = { ...prev };
      if (level === 'none') {
        delete next[resourceKey];
      } else {
        next[resourceKey] = level;
      }
      return next;
    });
  };

  const handleSave = async (e: React.FormEvent) => {
    e.preventDefault();
    const trimmedName = name.trim();
    if (!trimmedName) {
      setFormError('API instance name is required.');
      return;
    }

    const payload: SaveApiClientPayload = {
      name: trimmedName,
      description: description.trim() || null,
      permissions,
      isActive,
      expiresAt: expiresAtDate ? new Date(`${expiresAtDate}T23:59:59Z`).toISOString() : null,
    };

    if (usingDemoFallback) {
      const now = new Date().toISOString();
      if (editingClient) {
        const updated: ApiClientSummary = {
          ...editingClient,
          name: payload.name,
          description: payload.description ?? '',
          permissions: { ...payload.permissions },
          scopes: expandDemoScopes(payload.permissions),
          isActive: payload.isActive,
          expiresAt: payload.expiresAt,
          updatedAt: now,
        };
        const next = clients.map((c) => (c.id === updated.id ? updated : c));
        setClients(next);
        saveDemoClients(next);
        setDrawerOpen(false);
        showToast(`Updated "${updated.name}" (Demo)`);
      } else {
        const clientId = `sam_cli_${randomHex(12)}`;
        const clientSecret = `sam_sec_${randomHex(24)}`;
        const created: ApiClientSummary = {
          id: `demo-api-${Date.now()}`,
          name: payload.name,
          description: payload.description ?? '',
          clientId,
          secretPrefix: clientSecret.slice(0, 14),
          permissions: { ...payload.permissions },
          scopes: expandDemoScopes(payload.permissions),
          isActive: payload.isActive,
          expiresAt: payload.expiresAt,
          createdByEmail: 'admin@softcat.com',
          createdAt: now,
          updatedAt: now,
        };
        const next = [created, ...clients];
        setClients(next);
        saveDemoClients(next);
        setDrawerOpen(false);
        setRevealedSecret({ client: created, clientId, clientSecret });
      }
      return;
    }

    setSaving(true);
    setFormError('');
    try {
      const url = editingClient
        ? `/api/api-clients/${encodeURIComponent(editingClient.id)}`
        : '/api/api-clients';
      const method = editingClient ? 'PUT' : 'POST';
      const res = await fetch(url, {
        method,
        credentials: 'include',
        headers: buildHeaders(role, true),
        body: JSON.stringify(payload),
      });

      if (!res.ok) {
        const err = (await res.json().catch(() => ({ error: 'Save failed' }))) as {
          error?: string;
        };
        setFormError(err.error || 'Failed to save API instance.');
        return;
      }

      if (editingClient) {
        showToast(`Updated API instance "${trimmedName}"`);
        setDrawerOpen(false);
      } else {
        const created = (await res.json()) as ApiClientSecretResult;
        setDrawerOpen(false);
        setRevealedSecret(created);
        showToast(`Created API instance "${trimmedName}"`);
      }
      await loadClients();
    } catch {
      setFormError('Network error saving API instance.');
    } finally {
      setSaving(false);
    }
  };

  const handleToggleActive = async (client: ApiClientSummary) => {
    if (usingDemoFallback) {
      const next = clients.map((c) =>
        c.id === client.id ? { ...c, isActive: !c.isActive } : c
      );
      setClients(next);
      saveDemoClients(next);
      showToast(`${client.name} ${client.isActive ? 'disabled' : 'enabled'} (Demo)`);
      return;
    }

    setBusyId(client.id);
    try {
      const res = await fetch(`/api/api-clients/${encodeURIComponent(client.id)}`, {
        method: 'PUT',
        credentials: 'include',
        headers: buildHeaders(role, true),
        body: JSON.stringify({
          name: client.name,
          description: client.description || null,
          permissions: client.permissions,
          isActive: !client.isActive,
          expiresAt: client.expiresAt ?? null,
        } satisfies SaveApiClientPayload),
      });
      if (!res.ok) {
        showToast('Failed to update API instance status', 'error');
        return;
      }
      showToast(`${client.name} ${client.isActive ? 'disabled' : 'enabled'}`);
      await loadClients();
    } catch {
      showToast('Error updating API instance', 'error');
    } finally {
      setBusyId(null);
    }
  };

  const handleRotateSecret = async (client: ApiClientSummary) => {
    if (
      !window.confirm(
        `Rotate the Client Secret for "${client.name}"? Any existing integration using the old secret will immediately stop working.`
      )
    ) {
      return;
    }

    if (usingDemoFallback) {
      const clientSecret = `sam_sec_${randomHex(24)}`;
      const updated = { ...client, secretPrefix: clientSecret.slice(0, 14) };
      const next = clients.map((c) => (c.id === client.id ? updated : c));
      setClients(next);
      saveDemoClients(next);
      setRevealedSecret({ client: updated, clientId: client.clientId, clientSecret });
      return;
    }

    setBusyId(client.id);
    try {
      const res = await fetch(`/api/api-clients/${encodeURIComponent(client.id)}/rotate`, {
        method: 'POST',
        credentials: 'include',
        headers: buildHeaders(role),
      });
      if (!res.ok) {
        showToast('Failed to rotate Client Secret', 'error');
        return;
      }
      const rotated = (await res.json()) as ApiClientSecretResult;
      setRevealedSecret(rotated);
      showToast(`Rotated secret for "${client.name}"`);
      await loadClients();
    } catch {
      showToast('Error rotating Client Secret', 'error');
    } finally {
      setBusyId(null);
    }
  };

  const handleDeleteClient = async (client: ApiClientSummary) => {
    if (
      !window.confirm(
        `Permanently revoke and delete API instance "${client.name}" (${client.clientId})?`
      )
    ) {
      return;
    }

    if (usingDemoFallback) {
      const next = clients.filter((c) => c.id !== client.id);
      setClients(next);
      saveDemoClients(next);
      showToast(`Deleted "${client.name}"`, 'info');
      return;
    }

    setBusyId(client.id);
    try {
      const res = await fetch(`/api/api-clients/${encodeURIComponent(client.id)}`, {
        method: 'DELETE',
        credentials: 'include',
        headers: buildHeaders(role),
      });
      if (!res.ok) {
        showToast('Failed to delete API instance', 'error');
        return;
      }
      showToast(`Deleted API instance "${client.name}"`, 'info');
      await loadClients();
    } catch {
      showToast('Error deleting API instance', 'error');
    } finally {
      setBusyId(null);
    }
  };

  const apiOrigin = typeof window !== 'undefined' ? window.location.origin : 'https://ca-samsync-site-dev.icysmoke-4960490a.uksouth.azurecontainerapps.io';

  return (
    <div className="page-stack">
      <div className="page-header">
        <div>
          <h1>API Instances</h1>
          <p className="page-subtitle">
            Provision dedicated Client ID &amp; Secret credentials with scoped permissions for ORBIT,
            n8n workflows, and external integrations—isolated from human user accounts.
          </p>
        </div>
        <div className="header-actions">
          <button
            type="button"
            className="btn btn-ghost"
            onClick={() => void loadClients()}
            disabled={loading}
          >
            <RefreshCw size={15} strokeWidth={1.5} aria-hidden="true" />
            <span>Refresh</span>
          </button>
          <button type="button" className="btn btn-primary" onClick={openCreateDrawer}>
            <Plus size={15} strokeWidth={1.75} aria-hidden="true" />
            <span>New API Instance</span>
          </button>
        </div>
      </div>

      <div className="kpi-grid">
        <div className="kpi-card">
          <span className="kpi-label">API Instances</span>
          <span className="kpi-value">{kpis.total}</span>
          <span className="kpi-meta">{kpis.active} active</span>
        </div>
        <div className="kpi-card">
          <span className="kpi-label">Active Scopes</span>
          <span className="kpi-value">{kpis.totalScopes}</span>
          <span className="kpi-meta">Across all instances</span>
        </div>
        <div className="kpi-card">
          <span className="kpi-label">Authenticated Clients</span>
          <span className="kpi-value">{kpis.usedRecently}</span>
          <span className="kpi-meta">Seen on Dev API</span>
        </div>
        <div className="kpi-card">
          <span className="kpi-label">Token Endpoint</span>
          <span className="kpi-value" style={{ fontSize: 15 }}>OAuth2 + Headers</span>
          <span className="kpi-meta">
            <code>POST /api/auth/token</code>
          </span>
        </div>
      </div>

      {clients.length === 0 && !loading ? (
        <div className="card">
          <div className="empty-state">
            <KeyRound size={30} style={{ opacity: 0.45 }} aria-hidden="true" />
            <p>
              No API instances provisioned yet. Create an API instance to connect n8n, ORBIT, or
              scripts without using a human user account.
            </p>
            <button type="button" className="btn btn-primary" onClick={openCreateDrawer}>
              <Plus size={15} strokeWidth={1.75} aria-hidden="true" />
              <span>Create First API Instance</span>
            </button>
          </div>
        </div>
      ) : (
        <div className="auto-rules-grid">
          {clients.map((client) => {
            const isBusy = busyId === client.id;
            const permEntries = Object.entries(client.permissions);
            return (
              <article key={client.id} className="card auto-rule-card">
                <div className="auto-rule-head">
                  <div className="auto-rule-badges">
                    <span className={`badge ${client.isActive ? 'badge-green' : 'badge-gray'}`}>
                      {client.isActive ? 'Active' : 'Disabled'}
                    </span>
                    <span className="badge badge-blue">
                      {permEntries.length} resource{permEntries.length === 1 ? '' : 's'}
                    </span>
                    {client.expiresAt && (
                      <span className="badge badge-amber">
                        Expires {client.expiresAt.slice(0, 10)}
                      </span>
                    )}
                  </div>
                  <label className="auto-switch">
                    <input
                      type="checkbox"
                      checked={client.isActive}
                      disabled={isBusy}
                      onChange={() => void handleToggleActive(client)}
                    />
                    <span>{client.isActive ? 'Enabled' : 'Disabled'}</span>
                  </label>
                </div>

                <h3 className="auto-rule-title">{client.name}</h3>
                {client.description && <p className="auto-rule-desc">{client.description}</p>}

                <div className="api-inst-cred-row">
                  <div>
                    <span className="api-inst-cred-label">Client ID</span>
                    <code className="api-inst-cred-code">{client.clientId}</code>
                  </div>
                  <button
                    type="button"
                    className="btn btn-ghost btn-sm"
                    onClick={() => void copyText(`cid-${client.id}`, client.clientId, 'Client ID')}
                  >
                    {copiedKey === `cid-${client.id}` ? (
                      <Check size={13} strokeWidth={1.75} aria-hidden="true" />
                    ) : (
                      <Copy size={13} strokeWidth={1.5} aria-hidden="true" />
                    )}
                    <span>{copiedKey === `cid-${client.id}` ? 'Copied' : 'Copy'}</span>
                  </button>
                </div>

                <div className="api-inst-meta-line">
                  <span>
                    Secret prefix: <code>{client.secretPrefix}...</code>
                  </span>
                  <span>Last used: {formatDateTime(client.lastUsedAt)}</span>
                </div>

                <div className="auto-step-flow">
                  {permEntries.length === 0 ? (
                    <span className="auto-step-chip">No resource scopes granted</span>
                  ) : (
                    permEntries.map(([resKey, level]) => (
                      <span
                        key={`${client.id}-${resKey}`}
                        className={`badge ${
                          level === 'admin'
                            ? 'badge-red'
                            : level === 'write'
                              ? 'badge-blue'
                              : 'badge-gray'
                        }`}
                      >
                        {resKey}: {level}
                      </span>
                    ))
                  )}
                </div>

                <div className="auto-rule-foot">
                  <span className="auto-last-run">Created by {client.createdByEmail || 'Admin'}</span>
                  <div className="auto-rule-actions">
                    <button
                      type="button"
                      className="btn btn-ghost btn-sm"
                      disabled={isBusy}
                      onClick={() => openEditDrawer(client)}
                    >
                      <Shield size={13} strokeWidth={1.5} aria-hidden="true" />
                      <span>Permissions</span>
                    </button>
                    <button
                      type="button"
                      className="btn btn-ghost btn-sm"
                      disabled={isBusy}
                      onClick={() => void handleRotateSecret(client)}
                    >
                      <RotateCcw size={13} strokeWidth={1.5} aria-hidden="true" />
                      <span>Rotate Secret</span>
                    </button>
                    <button
                      type="button"
                      className="btn btn-ghost btn-sm"
                      disabled={isBusy}
                      onClick={() => void handleDeleteClient(client)}
                      title="Delete API instance"
                    >
                      <Trash2 size={13} strokeWidth={1.5} aria-hidden="true" />
                    </button>
                  </div>
                </div>
              </article>
            );
          })}
        </div>
      )}

      {drawerOpen && (
        <div
          className="drawer-backdrop"
          role="presentation"
          onClick={() => !saving && setDrawerOpen(false)}
        >
          <div
            className="drawer api-inst-drawer"
            role="dialog"
            aria-modal="true"
            aria-labelledby="api-inst-drawer-title"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="drawer-header">
              <h3 id="api-inst-drawer-title">
                {editingClient ? `Edit API Instance: ${editingClient.name}` : 'Create API Instance'}
              </h3>
              <button
                type="button"
                className="btn-icon"
                onClick={() => !saving && setDrawerOpen(false)}
                aria-label="Close API instance drawer"
              >
                <X size={16} strokeWidth={1.5} aria-hidden="true" />
              </button>
            </div>

            <form
              onSubmit={(e) => void handleSave(e)}
              style={{ display: 'flex', flexDirection: 'column', flex: 1, minHeight: 0 }}
            >
              <div className="drawer-body auto-drawer-body">
                {formError && (
                  <div className="notif-error-banner" role="alert">
                    {formError}
                  </div>
                )}

                <section className="auto-editor-section">
                  <h4>1. Instance Identity &amp; Lifecycle</h4>
                  <label className="notif-field">
                    <span className="notif-field-label">Instance Name *</span>
                    <input
                      type="text"
                      required
                      maxLength={100}
                      className="notif-input"
                      value={name}
                      onChange={(e) => setName(e.target.value)}
                      placeholder="e.g., n8n Workflow Runner or ORBIT Sync Service"
                    />
                  </label>
                  <label className="notif-field">
                    <span className="notif-field-label">Description</span>
                    <textarea
                      rows={2}
                      className="notif-input"
                      value={description}
                      onChange={(e) => setDescription(e.target.value)}
                      placeholder="What integration uses these credentials..."
                    />
                  </label>
                  <div className="auto-grid-2">
                    <label className="notif-field">
                      <span className="notif-field-label">Optional Expiry Date</span>
                      <input
                        type="date"
                        className="notif-input"
                        value={expiresAtDate}
                        onChange={(e) => setExpiresAtDate(e.target.value)}
                      />
                    </label>
                    <div className="notif-field" style={{ justifyContent: 'flex-end' }}>
                      <label className="auto-switch" style={{ paddingTop: 18 }}>
                        <input
                          type="checkbox"
                          checked={isActive}
                          onChange={(e) => setIsActive(e.target.checked)}
                        />
                        <span>Instance Active</span>
                      </label>
                    </div>
                  </div>
                </section>

                <section className="auto-editor-section">
                  <div className="auto-section-head">
                    <h4>2. Permission Level Matrix</h4>
                    <div className="auto-presets-row">
                      {PERMISSION_PRESETS.map((preset) => (
                        <button
                          key={preset.id}
                          type="button"
                          className="btn btn-ghost btn-sm"
                          onClick={() => setPermissions({ ...preset.permissions })}
                        >
                          {preset.label}
                        </button>
                      ))}
                    </div>
                  </div>

                  <div className="api-inst-perm-list">
                    {resources.map((res) => {
                      const current: ApiPermissionLevel = permissions[res.key] ?? 'none';
                      const levels: ApiPermissionLevel[] = [
                        'none',
                        'read',
                        ...(res.supportsWrite ? (['write'] as const) : []),
                        ...(res.supportsDelete ? (['admin'] as const) : []),
                      ];
                      return (
                        <div key={res.key} className="api-inst-perm-row">
                          <div className="api-inst-perm-info">
                            <strong>{res.label}</strong>
                            <span>{res.description}</span>
                          </div>
                          <div className="api-inst-perm-btns" role="group" aria-label={res.label}>
                            {levels.map((lvl) => (
                              <button
                                key={lvl}
                                type="button"
                                className={`api-inst-lvl-btn ${current === lvl ? `active lvl-${lvl}` : ''}`}
                                onClick={() => setResourcePermission(res.key, lvl)}
                              >
                                {lvl === 'none'
                                  ? 'None'
                                  : lvl === 'read'
                                    ? 'Read'
                                    : lvl === 'write'
                                      ? 'Write'
                                      : 'Admin'}
                              </button>
                            ))}
                          </div>
                        </div>
                      );
                    })}
                  </div>
                </section>
              </div>

              <div className="drawer-footer">
                <button
                  type="button"
                  className="btn btn-ghost"
                  disabled={saving}
                  onClick={() => setDrawerOpen(false)}
                >
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary" disabled={saving}>
                  {saving
                    ? 'Saving...'
                    : editingClient
                      ? 'Save Permissions'
                      : 'Generate Client & Secret'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {revealedSecret && (
        <div
          className="drawer-backdrop"
          role="presentation"
          onClick={() => setRevealedSecret(null)}
        >
          <div
            className="api-inst-secret-modal card"
            role="dialog"
            aria-modal="true"
            aria-labelledby="secret-modal-title"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="drawer-header">
              <h3 id="secret-modal-title">
                Save Your Client Credentials: {revealedSecret.client.name}
              </h3>
              <button
                type="button"
                className="btn-icon"
                onClick={() => setRevealedSecret(null)}
                aria-label="Close secret modal"
              >
                <X size={16} strokeWidth={1.5} aria-hidden="true" />
              </button>
            </div>
            <div className="api-inst-secret-body">
              <div className="alert-info">
                <strong>Shown Once Only:</strong> Store the Client Secret securely now. SAMSync only
                stores a PBKDF2 hash—if you lose it, use <strong>Rotate Secret</strong> to issue a
                new one.
              </div>

              <div className="api-inst-cred-row">
                <div>
                  <span className="api-inst-cred-label">Client ID</span>
                  <code className="api-inst-cred-code">{revealedSecret.clientId}</code>
                </div>
                <button
                  type="button"
                  className="btn btn-ghost btn-sm"
                  onClick={() =>
                    void copyText('modal-cid', revealedSecret.clientId, 'Client ID')
                  }
                >
                  <Copy size={13} strokeWidth={1.5} aria-hidden="true" />
                  <span>Copy</span>
                </button>
              </div>

              <div className="api-inst-cred-row">
                <div>
                  <span className="api-inst-cred-label">Client Secret</span>
                  <code className="api-inst-cred-code">{revealedSecret.clientSecret}</code>
                </div>
                <button
                  type="button"
                  className="btn btn-primary btn-sm"
                  onClick={() =>
                    void copyText('modal-csec', revealedSecret.clientSecret, 'Client Secret')
                  }
                >
                  <Copy size={13} strokeWidth={1.5} aria-hidden="true" />
                  <span>Copy Secret</span>
                </button>
              </div>

              <div className="api-inst-snippet-box">
                <strong>Option A — Direct Request Headers (n8n / Scripts)</strong>
                <pre>{`X-Client-Id: ${revealedSecret.clientId}
X-Client-Secret: ${revealedSecret.clientSecret}`}</pre>
              </div>

              <div className="api-inst-snippet-box">
                <strong>Option B — OAuth2 Client Credentials Token (1h Bearer JWT)</strong>
                <pre>{`curl -X POST "${apiOrigin}/api/auth/token" \\
  -H "Content-Type: application/json" \\
  -d '{"grant_type":"client_credentials","client_id":"${revealedSecret.clientId}","client_secret":"${revealedSecret.clientSecret}"}'`}</pre>
              </div>
            </div>
            <div className="drawer-footer">
              <button
                type="button"
                className="btn btn-primary"
                onClick={() => setRevealedSecret(null)}
              >
                Done — I&apos;ve Saved the Secret
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
};
