import React, { useEffect, useState } from 'react';
import { Cable, Pencil, Plus, Trash2, X } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { AccountOption, PlatformConnection } from '../types';

interface ConnectionsPageProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

export const ConnectionsPage: React.FC<ConnectionsPageProps> = ({ onToast }) => {
  const [connections, setConnections] = useState<PlatformConnection[]>([]);
  const [accounts, setAccounts] = useState<AccountOption[]>([]);
  const [platformTypes, setPlatformTypes] = useState<string[]>([]);
  const [authModes, setAuthModes] = useState<string[]>([]);
  const [loading, setLoading] = useState(true);

  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<PlatformConnection | null>(null);
  const [accountId, setAccountId] = useState('');
  const [platformType, setPlatformType] = useState('SnowAtlas');
  const [displayName, setDisplayName] = useState('');
  const [baseUrl, setBaseUrl] = useState('');
  const [tenantOrSiteKey, setTenantOrSiteKey] = useState('');
  const [authMode, setAuthMode] = useState('OAuthClientCredentials');
  const [keyVaultSecretRef, setKeyVaultSecretRef] = useState('');
  const [isSpeShared, setIsSpeShared] = useState(false);
  const [isEnabled, setIsEnabled] = useState(true);

  const load = async () => {
    setLoading(true);
    try {
      const res = await adminApi.get<{
        connections: PlatformConnection[];
        accounts: AccountOption[];
        platformTypes: string[];
        authModes: string[];
      }>('/api/connections');
      setConnections(res.connections);
      setAccounts(res.accounts);
      setPlatformTypes(res.platformTypes);
      setAuthModes(res.authModes);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Failed to load connections.', 'error');
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    void load();
  }, []);

  const openCreate = () => {
    setEditing(null);
    setAccountId('');
    setPlatformType(platformTypes[0] ?? 'SnowAtlas');
    setDisplayName('');
    setBaseUrl('');
    setTenantOrSiteKey('');
    setAuthMode(authModes[0] ?? 'OAuthClientCredentials');
    setKeyVaultSecretRef('');
    setIsSpeShared(false);
    setIsEnabled(true);
    setModalOpen(true);
  };

  const openEdit = (c: PlatformConnection) => {
    setEditing(c);
    setAccountId(c.accountId ?? '');
    setPlatformType(c.platformType);
    setDisplayName(c.displayName);
    setBaseUrl(c.baseUrl);
    setTenantOrSiteKey(c.tenantOrSiteKey);
    setAuthMode(c.authMode);
    setKeyVaultSecretRef(c.keyVaultSecretRef);
    setIsSpeShared(c.isSpeShared);
    setIsEnabled(c.isEnabled);
    setModalOpen(true);
  };

  const handleSave = async (e: React.FormEvent) => {
    e.preventDefault();
    try {
      const payload = {
        accountId: accountId || null,
        platformType,
        displayName,
        baseUrl,
        tenantOrSiteKey,
        authMode,
        keyVaultSecretRef,
        isSpeShared,
        isEnabled,
      };
      if (editing) {
        await adminApi.put(`/api/connections/${editing.id}`, payload);
        onToast(`Updated "${displayName}"`);
      } else {
        await adminApi.post('/api/connections', payload);
        onToast(`Created "${displayName}"`);
      }
      setModalOpen(false);
      await load();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Save failed.', 'error');
    }
  };

  const handleToggle = async (c: PlatformConnection) => {
    try {
      await adminApi.post(`/api/connections/${c.id}/toggle`);
      onToast(`${c.isEnabled ? 'Disabled' : 'Enabled'} "${c.displayName}"`);
      await load();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Toggle failed.', 'error');
    }
  };

  const handleDelete = async (c: PlatformConnection) => {
    if (!window.confirm(`Delete connection "${c.displayName}"?`)) return;
    try {
      await adminApi.del(`/api/connections/${c.id}`);
      onToast(`Deleted "${c.displayName}"`);
      await load();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete failed.', 'error');
    }
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Shared Platform Connections</h1>
          <p>Metadata-only connector registry (`shared.platform_connections`). Secrets live strictly in Key Vault / ACA Secrets.</p>
        </div>
        <button type="button" className="btn btn-primary" onClick={openCreate}>
          <Plus size={15} />
          <span>Add Connection</span>
        </button>
      </div>

      <div className="card">
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Connection</th>
                <th>Platform</th>
                <th>Account Scope</th>
                <th>Endpoint</th>
                <th>Key Vault Ref</th>
                <th>Status</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody>
              {loading && <tr><td colSpan={7} style={{ color: 'var(--muted)' }}>Loading connections...</td></tr>}
              {!loading && connections.length === 0 && (
                <tr><td colSpan={7} style={{ color: 'var(--muted)' }}>No platform connections registered.</td></tr>
              )}
              {connections.map((c) => (
                <tr key={c.id}>
                  <td>
                    <strong>{c.displayName}</strong>
                    {c.isSpeShared && <span className="pill pill-info" style={{ marginLeft: 8 }}>SPE Shared</span>}
                  </td>
                  <td><span className="pill pill-muted">{c.platformType}</span></td>
                  <td>{c.accountName || 'Global / Shared'}</td>
                  <td className="mono" style={{ fontSize: 12 }}>{c.baseUrl}</td>
                  <td className="mono" style={{ fontSize: 12 }}>{c.keyVaultSecretRef || '—'}</td>
                  <td>
                    <span className={`pill ${c.isEnabled ? 'pill-green' : 'pill-red'}`}>
                      {c.isEnabled ? 'Enabled' : 'Disabled'}
                    </span>
                  </td>
                  <td>
                    <div style={{ display: 'flex', gap: 6 }}>
                      <button type="button" className="btn btn-sm" onClick={() => openEdit(c)} title="Edit"><Pencil size={13} /></button>
                      <button type="button" className="btn btn-sm" onClick={() => void handleToggle(c)}>
                        {c.isEnabled ? 'Disable' : 'Enable'}
                      </button>
                      <button type="button" className="btn btn-sm btn-danger" onClick={() => void handleDelete(c)} title="Delete"><Trash2 size={13} /></button>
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
          <div className="modal">
            <div className="modal-header">
              <h2><Cable size={16} style={{ verticalAlign: 'middle', marginRight: 8 }} />{editing ? `Edit ${editing.displayName}` : 'Add Platform Connection'}</h2>
              <button type="button" className="btn btn-sm" onClick={() => setModalOpen(false)}><X size={14} /></button>
            </div>
            <form onSubmit={(e) => void handleSave(e)}>
              <div className="form-grid">
                <div className="field">
                  <label>Connection Name</label>
                  <input type="text" required value={displayName} onChange={(e) => setDisplayName(e.target.value)} />
                </div>
                <div className="field">
                  <label>Platform Type</label>
                  <select value={platformType} onChange={(e) => setPlatformType(e.target.value)}>
                    {platformTypes.map((t) => <option key={t} value={t}>{t}</option>)}
                  </select>
                </div>
                <div className="field">
                  <label>Customer Account (optional)</label>
                  <select value={accountId} onChange={(e) => setAccountId(e.target.value)}>
                    <option value="">Global / Shared Platform</option>
                    {accounts.map((a) => (
                      <option key={a.id} value={a.id}>{a.name}{a.code ? ` (${a.code})` : ''}</option>
                    ))}
                  </select>
                </div>
                <div className="field">
                  <label>Auth Mode</label>
                  <select value={authMode} onChange={(e) => setAuthMode(e.target.value)}>
                    {authModes.map((m) => <option key={m} value={m}>{m}</option>)}
                  </select>
                </div>
                <div className="field" style={{ gridColumn: '1 / -1' }}>
                  <label>Base URL</label>
                  <input type="url" required value={baseUrl} onChange={(e) => setBaseUrl(e.target.value)} placeholder="https://eu.snowsoftware.io/api" />
                </div>
                <div className="field">
                  <label>Tenant / Site Key</label>
                  <input type="text" value={tenantOrSiteKey} onChange={(e) => setTenantOrSiteKey(e.target.value)} />
                </div>
                <div className="field">
                  <label>Key Vault Secret Ref (name only)</label>
                  <input type="text" value={keyVaultSecretRef} onChange={(e) => setKeyVaultSecretRef(e.target.value)} placeholder="kv-snowatlas-tenant-secret" />
                </div>
              </div>
              <div style={{ display: 'flex', gap: 18, marginTop: 12 }}>
                <label style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13 }}>
                  <input type="checkbox" checked={isSpeShared} onChange={(e) => setIsSpeShared(e.target.checked)} />
                  SPE Shared Tenant
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13 }}>
                  <input type="checkbox" checked={isEnabled} onChange={(e) => setIsEnabled(e.target.checked)} />
                  Enabled
                </label>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setModalOpen(false)}>Cancel</button>
                <button type="submit" className="btn btn-primary">{editing ? 'Save Connection' : 'Create Connection'}</button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
