import React, { useEffect, useState, useCallback } from 'react';
import { copyText } from '../utils/copyText';
import { Copy, KeyRound, Pencil, Plus, RefreshCw, Trash2, X } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { useReconnectCount } from '../api/connection';
import { ApiClientSummary, ApiResourceDescriptor } from '../types';
import { Combobox } from '../components/Combobox';
import { confirmDialog } from '../utils/confirmDialog';

interface ApiClientsPageProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

export const ApiClientsPage: React.FC<ApiClientsPageProps> = ({ onToast }) => {
  const [clients, setClients] = useState<ApiClientSummary[]>([]);
  const [resources, setResources] = useState<ApiResourceDescriptor[]>([]);
  const [loading, setLoading] = useState(true);
  const [revealed, setRevealed] = useState<{ name: string; clientId: string; clientSecret: string } | null>(null);

  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<ApiClientSummary | null>(null);
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [isActive, setIsActive] = useState(true);
  const [expiresAt, setExpiresAt] = useState('');
  const [permissions, setPermissions] = useState<Record<string, string>>({});

  const fetchClients = useCallback(
    () =>
      adminApi.get<{ clients: ApiClientSummary[]; resources: ApiResourceDescriptor[] }>('/api/api-clients')
        .then((res) => {
            setClients(res.clients);
            setResources(res.resources);
        })
        .catch((err) => onToast(err instanceof ApiError ? err.message : 'Failed to load API clients.', 'error'))
        .finally(() => setLoading(false)),
    [onToast]
  );
  const load = () => {
    setLoading(true);
    return fetchClients();
  };

  const reconnects = useReconnectCount();
  useEffect(() => {
    void fetchClients();
  }, [fetchClients, reconnects]);

  const openCreate = () => {
    setEditing(null);
    setName('');
    setDescription('');
    setIsActive(true);
    setExpiresAt('');
    setPermissions({});
    setModalOpen(true);
  };

  const openEdit = (c: ApiClientSummary) => {
    setEditing(c);
    setName(c.name);
    setDescription(c.description);
    setIsActive(c.isActive);
    setExpiresAt(c.expiresAt ? c.expiresAt.slice(0, 10) : '');
    setPermissions({ ...c.permissions });
    setModalOpen(true);
  };

  const handleSave = async (e: React.FormEvent) => {
    e.preventDefault();
    try {
      const payload = {
        name,
        description,
        permissions,
        isActive,
        expiresAt: expiresAt ? new Date(`${expiresAt}T23:59:59Z`).toISOString() : null,
      };
      if (editing) {
        await adminApi.put(`/api/api-clients/${editing.id}`, payload);
        onToast(`Updated API client "${name}"`);
      } else {
        const res = await adminApi.post<{ client: ApiClientSummary; clientId: string; clientSecret: string }>('/api/api-clients', payload);
        setRevealed({ name: res.client.name, clientId: res.clientId, clientSecret: res.clientSecret });
        onToast(`Created API client "${name}"`);
      }
      setModalOpen(false);
      await load();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Save failed.', 'error');
    }
  };

  const handleRotate = async (c: ApiClientSummary) => {
    if (!(await confirmDialog({ title: `Rotate secret for "${c.name}"?`, message: 'The existing secret will immediately stop working.', confirmLabel: 'Rotate' }))) return;
    try {
      const res = await adminApi.post<{ client: ApiClientSummary; clientId: string; clientSecret: string }>(`/api/api-clients/${c.id}/rotate`);
      setRevealed({ name: res.client.name, clientId: res.clientId, clientSecret: res.clientSecret });
      await load();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Secret rotation failed.', 'error');
    }
  };

  const handleDelete = async (c: ApiClientSummary) => {
    if (!(await confirmDialog({ title: `Delete API client "${c.name}"?`, message: 'Systems using it lose access.', confirmLabel: 'Delete' }))) return;
    try {
      await adminApi.del(`/api/api-clients/${c.id}`);
      onToast(`Deleted API client "${c.name}"`);
      await load();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete failed.', 'error');
    }
  };

  const apps: ('samsync' | 'orbit' | 'platform')[] = ['samsync', 'orbit', 'platform'];

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>API Access</h1>
          <p>Create and manage the keys other systems use to connect, and choose what each one can do.</p>
        </div>
        <button type="button" className="btn btn-primary" onClick={openCreate}>
          <Plus size={15} />
          <span>New API Client</span>
        </button>
      </div>

      {revealed && (
        <div className="banner banner-info">
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8 }}>
            <strong>One-Time Secret for {revealed.name}</strong>
            <button type="button" className="btn btn-sm" onClick={() => setRevealed(null)} aria-label="Close"><X size={13} /></button>
          </div>
          <div style={{ display: 'flex', gap: 16, flexWrap: 'wrap', alignItems: 'center' }}>
            <div>Client ID: <code className="mono">{revealed.clientId}</code></div>
            <div>Secret: <code className="mono">{revealed.clientSecret}</code></div>
            <button
              type="button"
              className="btn btn-sm"
              onClick={() => {
                void copyText(`CLIENT_ID=${revealed.clientId}\nCLIENT_SECRET=${revealed.clientSecret}`, onToast, 'Copied credentials to clipboard');
              }}
            >
              <Copy size={13} />
              <span>Copy pair</span>
            </button>
          </div>
        </div>
      )}

      <div className="card">
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Name</th>
                <th>Client ID</th>
                <th>Scopes</th>
                <th>Status</th>
                <th>Last Used</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody>
              {loading && <tr><td colSpan={6} style={{ color: 'var(--muted)' }}>Loading API clients...</td></tr>}
              {!loading && clients.length === 0 && (
                <tr><td colSpan={6} style={{ color: 'var(--muted)' }}>No API clients provisioned yet.</td></tr>
              )}
              {clients.map((c) => (
                <tr key={c.id}>
                  <td>
                    <div><strong>{c.name}</strong></div>
                    {c.description && <div style={{ fontSize: 12, color: 'var(--muted)' }}>{c.description}</div>}
                  </td>
                  <td className="mono">{c.clientId}</td>
                  <td>
                    <div style={{ display: 'flex', flexWrap: 'wrap', gap: 4, maxWidth: 380 }}>
                      {c.scopes.slice(0, 6).map((s) => (
                        <span key={s} className="pill pill-muted mono" style={{ fontSize: 11 }}>{s}</span>
                      ))}
                      {c.scopes.length > 6 && (
                        <span className="pill pill-info">+{c.scopes.length - 6} more</span>
                      )}
                    </div>
                  </td>
                  <td>
                    <span className={`pill ${c.isActive ? 'pill-green' : 'pill-red'}`}>
                      {c.isActive ? 'Active' : 'Disabled'}
                    </span>
                  </td>
                  <td className="mono" style={{ fontSize: 12 }}>
                    {c.lastUsedAt ? `${new Date(c.lastUsedAt).toLocaleString()} (${c.lastUsedIp ?? '—'})` : 'Never'}
                  </td>
                  <td>
                    <div style={{ display: 'flex', gap: 6 }}>
                      <button type="button" className="btn btn-sm" onClick={() => openEdit(c)} title="Edit permissions"><Pencil size={13} /></button>
                      <button type="button" className="btn btn-sm" onClick={() => void handleRotate(c)} title="Rotate secret"><RefreshCw size={13} /></button>
                      <button type="button" className="btn btn-sm btn-danger" onClick={() => void handleDelete(c)} title="Delete" aria-label={`Delete ${c.name}`}><Trash2 size={13} /></button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {modalOpen && (
        <div className="modal-backdrop">
          <div className="modal" style={{ maxWidth: 780 }}>
            <div className="modal-header">
              <h2><KeyRound size={16} style={{ verticalAlign: 'middle', marginRight: 8 }} />{editing ? `Edit ${editing.name}` : 'Create API Client'}</h2>
              <button type="button" className="btn btn-sm" onClick={() => setModalOpen(false)} aria-label="Close"><X size={14} /></button>
            </div>
            <form onSubmit={(e) => void handleSave(e)}>
              <div className="form-grid" style={{ marginBottom: 14 }}>
                <div className="field">
                  <label>Instance Name</label>
                  <input aria-label="Instance Name" type="text" required value={name} onChange={(e) => setName(e.target.value)} placeholder="e.g. Reporting Integration" />
                </div>
                <div className="field">
                  <label>Expiration Date (optional)</label>
                  <input aria-label="Expiration Date (optional)" type="date" value={expiresAt} onChange={(e) => setExpiresAt(e.target.value)} />
                </div>
                <div className="field" style={{ gridColumn: '1 / -1' }}>
                  <label>Description</label>
                  <input aria-label="Description" type="text" value={description} onChange={(e) => setDescription(e.target.value)} />
                </div>
              </div>

              <label style={{ display: 'flex', alignItems: 'center', gap: 8, marginBottom: 14, fontSize: 13 }}>
                <input type="checkbox" checked={isActive} onChange={(e) => setIsActive(e.target.checked)} />
                Client active
              </label>

              {apps.map((appGroup) => {
                const groupItems = resources.filter((r) => r.app === appGroup);
                if (groupItems.length === 0) return null;
                return (
                  <div key={appGroup} style={{ marginBottom: 14 }}>
                    <div style={{ fontSize: 12, fontWeight: 600, textTransform: 'uppercase', color: 'var(--muted)', marginBottom: 6 }}>
                      {appGroup === 'samsync' ? 'Sync Scopes' : appGroup === 'orbit' ? 'ORBIT Scopes' : 'Shared Platform Scopes'}
                    </div>
                    <div className="table-wrap" style={{ border: '1px solid var(--border)', borderRadius: 8 }}>
                      <table>
                        <tbody>
                          {groupItems.map((res) => (
                            <tr key={res.key}>
                              <td>
                                <strong>{res.label}</strong>
                                <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>{res.description}</div>
                              </td>
                              <td style={{ width: 150 }}>
                                <Combobox aria-label={`Permission for ${res.key}`}
                                  value={permissions[res.key] ?? 'none'}
                                  onChange={(e) => setPermissions({ ...permissions, [res.key]: e.target.value })}
                                >
                                  <option value="none">None</option>
                                  <option value="read">{res.grantScope ? 'Granted' : 'Read'}</option>
                                  {res.supportsWrite && <option value="write">Read + Write</option>}
                                  {res.supportsDelete && <option value="admin">Admin (Delete)</option>}
                                </Combobox>
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </div>
                );
              })}

              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setModalOpen(false)}>Cancel</button>
                <button type="submit" className="btn btn-primary">{editing ? 'Save Permissions' : 'Issue Credentials'}</button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
