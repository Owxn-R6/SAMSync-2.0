import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { openReconnectingEventSource } from './sseReconnect';
import { useNavigate } from 'react-router-dom';
import {
  Bell,
  Check,
  CheckCheck,
  Megaphone,
  Search,
  Send,
  Settings2,
  Users,
  X,
} from 'lucide-react';
import { CSRF_HEADER, fetchWithFallback, isLocalDevHost } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useOnChange } from './useOnChange';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import {
  AdminSendNotificationPayload,
  AdminSendNotificationResponse,
  AppUser,
  NotificationAudience,
  NotificationItem,
  NotificationPreferences,
  NotificationSummary,
  RoleName,
} from '../types';
import { Combobox } from './Combobox';

const DEMO_NOTIFS_KEY = 'samsync_demo_notifications_v1';
const DEMO_PREFS_KEY = 'samsync_demo_notif_prefs_v1';

const ALL_ROLES: RoleName[] = ['Admin', 'Lead', 'Consultant', 'Support', 'CJT', 'ReadOnly'];

const ROUTE_PRESETS: { label: string; value: string }[] = [
  { label: 'No page link', value: '' },
  { label: 'Home (/)' , value: '/' },
  { label: 'Customers (/accounts)', value: '/accounts' },
  { label: 'Consultancy (/consultancy)', value: '/consultancy' },
  { label: 'Consultancy Tasks (/tasks)', value: '/tasks' },
  { label: 'Documents (/documents)', value: '/documents' },
  { label: 'Cases (/cases)', value: '/cases' },
  { label: 'ServiceNow Mappings (/mappings)', value: '/mappings' },
  { label: 'Reporting (/reporting)', value: '/reporting' },
  { label: 'Custom relative path...', value: '__custom__' },
];

const ROLE_DEV_USER: Record<RoleName, string> = {
  Admin: 'Alex Morgan (Dev Admin)',
  Lead: 'Samira Patel (Dev Lead)',
  Consultant: 'Jordan Reed (Dev Consultant)',
  Support: 'Casey Brooks (Dev Support)',
  CJT: 'Taylor Green (Dev CJT)',
  ReadOnly: 'Riley Quinn (Read-Only)',
};

const INITIAL_DEMO_NOTIFICATIONS: NotificationItem[] = [
  {
    id: 'demo-ntf-1',
    sourceApp: 'samsync',
    eventType: 'samsync.admin.announcement',
    title: 'Welcome to Sync notifications',
    message: 'In-app notifications are live. Admins can push updates to specific users, roles, or the entire platform.',
    deepLinkUrl: '/',
    isRead: false,
    createdAt: new Date(Date.now() - 12 * 60_000).toISOString(),
  },
  {
    id: 'demo-ntf-2',
    sourceApp: 'samsync',
    eventType: 'samsync.renewal.expired',
    title: 'Renewal Check Completed',
    message: 'Scheduled automation scanned active renewals and flagged expired contracts for review.',
    deepLinkUrl: '/accounts',
    isRead: true,
    createdAt: new Date(Date.now() - 3 * 3600_000).toISOString(),
  },
];

function loadDemoNotifications(): NotificationItem[] {
  try {
    const raw = window.localStorage.getItem(DEMO_NOTIFS_KEY);
    if (raw) {
      const parsed = JSON.parse(raw) as NotificationItem[];
      if (Array.isArray(parsed)) return parsed;
    }
  } catch {
    // Ignore storage errors
  }
  return INITIAL_DEMO_NOTIFICATIONS;
}

function loadDemoPreferences(): NotificationPreferences {
  try {
    const raw = window.localStorage.getItem(DEMO_PREFS_KEY);
    if (raw) {
      return JSON.parse(raw) as NotificationPreferences;
    }
  } catch {
    // Ignore storage errors
  }
  return { inApp: true, email: false, teams: false, morningSummaryEnabled: true };
}

function buildRequestHeaders(role: RoleName, contentType?: string): Record<string, string> {
  const headers: Record<string, string> = { ...CSRF_HEADER };
  if (contentType) headers['Content-Type'] = contentType;
  if (isLocalDevHost()) {
    headers['X-Dev-Role'] = role;
    headers['X-Dev-User'] = ROLE_DEV_USER[role];
  }
  return headers;
}

