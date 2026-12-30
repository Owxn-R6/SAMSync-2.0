import React, { useEffect, useState, useCallback } from 'react';
import { copyText } from '../utils/copyText';
import { LinkResult, linkMessage } from './userLinks';
import { Copy, Download, ExternalLink, KeyRound, Mail, Pencil, Trash2, UserCheck, UserPlus, UserX, X } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { useReconnectCount } from '../api/connection';
import { AccessRequest, AdminUser, ImpersonationLogEntry, RoleName } from '../types';
import { Combobox } from '../components/Combobox';
import { TeamHandover, type HandoverChoice, type HandoverPreview } from '../components/TeamHandover';
import { TabPanel, Tabs } from '../components/Tabs';
import { useTabParam } from '../hooks/useTabParam';
import { confirmDialog } from '../utils/confirmDialog';

const ROLES: RoleName[] = ['Admin', 'Lead', 'Consultant', 'Support', 'CJT', 'ReadOnly'];
// ORBIT's teams. Keep in step with TeamNames in orbit/src/Orbit.Core/OrbitStore.cs, which turns these names into a home team.
const TEAMS = ['SAM Technical', 'SAM Intelligence', 'Delivery', 'Aternity DEX', 'Customer Journey', 'FinOps'];
// Sub-roles describe a user's function and grant no permissions. KEEP IN STEP with TeamSubRoles in backend/Admin.Api/Controllers/UsersController.cs
const TEAM_SUB_ROLES: Record<string, string[]> = { 'SAM Technical': ['Consultant', 'Support Analyst'] };

interface UsersPageProps {
  currentUserId: string;
  onToast: (msg: string, kind?: 'info' | 'error') => void;
  onRequestsChanged: () => Promise<void>;
}

interface SecretNotice {
  title: string;
  email: string;
  password: string;
  note?: string;
}

