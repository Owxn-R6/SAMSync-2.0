import React, { useCallback, useEffect, useState } from 'react';
import {
  Bell,
  Check,
  Copy,
  KeyRound,
  Minus,
  ShieldAlert,
  UserCheck,
  UserX,
  X,
} from 'lucide-react';
import { fetchWithFallback } from '../api/client';
import { PermissionAction, useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { mockUsers } from '../data/mockData';
import {
  AccessRequestRecord,
  AccessRequestsResponse,
  AdminAlertNotification,
  AppUser,
  ApproveAccessResponse,
  RoleName,
} from '../types';

const ALL_ROLES: RoleName[] = ['Admin', 'Lead', 'Consultant', 'Support', 'CJT', 'ReadOnly'];

const PERMISSION_LABELS: { action: PermissionAction; label: string }[] = [
  { action: 'accounts:write', label: 'Create / Edit Accounts' },
  { action: 'consultancy:write', label: 'Create / Edit Consultancy Projects' },
  { action: 'consultancy:finance', label: 'View Revenue / Gross Profit / Invoicing' },
  { action: 'documents:write', label: 'Edit Document Sections & Templates' },
  { action: 'cases:write', label: 'Manage Support Cases' },
  { action: 'mappings:write', label: 'Reconcile ServiceNow Mappings' },
  { action: 'bugs:write', label: 'Log Bugs & Feature Requests' },
  { action: 'reporting:export', label: 'Export Reporting CSVs' },
  { action: 'pages:edit', label: 'Edit Pages In-Browser (Page Studio)' },
  { action: 'users:manage', label: 'Manage System Users & RBAC Roles' },
];

interface IssuedCredentialNotice {
  title: string;
  email: string;
  assignedRole?: RoleName;
  temporaryPassword: string;
}

function generateTempPassword(): string {
  const bytes = new Uint8Array(9);
  window.crypto.getRandomValues(bytes);
  const hex = Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('').toUpperCase();
  return `S@mSync-${hex.slice(0, 12)}`;
}

function extractEmail(text: string): string | null {
  const match = text.match(/[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}/);
  return match ? match[0] : null;
}

export const UsersRolesPage: React.FC = () => {
  const { role, roleMatrix, can, isAuthenticatedMode } = useRole();
  const { showToast } = useToast();
  const canManageUsers = can('users:manage');

  const [users, setUsers] = useState<AppUser[]>(mockUsers);
  const [requests, setRequests] = useState<AccessRequestRecord[]>([]);
  const [resetAlerts, setResetAlerts] = useState<AdminAlertNotification[]>([]);
  const [roleOverrides, setRoleOverrides] = useState<Record<string, RoleName>>({});
  const [reviewNotes, setReviewNotes] = useState<Record<string, string>>({});
  const [busyId, setBusyId] = useState<string | null>(null);
  const [issuedCred, setIssuedCred] = useState<IssuedCredentialNotice | null>(null);
  const [adminError, setAdminError] = useState<string | null>(null);

  const loadUsers = useCallback(() => {
    void fetchWithFallback<AppUser[]>('/users', role, mockUsers)
      .then((r) => setUsers(r.data))
      .catch(() => {
        // Error surfaced cleanly via API handler
      });
  }, [role]);

  const loadAdminInbox = useCallback(async () => {
    if (!canManageUsers || !isAuthenticatedMode) {
      setRequests([]);
      setResetAlerts([]);
      return;
    }

    try {
      const res = await fetch('/api/auth/access-requests', { credentials: 'include' });
      if (!res.ok) return;
      const data = (await res.json()) as AccessRequestsResponse;
      setRequests(data.requests ?? []);
      setResetAlerts(data.passwordResetAlerts ?? []);
    } catch {
      // Non-fatal background load
    }
  }, [canManageUsers, isAuthenticatedMode]);

  useEffect(() => {
    loadUsers();
    void loadAdminInbox();
  }, [loadUsers, loadAdminInbox]);

  const notifyBadgeRefresh = () => {
    window.dispatchEvent(new CustomEvent('samsync:access-requests-updated'));
  };

  const handleCopyPassword = async (value: string) => {
    try {
      await navigator.clipboard.writeText(value);
      showToast('Temporary password copied to clipboard.');
    } catch {
      showToast('Copy failed — please highlight and copy the password manually.', 'info');
    }
  };

  const handleApprove = async (req: AccessRequestRecord) => {
    setAdminError(null);
    setBusyId(req.id);
    const assignedRole = roleOverrides[req.id] ?? req.requestedRole;
    const reviewNote = reviewNotes[req.id]?.trim() || null;
    try {
      const res = await fetch(`/api/auth/access-requests/${req.id}/approve`, {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ assignedRole, reviewNote }),
      });
      const body = (await res.json().catch(() => ({}))) as Partial<ApproveAccessResponse> & {
        error?: string;
      };
      if (!res.ok) {
        throw new Error(body.error || 'Failed to approve access request.');
      }

      if (body.email && body.temporaryPassword) {
        setIssuedCred({
          title: `Account provisioned for ${body.fullName ?? body.email}`,
          email: body.email,
          assignedRole: body.assignedRole ?? assignedRole,
          temporaryPassword: body.temporaryPassword,
        });
      }

      showToast(`Approved ${req.email} as ${assignedRole}.`);
      loadUsers();
      await loadAdminInbox();
      notifyBadgeRefresh();
    } catch (err) {
      setAdminError(err instanceof Error ? err.message : 'Unable to approve request.');
    } finally {
      setBusyId(null);
    }
  };

  const handleDecline = async (req: AccessRequestRecord) => {
    setAdminError(null);
    setBusyId(req.id);
    const reviewNote = reviewNotes[req.id]?.trim() || null;
    try {
      const res = await fetch(`/api/auth/access-requests/${req.id}/decline`, {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ reviewNote }),
      });
      const body = (await res.json().catch(() => ({}))) as { error?: string };
      if (!res.ok) {
        throw new Error(body.error || 'Failed to decline access request.');
      }

      showToast(`Declined access request for ${req.email}.`, 'info');
      await loadAdminInbox();
      notifyBadgeRefresh();
    } catch (err) {
      setAdminError(err instanceof Error ? err.message : 'Unable to decline request.');
    } finally {
      setBusyId(null);
    }
  };

  const handleDismissAlert = async (alertId: string) => {
    setBusyId(alertId);
    try {
      await fetch(`/api/auth/notifications/${alertId}/dismiss`, {
        method: 'POST',
        credentials: 'include',
      });
      await loadAdminInbox();
      notifyBadgeRefresh();
    } finally {
      setBusyId(null);
    }
  };

  const handleIssueTempPassword = async (alert: AdminAlertNotification) => {
    const targetEmail = extractEmail(alert.message);
    if (!targetEmail) {
      setAdminError('Could not determine email address from alert.');
      return;
    }

    setAdminError(null);
    setBusyId(alert.id);
    const temporaryPassword = generateTempPassword();
    try {
      const res = await fetch('/api/auth/admin/set-password', {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          email: targetEmail,
          temporaryPassword,
          mustChangePassword: true,
        }),
      });
      const body = (await res.json().catch(() => ({}))) as { error?: string };
      if (!res.ok) {
        throw new Error(body.error || 'Failed to reset user password.');
      }

      await fetch(`/api/auth/notifications/${alert.id}/dismiss`, {
        method: 'POST',
        credentials: 'include',
      });

      setIssuedCred({
        title: `Temporary password issued for ${targetEmail}`,
        email: targetEmail,
        temporaryPassword,
      });
      showToast(`Issued temporary password for ${targetEmail}.`);
      await loadAdminInbox();
      notifyBadgeRefresh();
    } catch (err) {
      setAdminError(err instanceof Error ? err.message : 'Unable to issue temporary password.');
    } finally {
      setBusyId(null);
    }
  };

  const pendingRequests = requests.filter((r) => r.status === 'Pending');
  const reviewedRequests = requests.filter((r) => r.status !== 'Pending').slice(0, 10);

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>System Users &amp; Access Matrix</h1>
          <p className="page-desc">
            Least-privilege role assignments, user access approvals, and capability matrix for Softcat SAM internal users (20&ndash;40 user scope).
          </p>
        </div>
      </div>

      {adminError && (
        <div role="alert" className="alert-error">
          {adminError}
        </div>
      )}

      {issuedCred && (
        <div className="alert-success" role="status">
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', gap: 12, flexWrap: 'wrap' }}>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
              <strong>{issuedCred.title}</strong>
              <span>
                Email: <code>{issuedCred.email}</code>
                {issuedCred.assignedRole ? (
                  <>
                    {' '}&bull; Role: <span className="badge badge-blue">{issuedCred.assignedRole}</span>
                  </>
                ) : null}
              </span>
              <span>
                One-time temporary password: <code>{issuedCred.temporaryPassword}</code> (user will be required to change it on first login)
              </span>
            </div>
            <div style={{ display: 'flex', gap: 8 }}>
              <button
                type="button"
                className="btn"
                onClick={() => void handleCopyPassword(issuedCred.temporaryPassword)}
              >
                <Copy size={14} aria-hidden="true" />
                <span>Copy Password</span>
              </button>
              <button
                type="button"
                className="btn-icon"
                onClick={() => setIssuedCred(null)}
                aria-label="Dismiss credential notice"
              >
                <X size={16} aria-hidden="true" />
              </button>
            </div>
          </div>
        </div>
      )}

      {canManageUsers && isAuthenticatedMode && (
        <>
          {resetAlerts.length > 0 && (
            <div className="card">
              <div className="card-header">
                <h3 style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                  <ShieldAlert size={16} aria-hidden="true" />
                  <span>Password Reset Alerts ({resetAlerts.length})</span>
                </h3>
              </div>
              <div className="card-body" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
                {resetAlerts.map((alert) => (
                  <div
                    key={alert.id}
                    className="detail-field"
                    style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 12, flexWrap: 'wrap' }}
                  >
                    <div>
                      <div className="val">{alert.title}</div>
                      <div style={{ fontSize: 13, color: 'var(--muted)', marginTop: 2 }}>{alert.message}</div>
                    </div>
                    <div style={{ display: 'flex', gap: 8 }}>
                      <button
                        type="button"
                        className="btn btn-primary"
                        disabled={busyId === alert.id}
                        onClick={() => void handleIssueTempPassword(alert)}
                      >
                        <KeyRound size={14} aria-hidden="true" />
                        <span>Issue Temp Password</span>
                      </button>
                      <button
                        type="button"
                        className="btn"
                        disabled={busyId === alert.id}
                        onClick={() => void handleDismissAlert(alert.id)}
                      >
                        <span>Dismiss</span>
                      </button>
                    </div>
                  </div>
                ))}
              </div>
            </div>
          )}

          <div className="card">
            <div className="card-header">
              <h3 style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                <Bell size={16} aria-hidden="true" />
                <span>Pending Access Requests ({pendingRequests.length})</span>
              </h3>
            </div>
            <div className="card-body">
              {pendingRequests.length === 0 ? (
                <p style={{ margin: 0, color: 'var(--muted)', fontSize: 13.5 }}>
                  No pending user access requests. New submissions from the Sign In page appear here for Admin review.
                </p>
              ) : (
                <div className="table-wrap">
                  <table className="data-table">
                    <thead>
                      <tr>
                        <th>Requester</th>
                        <th>Team &amp; Justification</th>
                        <th>Assign Role</th>
                        <th>Review Note</th>
                        <th>Actions</th>
                      </tr>
                    </thead>
                    <tbody>
                      {pendingRequests.map((req) => (
                        <tr key={req.id}>
                          <td>
                            <div style={{ fontWeight: 600 }}>{req.fullName}</div>
                            <div style={{ fontSize: 12.5, color: 'var(--muted)' }}>{req.email}</div>
                          </td>
                          <td>
                            <div>{req.teamName || '—'}</div>
                            {req.justification && (
                              <div style={{ fontSize: 12.5, color: 'var(--muted)', marginTop: 2 }}>
                                {req.justification}
                              </div>
                            )}
                          </td>
                          <td>
                            <select
                              aria-label={`Role for ${req.fullName}`}
                              className="select"
                              style={{ minWidth: 130 }}
                              value={roleOverrides[req.id] ?? req.requestedRole}
                              disabled={busyId === req.id}
                              onChange={(e) =>
                                setRoleOverrides((prev) => ({
                                  ...prev,
                                  [req.id]: e.target.value as RoleName,
                                }))
                              }
                            >
                              {ALL_ROLES.map((r) => (
                                <option key={r} value={r}>
                                  {r}
                                </option>
                              ))}
                            </select>
                          </td>
                          <td>
                            <input
                              type="text"
                              className="input"
                              placeholder="Optional note"
                              aria-label={`Review note for ${req.fullName}`}
                              value={reviewNotes[req.id] ?? ''}
                              disabled={busyId === req.id}
                              onChange={(e) =>
                                setReviewNotes((prev) => ({
                                  ...prev,
                                  [req.id]: e.target.value,
                                }))
                              }
                            />
                          </td>
                          <td>
                            <div style={{ display: 'flex', gap: 8 }}>
                              <button
                                type="button"
                                className="btn btn-primary"
                                disabled={busyId === req.id}
                                onClick={() => void handleApprove(req)}
                              >
                                <UserCheck size={14} aria-hidden="true" />
                                <span>Approve</span>
                              </button>
                              <button
                                type="button"
                                className="btn btn-danger"
                                disabled={busyId === req.id}
                                onClick={() => void handleDecline(req)}
                              >
                                <UserX size={14} aria-hidden="true" />
                                <span>Decline</span>
                              </button>
                            </div>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}

              {reviewedRequests.length > 0 && (
                <div style={{ marginTop: 18 }}>
                  <div style={{ fontSize: 12, fontWeight: 700, textTransform: 'uppercase', color: 'var(--muted)', marginBottom: 8 }}>
                    Recent Decisions
                  </div>
                  <div className="table-wrap">
                    <table className="data-table">
                      <thead>
                        <tr>
                          <th>Name</th>
                          <th>Email</th>
                          <th>Requested Role</th>
                          <th>Decision</th>
                          <th>Note</th>
                        </tr>
                      </thead>
                      <tbody>
                        {reviewedRequests.map((req) => (
                          <tr key={req.id}>
                            <td style={{ fontWeight: 600 }}>{req.fullName}</td>
                            <td>{req.email}</td>
                            <td>
                              <span className="badge badge-blue">{req.requestedRole}</span>
                            </td>
                            <td>
                              <span className={`badge ${req.status === 'Approved' ? 'badge-green' : 'badge-red'}`}>
                                {req.status}
                              </span>
                            </td>
                            <td>{req.reviewNote || '—'}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                </div>
              )}
            </div>
          </div>
        </>
      )}

      <div className="card">
        <div className="card-header">
          <h3>Internal Users ({users.length})</h3>
        </div>
        <div className="card-body">
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Full Name</th>
                  <th>Email</th>
                  <th>Assigned Role</th>
                  <th>ServiceNow ID</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {users.map((u) => (
                  <tr key={u.id}>
                    <td style={{ fontWeight: 600 }}>{u.fullName}</td>
                    <td>{u.email}</td>
                    <td>
                      <span className="badge badge-blue">{u.role}</span>
                    </td>
                    <td>{u.serviceNowId ?? '—'}</td>
                    <td>
                      <span className={`badge ${u.isActive ? 'badge-green' : 'badge-gray'}`}>
                        {u.isActive ? 'Active' : 'Inactive'}
                      </span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h3>6-Role Permission Matrix (Active Role Highlighted: {role})</h3>
        </div>
        <div className="card-body">
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Capability</th>
                  {ALL_ROLES.map((r) => (
                    <th key={r} className={r === role ? 'col-active' : undefined}>
                      {r}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {PERMISSION_LABELS.map((p) => (
                  <tr key={p.action}>
                    <td style={{ fontWeight: 600 }}>{p.label}</td>
                    {ALL_ROLES.map((r) => {
                      const allowed = roleMatrix[r].includes(p.action);
                      return (
                        <td key={r} className={r === role ? 'col-active' : undefined}>
                          {allowed ? (
                            <Check size={16} color="var(--green-fg)" aria-hidden="true" />
                          ) : (
                            <Minus size={16} color="var(--muted)" aria-hidden="true" />
                          )}
                          <span className="sr-only">{allowed ? 'Allowed' : 'Not allowed'}</span>
                        </td>
                      );
                    })}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </div>
  );
};
