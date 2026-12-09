import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import {
  ArrowLeft,
  Bell,
  Check,
  Copy,
  History,
  KeyRound,
  Minus,
  Pencil,
  RefreshCw,
  Search,
  ShieldAlert,
  Trash2,
  UserCheck,
  UserCog,
  UserPlus,
  UserX,
  X,
} from 'lucide-react';
import {
  deleteWithFallback,
  fetchWithFallback,
  postWithFallback,
  putWithFallback,
} from '../api/client';
import { PermissionAction, useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { mockUsers } from '../data/mockData';
import {
  AccessRequestRecord,
  AccessRequestsResponse,
  AdminAlertNotification,
  AppUser,
  ApproveAccessResponse,
  CreateUserPayload,
  CreateUserResponse,
  ImpersonationLogEntry,
  RoleName,
  UpdateUserPayload,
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
  { action: 'automation:manage', label: 'Manage Automation Rules & Jobs' },
  { action: 'users:manage', label: 'Manage System Users & RBAC Roles' },
];

interface IssuedCredentialNotice {
  title: string;
  email: string;
  assignedRole?: RoleName;
  temporaryPassword: string;
}

interface UserFormState {
  fullName: string;
  email: string;
  role: RoleName;
  teamName: string;
  specialties: string;
  serviceNowId: string;
  isActive: boolean;
  temporaryPassword: string;
  mustChangePassword: boolean;
}

const EMPTY_USER_FORM: UserFormState = {
  fullName: '',
  email: '',
  role: 'Consultant',
  teamName: '',
  specialties: '',
  serviceNowId: '',
  isActive: true,
  temporaryPassword: '',
  mustChangePassword: true,
};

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

function formatLogTimestamp(iso: string): string {
  const parsed = Date.parse(iso);
  if (Number.isNaN(parsed)) return iso;
  return new Date(parsed).toLocaleString();
}

export const UsersRolesPage: React.FC = () => {
  const {
    role,
    roleMatrix,
    can,
    user,
    isAuthenticatedMode,
    isImpersonating,
    startImpersonation,
    localImpersonationLogs,
  } = useRole();
  const { showToast } = useToast();
  const navigate = useNavigate();
  const canManageUsers = can('users:manage');

  const [users, setUsers] = useState<AppUser[]>(mockUsers);
  const [requests, setRequests] = useState<AccessRequestRecord[]>([]);
  const [resetAlerts, setResetAlerts] = useState<AdminAlertNotification[]>([]);
  const [impersonationLogs, setImpersonationLogs] = useState<ImpersonationLogEntry[]>([]);
  const [logsLoading, setLogsLoading] = useState(false);

  const [roleOverrides, setRoleOverrides] = useState<Record<string, RoleName>>({});
  const [reviewNotes, setReviewNotes] = useState<Record<string, string>>({});
  const [busyId, setBusyId] = useState<string | null>(null);
  const [issuedCred, setIssuedCred] = useState<IssuedCredentialNotice | null>(null);
  const [adminError, setAdminError] = useState<string | null>(null);

  const [userSearch, setUserSearch] = useState('');
  const [roleFilter, setRoleFilter] = useState<'All' | RoleName>('All');
  const [statusFilter, setStatusFilter] = useState<'All' | 'Active' | 'Inactive'>('All');

  const [showAddModal, setShowAddModal] = useState(false);
  const [addForm, setAddForm] = useState<UserFormState>(EMPTY_USER_FORM);
  const [addSubmitting, setAddSubmitting] = useState(false);
  const [addError, setAddError] = useState('');

  const [editingUser, setEditingUser] = useState<AppUser | null>(null);
  const [editForm, setEditForm] = useState<UserFormState>(EMPTY_USER_FORM);
  const [editSubmitting, setEditSubmitting] = useState(false);
  const [editError, setEditError] = useState('');

  const [removingUser, setRemovingUser] = useState<AppUser | null>(null);
  const [removeSubmitting, setRemoveSubmitting] = useState(false);
  const [removeError, setRemoveError] = useState('');

  const [impersonateTarget, setImpersonateTarget] = useState<AppUser | null>(null);
  const [impersonateReason, setImpersonateReason] = useState('');
  const [impersonateSubmitting, setImpersonateSubmitting] = useState(false);
  const [impersonateError, setImpersonateError] = useState('');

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

  const loadImpersonationLogs = useCallback(async () => {
    if (!canManageUsers) {
      setImpersonationLogs([]);
      return;
    }

    setLogsLoading(true);
    try {
      const res = await fetch('/api/auth/impersonation-logs', {
        credentials: 'include',
        headers: isAuthenticatedMode ? undefined : { 'X-Dev-Role': role },
      });
      if (res.ok) {
        const data = (await res.json()) as ImpersonationLogEntry[];
        if (!isAuthenticatedMode && data.length === 0 && localImpersonationLogs.length > 0) {
          setImpersonationLogs(localImpersonationLogs);
        } else {
          setImpersonationLogs(data);
        }
        return;
      }
      if (!isAuthenticatedMode) {
        setImpersonationLogs(localImpersonationLogs);
      }
    } catch {
      if (!isAuthenticatedMode) {
        setImpersonationLogs(localImpersonationLogs);
      }
    } finally {
      setLogsLoading(false);
    }
  }, [canManageUsers, isAuthenticatedMode, localImpersonationLogs, role]);

  useEffect(() => {
    if (!canManageUsers) return;
    loadUsers();
    void loadAdminInbox();
    void loadImpersonationLogs();
  }, [canManageUsers, loadUsers, loadAdminInbox, loadImpersonationLogs]);

  useEffect(() => {
    const anyModalOpen =
      showAddModal || Boolean(editingUser) || Boolean(removingUser) || Boolean(impersonateTarget);
    if (!anyModalOpen) return;

    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setShowAddModal(false);
        setEditingUser(null);
        setRemovingUser(null);
        setImpersonateTarget(null);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [showAddModal, editingUser, removingUser, impersonateTarget]);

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

  const isCurrentUserRow = (u: AppUser): boolean => {
    if (!user) return false;
    return (
      u.id === user.id ||
      u.email.trim().toLowerCase() === user.email.trim().toLowerCase()
    );
  };

  const filteredUsers = useMemo(() => {
    const q = userSearch.trim().toLowerCase();
    return users.filter((u) => {
      const matchesQuery =
        !q ||
        u.fullName.toLowerCase().includes(q) ||
        u.email.toLowerCase().includes(q) ||
        (u.teamName ?? '').toLowerCase().includes(q) ||
        (u.specialties ?? '').toLowerCase().includes(q) ||
        (u.serviceNowId ?? '').toLowerCase().includes(q);
      const matchesRole = roleFilter === 'All' || u.role === roleFilter;
      const matchesStatus =
        statusFilter === 'All' ||
        (statusFilter === 'Active' ? u.isActive : !u.isActive);
      return matchesQuery && matchesRole && matchesStatus;
    });
  }, [users, userSearch, roleFilter, statusFilter]);

  const handleCreateUser = async (e: React.FormEvent) => {
    e.preventDefault();
    if (addSubmitting) return;

    setAddError('');
    setAddSubmitting(true);
    const payload: CreateUserPayload = {
      fullName: addForm.fullName.trim(),
      email: addForm.email.trim(),
      role: addForm.role,
      teamName: addForm.teamName.trim() || null,
      specialties: addForm.specialties.trim() || null,
      serviceNowId: addForm.serviceNowId.trim() || null,
      isActive: addForm.isActive,
      temporaryPassword: addForm.temporaryPassword.trim() || null,
      mustChangePassword: addForm.mustChangePassword,
    };

    try {
      let result: CreateUserResponse;
      if (isAuthenticatedMode) {
        const res = await fetch('/api/users', {
          method: 'POST',
          credentials: 'include',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(payload),
        });
        const body = (await res.json().catch(() => ({}))) as Partial<CreateUserResponse> & {
          error?: string;
        };
        if (!res.ok || !body.user) {
          throw new Error(body.error || 'Failed to create user.');
        }
        result = body as CreateUserResponse;
      } else {
        const tempPassword = payload.temporaryPassword || generateTempPassword();
        const fallbackUser: AppUser = {
          id: `usr-${Date.now()}`,
          fullName: payload.fullName,
          email: payload.email,
          role: payload.role,
          teamName: payload.teamName,
          specialties: payload.specialties,
          serviceNowId: payload.serviceNowId ?? undefined,
          isActive: payload.isActive,
        };
        const res = await postWithFallback<CreateUserPayload, CreateUserResponse>(
          '/users',
          role,
          payload,
          () => ({ user: fallbackUser, temporaryPassword: tempPassword })
        );
        result = res.data;
      }

      setUsers((prev) =>
        [...prev.filter((u) => u.id !== result.user.id), result.user].sort((a, b) =>
          a.fullName.localeCompare(b.fullName)
        )
      );
      setIssuedCred({
        title: `User account created for ${result.user.fullName}`,
        email: result.user.email,
        assignedRole: result.user.role,
        temporaryPassword: result.temporaryPassword,
      });
      setAddForm(EMPTY_USER_FORM);
      setShowAddModal(false);
      showToast(`Added user "${result.user.fullName}" (${result.user.role}).`);
    } catch (err) {
      setAddError(err instanceof Error ? err.message : 'Unable to create user.');
    } finally {
      setAddSubmitting(false);
    }
  };

  const openEditModal = (target: AppUser) => {
    setEditError('');
    setEditingUser(target);
    setEditForm({
      fullName: target.fullName,
      email: target.email,
      role: target.role,
      teamName: target.teamName ?? '',
      specialties: target.specialties ?? '',
      serviceNowId: target.serviceNowId ?? '',
      isActive: target.isActive,
      temporaryPassword: '',
      mustChangePassword: true,
    });
  };

  const handleUpdateUser = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingUser || editSubmitting) return;

    setEditError('');
    setEditSubmitting(true);
    const payload: UpdateUserPayload = {
      fullName: editForm.fullName.trim(),
      email: editForm.email.trim(),
      role: editForm.role,
      teamName: editForm.teamName.trim() || null,
      specialties: editForm.specialties.trim() || null,
      serviceNowId: editForm.serviceNowId.trim() || null,
      isActive: editForm.isActive,
    };

    try {
      let updated: AppUser;
      if (isAuthenticatedMode) {
        const res = await fetch(`/api/users/${editingUser.id}`, {
          method: 'PUT',
          credentials: 'include',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(payload),
        });
        const body = (await res.json().catch(() => ({}))) as Partial<AppUser> & { error?: string };
        if (!res.ok || !body.id) {
          throw new Error(body.error || 'Failed to update user.');
        }
        updated = body as AppUser;
      } else {
        const fallbackUpdated: AppUser = {
          ...editingUser,
          fullName: payload.fullName,
          email: payload.email,
          role: payload.role,
          teamName: payload.teamName,
          specialties: payload.specialties,
          serviceNowId: payload.serviceNowId ?? undefined,
          isActive: payload.isActive,
        };
        const res = await putWithFallback<UpdateUserPayload, AppUser>(
          `/users/${editingUser.id}`,
          role,
          payload,
          () => fallbackUpdated
        );
        updated = res.data;
      }

      setUsers((prev) =>
        prev
          .map((u) => (u.id === updated.id ? updated : u))
          .sort((a, b) => a.fullName.localeCompare(b.fullName))
      );
      setEditingUser(null);
      showToast(`Updated user "${updated.fullName}".`);
    } catch (err) {
      setEditError(err instanceof Error ? err.message : 'Unable to update user.');
    } finally {
      setEditSubmitting(false);
    }
  };

  const handleResetUserPassword = async () => {
    if (!editingUser || !isAuthenticatedMode || editSubmitting) return;

    setEditError('');
    setEditSubmitting(true);
    const temporaryPassword = generateTempPassword();
    try {
      const res = await fetch('/api/auth/admin/set-password', {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          email: editingUser.email,
          temporaryPassword,
          mustChangePassword: true,
        }),
      });
      const body = (await res.json().catch(() => ({}))) as { error?: string };
      if (!res.ok) {
        throw new Error(body.error || 'Failed to reset user password.');
      }

      setIssuedCred({
        title: `Temporary password issued for ${editingUser.fullName}`,
        email: editingUser.email,
        assignedRole: editingUser.role,
        temporaryPassword,
      });
      setEditingUser(null);
      showToast(`Issued temporary password for ${editingUser.email}.`);
    } catch (err) {
      setEditError(err instanceof Error ? err.message : 'Unable to reset user password.');
    } finally {
      setEditSubmitting(false);
    }
  };

  const handleRemoveUser = async () => {
    if (!removingUser || removeSubmitting) return;

    setRemoveError('');
    setRemoveSubmitting(true);
    const target = removingUser;

    try {
      if (isAuthenticatedMode) {
        const res = await fetch(`/api/users/${target.id}`, {
          method: 'DELETE',
          credentials: 'include',
        });
        const body = (await res.json().catch(() => ({}))) as { error?: string };
        if (!res.ok) {
          throw new Error(body.error || 'Failed to remove user.');
        }
      } else {
        await deleteWithFallback<{ removed: boolean; id: string }>(
          `/users/${target.id}`,
          role,
          () => ({ removed: true, id: target.id })
        );
      }

      setUsers((prev) => prev.filter((u) => u.id !== target.id));
      setRemovingUser(null);
      showToast(`Removed user "${target.fullName}".`, 'info');
    } catch (err) {
      setRemoveError(err instanceof Error ? err.message : 'Unable to remove user.');
    } finally {
      setRemoveSubmitting(false);
    }
  };

  const handleStartImpersonation = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!impersonateTarget || impersonateSubmitting) return;

    setImpersonateError('');
    setImpersonateSubmitting(true);
    try {
      await startImpersonation(impersonateTarget, impersonateReason);
      const targetName = impersonateTarget.fullName;
      const targetRole = impersonateTarget.role;
      setImpersonateTarget(null);
      setImpersonateReason('');
      showToast(`Now impersonating ${targetName} (${targetRole}).`, 'info');
      navigate('/');
    } catch (err) {
      setImpersonateError(
        err instanceof Error ? err.message : 'Unable to start impersonation.'
      );
    } finally {
      setImpersonateSubmitting(false);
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

  if (!canManageUsers) {
    return (
      <div className="card">
        <div className="card-body">
          <h3 style={{ marginTop: 0 }}>Administration Access Required</h3>
          <p style={{ color: 'var(--muted)' }}>
            User Management and impersonation are restricted to the <strong>Admin</strong> role.
            Your current active role is <strong>{role}</strong>.
          </p>
          <Link className="btn" to="/">
            <ArrowLeft size={14} aria-hidden="true" /> Back to Home
          </Link>
        </div>
      </div>
    );
  }

  const pendingRequests = requests.filter((r) => r.status === 'Pending');
  const reviewedRequests = requests.filter((r) => r.status !== 'Pending').slice(0, 10);

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>User Management</h1>
          <p className="page-desc">
            Administration console to add, update, and remove SAMSync user accounts, adjust RBAC roles, review access requests, and impersonate users for access troubleshooting.
          </p>
        </div>
        <button
          type="button"
          className="btn btn-primary"
          onClick={() => {
            setAddError('');
            setAddForm(EMPTY_USER_FORM);
            setShowAddModal(true);
          }}
        >
          <UserPlus size={15} aria-hidden="true" /> Add User
        </button>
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

      {isAuthenticatedMode && (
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
          <div className="toolbar">
            <div className="toolbar-left">
              <div className="search-box">
                <Search size={16} strokeWidth={1.5} aria-hidden="true" />
                <input
                  className="input"
                  aria-label="Search users"
                  placeholder="Search users"
                  value={userSearch}
                  onChange={(e) => setUserSearch(e.target.value)}
                />
              </div>
              <select
                className="select"
                aria-label="Filter users by role"
                value={roleFilter}
                onChange={(e) => setRoleFilter(e.target.value as 'All' | RoleName)}
              >
                <option value="All">Role: All</option>
                {ALL_ROLES.map((r) => (
                  <option key={r} value={r}>
                    {r}
                  </option>
                ))}
              </select>
              <select
                className="select"
                aria-label="Filter users by status"
                value={statusFilter}
                onChange={(e) => setStatusFilter(e.target.value as 'All' | 'Active' | 'Inactive')}
              >
                <option value="All">Status: All</option>
                <option value="Active">Active</option>
                <option value="Inactive">Inactive</option>
              </select>
            </div>
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
              Showing {filteredUsers.length} of {users.length} users
            </span>
          </div>

          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>User</th>
                  <th>Assigned Role</th>
                  <th>Team &amp; Specialties</th>
                  <th>ServiceNow ID</th>
                  <th>Status</th>
                  <th>Actions</th>
                </tr>
              </thead>
              <tbody>
                {filteredUsers.map((u) => {
                  const isSelf = isCurrentUserRow(u);
                  return (
                    <tr key={u.id}>
                      <td>
                        <div style={{ fontWeight: 600 }}>
                          {u.fullName}
                          {isSelf && (
                            <span className="badge badge-gray" style={{ marginLeft: 8 }}>
                              You
                            </span>
                          )}
                        </div>
                        <div style={{ fontSize: 12.5, color: 'var(--muted)' }}>{u.email}</div>
                      </td>
                      <td>
                        <span className="badge badge-blue">{u.role}</span>
                      </td>
                      <td>
                        <div>{u.teamName || '—'}</div>
                        {u.specialties && (
                          <div style={{ fontSize: 12, color: 'var(--muted)' }}>{u.specialties}</div>
                        )}
                      </td>
                      <td>{u.serviceNowId ?? '—'}</td>
                      <td>
                        <span className={`badge ${u.isActive ? 'badge-green' : 'badge-gray'}`}>
                          {u.isActive ? 'Active' : 'Inactive'}
                        </span>
                      </td>
                      <td>
                        <div className="action-row">
                          <button
                            type="button"
                            className="btn btn-sm"
                            onClick={() => openEditModal(u)}
                            title={`Edit ${u.fullName}`}
                          >
                            <Pencil size={13} aria-hidden="true" />
                            <span>Edit</span>
                          </button>
                          <button
                            type="button"
                            className="btn btn-sm"
                            disabled={isSelf || !u.isActive || isImpersonating}
                            title={
                              isSelf
                                ? 'Cannot impersonate your own active account'
                                : !u.isActive
                                  ? 'Cannot impersonate an inactive user'
                                  : isImpersonating
                                    ? 'Stop current impersonation first'
                                    : `Impersonate ${u.fullName} to test access`
                            }
                            onClick={() => {
                              setImpersonateError('');
                              setImpersonateReason('');
                              setImpersonateTarget(u);
                            }}
                          >
                            <UserCog size={13} aria-hidden="true" />
                            <span>Impersonate</span>
                          </button>
                          <button
                            type="button"
                            className="btn btn-sm btn-danger"
                            disabled={isSelf}
                            title={
                              isSelf
                                ? 'You cannot remove your own account'
                                : `Remove ${u.fullName}`
                            }
                            onClick={() => {
                              setRemoveError('');
                              setRemovingUser(u);
                            }}
                          >
                            <Trash2 size={13} aria-hidden="true" />
                            <span>Remove</span>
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
      </div>

      <div className="card">
        <div className="card-header">
          <h3 style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <History size={16} aria-hidden="true" />
            <span>Impersonation Audit Log ({impersonationLogs.length})</span>
          </h3>
          <button
            type="button"
            className="btn btn-sm"
            disabled={logsLoading}
            onClick={() => void loadImpersonationLogs()}
          >
            <RefreshCw size={13} aria-hidden="true" />
            <span>{logsLoading ? 'Refreshing...' : 'Refresh'}</span>
          </button>
        </div>
        <div className="card-body">
          {impersonationLogs.length === 0 ? (
            <p style={{ margin: 0, color: 'var(--muted)', fontSize: 13.5 }}>
              No impersonation sessions have been recorded yet. Start and stop events are logged automatically whenever an Admin impersonates a user.
            </p>
          ) : (
            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Time</th>
                    <th>Event</th>
                    <th>Admin Account</th>
                    <th>Impersonated User</th>
                    <th>Role</th>
                    <th>Reason / Close Details</th>
                  </tr>
                </thead>
                <tbody>
                  {impersonationLogs.map((log) => {
                    const isStart = log.action === 'ImpersonationStarted';
                    return (
                      <tr key={log.id}>
                        <td>{formatLogTimestamp(log.occurredAt)}</td>
                        <td>
                          <span className={`badge ${isStart ? 'badge-amber' : 'badge-green'}`}>
                            {isStart ? 'Started' : 'Closed'}
                          </span>
                        </td>
                        <td>
                          <div style={{ fontWeight: 600 }}>{log.adminFullName || 'Admin'}</div>
                          <div style={{ fontSize: 12, color: 'var(--muted)' }}>{log.adminEmail}</div>
                        </td>
                        <td>
                          <div style={{ fontWeight: 600 }}>{log.targetFullName || 'User'}</div>
                          <div style={{ fontSize: 12, color: 'var(--muted)' }}>{log.targetEmail}</div>
                        </td>
                        <td>
                          <span className="badge badge-blue">{log.targetRole}</span>
                        </td>
                        <td>
                          <div>
                            {isStart
                              ? log.reason || 'Access troubleshooting'
                              : `Closed (${log.stopReason || 'ManualStop'})`}
                          </div>
                          {log.impersonationSessionId && (
                            <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>
                              Session: <code>{log.impersonationSessionId.slice(0, 8)}</code>
                            </div>
                          )}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          )}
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

      {showAddModal && (
        <div className="overlay-center" onClick={() => setShowAddModal(false)}>
          <div
            className="modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="add-user-title"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="modal-header">
              <h3 id="add-user-title">Add User Account</h3>
              <button
                type="button"
                className="btn-icon"
                aria-label="Close modal"
                onClick={() => setShowAddModal(false)}
              >
                <X size={18} />
              </button>
            </div>
            <form onSubmit={(e) => void handleCreateUser(e)}>
              <div className="modal-body">
                {addError && (
                  <div className="alert-error" role="alert">
                    {addError}
                  </div>
                )}
                <div className="form-grid">
                  <div className="form-group">
                    <label htmlFor="add-user-name">Full Name *</label>
                    <input
                      id="add-user-name"
                      className="input"
                      required
                      value={addForm.fullName}
                      onChange={(e) => setAddForm((f) => ({ ...f, fullName: e.target.value }))}
                      placeholder="e.g. Jamie Taylor"
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="add-user-email">Work Email *</label>
                    <input
                      id="add-user-email"
                      className="input"
                      type="email"
                      required
                      value={addForm.email}
                      onChange={(e) => setAddForm((f) => ({ ...f, email: e.target.value }))}
                      placeholder="name@softcat.com"
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="add-user-role">Assigned Role *</label>
                    <select
                      id="add-user-role"
                      className="select"
                      value={addForm.role}
                      onChange={(e) => setAddForm((f) => ({ ...f, role: e.target.value as RoleName }))}
                    >
                      {ALL_ROLES.map((r) => (
                        <option key={r} value={r}>
                          {r}
                        </option>
                      ))}
                    </select>
                  </div>
                  <div className="form-group">
                    <label htmlFor="add-user-team">Team Name</label>
                    <input
                      id="add-user-team"
                      className="input"
                      value={addForm.teamName}
                      onChange={(e) => setAddForm((f) => ({ ...f, teamName: e.target.value }))}
                      placeholder="e.g. SAM Consultancy"
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="add-user-specialties">Specialties</label>
                    <input
                      id="add-user-specialties"
                      className="input"
                      value={addForm.specialties}
                      onChange={(e) => setAddForm((f) => ({ ...f, specialties: e.target.value }))}
                      placeholder="e.g. Snow SLM, Flexera"
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="add-user-sn">ServiceNow ID</label>
                    <input
                      id="add-user-sn"
                      className="input"
                      value={addForm.serviceNowId}
                      onChange={(e) => setAddForm((f) => ({ ...f, serviceNowId: e.target.value }))}
                      placeholder="e.g. sn-usr-204"
                    />
                  </div>
                  <div className="form-group full">
                    <label htmlFor="add-user-pw">Temporary Password (optional, min 12 chars)</label>
                    <input
                      id="add-user-pw"
                      className="input"
                      type="text"
                      value={addForm.temporaryPassword}
                      onChange={(e) =>
                        setAddForm((f) => ({ ...f, temporaryPassword: e.target.value }))
                      }
                      placeholder="Leave blank to auto-generate a secure one-time password"
                    />
                  </div>
                  <div className="form-group">
                    <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <input
                        type="checkbox"
                        checked={addForm.isActive}
                        onChange={(e) => setAddForm((f) => ({ ...f, isActive: e.target.checked }))}
                      />
                      Active Account
                    </label>
                  </div>
                  <div className="form-group">
                    <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <input
                        type="checkbox"
                        checked={addForm.mustChangePassword}
                        onChange={(e) =>
                          setAddForm((f) => ({ ...f, mustChangePassword: e.target.checked }))
                        }
                      />
                      Require Password Change on First Login
                    </label>
                  </div>
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setShowAddModal(false)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary" disabled={addSubmitting}>
                  {addSubmitting ? 'Creating...' : 'Create User'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {editingUser && (
        <div className="overlay-center" onClick={() => setEditingUser(null)}>
          <div
            className="modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="edit-user-title"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="modal-header">
              <h3 id="edit-user-title">Edit User Account</h3>
              <button
                type="button"
                className="btn-icon"
                aria-label="Close modal"
                onClick={() => setEditingUser(null)}
              >
                <X size={18} />
              </button>
            </div>
            <form onSubmit={(e) => void handleUpdateUser(e)}>
              <div className="modal-body">
                {editError && (
                  <div className="alert-error" role="alert">
                    {editError}
                  </div>
                )}
                <div className="form-grid">
                  <div className="form-group">
                    <label htmlFor="edit-user-name">Full Name *</label>
                    <input
                      id="edit-user-name"
                      className="input"
                      required
                      value={editForm.fullName}
                      onChange={(e) => setEditForm((f) => ({ ...f, fullName: e.target.value }))}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="edit-user-email">Work Email *</label>
                    <input
                      id="edit-user-email"
                      className="input"
                      type="email"
                      required
                      value={editForm.email}
                      onChange={(e) => setEditForm((f) => ({ ...f, email: e.target.value }))}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="edit-user-role">Assigned Role *</label>
                    <select
                      id="edit-user-role"
                      className="select"
                      value={editForm.role}
                      onChange={(e) => setEditForm((f) => ({ ...f, role: e.target.value as RoleName }))}
                    >
                      {ALL_ROLES.map((r) => (
                        <option key={r} value={r}>
                          {r}
                        </option>
                      ))}
                    </select>
                  </div>
                  <div className="form-group">
                    <label htmlFor="edit-user-team">Team Name</label>
                    <input
                      id="edit-user-team"
                      className="input"
                      value={editForm.teamName}
                      onChange={(e) => setEditForm((f) => ({ ...f, teamName: e.target.value }))}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="edit-user-specialties">Specialties</label>
                    <input
                      id="edit-user-specialties"
                      className="input"
                      value={editForm.specialties}
                      onChange={(e) => setEditForm((f) => ({ ...f, specialties: e.target.value }))}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="edit-user-sn">ServiceNow ID</label>
                    <input
                      id="edit-user-sn"
                      className="input"
                      value={editForm.serviceNowId}
                      onChange={(e) => setEditForm((f) => ({ ...f, serviceNowId: e.target.value }))}
                    />
                  </div>
                  <div className="form-group full">
                    <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <input
                        type="checkbox"
                        checked={editForm.isActive}
                        disabled={isCurrentUserRow(editingUser)}
                        onChange={(e) => setEditForm((f) => ({ ...f, isActive: e.target.checked }))}
                      />
                      Active Account
                      {isCurrentUserRow(editingUser) && (
                        <span style={{ color: 'var(--muted)', fontSize: 12 }}>
                          (You cannot deactivate your own account)
                        </span>
                      )}
                    </label>
                  </div>
                </div>
              </div>
              <div className="modal-footer" style={{ justifyContent: 'space-between', flexWrap: 'wrap' }}>
                <div>
                  {isAuthenticatedMode && editingUser.isActive && (
                    <button
                      type="button"
                      className="btn"
                      disabled={editSubmitting}
                      onClick={() => void handleResetUserPassword()}
                    >
                      <KeyRound size={14} aria-hidden="true" />
                      <span>Issue Temp Password</span>
                    </button>
                  )}
                </div>
                <div style={{ display: 'flex', gap: 10 }}>
                  <button type="button" className="btn" onClick={() => setEditingUser(null)}>
                    Cancel
                  </button>
                  <button type="submit" className="btn btn-primary" disabled={editSubmitting}>
                    {editSubmitting ? 'Saving...' : 'Save Changes'}
                  </button>
                </div>
              </div>
            </form>
          </div>
        </div>
      )}

      {removingUser && (
        <div className="overlay-center" onClick={() => setRemovingUser(null)}>
          <div
            className="modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="remove-user-title"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="modal-header">
              <h3 id="remove-user-title">Remove User Account</h3>
              <button
                type="button"
                className="btn-icon"
                aria-label="Close modal"
                onClick={() => setRemovingUser(null)}
              >
                <X size={18} />
              </button>
            </div>
            <div className="modal-body">
              {removeError && (
                <div className="alert-error" role="alert">
                  {removeError}
                </div>
              )}
              <p style={{ marginTop: 0 }}>
                Are you sure you want to remove <strong>{removingUser.fullName}</strong> (
                <code>{removingUser.email}</code>)?
              </p>
              <p style={{ marginBottom: 0, color: 'var(--muted)', fontSize: 13 }}>
                Their account will be deactivated and archived immediately so they can no longer sign in, while preserving historical audit logs and project assignments.
              </p>
            </div>
            <div className="modal-footer">
              <button type="button" className="btn" onClick={() => setRemovingUser(null)}>
                Cancel
              </button>
              <button
                type="button"
                className="btn btn-danger"
                disabled={removeSubmitting}
                onClick={() => void handleRemoveUser()}
              >
                {removeSubmitting ? 'Removing...' : 'Remove User'}
              </button>
            </div>
          </div>
        </div>
      )}

      {impersonateTarget && (
        <div className="overlay-center" onClick={() => setImpersonateTarget(null)}>
          <div
            className="modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="impersonate-user-title"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="modal-header">
              <h3 id="impersonate-user-title">Impersonate User Account</h3>
              <button
                type="button"
                className="btn-icon"
                aria-label="Close modal"
                onClick={() => setImpersonateTarget(null)}
              >
                <X size={18} />
              </button>
            </div>
            <form onSubmit={(e) => void handleStartImpersonation(e)}>
              <div className="modal-body">
                {impersonateError && (
                  <div className="alert-error" role="alert">
                    {impersonateError}
                  </div>
                )}
                <div className="alert-info">
                  You are about to view and operate SAMSync as{' '}
                  <strong>{impersonateTarget.fullName}</strong> (
                  <span className="badge badge-blue">{impersonateTarget.role}</span>). A start
                  audit log will be recorded immediately, and a close audit log will be recorded when
                  you stop impersonating.
                </div>
                <div className="form-group">
                  <label htmlFor="impersonate-reason">Reason for Impersonation (optional)</label>
                  <input
                    id="impersonate-reason"
                    className="input"
                    value={impersonateReason}
                    onChange={(e) => setImpersonateReason(e.target.value)}
                    placeholder="e.g. Testing user access issue"
                  />
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setImpersonateTarget(null)}>
                  Cancel
                </button>
                <button
                  type="submit"
                  className="btn btn-primary"
                  disabled={impersonateSubmitting}
                >
                  <UserCog size={14} aria-hidden="true" />
                  <span>{impersonateSubmitting ? 'Starting...' : 'Start Impersonation'}</span>
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