function formatRelativeTime(iso: string): string {
  const ts = Date.parse(iso);
  if (Number.isNaN(ts)) return '';
  const diffSec = Math.max(0, Math.floor((Date.now() - ts) / 1000));
  if (diffSec < 60) return 'Just now';
  if (diffSec < 3600) return `${Math.floor(diffSec / 60)}m ago`;
  if (diffSec < 86_400) return `${Math.floor(diffSec / 3600)}h ago`;
  return `${Math.floor(diffSec / 86_400)}d ago`;
}

function getEventBadgeLabel(eventType: string): string {
  const lower = eventType.toLowerCase();
  if (lower.includes('announcement')) return 'Announcement';
  if (lower.includes('direct')) return 'Direct';
  if (lower.includes('password') || lower.includes('access')) return 'Admin Alert';
  if (lower.includes('renewal') || lower.includes('consultancy')) return 'Automation';
  return 'System';
}

interface NotificationCenterProps {
  apiConnected: boolean;
}

export const NotificationCenter: React.FC<NotificationCenterProps> = ({ apiConnected }) => {
  const { role, can, isAuthenticatedMode } = useRole();
  const { users: contextUsers } = useSamSyncData();
  const { showToast } = useToast();
  const navigate = useNavigate();

  const canPush = can('users:manage');
  const useLiveApi = isAuthenticatedMode || apiConnected;

  const [open, setOpen] = useState(false);
  const [filterTab, setFilterTab] = useState<'all' | 'unread'>('all');
  const [typeFilter, setTypeFilter] = useState('');
  const [showPrefs, setShowPrefs] = useState(false);

  const [items, setItems] = useState<NotificationItem[]>(() =>
    useLiveApi ? [] : loadDemoNotifications()
  );
  const [unreadCount, setUnreadCount] = useState<number>(() =>
    useLiveApi ? 0 : loadDemoNotifications().filter((n) => !n.isRead).length
  );
  const [loading, setLoading] = useState(useLiveApi);

  const [prefs, setPrefs] = useState<NotificationPreferences>(loadDemoPreferences);
  const [savingPrefs, setSavingPrefs] = useState(false);

  // Admin Push Modal State
  const [pushModalOpen, setPushModalOpen] = useState(false);
  const [directoryUsers, setDirectoryUsers] = useState<AppUser[]>(contextUsers);
  const [loadingUsers, setLoadingUsers] = useState(false);
  const [audience, setAudience] = useState<NotificationAudience>('all');
  const [selectedUserIds, setSelectedUserIds] = useState<string[]>([]);
  const [selectedRoles, setSelectedRoles] = useState<RoleName[]>(['Consultant']);
  const [userSearch, setUserSearch] = useState('');
  const [pushTitle, setPushTitle] = useState('');
  const [pushMessage, setPushMessage] = useState('');
  const [linkPreset, setLinkPreset] = useState('');
  const [customLink, setCustomLink] = useState('/');
  const [channelInApp, setChannelInApp] = useState(true);
  const [channelWebhook, setChannelWebhook] = useState(false);
  const [channelEmail, setChannelEmail] = useState(false);
  const [sendingPush, setSendingPush] = useState(false);
  const [pushError, setPushError] = useState('');

  const wrapperRef = useRef<HTMLDivElement>(null);
  const prevUnreadRef = useRef<number | null>(null);

  const fetchNotifications = useCallback(
    () =>
      Promise.all([
        fetch('/api/notifications', {
          credentials: 'include',
          headers: buildRequestHeaders(role),
        }),
        fetch('/api/notifications/summary', {
          credentials: 'include',
          headers: buildRequestHeaders(role),
        }),
      ])
        .then(async ([listRes, summaryRes]) => {
          // Signed out: the sign-in screen replaces the page, which also stops the stream asking again
          if (listRes.status === 401) window.dispatchEvent(new CustomEvent('samsync:unauthorized'));
          if (!listRes.ok) return;
          const data = (await listRes.json()) as NotificationItem[];
          setItems(data);
          if (summaryRes.ok) {
            const summary = (await summaryRes.json()) as NotificationSummary;
            setUnreadCount(summary.unreadCount);
            prevUnreadRef.current = summary.unreadCount;
          } else {
            const count = data.filter((n) => !n.isRead).length;
            setUnreadCount(count);
            prevUnreadRef.current = count;
          }
        })
        .catch(() => {
          // Ignore transient network errors
        })
        .finally(() => setLoading(false)),
    [role]
  );

  const loadNotifications = useCallback(async () => {
    if (!useLiveApi) {
      const local = loadDemoNotifications();
      setItems(local);
      setUnreadCount(local.filter((n) => !n.isRead).length);
      return;
    }
    await fetchNotifications();
  }, [fetchNotifications, useLiveApi]);

  const fetchPreferences = useCallback(
    () =>
      fetch('/api/notifications/preferences', {
        credentials: 'include',
        headers: buildRequestHeaders(role),
      })
        .then(async (res) => {
          if (res.ok) setPrefs((await res.json()) as NotificationPreferences);
        })
        .catch(() => {
          // Ignore transient errors
        }),
    [role]
  );

  // The spinner and the offline demo copies follow the data source straight away
  useOnChange(fetchNotifications, () => setLoading(useLiveApi));
  useOnChange(useLiveApi, () => {
    setLoading(useLiveApi);
    if (useLiveApi) return;
    void loadNotifications();
    setPrefs(loadDemoPreferences());
  });

  useEffect(() => {
    if (!useLiveApi) return;
    void fetchNotifications();
    void fetchPreferences();
  }, [fetchNotifications, fetchPreferences, useLiveApi]);

  // Persist local demo notifications when offline
  useEffect(() => {
    if (useLiveApi) return;
    try {
      window.localStorage.setItem(DEMO_NOTIFS_KEY, JSON.stringify(items));
    } catch {
      // Ignore quota errors
    }
  }, [items, useLiveApi]);

  // Subscribe to SSE live notifications when connected to the API
  useEffect(() => {
    if (!useLiveApi || typeof EventSource === 'undefined') return;

    const handleSyncOrCreated = (isCreated: boolean) => (event: MessageEvent) => {
      try {
        const payload = JSON.parse(event.data) as { unreadCount?: number };
        if (typeof payload.unreadCount === 'number') {
          const prev = prevUnreadRef.current;
          setUnreadCount(payload.unreadCount);
          if (isCreated && prev !== null && payload.unreadCount > prev) {
            showToast('New notification received', 'info');
          }
          prevUnreadRef.current = payload.unreadCount;
        }
      } catch {
        // Ignore malformed SSE payload
      }
      void loadNotifications();
    };

    const onSync = handleSyncOrCreated(false);
    const onCreated = handleSyncOrCreated(true);
    // Reopens the stream with back-off if the server answers with an error (issue #29)
    const stream = openReconnectingEventSource('/api/notifications/stream', {
      attach: (es) => {
        es.addEventListener('notification-sync', onSync as EventListener);
        es.addEventListener('notification-created', onCreated as EventListener);
      },
      onRefused: () => void loadNotifications(),
    });

    return () => stream.close();
  }, [loadNotifications, showToast, useLiveApi]);

  // Close popover on outside click or Escape
  useEffect(() => {
    if (!open) return;
    const onMouseDown = (e: MouseEvent) => {
      if (wrapperRef.current && !wrapperRef.current.contains(e.target as Node)) {
        setOpen(false);
      }
    };
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setOpen(false);
        // Back to the bell, its first button
        wrapperRef.current?.querySelector('button')?.focus();
      }
    };
    document.addEventListener('mousedown', onMouseDown);
    window.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('mousedown', onMouseDown);
      window.removeEventListener('keydown', onKeyDown);
    };
  }, [open]);

  // Load real directory users when opening Admin Push Modal
  useEffect(() => {
    if (!pushModalOpen || !canPush) return;
    let cancelled = false;
    fetchWithFallback<AppUser[]>('/users', role, contextUsers)
      .then((res) => {
        if (!cancelled) {
          setDirectoryUsers(res.data);
        }
      })
      .finally(() => {
        if (!cancelled) setLoadingUsers(false);
      });

    return () => {
      cancelled = true;
    };
  }, [pushModalOpen, canPush, role, contextUsers]);

  const activeUsers = useMemo(
    () => directoryUsers.filter((u) => u.isActive),
    [directoryUsers]
  );

  const filteredDirectoryUsers = useMemo(() => {
    const q = userSearch.trim().toLowerCase();
    if (!q) return activeUsers;
    return activeUsers.filter(
      (u) =>
        u.fullName.toLowerCase().includes(q) ||
        u.email.toLowerCase().includes(q) ||
        u.role.toLowerCase().includes(q)
    );
  }, [activeUsers, userSearch]);

  const roleCounts = useMemo(() => {
    const map: Record<string, number> = {};
    ALL_ROLES.forEach((r) => {
      map[r] = 0;
    });
    activeUsers.forEach((u) => {
      map[u.role] = (map[u.role] || 0) + 1;
    });
    return map;
  }, [activeUsers]);

  const typeLabel = (eventType: string) =>
    prefs.types?.find((t) => t.key === eventType)?.label ?? getEventBadgeLabel(eventType);
  const presentTypes = [...new Set(items.map((n) => n.eventType))];
  // A type that has left the list stops filtering, so the bell never looks empty for no reason
  const activeType = presentTypes.includes(typeFilter) ? typeFilter : '';
  const displayedItems = items.filter(
    (n) => (filterTab === 'all' || !n.isRead) && (!activeType || n.eventType === activeType)
  );

  const handleMarkRead = async (id: string) => {
    const target = items.find((i) => i.id === id);
    if (!target || target.isRead) return;

    const nowIso = new Date().toISOString();
    setItems((prev) =>
      prev.map((n) => (n.id === id ? { ...n, isRead: true, readAt: nowIso } : n))
    );
    setUnreadCount((c) => {
      const next = Math.max(0, c - 1);
      prevUnreadRef.current = next;
      return next;
    });

    if (useLiveApi) {
      try {
        await fetch(`/api/notifications/${encodeURIComponent(id)}/read`, {
          method: 'POST',
          credentials: 'include',
          headers: buildRequestHeaders(role),
        });
      } catch {
        // Ignore transient errors
      }
    }
  };

  const handleMarkAllRead = async () => {
    if (unreadCount === 0) return;

    const nowIso = new Date().toISOString();
    setItems((prev) => prev.map((n) => (n.isRead ? n : { ...n, isRead: true, readAt: nowIso })));
    setUnreadCount(0);
    prevUnreadRef.current = 0;

    if (useLiveApi) {
      try {
        await fetch('/api/notifications/read-all', {
          method: 'POST',
          credentials: 'include',
          headers: buildRequestHeaders(role),
        });
      } catch {
        // Ignore transient errors
      }
    }
    showToast('All notifications marked as read');
  };

  const handleNotificationClick = async (item: NotificationItem) => {
    if (!item.isRead) {
      await handleMarkRead(item.id);
    }
    if (item.deepLinkUrl && item.deepLinkUrl.startsWith('/') && !item.deepLinkUrl.startsWith('//')) {
      setOpen(false);
      navigate(item.deepLinkUrl);
    }
  };

  const handleSavePreferences = async (next: NotificationPreferences) => {
    setPrefs(next);
    if (!useLiveApi) {
      try {
        window.localStorage.setItem(DEMO_PREFS_KEY, JSON.stringify(next));
      } catch {
        // Ignore storage errors
      }
      showToast('Notification preferences updated');
      return;
    }

    setSavingPrefs(true);
    try {
      const res = await fetch('/api/notifications/preferences', {
        method: 'PUT',
        credentials: 'include',
        headers: buildRequestHeaders(role, 'application/json'),
        body: JSON.stringify(next),
      });
      if (res.ok) {
        setPrefs((await res.json()) as NotificationPreferences);
        showToast('Notification preferences saved');
      } else {
        showToast('Failed to save preferences', 'error');
      }
    } catch {
      showToast('Unable to save preferences right now', 'error');
    } finally {
      setSavingPrefs(false);
    }
  };

  const openPushModal = () => {
    setOpen(false);
    setPushError('');
    setLoadingUsers(true);
    setPushModalOpen(true);
  };

  const toggleUserSelection = (id: string) => {
    setSelectedUserIds((prev) =>
      prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id]
    );
  };

  const toggleRoleSelection = (targetRole: RoleName) => {
    setSelectedRoles((prev) =>
      prev.includes(targetRole) ? prev.filter((r) => r !== targetRole) : [...prev, targetRole]
    );
  };

  const handleSendPush = async (e: React.FormEvent) => {
    e.preventDefault();
    setPushError('');

    const title = pushTitle.trim();
    const message = pushMessage.trim();
    if (!title) {
      setPushError('Enter a notification title.');
      return;
    }
    if (!message) {
      setPushError('Enter a notification message.');
      return;
    }
    if (audience === 'users' && selectedUserIds.length === 0) {
      setPushError('Select at least one recipient user.');
      return;
    }
    if (audience === 'roles' && selectedRoles.length === 0) {
      setPushError('Select at least one target role.');
      return;
    }

    const resolvedDeepLink =
      linkPreset === '__custom__' ? customLink.trim() : linkPreset.trim();
    if (
      resolvedDeepLink &&
      (!resolvedDeepLink.startsWith('/') || resolvedDeepLink.startsWith('//'))
    ) {
      setPushError('Page link must be a relative in-app route starting with "/".');
      return;
    }

    const channels: string[] = [];
    if (channelInApp) channels.push('in_app');
    if (channelWebhook) channels.push('webhook');
    if (channelEmail) channels.push('email');
    if (channels.length === 0) {
      setPushError('Select at least one delivery channel.');
      return;
    }

    const payload: AdminSendNotificationPayload = {
      audience,
      recipientUserIds: audience === 'users' ? selectedUserIds : undefined,
      recipientRoles: audience === 'roles' ? selectedRoles : undefined,
      title,
      message,
      deepLinkUrl: resolvedDeepLink || null,
      channels,
    };

    if (!useLiveApi) {
      const demoCount =
        audience === 'all'
          ? activeUsers.length
          : audience === 'users'
            ? selectedUserIds.length
            : activeUsers.filter((u) => selectedRoles.includes(u.role)).length;

      const demoItem: NotificationItem = {
        id: `demo-${Date.now()}`,
        sourceApp: 'samsync',
        eventType: audience === 'all' ? 'samsync.admin.announcement' : 'samsync.admin.direct',
        title,
        message,
        deepLinkUrl: resolvedDeepLink || null,
        isRead: false,
        createdAt: new Date().toISOString(),
      };
      setItems((prev) => [demoItem, ...prev]);
      setUnreadCount((c) => c + 1);
      setPushTitle('');
      setPushMessage('');
      setPushModalOpen(false);
      showToast(`Demo notification pushed to ${Math.max(1, demoCount)} recipient(s)`);
      return;
    }

    setSendingPush(true);
    try {
      const res = await fetch('/api/notifications/admin/send', {
        method: 'POST',
        credentials: 'include',
        headers: buildRequestHeaders(role, 'application/json'),
        body: JSON.stringify(payload),
      });

      if (!res.ok) {
        const err = (await res.json().catch(() => ({ error: `HTTP ${res.status}` }))) as {
          error?: string;
        };
        setPushError(err.error || `Failed to send notification (HTTP ${res.status})`);
        return;
      }

      const data = (await res.json()) as AdminSendNotificationResponse;
      setPushTitle('');
      setPushMessage('');
      setPushModalOpen(false);
      showToast(
        `Notification pushed to ${data.deliveredCount} ${
          data.deliveredCount === 1 ? 'recipient' : 'recipients'
        }`
      );
      void loadNotifications();
    } catch {
      setPushError('Network error while sending notification.');
    } finally {
      setSendingPush(false);
    }
  };

  return (
    <div className="notif-root" ref={wrapperRef}>
      <button
        type="button"
        className="btn btn-ghost notif-bell-btn"
        onClick={() => {
          const next = !open;
          setOpen(next);
          if (next) void loadNotifications();
        }}
        // Starts with the visible count, so the name matches what is on screen (WCAG 2.5.3)
        aria-label={unreadCount > 0 ? `${unreadCount > 99 ? '99+' : unreadCount} unread notifications` : 'Notifications'}
        aria-expanded={open}
        title="Notifications"
      >
        <Bell size={16} strokeWidth={1.5} aria-hidden="true" />
        {unreadCount > 0 && (
          <span className="notif-badge" aria-hidden="true">
            {unreadCount > 99 ? '99+' : unreadCount}
          </span>
        )}
      </button>

      {open && (
        <div className="notif-popover" role="dialog" aria-label="Notifications inbox">
          <div className="notif-popover-header">
            <div className="notif-popover-title-row">
              <strong>Notifications</strong>
              {unreadCount > 0 && <span className="badge badge-blue">{unreadCount} unread</span>}
            </div>
            <div className="notif-popover-actions">
              {unreadCount > 0 && (
                <button
                  type="button"
                  className="btn btn-ghost btn-sm"
                  onClick={() => void handleMarkAllRead()}
                  title="Mark all as read"
                >
                  <CheckCheck size={14} strokeWidth={1.5} aria-hidden="true" />
                  <span>Mark all</span>
                </button>
              )}
              <button
                type="button"
                className="btn btn-ghost btn-sm"
                onClick={() => setShowPrefs((p) => !p)}
                aria-expanded={showPrefs}
                title="Notification preferences"
              >
                <Settings2 size={14} strokeWidth={1.5} aria-hidden="true" />
              </button>
              {canPush && (
                <button
                  type="button"
                  className="btn btn-primary btn-sm"
                  onClick={openPushModal}
                  title="Push notification to users or platform"
                >
                  <Megaphone size={14} strokeWidth={1.5} aria-hidden="true" />
                  <span>Push</span>
                </button>
              )}
            </div>
          </div>

          {showPrefs && (
            <div className="notif-prefs-panel">
              <div className="notif-prefs-title">Delivery Preferences</div>
              <label className="notif-pref-row">
                <input
                  type="checkbox"
                  checked={prefs.inApp}
                  disabled={savingPrefs}
                  onChange={(e) =>
                    void handleSavePreferences({ ...prefs, inApp: e.target.checked })
                  }
                />
                <span>In-app Notification Bell</span>
              </label>
              <label className="notif-pref-row">
                <input
                  type="checkbox"
                  checked={prefs.teams}
                  disabled={savingPrefs}
                  onChange={(e) =>
                    void handleSavePreferences({ ...prefs, teams: e.target.checked })
                  }
                />
                <span>Webhook / Teams alerts</span>
              </label>
              <label className="notif-pref-row">
                <input
                  type="checkbox"
                  checked={prefs.email}
                  disabled={savingPrefs}
                  onChange={(e) =>
                    void handleSavePreferences({ ...prefs, email: e.target.checked })
                  }
                />
                <span>Email alerts (when SMTP enabled)</span>
              </label>
              <label className="notif-pref-row">
                <input
                  type="checkbox"
                  checked={prefs.morningSummaryEnabled}
                  disabled={savingPrefs}
                  onChange={(e) =>
                    void handleSavePreferences({
                      ...prefs,
                      morningSummaryEnabled: e.target.checked,
                    })
                  }
                />
                <span>Daily and weekly digest</span>
              </label>
              {prefs.types && (
                <fieldset className="notif-pref-types">
                  <legend className="notif-prefs-title">Notification types</legend>
                  {prefs.types.map((t) => (
                    <label className="notif-pref-row" key={t.key}>
                      <input
                        type="checkbox"
                        checked={t.locked || !prefs.mutedTypes?.includes(t.key)}
                        disabled={t.locked || savingPrefs}
                        onChange={(e) =>
                          void handleSavePreferences({
                            ...prefs,
                            mutedTypes: e.target.checked
                              ? (prefs.mutedTypes ?? []).filter((k) => k !== t.key)
                              : [...(prefs.mutedTypes ?? []), t.key],
                          })
                        }
                      />
                      <span>{t.locked ? `${t.label} (urgent, always on)` : t.label}</span>
                    </label>
                  ))}
                </fieldset>
              )}
            </div>
          )}

          <div className="notif-tabs">
            <button
              type="button"
              className={`notif-tab ${filterTab === 'all' ? 'active' : ''}`}
              onClick={() => setFilterTab('all')}
            >
              All ({items.length})
            </button>
            <button
              type="button"
              className={`notif-tab ${filterTab === 'unread' ? 'active' : ''}`}
              onClick={() => setFilterTab('unread')}
            >
              Unread ({unreadCount})
            </button>
            {presentTypes.length > 1 && (
              <select
                className="notif-type-filter"
                aria-label="Filter by type"
                value={activeType}
                onChange={(e) => setTypeFilter(e.target.value)}
              >
                <option value="">All types</option>
                {presentTypes.map((t) => (
                  <option key={t} value={t}>
                    {typeLabel(t)}
                  </option>
                ))}
              </select>
            )}
          </div>

          <div className="notif-list">
            {loading && items.length === 0 ? (
              <div className="notif-empty">Loading notifications...</div>
            ) : displayedItems.length === 0 ? (
              <div className="notif-empty">
                {filterTab === 'unread' ? 'You are all caught up.' : 'No notifications yet.'}
              </div>
            ) : (
              displayedItems.map((item) => (
                <div
                  key={item.id}
                  className={`notif-item ${item.isRead ? 'read' : 'unread'}`}
                >
                  <button
                    type="button"
                    className="notif-item-main"
                    onClick={() => void handleNotificationClick(item)}
                  >
                    <div className="notif-item-meta">
                      <span className="notif-item-type">{getEventBadgeLabel(item.eventType)}</span>
                      <span className="notif-item-time">{formatRelativeTime(item.createdAt)}</span>
                    </div>
                    <div className="notif-item-title">
                      {!item.isRead && <span className="notif-unread-dot" aria-hidden="true" />}
                      <span>{item.title}</span>
                    </div>
                    <div className="notif-item-msg">{item.message}</div>
                  </button>
                  {!item.isRead && (
                    <button
                      type="button"
                      className="btn btn-ghost btn-sm notif-item-read-btn"
                      onClick={() => void handleMarkRead(item.id)}
                      aria-label={`Mark "${item.title}" as read`}
                      title="Mark as read"
                    >
                      <Check size={14} strokeWidth={1.75} aria-hidden="true" />
                    </button>
                  )}
                </div>
              ))
            )}
          </div>
        </div>
      )}

      {/* On the page itself, not in the menu, which is where this button is */}
      {pushModalOpen && canPush && createPortal(
        <div
          className="overlay-center" data-dismiss
          role="presentation"
          onClick={() => !sendingPush && setPushModalOpen(false)}
        >
          <div
            className="modal notif-push-modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="push-notif-title"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="modal-header">
              <h3 id="push-notif-title">Push Notification</h3>
              <button
                type="button"
                className="btn-icon"
                onClick={() => !sendingPush && setPushModalOpen(false)}
                aria-label="Close push notification dialog"
              >
                <X size={16} strokeWidth={1.5} aria-hidden="true" />
              </button>
            </div>

            <form onSubmit={(e) => void handleSendPush(e)}>
              <div className="modal-body notif-push-body">
                {pushError && (
                  <div className="notif-error-banner" role="alert">
                    {pushError}
                  </div>
                )}

                <div className="notif-field">
                  <span className="notif-field-label">Target Audience</span>
                  <div className="notif-audience-grid" role="group" aria-label="Target audience">
                    <button
                      type="button"
                      className={`notif-audience-btn ${audience === 'all' ? 'active' : ''}`}
                      onClick={() => setAudience('all')}
                    >
                      <Megaphone size={15} strokeWidth={1.5} aria-hidden="true" />
                      <span>Whole Platform</span>
                      <small>{activeUsers.length} active</small>
                    </button>
                    <button
                      type="button"
                      className={`notif-audience-btn ${audience === 'users' ? 'active' : ''}`}
                      onClick={() => setAudience('users')}
                    >
                      <Users size={15} strokeWidth={1.5} aria-hidden="true" />
                      <span>Specific Users</span>
                      <small>{selectedUserIds.length} selected</small>
                    </button>
                    <button
                      type="button"
                      className={`notif-audience-btn ${audience === 'roles' ? 'active' : ''}`}
                      onClick={() => setAudience('roles')}
                    >
                      <Settings2 size={15} strokeWidth={1.5} aria-hidden="true" />
                      <span>By Role</span>
                      <small>{selectedRoles.length} role(s)</small>
                    </button>
                  </div>
                </div>

                {audience === 'users' && (
                  <div className="notif-picker-box">
                    <div className="notif-picker-toolbar">
                      <div className="notif-picker-search">
                        <Search size={14} strokeWidth={1.5} aria-hidden="true" />
                        <input
                          type="search"
                          aria-label="Search users" value={userSearch}
                          onChange={(e) => setUserSearch(e.target.value)}
                          placeholder="Search active users by name, email, or role..."
                        />
                      </div>
                      <button
                        type="button"
                        className="btn btn-ghost btn-sm"
                        onClick={() => setSelectedUserIds(activeUsers.map((u) => u.id))}
                      >
                        All
                      </button>
                      <button
                        type="button"
                        className="btn btn-ghost btn-sm"
                        onClick={() => setSelectedUserIds([])}
                      >
                        Clear
                      </button>
                    </div>
                    <div className="notif-picker-list">
                      {loadingUsers ? (
                        <div className="notif-empty">Loading users...</div>
                      ) : filteredDirectoryUsers.length === 0 ? (
                        <div className="notif-empty">No matching active users.</div>
                      ) : (
                        filteredDirectoryUsers.map((u) => (
                          <label key={u.id} className="notif-picker-row">
                            <input
                              type="checkbox"
                              checked={selectedUserIds.includes(u.id)}
                              onChange={() => toggleUserSelection(u.id)}
                            />
                            <span className="notif-picker-user">
                              <strong>{u.fullName}</strong>
                              <small>{u.email}</small>
                            </span>
                            <span className="badge badge-gray">{u.role}</span>
                          </label>
                        ))
                      )}
                    </div>
                  </div>
                )}

                {audience === 'roles' && (
                  <div className="notif-roles-grid">
                    {ALL_ROLES.map((r) => {
                      const active = selectedRoles.includes(r);
                      return (
                        <button
                          key={r}
                          type="button"
                          className={`notif-role-chip ${active ? 'active' : ''}`}
                          onClick={() => toggleRoleSelection(r)}
                        >
                          <span>{r}</span>
                          <small>({roleCounts[r] ?? 0})</small>
                        </button>
                      );
                    })}
                  </div>
                )}

                <label className="notif-field">
                  <span className="notif-field-label">Title *</span>
                  <input
                    type="text"
                    required
                    maxLength={160}
                    value={pushTitle}
                    onChange={(e) => setPushTitle(e.target.value)}
                    placeholder="e.g., Scheduled Maintenance Tonight or Action Required"
                    className="notif-input"
                  />
                </label>

                <label className="notif-field">
                  <span className="notif-field-label">Message *</span>
                  <textarea
                    required
                    rows={3}
                    maxLength={2000}
                    value={pushMessage}
                    onChange={(e) => setPushMessage(e.target.value)}
                    placeholder="Write the message users will see in their Notification Bell..."
                    className="notif-input"
                  />
                </label>

                <div className="notif-field">
                  <span className="notif-field-label">Page Link (optional)</span>
                  <Combobox
                    aria-label="Page link" value={linkPreset}
                    onChange={(e) => setLinkPreset(e.target.value)}
                    className="notif-input"
                  >
                    {ROUTE_PRESETS.map((p) => (
                      <option key={p.label} value={p.value}>
                        {p.label}
                      </option>
                    ))}
                  </Combobox>
                  {linkPreset === '__custom__' && (
                    <input
                      type="text"
                      aria-label="Custom page link" value={customLink}
                      onChange={(e) => setCustomLink(e.target.value)}
                      placeholder="/accounts"
                      className="notif-input"
                      style={{ marginTop: 6 }}
                    />
                  )}
                </div>

                <div className="notif-field">
                  <span className="notif-field-label">Delivery Channels</span>
                  <div className="notif-channels-row">
                    <label className="notif-pref-row">
                      <input
                        type="checkbox"
                        checked={channelInApp}
                        onChange={(e) => setChannelInApp(e.target.checked)}
                      />
                      <span>In-App Bell</span>
                    </label>
                    <label className="notif-pref-row">
                      <input
                        type="checkbox"
                        checked={channelWebhook}
                        onChange={(e) => setChannelWebhook(e.target.checked)}
                      />
                      <span>Webhook / Teams</span>
                    </label>
                    <label className="notif-pref-row">
                      <input
                        type="checkbox"
                        checked={channelEmail}
                        onChange={(e) => setChannelEmail(e.target.checked)}
                      />
                      <span>Email (SMTP)</span>
                    </label>
                  </div>
                </div>
              </div>

              <div className="modal-footer">
                <button
                  type="button"
                  className="btn btn-ghost"
                  disabled={sendingPush}
                  onClick={() => setPushModalOpen(false)}
                >
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary" disabled={sendingPush}>
                  <Send size={14} strokeWidth={1.5} aria-hidden="true" />
                  <span>{sendingPush ? 'Sending...' : 'Send Notification'}</span>
                </button>
              </div>
            </form>
          </div>
        </div>,
        document.body
      )}
    </div>
  );
};