export const UsersPage: React.FC<UsersPageProps> = ({ currentUserId, onToast, onRequestsChanged }) => {
  const [tab, setTab] = useTabParam(['users', 'requests', 'impersonation', 'rbac']);
  const [users, setUsers] = useState<AdminUser[]>([]);
  const [requests, setRequests] = useState<AccessRequest[]>([]);
  const [impLogs, setImpLogs] = useState<ImpersonationLogEntry[]>([]);
  const [search, setSearch] = useState('');
  const [loading, setLoading] = useState(true);

  const [editing, setEditing] = useState<AdminUser | null>(null);
  const [modalOpen, setModalOpen] = useState(false);
  const [fullName, setFullName] = useState('');
  const [email, setEmail] = useState('');
  const [role, setRole] = useState<RoleName>('Consultant');
  const [teamName, setTeamName] = useState('');
  const [subRole, setSubRole] = useState('');
  const [specialties, setSpecialties] = useState('');
  const [serviceNowId, setServiceNowId] = useState('');
  const [isActive, setIsActive] = useState(true);
  const [canBeAssigned, setCanBeAssigned] = useState(true);
  const [handover, setHandover] = useState<HandoverPreview | null>(null);
  const [archiving, setArchiving] = useState<{ user: AdminUser; preview: HandoverPreview } | null>(null);
  const leaving = !!editing?.isActive && !isActive;

  const [secretNotice, setSecretNotice] = useState<SecretNotice | null>(null);
  const [linkNotice, setLinkNotice] = useState<{ email: string; result: LinkResult } | null>(null);
  const [approveRoles, setApproveRoles] = useState<Record<string, RoleName>>({});
  const [handoffLaunch, setHandoffLaunch] = useState<{
    launchUrl: string;
    targetApp: string;
    targetName: string;
    expiresAt: string;
  } | null>(null);

  const fetchAll = useCallback(
    () =>
      Promise.all([
        adminApi.get<AdminUser[]>('/api/users'),
        adminApi.get<{ requests: AccessRequest[] }>('/api/users/access-requests'),
        adminApi.get<ImpersonationLogEntry[]>('/api/users/impersonation-logs'),
      ])
        .then(([u, r, l]) => {
          setUsers(u);
          setRequests(r.requests);
          setImpLogs(l);
          const roleDefaults: Record<string, RoleName> = {};
          r.requests.forEach((req) => {
            roleDefaults[req.id] = req.requestedRole;
          });
          setApproveRoles(roleDefaults);
        })
        .catch((err) => onToast(err instanceof ApiError ? err.message : 'Failed to load users.', 'error'))
        .finally(() => setLoading(false)),
    [onToast]
  );
  const loadAll = () => {
    setLoading(true);
    return fetchAll();
  };

  const reconnects = useReconnectCount();
  useEffect(() => {
    void fetchAll();
  }, [fetchAll, reconnects]);

  const openCreate = () => {
    setEditing(null);
    setFullName('');
    setEmail('');
    setRole('Consultant');
    setTeamName('');
    setSubRole('');
    setSpecialties('');
    setServiceNowId('');
    setIsActive(true);
    setCanBeAssigned(true);
    setHandover(null);
    setModalOpen(true);
  };

  const openEdit = (u: AdminUser) => {
    setEditing(u);
    setFullName(u.fullName);
    setEmail(u.email);
    setRole(u.role);
    setTeamName(u.teamName);
    setSubRole(u.subRole ?? '');
    setSpecialties(u.specialties);
    setServiceNowId(u.serviceNowId);
    setIsActive(u.isActive);
    setCanBeAssigned(u.canBeAssigned ?? true);
    setHandover(null);
    setModalOpen(true);
  };

  const saveUser = async (e?: React.FormEvent, handovers?: HandoverChoice[]) => {
    e?.preventDefault();
    try {
      if (editing) {
        // A team move or a switch-off with open work stops here first, to hand it over
        if (!handovers && (leaving || teamName !== editing.teamName)) {
          const preview = leaving
            ? await leavingWork(editing.id)
            : await adminApi.get<HandoverPreview>(`/api/users/${editing.id}/handover?teamName=${encodeURIComponent(teamName)}`);
          if (preview.items.length) {
            setHandover(preview);
            return;
          }
        }
        await adminApi.put(`/api/users/${editing.id}`, {
          fullName,
          email,
          role,
          teamName,
          subRole,
          specialties,
          serviceNowUserId: serviceNowId,
          isActive,
          canBeAssigned,
          handovers,
        });
        onToast(`Updated ${fullName}`);
      } else {
        const res = await adminApi.post<{ user: AdminUser; temporaryPassword: string; invite?: LinkResult | null }>('/api/users', {
          fullName,
          email,
          role,
          teamName,
          subRole,
          specialties,
          serviceNowUserId: serviceNowId,
          isActive,
          canBeAssigned,
        });
        setSecretNotice({
          title: 'User Created — One-Time Temporary Password',
          email: res.user.email,
          password: res.temporaryPassword,
          note: 'Share securely. User must rotate on first login.',
        });
        setLinkNotice(res.invite ? { email: res.user.email, result: { ...res.invite, purpose: 'invite' } } : null);
        onToast(`Created ${fullName}`);
      }
      setModalOpen(false);
      await loadAll();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Save failed.', 'error');
    }
  };

  const handleResetPassword = async (u: AdminUser) => {
    if (!(await confirmDialog({ title: `Reset password for ${u.fullName}?`, message: u.email, confirmLabel: 'Reset password' }))) return;
    try {
      const res = await adminApi.post<{ email: string; temporaryPassword: string }>(`/api/users/${u.id}/reset-password`, {});
      setSecretNotice({
        title: 'Temporary Password Issued',
        email: res.email,
        password: res.temporaryPassword,
        note: 'Account lockout cleared and must-change-password set.',
      });
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Password reset failed.', 'error');
    }
  };

  const handleSendLink = async (u: AdminUser) => {
    if (!(await confirmDialog({ title: `Email ${u.fullName} a link to choose a new password?`, message: u.email, confirmLabel: 'Send link' }))) return;
    try {
      const res = await adminApi.post<LinkResult>(`/api/users/${u.id}/send-reset-link`, {});
      setLinkNotice({ email: u.email, result: res });
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'The reset link could not be sent.', 'error');
    }
  };

  // A server from before #782 can't say what may be left, so nothing is offered there
  const leavingWork = async (id: string): Promise<HandoverPreview> => {
    const preview = await adminApi.get<HandoverPreview>(`/api/users/${id}/handover?leaving=true`);
    return preview.items.some((i) => i.canLeave !== undefined) ? preview : { items: [], people: [] };
  };

  const archive = async (u: AdminUser, handovers?: HandoverChoice[]) => {
    try {
      await adminApi.del(`/api/users/${u.id}`, handovers && { handovers });
      setArchiving(null);
      onToast(`Archived ${u.fullName}`);
      await loadAll();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Archive failed.', 'error');
    }
  };

  const handleArchive = async (u: AdminUser) => {
    try {
      const preview = await leavingWork(u.id);
      // With open work, the handover step is the confirmation
      if (preview.items.length) return setArchiving({ user: u, preview });
    } catch (err) {
      return onToast(err instanceof ApiError ? err.message : 'Archive failed.', 'error');
    }
    if (await confirmDialog({ title: `Archive ${u.fullName}?`, message: 'They will lose access to both Sync and ORBIT.', confirmLabel: 'Archive' }))
      await archive(u);
  };

  // Issue #580: export what we hold about a staff user, or remove their personal details for good. Each needs a reason, audited
  const handleExport = async (u: AdminUser) => {
    const reason = window.prompt(`Why export the data held about ${u.fullName}? (required, audited)`)?.trim();
    if (!reason) return;
    try {
      const url = URL.createObjectURL(await adminApi.postBlob(`/api/users/${u.id}/export`, { reason }));
      const a = document.createElement('a');
      a.href = url;
      a.download = `staff-user-${u.id}.json`;
      a.click();
      URL.revokeObjectURL(url);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Export failed.', 'error');
    }
  };

  const handleAnonymise = async (u: AdminUser) => {
    const reason = window.prompt(
      `Anonymise ${u.fullName}? Their name becomes "Former staff member", their email is replaced and their sign-in, links and sessions are removed. History keeps their id. This cannot be undone.\n\nReason (required, audited):`
    )?.trim();
    if (!reason) return;
    try {
      await adminApi.post(`/api/users/${u.id}/anonymise`, { reason });
      onToast('Anonymised the user.');
      await loadAll();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Anonymise failed.', 'error');
    }
  };

  const handleApprove = async (req: AccessRequest) => {
    try {
      const assignedRole = approveRoles[req.id] ?? req.requestedRole;
      const res = await adminApi.post<{ email: string; temporaryPassword: string; invite?: LinkResult | null }>(
        `/api/users/access-requests/${req.id}/approve`,
        { assignedRole }
      );
      setSecretNotice({
        title: `Approved Access Request (${assignedRole})`,
        email: res.email,
        password: res.temporaryPassword,
      });
      setLinkNotice(res.invite ? { email: res.email, result: { ...res.invite, purpose: 'invite' } } : null);
      await loadAll();
      await onRequestsChanged();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Approval failed.', 'error');
    }
  };

  const handleDecline = async (req: AccessRequest) => {
    try {
      const res = await adminApi.post<{ email?: LinkResult }>(`/api/users/access-requests/${req.id}/decline`, {});
      onToast(
        res.email && !res.email.sent
          ? `Declined request for ${req.email}. They weren't emailed: ${res.email.detail}`
          : `Declined request for ${req.email}`
      );
      await loadAll();
      await onRequestsChanged();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Decline failed.', 'error');
    }
  };

  const launchImpersonation = async (u: AdminUser, targetApp: 'samsync' | 'orbit') => {
    const reason = window.prompt(`Reason for impersonating ${u.fullName} in ${targetApp.toUpperCase()} (optional):`) ?? '';
    try {
      const res = await adminApi.post<{ launchUrl: string; targetApp: string; expiresAt: string }>(
        '/api/users/impersonate/handoff',
        { targetUserId: u.id, targetApp, reason }
      );
      setHandoffLaunch({
        launchUrl: res.launchUrl,
        targetApp: res.targetApp,
        targetName: u.fullName,
        expiresAt: res.expiresAt,
      });
      window.open(res.launchUrl, '_blank', 'noopener');
      await loadAll();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Impersonation handoff failed.', 'error');
    }
  };

  const filteredUsers = users.filter((u) => {
    const q = search.trim().toLowerCase();
    if (!q) return true;
    return (
      u.fullName.toLowerCase().includes(q) ||
      u.email.toLowerCase().includes(q) ||
      u.role.toLowerCase().includes(q) ||
      u.teamName.toLowerCase().includes(q)
    );
  });

  // A team saved before this was a list stays on offer, so editing somebody never drops it
  const savedTeam = editing?.teamName ?? '';
  const teamChoices = savedTeam && !TEAMS.includes(savedTeam) ? [...TEAMS, savedTeam] : TEAMS;

  const pendingCount = requests.filter((r) => r.status === 'Pending').length;

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Users &amp; Access</h1>
          <p>One staff list for both Sync and ORBIT.</p>
        </div>
        <button type="button" className="btn btn-primary" onClick={openCreate}>
          <UserPlus size={15} />
          <span>Add Staff User</span>
        </button>
      </div>

      {secretNotice && (
        <div className="banner banner-info" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
          <div>
            <strong>{secretNotice.title}</strong> — <span className="mono">{secretNotice.email}</span> &bull; Temp password:{' '}
            <code className="mono" style={{ fontWeight: 600 }}>{secretNotice.password}</code>
            {secretNotice.note && <span style={{ marginLeft: 8, opacity: 0.85 }}>({secretNotice.note})</span>}
          </div>
          <div style={{ display: 'flex', gap: 8 }}>
            <button
              type="button"
              className="btn btn-sm"
              onClick={() => {
                void copyText(secretNotice.password, onToast, 'Copied temporary password');
              }}
            >
              <Copy size={13} />
              <span>Copy</span>
            </button>
            <button aria-label="Close" type="button" className="btn btn-sm" onClick={() => setSecretNotice(null)}>
              <X size={13} />
            </button>
          </div>
        </div>
      )}

      {linkNotice && (
        <div
          role="status"
          className={`banner ${linkNotice.result.sent ? 'banner-info' : 'banner-warn'}`}
          style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}
        >
          <div>
            {linkMessage(linkNotice.email, linkNotice.result)}
            {linkNotice.result.link && (
              <div className="mono" style={{ marginTop: 6, wordBreak: 'break-all' }}>{linkNotice.result.link}</div>
            )}
          </div>
          <div style={{ display: 'flex', gap: 8 }}>
            {linkNotice.result.link && (
              <button
                type="button"
                className="btn btn-sm"
                onClick={() => void copyText(linkNotice.result.link ?? '', onToast, 'Copied the link')}
              >
                <Copy size={13} />
                <span>Copy link</span>
              </button>
            )}
            <button aria-label="Close" type="button" className="btn btn-sm" onClick={() => setLinkNotice(null)}>
              <X size={13} />
            </button>
          </div>
        </div>
      )}

      {handoffLaunch && (
        <div className="banner banner-warn" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
          <div>
            Impersonation handoff issued for <strong>{handoffLaunch.targetName}</strong> ({handoffLaunch.targetApp.toUpperCase()}). Single-use link expires at{' '}
            <span className="mono">{new Date(handoffLaunch.expiresAt).toLocaleTimeString()}</span>.
          </div>
          <div style={{ display: 'flex', gap: 8 }}>
            <a href={handoffLaunch.launchUrl} target="_blank" rel="noreferrer" className="btn btn-sm btn-primary">
              <span>Launch {handoffLaunch.targetApp.toUpperCase()}</span>
              <ExternalLink size={12} />
            </a>
            <button type="button" className="btn btn-sm" onClick={() => setHandoffLaunch(null)}>Dismiss</button>
          </div>
        </div>
      )}

      <Tabs
        label="Users and access"
        active={tab}
        onChange={setTab}
        tabs={[
          { id: 'users', label: `Staff Directory (${users.length})` },
          { id: 'requests', label: `Access Requests ${pendingCount > 0 ? `(${pendingCount} Pending)` : ''}` },
          { id: 'impersonation', label: `Impersonation Logs (${impLogs.length})` },
          { id: 'rbac', label: '6-Role Matrix' },
        ]}
      />

      <TabPanel tab={tab}>
      {tab === 'users' && (
        <div className="card">
          <div className="card-header">
            <input aria-label="Search name, email, role, or team..."
              type="text"
              placeholder="Search name, email, role, or team..."
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              style={{ maxWidth: 340 }}
            />
          </div>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Name</th>
                  <th>Email</th>
                  <th>Role</th>
                  <th>Team</th>
                  <th>Status</th>
                  <th>Impersonate</th>
                  <th>Actions</th>
                </tr>
              </thead>
              <tbody aria-busy={loading}>
                {loading &&
                  [0, 1, 2, 3].map((i) => (
                    <tr key={i} aria-hidden="true"><td colSpan={7}><div className="skeleton-row" /></td></tr>
                  ))}
                {!loading && filteredUsers.map((u) => {
                  const isSelf = u.id === currentUserId;
                  // The API refuses Admin-to-Admin impersonation, so don't offer it.
                  const cannotImpersonate = !u.isActive || isSelf || u.role === 'Admin';
                  return (
                    <tr key={u.id}>
                      <td><strong>{u.fullName}</strong></td>
                      <td className="mono">{u.email}</td>
                      <td><span className={`pill ${u.role === 'Admin' ? 'pill-info' : 'pill-muted'}`}>{u.role}</span></td>
                      <td>{u.teamName || '—'}{u.subRole ? ` · ${u.subRole}` : ''}</td>
                      <td>
                        <span className={`pill ${u.isActive ? 'pill-green' : 'pill-red'}`}>
                          {u.isActive ? 'Active' : 'Disabled'}
                        </span>
                        {u.isActive && u.canBeAssigned === false && <span className="pill pill-muted" style={{ marginLeft: 4 }}>Not assignable</span>}
                      </td>
                      <td>
                        <div style={{ display: 'flex', gap: 6 }}>
                          <button
                            type="button"
                            className="btn btn-sm"
                            disabled={cannotImpersonate}
                            onClick={() => void launchImpersonation(u, 'samsync')}
                            title={isSelf ? 'Cannot impersonate self' : 'Launch Sync as this user'}
                          >
                            <UserCheck size={12} />
                            <span>Sync</span>
                          </button>
                          <button
                            type="button"
                            className="btn btn-sm"
                            disabled={cannotImpersonate}
                            onClick={() => void launchImpersonation(u, 'orbit')}
                            title={isSelf ? 'Cannot impersonate self' : 'Launch ORBIT as this user'}
                          >
                            <UserCheck size={12} />
                            <span>ORBIT</span>
                          </button>
                        </div>
                      </td>
                      <td>
                        <div style={{ display: 'flex', gap: 6 }}>
                          <button type="button" className="btn btn-sm" onClick={() => openEdit(u)} title="Edit user">
                            <Pencil size={13} />
                          </button>
                          <button
                            type="button"
                            className="btn btn-sm"
                            disabled={!u.isActive}
                            onClick={() => void handleSendLink(u)}
                            title="Email a reset link"
                            aria-label={`Email ${u.fullName} a reset link`}
                          >
                            <Mail size={13} />
                          </button>
                          <button type="button" className="btn btn-sm" onClick={() => void handleResetPassword(u)} title="Reset password">
                            <KeyRound size={13} />
                          </button>
                          <button
                            type="button"
                            className="btn btn-sm btn-danger"
                            disabled={isSelf}
                            onClick={() => void handleArchive(u)}
                            title="Archive user"
                          >
                            <Trash2 size={13} />
                          </button>
                          <button type="button" className="btn btn-sm" onClick={() => void handleExport(u)} title="Export their data" aria-label={`Export the data held about ${u.fullName}`}>
                            <Download size={13} />
                          </button>
                          <button
                            type="button"
                            className="btn btn-sm btn-danger"
                            disabled={isSelf}
                            onClick={() => void handleAnonymise(u)}
                            title="Anonymise user"
                            aria-label={`Anonymise ${u.fullName}`}
                          >
                            <UserX size={13} />
                          </button>
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {tab === 'requests' && (
        <div className="card">
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Applicant</th>
                  <th>Email</th>
                  <th>Team</th>
                  <th>Justification</th>
                  <th>Assign Role</th>
                  <th>Status</th>
                  <th>Review</th>
                </tr>
              </thead>
              <tbody>
                {requests.length === 0 && (
                  <tr><td colSpan={7} style={{ color: 'var(--muted)' }}>No access requests found.</td></tr>
                )}
                {requests.map((req) => (
                  <tr key={req.id}>
                    <td><strong>{req.fullName}</strong></td>
                    <td className="mono">{req.email}</td>
                    <td>{req.teamName || '—'}</td>
                    <td style={{ maxWidth: 280 }}>{req.justification || '—'}</td>
                    <td>
                      {req.status === 'Pending' ? (
                        <Combobox aria-label={`Role for ${req.fullName}`}
                          value={approveRoles[req.id] ?? req.requestedRole}
                          onChange={(e) => setApproveRoles({ ...approveRoles, [req.id]: e.target.value as RoleName })}
                        >
                          {ROLES.map((r) => <option key={r} value={r}>{r}</option>)}
                        </Combobox>
                      ) : (
                        req.requestedRole
                      )}
                    </td>
                    <td>
                      <span className={`pill ${req.status === 'Approved' ? 'pill-green' : req.status === 'Declined' ? 'pill-red' : 'pill-amber'}`}>
                        {req.status}
                      </span>
                    </td>
                    <td>
                      {req.status === 'Pending' ? (
                        <div style={{ display: 'flex', gap: 6 }}>
                          <button type="button" className="btn btn-sm btn-primary" onClick={() => void handleApprove(req)}>Approve</button>
                          <button type="button" className="btn btn-sm btn-danger" onClick={() => void handleDecline(req)}>Decline</button>
                        </div>
                      ) : (
                        <span style={{ color: 'var(--muted)' }}>
                          {req.reviewedAt ? new Date(req.reviewedAt).toLocaleDateString() : 'Reviewed'}
                        </span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {tab === 'impersonation' && (
        <div className="card">
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Time</th>
                  <th>Event</th>
                  <th>Admin</th>
                  <th>Target User</th>
                  <th>Role</th>
                  <th>Reason</th>
                </tr>
              </thead>
              <tbody>
                {impLogs.length === 0 && (
                  <tr><td colSpan={6} style={{ color: 'var(--muted)' }}>No impersonation activity recorded.</td></tr>
                )}
                {impLogs.map((log) => (
                  <tr key={log.id}>
                    <td className="mono">{new Date(log.occurredAt).toLocaleString()}</td>
                    <td className="mono">{log.action}</td>
                    <td>{log.adminFullName} ({log.adminEmail})</td>
                    <td>{log.targetFullName} ({log.targetEmail})</td>
                    <td><span className="pill pill-muted">{log.targetRole}</span></td>
                    <td>{log.reason || log.stopReason || '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {tab === 'rbac' && (
        <div className="card">
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Role</th>
                  <th>Sync Scope</th>
                  <th>ORBIT Scope</th>
                  <th>Admin console</th>
                </tr>
              </thead>
              <tbody>
                <tr><td><strong>Admin</strong></td><td>Full domain + finance + automation</td><td>Full ORBIT + settings + exports</td><td>Full Access (Exclusive)</td></tr>
                <tr><td><strong>Lead</strong></td><td>Customers, Consultancy, Finance, Documents, Mappings</td><td>Read + Write (notes, plans, mutes)</td><td>No Access (403)</td></tr>
                <tr><td><strong>Consultant</strong></td><td>Customers, Consultancy, Tasks, Documents, Cases</td><td>Read + Write</td><td>No Access (403)</td></tr>
                <tr><td><strong>Support</strong></td><td>Cases, Servers, Tasks, Mappings</td><td>Read + Write</td><td>No Access (403)</td></tr>
                <tr><td><strong>CJT</strong></td><td>Customers (read/write), Renewals, Reporting</td><td>Read + Write</td><td>No Access (403)</td></tr>
                <tr><td><strong>ReadOnly</strong></td><td>Read-only operational visibility</td><td>Read-only</td><td>No Access (403)</td></tr>
              </tbody>
            </table>
          </div>
        </div>
      )}

      </TabPanel>

      {archiving && (
        <div className="modal-backdrop">
          <div className="modal" role="dialog" aria-modal="true" aria-labelledby="archive-title"
            onKeyDown={(e) => e.key === 'Escape' && setArchiving(null)}>
            <div className="modal-header">
              <h2 id="archive-title">Archive {archiving.user.fullName}</h2>
              <button type="button" className="btn btn-sm" autoFocus onClick={() => setArchiving(null)} aria-label="Close"><X size={14} /></button>
            </div>
            <TeamHandover name={archiving.user.fullName} teamName="" preview={archiving.preview} leaving="Archive" onCancel={() => setArchiving(null)}
              onConfirm={(choices) => void archive(archiving.user, choices)} />
          </div>
        </div>
      )}

      {modalOpen && (
        <div className="modal-backdrop">
          <div className="modal">
            <div className="modal-header">
              <h2>{editing ? `Edit ${editing.fullName}` : 'Add Staff User'}</h2>
              <button type="button" className="btn btn-sm" onClick={() => setModalOpen(false)} aria-label="Close"><X size={14} /></button>
            </div>
            {handover && (
              <TeamHandover name={fullName} teamName={teamName} preview={handover} leaving={leaving ? 'Switch off' : undefined} onCancel={() => setHandover(null)}
                onConfirm={(choices) => void saveUser(undefined, choices)} />
            )}
            <form onSubmit={(e) => void saveUser(e)} hidden={!!handover}>
              <div className="form-grid">
                <div className="field">
                  <label>Full name</label>
                  <input aria-label="Full name" type="text" required value={fullName} onChange={(e) => setFullName(e.target.value)} />
                </div>
                <div className="field">
                  <label>Email</label>
                  <input aria-label="Email" type="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
                </div>
                <div className="field">
                  <label>App role</label>
                  <Combobox aria-label="App role" value={role} onChange={(e) => setRole(e.target.value as RoleName)}>
                    {ROLES.map((r) => <option key={r} value={r}>{r}</option>)}
                  </Combobox>
                </div>
                <div className="field">
                  <label htmlFor="user-team">Team</label>
                  <Combobox
                    id="user-team"
                    value={teamName}
                    onChange={(e) => {
                      setTeamName(e.target.value);
                      setSubRole(''); // a sub-role belongs to one team
                    }}
                  >
                    <option value="">No team</option>
                    {teamChoices.map((t) => <option key={t} value={t}>{t}</option>)}
                  </Combobox>
                </div>
                {TEAM_SUB_ROLES[teamName] && (
                  <div className="field">
                    <label htmlFor="user-sub-role">Sub-role</label>
                    <Combobox id="user-sub-role" value={subRole} onChange={(e) => setSubRole(e.target.value)}>
                      <option value="">Unassigned</option>
                      {TEAM_SUB_ROLES[teamName].map((r) => <option key={r} value={r}>{r}</option>)}
                    </Combobox>
                  </div>
                )}
                <div className="field">
                  <label>Specialties</label>
                  <input aria-label="Specialties" type="text" value={specialties} onChange={(e) => setSpecialties(e.target.value)} />
                </div>
                <div className="field">
                  <label>ServiceNow User ID</label>
                  <input aria-label="ServiceNow User ID" type="text" value={serviceNowId} onChange={(e) => setServiceNowId(e.target.value)} />
                </div>
              </div>
              <label style={{ display: 'flex', alignItems: 'center', gap: 8, marginTop: 12, fontSize: 13 }}>
                <input type="checkbox" checked={isActive} onChange={(e) => setIsActive(e.target.checked)} />
                Account active
              </label>
              <label style={{ display: 'flex', alignItems: 'center', gap: 8, marginTop: 8, fontSize: 13 }}>
                <input type="checkbox" checked={canBeAssigned} onChange={(e) => setCanBeAssigned(e.target.checked)} />
                Can be assigned to (Sync offers them for projects, tasks, cases, follow-ups and customer account roles)
              </label>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setModalOpen(false)}>Cancel</button>
                <button type="submit" className="btn btn-primary">{editing ? 'Save Changes' : 'Create User'}</button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
