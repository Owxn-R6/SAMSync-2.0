import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import {
  Calendar as CalendarIcon,
  CalendarPlus,
  ChevronLeft,
  ChevronRight,
  Clock,
  ExternalLink,
  RefreshCw,
  Search,
  Trash2,
  X,
} from 'lucide-react';
import { apiJson, isLocalDevHost } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useOpenFromLink } from '../hooks/useOpenFromLink';
import { useOnChange } from '../components/useOnChange';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import {
  CalendarEventItem,
  CalendarEventStatus,
  CalendarEventType,
  RULE_EVENT_TYPES,
  CalendarRuleEventType,
  CreateCalendarEventPayload,
  RescheduleCalendarEventResult,
  UpdateCalendarEventPayload,
} from '../types';
import { SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { TableColumn } from '../utils/tableControls';
import { formatDate, localDate } from '../utils/localDate';
import { Combobox } from '../components/Combobox';

type TimeScale = '7d' | '14d' | '1m' | '3m' | '6m';

const TIME_SCALES: { key: TimeScale; label: string }[] = [
  { key: '7d', label: '7 Days' },
  { key: '14d', label: '14 Days' },
  { key: '1m', label: '1 Month' },
  { key: '3m', label: '3 Months' },
  { key: '6m', label: '6 Months' },
];

const ALL_EVENT_TYPES: { key: CalendarEventType; label: string; colorClass: string }[] = [
  { key: 'LicenseEnd', label: 'License End', colorClass: 'cal-tone-red' },
  { key: 'Renewal', label: 'Renewal', colorClass: 'cal-tone-amber' },
  { key: 'Consultancy', label: 'Consultancy', colorClass: 'cal-tone-accent' },
  { key: 'ConsultancyTask', label: 'Tasks', colorClass: 'cal-tone-indigo' },
  { key: 'Healthcheck', label: 'Healthcheck', colorClass: 'cal-tone-green' },
  { key: 'QBR', label: 'QBR', colorClass: 'cal-tone-blue' },
  { key: 'Call', label: 'Call', colorClass: 'cal-tone-blue' },
  { key: 'Check-in', label: 'Check-in', colorClass: 'cal-tone-blue' },
  { key: 'Kick-off', label: 'Kick-off', colorClass: 'cal-tone-accent' },
  { key: 'Sign-off', label: 'Sign-off', colorClass: 'cal-tone-accent' },
  { key: 'Session', label: 'Session', colorClass: 'cal-tone-green' },
  { key: 'Reminder', label: 'Reminder', colorClass: 'cal-tone-pink' },
  { key: 'Custom', label: 'Custom', colorClass: 'cal-tone-gray' },
];

const LOCAL_FALLBACK_EVENTS_KEY = 'samsync_calendar_local_events_v1';

function parseIsoDate(iso: string): Date {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y, (m || 1) - 1, d || 1);
}

function addDays(d: Date, days: number): Date {
  const copy = new Date(d.getFullYear(), d.getMonth(), d.getDate());
  copy.setDate(copy.getDate() + days);
  return copy;
}

function addMonths(d: Date, months: number): Date {
  const copy = new Date(d.getFullYear(), d.getMonth() + months, d.getDate());
  return copy;
}

function startOfWeekMonday(d: Date): Date {
  const day = d.getDay();
  const diff = day === 0 ? -6 : 1 - day;
  return addDays(d, diff);
}

function diffDays(fromIso: string, toIso: string): number {
  const a = parseIsoDate(fromIso);
  const b = parseIsoDate(toIso);
  return Math.round((b.getTime() - a.getTime()) / (1000 * 60 * 60 * 24));
}

function getRangeWindow(anchor: Date, scale: TimeScale): { from: Date; to: Date; title: string } {
  if (scale === '7d') {
    const from = startOfWeekMonday(anchor);
    const to = addDays(from, 6);
    return {
      from,
      to,
      title: `${from.toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })} – ${to.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })}`,
    };
  }
  if (scale === '14d') {
    const from = startOfWeekMonday(anchor);
    const to = addDays(from, 13);
    return {
      from,
      to,
      title: `${from.toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })} – ${to.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })}`,
    };
  }
  if (scale === '1m') {
    const from = new Date(anchor.getFullYear(), anchor.getMonth(), 1);
    const to = new Date(anchor.getFullYear(), anchor.getMonth() + 1, 0);
    return {
      from,
      to,
      title: from.toLocaleDateString('en-GB', { month: 'long', year: 'numeric' }),
    };
  }
  const monthsCount = scale === '3m' ? 3 : 6;
  const from = new Date(anchor.getFullYear(), anchor.getMonth(), 1);
  const to = new Date(anchor.getFullYear(), anchor.getMonth() + monthsCount, 0);
  return {
    from,
    to,
    title: `${from.toLocaleDateString('en-GB', { month: 'short', year: 'numeric' })} – ${to.toLocaleDateString('en-GB', { month: 'short', year: 'numeric' })}`,
  };
}

function shiftAnchor(anchor: Date, scale: TimeScale, dir: -1 | 1): Date {
  if (scale === '7d') return addDays(anchor, dir * 7);
  if (scale === '14d') return addDays(anchor, dir * 14);
  if (scale === '1m') return addMonths(anchor, dir);
  if (scale === '3m') return addMonths(anchor, dir * 3);
  return addMonths(anchor, dir * 6);
}

function getToneClass(eventType: CalendarEventType): string {
  return ALL_EVENT_TYPES.find((t) => t.key === eventType)?.colorClass ?? 'cal-tone-gray';
}

function getEventTypeLabel(eventType: CalendarEventType): string {
  return ALL_EVENT_TYPES.find((t) => t.key === eventType)?.label ?? eventType;
}

const eventColumns: TableColumn<CalendarEventItem>[] = [
  { key: 'date', label: 'Date', value: (ev) => ev.scheduledDate, type: 'date' },
  { key: 'customer', label: 'Customer', value: (ev) => ev.accountName },
  { key: 'type', label: 'Type', value: (ev) => getEventTypeLabel(ev.eventType) },
  { key: 'event', label: 'Event', value: (ev) => ev.title },
  { key: 'status', label: 'Status', value: (ev) => ev.status },
  { key: 'owner', label: 'Owner', value: (ev) => ev.ownerName ?? '' },
];

/** One month's events in the 3 and 6 month views, sortable and filterable. */
const EventTable: React.FC<{ events: CalendarEventItem[]; onSelect: (ev: CalendarEventItem) => void }> = ({ events, onSelect }) => {
  const table = useTableControls(events, eventColumns);
  return (
    <div className="table-wrap">
      <table className="data-table">
        <SortFilterHead table={table} />
        <tbody>
          {table.rows.map((ev) => (
            <tr key={ev.id} style={{ cursor: 'pointer' }} onClick={() => onSelect(ev)}>
              <td className="mono-id">{formatDate(ev.scheduledDate)}</td>
              <td>{ev.accountName}</td>
              <td>
                <span className={`cal-inline-badge ${getToneClass(ev.eventType)}`}>{getEventTypeLabel(ev.eventType)}</span>
              </td>
              {/* The click bubbles to the row; the button is there so the keyboard can open an event */}
              <td><button type="button" className="table-link">{ev.title}</button></td>
              <td>{ev.status}</td>
              <td style={{ color: 'var(--muted)' }}>{ev.ownerName ?? '—'}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
};

export const CalendarPage: React.FC = () => {
  const { role, can, authStatus } = useRole();
  const { accounts, renewals, projects, tasks } = useSamSyncData();
  const { showToast } = useToast();

  const canWrite = can('calendar:write');

  const [scale, setScale] = useState<TimeScale>('1m');
  const [anchorDate, setAnchorDate] = useState<Date>(() => new Date());
  const [selectedAccountId, setSelectedAccountId] = useState<string>('All');
  const [activeTypes, setActiveTypes] = useState<Set<CalendarEventType>>(
    () => new Set(ALL_EVENT_TYPES.map((t) => t.key))
  );
  const [search, setSearch] = useState('');

  const [events, setEvents] = useState<CalendarEventItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState('');
  const [usingLocalFallback, setUsingLocalFallback] = useState(false);

  const [expandedDays, setExpandedDays] = useState<Set<string>>(() => new Set());
  const [selectedEvent, setSelectedEvent] = useState<CalendarEventItem | null>(null);

  // Drawer reschedule form state
  const [editDate, setEditDate] = useState('');
  const [editTitle, setEditTitle] = useState('');
  const [editStatus, setEditStatus] = useState<CalendarEventStatus>('Planned');
  const [editNotes, setEditNotes] = useState('');
  const [editTime, setEditTime] = useState('');
  const [cascadeFuture, setCascadeFuture] = useState(true);
  const [savingEdit, setSavingEdit] = useState(false);

  // Add event modal state
  const [showCreate, setShowCreate] = useState(false);
  const [newAccountId, setNewAccountId] = useState('');
  const [newTitle, setNewTitle] = useState('');
  const [newEventType, setNewEventType] = useState<CalendarRuleEventType>('Healthcheck');
  const [newDate, setNewDate] = useState(() => localDate(new Date()));
  const [newNotes, setNewNotes] = useState('');
  const [newTime, setNewTime] = useState('');
  const [creating, setCreating] = useState(false);
  // /calendar?new=1 opens the form
  useOpenFromLink(
    () => canWrite,
    () => setShowCreate(true)
  );

  const range = useMemo(() => getRangeWindow(anchorDate, scale), [anchorDate, scale]);
  const fromIso = useMemo(() => localDate(range.from), [range.from]);
  const toIso = useMemo(() => localDate(range.to), [range.to]);

  const buildLocalFallbackEvents = useCallback((): CalendarEventItem[] => {
    const items: CalendarEventItem[] = [];
    const renKeys = new Set<string>();

    for (const r of renewals) {
      if (!r.endDate || r.endDate < fromIso || r.endDate > toIso) continue;
      renKeys.add(`${r.accountId}:${r.endDate}`);
      items.push({
        id: `ren:${r.id}`,
        accountId: r.accountId,
        accountName: r.accountName,
        title: `${r.accountName} — License Expiry (${r.licenseCount.toLocaleString()} seats)`,
        eventType: 'LicenseEnd',
        source: 'Renewal',
        scheduledDate: r.endDate,
        occurrenceIndex: 0,
        status: r.expired ? 'Completed' : r.noticeServed ? 'Confirmed' : 'Planned',
        isDateOverridden: false,
        canReschedule: false,
        cascadeSupported: false,
        linkUrl: `/accounts/${r.accountId}`,
        notes: r.note,
        expired: r.expired,
        noticeServed: r.noticeServed,
        licenseCount: r.licenseCount,
        billingSchedule: r.billingSchedule,
      });
    }

    for (const acc of accounts) {
      if (!acc.renewalDate || acc.renewalDate < fromIso || acc.renewalDate > toIso) continue;
      if (renKeys.has(`${acc.id}:${acc.renewalDate}`)) continue;
      items.push({
        id: `acc-ren:${acc.id}`,
        accountId: acc.id,
        accountName: acc.name,
        title: `${acc.name} — Customer Renewal`,
        eventType: 'Renewal',
        source: 'Account',
        scheduledDate: acc.renewalDate,
        occurrenceIndex: 0,
        status: 'Planned',
        isDateOverridden: false,
        canReschedule: false,
        cascadeSupported: false,
        linkUrl: `/accounts/${acc.id}`,
        notes: '',
        ownerName: acc.accountManager,
        billingSchedule: acc.billingSchedule,
      });
    }

    for (const p of projects) {
      if (!p.bookedDate || p.bookedDate < fromIso || p.bookedDate > toIso) continue;
      items.push({
        id: `prj:${p.id}`,
        accountId: p.accountId,
        accountName: p.accountName,
        title: p.projectName,
        eventType: 'Consultancy',
        source: 'ConsultancyProject',
        scheduledDate: p.bookedDate,
        occurrenceIndex: 0,
        status: p.status,
        isDateOverridden: false,
        canReschedule: false,
        cascadeSupported: false,
        linkUrl: `/consultancy/${p.id}`,
        notes: p.description,
        ownerName: p.consultant,
        workType: p.workType,
      });
    }

    for (const t of tasks) {
      if (!t.bookedDate || t.bookedDate < fromIso || t.bookedDate > toIso) continue;
      const parent = projects.find((p) => p.id === t.projectId);
      items.push({
        id: `tsk:${t.id}`,
        accountId: parent?.accountId ?? '',
        accountName: parent?.accountName ?? '',
        title: `${t.taskName} (${t.projectName})`,
        eventType: 'ConsultancyTask',
        source: 'ConsultancyTask',
        scheduledDate: t.bookedDate,
        occurrenceIndex: 0,
        status: t.status,
        isDateOverridden: false,
        canReschedule: false,
        cascadeSupported: false,
        linkUrl: '/tasks',
        notes: '',
        ownerName: t.assignedTo,
        workType: parent?.workType,
      });
    }

    try {
      const storedRaw = localStorage.getItem(LOCAL_FALLBACK_EVENTS_KEY);
      if (storedRaw) {
        const stored = JSON.parse(storedRaw) as CalendarEventItem[];
        for (const ev of stored) {
          if (ev.scheduledDate >= fromIso && ev.scheduledDate <= toIso) {
            items.push(ev);
          }
        }
      }
    } catch {
      // ignore local fallback parse errors
    }

    return items.sort((a, b) => a.scheduledDate.localeCompare(b.scheduledDate));
  }, [accounts, renewals, projects, tasks, fromIso, toIso]);

  const fetchEvents = useCallback(() => {
    const qs = new URLSearchParams({ from: fromIso, to: toIso });
    return apiJson<CalendarEventItem[]>(`/calendar/events?${qs.toString()}`, role)
      .then((data) => {
        setEvents(data);
        setUsingLocalFallback(false);
      })
      .catch((err) => {
        if (isLocalDevHost() && authStatus === 'local_demo') {
          setEvents(buildLocalFallbackEvents());
          setUsingLocalFallback(true);
        } else {
          setLoadError(err instanceof Error ? err.message : 'Failed to load calendar events.');
        }
      })
      .finally(() => setLoading(false));
  }, [fromIso, toIso, role, authStatus, buildLocalFallbackEvents]);

  const startLoading = () => {
    setLoading(true);
    setLoadError('');
  };
  const loadEvents = () => {
    startLoading();
    return fetchEvents();
  };
  useOnChange(fetchEvents, startLoading);
  const reconnects = useReconnectCount();

  useEffect(() => {
    void fetchEvents();
  }, [fetchEvents, reconnects]);

  useOnChange(selectedEvent, () => {
    if (!selectedEvent) return;
    setEditDate(selectedEvent.scheduledDate);
    setEditTitle(selectedEvent.title);
    const st = selectedEvent.status as CalendarEventStatus;
    setEditStatus(
      st === 'Planned' || st === 'Confirmed' || st === 'Completed' || st === 'Cancelled' ? st : 'Planned'
    );
    setEditNotes(selectedEvent.notes ?? '');
    setEditTime(selectedEvent.startTime ?? '');
    setCascadeFuture(selectedEvent.cascadeSupported);
  });

  if (!newAccountId && accounts.length > 0 && accounts[0].id) {
    setNewAccountId(accounts[0].id);
  }

  const toggleType = (type: CalendarEventType) => {
    setActiveTypes((prev) => {
      const next = new Set(prev);
      if (next.has(type)) {
        if (next.size > 1) next.delete(type);
      } else {
        next.add(type);
      }
      return next;
    });
  };

  const filteredEvents = useMemo(() => {
    const q = search.trim().toLowerCase();
    return events.filter((ev) => {
      if (selectedAccountId !== 'All' && ev.accountId !== selectedAccountId) return false;
      if (!activeTypes.has(ev.eventType)) return false;
      if (q) {
        const hit =
          ev.title.toLowerCase().includes(q) ||
          ev.accountName.toLowerCase().includes(q) ||
          (ev.ownerName ?? '').toLowerCase().includes(q) ||
          (ev.ruleName ?? '').toLowerCase().includes(q);
        if (!hit) return false;
      }
      return true;
    });
  }, [events, selectedAccountId, activeTypes, search]);

  const eventsByDate = useMemo(() => {
    const map = new Map<string, CalendarEventItem[]>();
    for (const ev of filteredEvents) {
      const list = map.get(ev.scheduledDate) ?? [];
      list.push(ev);
      map.set(ev.scheduledDate, list);
    }
    return map;
  }, [filteredEvents]);

  const stats = useMemo(() => {
    const renewalsCount = filteredEvents.filter(
      (e) => e.eventType === 'LicenseEnd' || e.eventType === 'Renewal'
    ).length;
    const consultancyCount = filteredEvents.filter(
      (e) => e.eventType === 'Consultancy' || e.eventType === 'ConsultancyTask'
    ).length;
    const preplannedCount = filteredEvents.filter(
      (e) => e.source === 'Preplanned' || e.source === 'Manual'
    ).length;
    return {
      total: filteredEvents.length,
      renewalsCount,
      consultancyCount,
      preplannedCount,
    };
  }, [filteredEvents]);

  const dayColumns = useMemo(() => {
    if (scale !== '7d' && scale !== '14d') return [];
    const totalDays = scale === '7d' ? 7 : 14;
    return Array.from({ length: totalDays }, (_, idx) => {
      const dt = addDays(range.from, idx);
      return { date: dt, iso: localDate(dt) };
    });
  }, [scale, range.from]);

  const monthGridDays = useMemo(() => {
    if (scale !== '1m') return [];
    const first = new Date(range.from.getFullYear(), range.from.getMonth(), 1);
    const start = startOfWeekMonday(first);
    return Array.from({ length: 42 }, (_, idx) => {
      const dt = addDays(start, idx);
      return {
        date: dt,
        iso: localDate(dt),
        inMonth: dt.getMonth() === range.from.getMonth(),
      };
    });
  }, [scale, range.from]);

  const multiMonthBuckets = useMemo(() => {
    if (scale !== '3m' && scale !== '6m') return [];
    const count = scale === '3m' ? 3 : 6;
    return Array.from({ length: count }, (_, idx) => {
      const mStart = new Date(range.from.getFullYear(), range.from.getMonth() + idx, 1);
      const mEnd = new Date(range.from.getFullYear(), range.from.getMonth() + idx + 1, 0);
      const mFrom = localDate(mStart);
      const mTo = localDate(mEnd);
      const monthEvents = filteredEvents.filter(
        (ev) => ev.scheduledDate >= mFrom && ev.scheduledDate <= mTo
      );
      return {
        key: `${mStart.getFullYear()}-${mStart.getMonth()}`,
        label: mStart.toLocaleDateString('en-GB', { month: 'long', year: 'numeric' }),
        shortLabel: mStart.toLocaleDateString('en-GB', { month: 'short', year: '2-digit' }),
        monthDate: mStart,
        events: monthEvents,
      };
    });
  }, [scale, range.from, filteredEvents]);

  const deltaPreview = useMemo(() => {
    if (!selectedEvent || !editDate || editDate === selectedEvent.scheduledDate) return 0;
    return diffDays(selectedEvent.scheduledDate, editDate);
  }, [selectedEvent, editDate]);

  const handleSaveEdit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedEvent || !selectedEvent.canReschedule || savingEdit) return;

    setSavingEdit(true);
    try {
      const payload: UpdateCalendarEventPayload = {
        title: editTitle.trim(),
        scheduledDate: editDate,
        status: editStatus,
        notes: editNotes,
        startTime: editTime,
        cascadeFuture,
      };

      if (usingLocalFallback) {
        const storedRaw = localStorage.getItem(LOCAL_FALLBACK_EVENTS_KEY);
        const stored: CalendarEventItem[] = storedRaw ? JSON.parse(storedRaw) : [];
        const updated = stored.map((item) =>
          item.id === selectedEvent.id
            ? {
                ...item,
                title: payload.title || item.title,
                scheduledDate: payload.scheduledDate || item.scheduledDate,
                status: payload.status || item.status,
                notes: payload.notes ?? item.notes,
                startTime: payload.startTime || null,
                isDateOverridden: item.scheduledDate !== payload.scheduledDate || item.isDateOverridden,
              }
            : item
        );
        localStorage.setItem(LOCAL_FALLBACK_EVENTS_KEY, JSON.stringify(updated));
        showToast('Calendar event updated (local mode).', 'success');
        setSelectedEvent(null);
        await loadEvents();
        return;
      }

      const res = await apiJson<RescheduleCalendarEventResult>(
        `/calendar/events/${selectedEvent.id}`,
        role,
        { method: 'PATCH', body: payload }
      );
      if (res.cascadedCount > 0) {
        showToast(
          `Saved & shifted ${res.cascadedCount} future record(s) for ${selectedEvent.accountName} by ${res.deltaDays > 0 ? '+' : ''}${res.deltaDays} days.`,
          'success'
        );
      } else {
        showToast('Calendar event saved.', 'success');
      }
      setSelectedEvent(null);
      await loadEvents();
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to update calendar event.', 'error');
    } finally {
      setSavingEdit(false);
    }
  };

  const handleDeleteEvent = async () => {
    if (!selectedEvent || !selectedEvent.canReschedule || savingEdit) return;
    setSavingEdit(true);
    try {
      if (usingLocalFallback) {
        const storedRaw = localStorage.getItem(LOCAL_FALLBACK_EVENTS_KEY);
        const stored: CalendarEventItem[] = storedRaw ? JSON.parse(storedRaw) : [];
        localStorage.setItem(
          LOCAL_FALLBACK_EVENTS_KEY,
          JSON.stringify(stored.filter((item) => item.id !== selectedEvent.id))
        );
      } else {
        await apiJson<void>(`/calendar/events/${selectedEvent.id}`, role, { method: 'DELETE' });
      }
      showToast('Calendar event deleted.', 'success');
      setSelectedEvent(null);
      await loadEvents();
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to delete event.', 'error');
    } finally {
      setSavingEdit(false);
    }
  };

  const handleCreateEvent = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!newAccountId || !newTitle.trim() || !newDate || creating) return;

    setCreating(true);
    try {
      const payload: CreateCalendarEventPayload = {
        accountId: newAccountId,
        title: newTitle.trim(),
        eventType: newEventType,
        scheduledDate: newDate,
        status: 'Planned',
        notes: newNotes.trim(),
        startTime: newTime || undefined,
      };

      if (usingLocalFallback) {
        const acc = accounts.find((a) => a.id === newAccountId);
        const storedRaw = localStorage.getItem(LOCAL_FALLBACK_EVENTS_KEY);
        const stored: CalendarEventItem[] = storedRaw ? JSON.parse(storedRaw) : [];
        stored.push({
          id: `local-${Date.now()}`,
          accountId: newAccountId,
          accountName: acc?.name ?? 'Customer',
          title: payload.title,
          eventType: payload.eventType,
          source: 'Manual',
          scheduledDate: payload.scheduledDate,
          occurrenceIndex: 0,
          status: 'Planned',
          isDateOverridden: false,
          canReschedule: true,
          cascadeSupported: false,
          linkUrl: `/accounts/${newAccountId}`,
          notes: payload.notes ?? '',
          startTime: payload.startTime,
          ownerName: acc?.accountManager,
        });
        localStorage.setItem(LOCAL_FALLBACK_EVENTS_KEY, JSON.stringify(stored));
      } else {
        await apiJson<CalendarEventItem>('/calendar/events', role, {
          method: 'POST',
          body: payload,
        });
      }

      showToast('Calendar event created.', 'success');
      setShowCreate(false);
      setNewTitle('');
      setNewNotes('');
      setNewTime('');
      await loadEvents();
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to create event.', 'error');
    } finally {
      setCreating(false);
    }
  };

  const todayIso = localDate(new Date());

  return (
    <div className="page-stack">
      <div className="page-header">
        <div className="page-header-text">
          <h1>
            <CalendarIcon size={20} strokeWidth={1.75} style={{ verticalAlign: '-3px', marginRight: 8 }} />
            Customer &amp; Consultancy Calendar
          </h1>
          <p className="page-subtitle">
            Unified schedule across license expiries, renewals, booked consultancy, and staggered pre-planning events.
          </p>
        </div>
        <div className="header-actions">
          {canWrite && (
            <button type="button" className="btn btn-primary" onClick={() => setShowCreate(true)}>
              <CalendarPlus size={15} />
              Add Event
            </button>
          )}
        </div>
      </div>

      {/* KPI Strip */}
      <div className="kpi-grid kpi-compact">
        <div className="kpi-card">
          <span className="kpi-label">Events in Window</span>
          <span className="kpi-value mono-id">{stats.total}</span>
        </div>
        <div className="kpi-card">
          <span className="kpi-label">License Ends &amp; Renewals</span>
          <span className="kpi-value mono-id">{stats.renewalsCount}</span>
        </div>
        <div className="kpi-card">
          <span className="kpi-label">Consultancy &amp; Tasks</span>
          <span className="kpi-value mono-id">{stats.consultancyCount}</span>
        </div>
        <div className="kpi-card">
          <span className="kpi-label">Preplanned &amp; Reminders</span>
          <span className="kpi-value mono-id">{stats.preplannedCount}</span>
        </div>
      </div>

      {/* Toolbar: Time Scales + Navigation + Filters */}
      <div className="card">
        <div className="card-body cal-toolbar">
          <div className="cal-toolbar-row">
            <div className="cal-scale-group" role="group" aria-label="Time scale">
              {TIME_SCALES.map((ts) => (
                <button
                  key={ts.key}
                  type="button"
                  className={`cal-scale-btn ${scale === ts.key ? 'active' : ''}`}
                  onClick={() => setScale(ts.key)}
                >
                  {ts.label}
                </button>
              ))}
            </div>

            <div className="cal-nav-group">
              <button
                type="button"
                className="btn btn-ghost btn-sm"
                aria-label="Previous range"
                onClick={() => setAnchorDate((d) => shiftAnchor(d, scale, -1))}
              >
                <ChevronLeft size={16} />
              </button>
              <button
                type="button"
                className="btn btn-ghost btn-sm"
                onClick={() => setAnchorDate(new Date())}
              >
                Today
              </button>
              <button
                type="button"
                className="btn btn-ghost btn-sm"
                aria-label="Next range"
                onClick={() => setAnchorDate((d) => shiftAnchor(d, scale, 1))}
              >
                <ChevronRight size={16} />
              </button>
              <span className="cal-range-title">{range.title}</span>
            </div>

            <button
              type="button"
              className="btn btn-ghost btn-sm"
              onClick={() => void loadEvents()}
              disabled={loading}
              title="Refresh calendar"
            >
              <RefreshCw size={14} className={loading ? 'spin' : ''} />
              Refresh
            </button>
          </div>

          <div className="cal-toolbar-row cal-search-row">
            <div className="search-box">
              <Search size={14} aria-hidden="true" />
              <input aria-label="Search calendar"
                className="input"
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                placeholder="Search customer, title, owner..."
              />
            </div>

            <Combobox
              className="select"
              aria-label="Filter by customer"
              value={selectedAccountId}
              onChange={(e) => setSelectedAccountId(e.target.value)}
            >
              <option value="All">All Customers ({accounts.length})</option>
              {accounts.map((acc) => (
                <option key={acc.id} value={acc.id}>
                  {acc.name}
                </option>
              ))}
            </Combobox>
          </div>

          <div className="cal-filter-pills" aria-label="Event type filters">
            {ALL_EVENT_TYPES.map((t) => {
              const active = activeTypes.has(t.key);
              return (
                <button
                  key={t.key}
                  type="button"
                  className={`cal-type-pill ${t.colorClass} ${active ? 'active' : 'muted'}`}
                  onClick={() => toggleType(t.key)}
                >
                  <span className="cal-dot" aria-hidden="true" />
                  {t.label}
                </button>
              );
            })}
          </div>
        </div>
      </div>

      {loadError && (
        <div className="alert-error" role="alert">
          {loadError}
        </div>
      )}

      {/* Main Calendar View */}
      {loading && events.length === 0 ? (
        <div className="card">
          <div className="card-body" style={{ textAlign: 'center', padding: 40, color: 'var(--muted)' }}>
            Loading calendar schedule...
          </div>
        </div>
      ) : scale === '7d' || scale === '14d' ? (
        <div className={`cal-columns-grid ${scale === '14d' ? 'cal-columns-14' : 'cal-columns-7'}`}>
          {dayColumns.map((col) => {
            const list = eventsByDate.get(col.iso) ?? [];
            const isToday = col.iso === todayIso;
            return (
              <div key={col.iso} className={`cal-day-col ${isToday ? 'is-today' : ''}`}>
                <div className="cal-day-col-header">
                  <span className="cal-day-dow">
                    {col.date.toLocaleDateString('en-GB', { weekday: 'short' })}
                  </span>
                  <span className="cal-day-num mono-id">
                    {col.date.toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })}
                  </span>
                </div>
                <div className="cal-day-col-body">
                  {list.length === 0 ? (
                    <span className="cal-empty-slot">—</span>
                  ) : (
                    list.map((ev) => (
                      <button
                        key={ev.id}
                        type="button"
                        className={`cal-event-card ${getToneClass(ev.eventType)}`}
                        title={`${ev.accountName}: ${ev.title}`}
                        onClick={() => setSelectedEvent(ev)}
                      >
                        <span className="cal-event-tag">{getEventTypeLabel(ev.eventType)}</span>
                        <strong className="cal-event-title">{ev.accountName}</strong>
                        <span className="cal-event-sub">{ev.title}</span>
                      </button>
                    ))
                  )}
                </div>
              </div>
            );
          })}
        </div>
      ) : scale === '1m' ? (
        <div className="card">
          <div className="cal-month-weekdays">
            {['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'].map((d) => (
              <div key={d} className="cal-month-weekday">
                {d}
              </div>
            ))}
          </div>
          <div className="cal-month-grid">
            {monthGridDays.map((cell) => {
              const list = eventsByDate.get(cell.iso) ?? [];
              const expanded = expandedDays.has(cell.iso);
              const visible = expanded ? list : list.slice(0, 3);
              const hiddenCount = list.length - visible.length;
              const isToday = cell.iso === todayIso;

              return (
                <div
                  key={cell.iso}
                  className={`cal-month-cell ${cell.inMonth ? '' : 'out-month'} ${isToday ? 'is-today' : ''}`}
                >
                  <div className="cal-month-cell-head">
                    <span className="mono-id">{cell.date.getDate()}</span>
                    {list.length > 0 && <span className="cal-cell-count">{list.length}</span>}
                  </div>
                  <div className="cal-month-cell-list">
                    {visible.map((ev) => (
                      <button
                        key={ev.id}
                        type="button"
                        className={`cal-chip ${getToneClass(ev.eventType)}`}
                        onClick={() => setSelectedEvent(ev)}
                        title={`${ev.accountName} · ${getEventTypeLabel(ev.eventType)}: ${ev.title}`}
                        aria-label={`${ev.accountName} · ${getEventTypeLabel(ev.eventType)}: ${ev.title}`}
                      >
                        <span className="cal-dot" aria-hidden="true" />
                        <span className="cal-chip-text">
                          {ev.accountName} · {getEventTypeLabel(ev.eventType)}
                        </span>
                      </button>
                    ))}
                    {hiddenCount > 0 && (
                      <button
                        type="button"
                        className="cal-more-btn"
                        onClick={() =>
                          setExpandedDays((prev) => new Set(prev).add(cell.iso))
                        }
                      >
                        +{hiddenCount} more
                      </button>
                    )}
                    {expanded && list.length > 3 && (
                      <button
                        type="button"
                        className="cal-more-btn"
                        onClick={() =>
                          setExpandedDays((prev) => {
                            const next = new Set(prev);
                            next.delete(cell.iso);
                            return next;
                          })
                        }
                      >
                        Show less
                      </button>
                    )}
                  </div>
                </div>
              );
            })}
          </div>
        </div>
      ) : (
        <div className="cal-multi-wrap">
          <div className="cal-multi-strip">
            {multiMonthBuckets.map((b) => (
              <button
                key={b.key}
                type="button"
                className="cal-month-summary-card"
                onClick={() => {
                  setAnchorDate(b.monthDate);
                  setScale('1m');
                }}
              >
                <span className="cal-month-summary-title">{b.shortLabel}</span>
                <span className="cal-month-summary-count mono-id">{b.events.length} events</span>
                <span className="cal-month-summary-hint">Open month view →</span>
              </button>
            ))}
          </div>

          {multiMonthBuckets.map((b) => (
            <div key={b.key} className="card">
              <div className="card-header">
                <h3>{b.label}</h3>
                <span className="badge badge-gray">{b.events.length} scheduled</span>
              </div>
              {b.events.length === 0 ? (
                <div className="card-body" style={{ color: 'var(--muted)', fontSize: 13 }}>
                  No matching events in {b.label}.
                </div>
              ) : (
                <EventTable events={b.events} onSelect={setSelectedEvent} />
              )}
            </div>
          ))}
        </div>
      )}

      {/* Slide-over Detail & Reschedule Drawer */}
      {selectedEvent && (
        <div className="overlay" data-dismiss onClick={() => setSelectedEvent(null)}>
          <div
            className="drawer"
            role="dialog"
            aria-modal="true"
            aria-label="Calendar event details"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="drawer-header">
              <div>
                <span className={`cal-inline-badge ${getToneClass(selectedEvent.eventType)}`}>
                  {getEventTypeLabel(selectedEvent.eventType)}
                </span>
                <h3 style={{ marginTop: 6 }}>{selectedEvent.title}</h3>
              </div>
              <button
                type="button"
                className="btn-icon"
                aria-label="Close drawer"
                onClick={() => setSelectedEvent(null)}
              >
                <X size={18} />
              </button>
            </div>

            <div className="drawer-body">
              <div className="detail-grid" style={{ marginBottom: 18 }}>
                <div>
                  <span className="detail-label">Customer</span>
                  <div className="detail-value">{selectedEvent.accountName}</div>
                </div>
                <div>
                  <span className="detail-label">Source</span>
                  <div className="detail-value">{selectedEvent.source === 'Account' ? 'Customer' : selectedEvent.source}</div>
                </div>
                <div>
                  <span className="detail-label">Scheduled Date</span>
                  <div className="detail-value mono-id">
                    {formatDate(selectedEvent.scheduledDate)}
                    {selectedEvent.startTime && ` at ${selectedEvent.startTime}`}
                    {selectedEvent.startTime && selectedEvent.durationMinutes ? ` (${selectedEvent.durationMinutes} min)` : ''}
                  </div>
                </div>
                <div>
                  <span className="detail-label">Owner</span>
                  <div className="detail-value">{selectedEvent.ownerName || '—'}</div>
                </div>
                {selectedEvent.attendees && (
                  <div className="full">
                    <span className="detail-label">Who's invited</span>
                    <div className="detail-value">{selectedEvent.attendees}</div>
                  </div>
                )}
                {selectedEvent.ruleName && (
                  <div className="full">
                    <span className="detail-label">Preplanning Rule</span>
                    <div className="detail-value">{selectedEvent.ruleName}</div>
                  </div>
                )}
                {selectedEvent.licenseCount !== undefined && selectedEvent.licenseCount !== null && (
                  <div>
                    <span className="detail-label">Licenses</span>
                    <div className="detail-value mono-id">{selectedEvent.licenseCount.toLocaleString()}</div>
                  </div>
                )}
              </div>

              {selectedEvent.linkUrl && (
                <div style={{ marginBottom: 18, display: 'flex', gap: 8 }}>
                  <Link to={selectedEvent.linkUrl} className="btn btn-ghost btn-sm">
                    <ExternalLink size={14} />
                    Open Linked Record
                  </Link>
                  {selectedEvent.joinUrl?.startsWith('https://') && (
                    <a href={selectedEvent.joinUrl} target="_blank" rel="noreferrer" className="btn btn-ghost btn-sm">
                      <ExternalLink size={14} />
                      Join Meeting
                    </a>
                  )}
                </div>
              )}

              {selectedEvent.canReschedule && canWrite ? (
                <form onSubmit={handleSaveEdit} className="cal-drawer-form">
                  <h4 style={{ margin: '0 0 8px' }}>Reschedule &amp; Update</h4>
                  <div className="form-grid">
                    <div className="form-group full">
                      <label htmlFor="cal-edit-title">Event Title</label>
                      <input
                        id="cal-edit-title"
                        className="input"
                        value={editTitle}
                        onChange={(e) => setEditTitle(e.target.value)}
                        required
                      />
                    </div>
                    <div className="form-group">
                      <label htmlFor="cal-edit-date">Scheduled Date</label>
                      <input
                        id="cal-edit-date"
                        type="date"
                        className="input"
                        value={editDate}
                        onChange={(e) => setEditDate(e.target.value)}
                        required
                      />
                    </div>
                    <div className="form-group">
                      <label htmlFor="cal-edit-time">Start Time (UK)</label>
                      <input
                        id="cal-edit-time"
                        type="time"
                        className="input"
                        value={editTime}
                        onChange={(e) => setEditTime(e.target.value)}
                      />
                    </div>
                    <div className="form-group">
                      <label htmlFor="cal-edit-status">Status</label>
                      <Combobox
                        id="cal-edit-status"
                        className="select"
                        value={editStatus}
                        onChange={(e) => setEditStatus(e.target.value as CalendarEventStatus)}
                      >
                        <option value="Planned">Planned</option>
                        <option value="Confirmed">Confirmed</option>
                        <option value="Completed">Completed</option>
                        <option value="Cancelled">Cancelled</option>
                      </Combobox>
                    </div>
                  </div>

                  {selectedEvent.cascadeSupported && (
                    <label className="cal-cascade-box">
                      <input
                        type="checkbox"
                        checked={cascadeFuture}
                        onChange={(e) => setCascadeFuture(e.target.checked)}
                      />
                      <div>
                        <strong>Shift all future records for {selectedEvent.accountName} by the same offset</strong>
                        <div style={{ fontSize: 12, color: 'var(--muted)', marginTop: 2 }}>
                          {deltaPreview === 0
                            ? 'Change the date above to preview the shift applied to future occurrences.'
                            : `Delta preview: ${deltaPreview > 0 ? `+${deltaPreview}` : deltaPreview} day(s) will shift all future planned occurrences for this rule & customer.`}
                        </div>
                      </div>
                    </label>
                  )}

                  <div className="form-group" style={{ marginTop: 12 }}>
                    <label htmlFor="cal-edit-notes">Notes</label>
                    <textarea
                      id="cal-edit-notes"
                      className="textarea"
                      rows={3}
                      value={editNotes}
                      onChange={(e) => setEditNotes(e.target.value)}
                    />
                  </div>

                  <div className="cal-drawer-actions">
                    {role !== 'CJT' && (
                      <button
                        type="button"
                        className="btn btn-danger btn-sm"
                        onClick={() => void handleDeleteEvent()}
                        disabled={savingEdit}
                      >
                        <Trash2 size={14} />
                        Delete Event
                      </button>
                    )}
                    <button type="submit" className="btn btn-primary" disabled={savingEdit}>
                      <Clock size={14} />
                      {savingEdit ? 'Saving...' : 'Save Changes'}
                    </button>
                  </div>
                </form>
              ) : (
                <div className="cal-readonly-hint">
                  {selectedEvent.canReschedule
                    ? 'Your role has read-only access to calendar records.'
                    : 'This date is derived directly from its Customer Renewal, License Expiry, or Consultancy booking. Open the linked record above to modify the source date.'}
                </div>
              )}
            </div>
          </div>
        </div>
      )}

      {/* Add Manual Event Modal */}
      {showCreate && (
        <div className="overlay-center" data-dismiss onClick={() => setShowCreate(false)}>
          <div
            className="modal"
            role="dialog"
            aria-modal="true"
            aria-label="Add calendar event"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="modal-header">
              <h3>Add Calendar Event</h3>
              <button
                type="button"
                className="btn-icon"
                aria-label="Close modal"
                onClick={() => setShowCreate(false)}
              >
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleCreateEvent}>
              <div className="modal-body">
                <div className="form-grid">
                  <div className="form-group full">
                    <label htmlFor="new-ev-account">Customer *</label>
                    <Combobox
                      id="new-ev-account"
                      className="select"
                      value={newAccountId}
                      onChange={(e) => setNewAccountId(e.target.value)}
                      required
                    >
                      {accounts.map((acc) => (
                        <option key={acc.id} value={acc.id}>
                          {acc.name}
                        </option>
                      ))}
                    </Combobox>
                  </div>
                  <div className="form-group full">
                    <label htmlFor="new-ev-title">Event Title *</label>
                    <input
                      id="new-ev-title"
                      className="input"
                      value={newTitle}
                      onChange={(e) => setNewTitle(e.target.value)}
                      placeholder="e.g. Annual Healthcheck Kickoff Call"
                      required
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-ev-type">Event Type</label>
                    <Combobox
                      id="new-ev-type"
                      className="select"
                      value={newEventType}
                      onChange={(e) => setNewEventType(e.target.value as CalendarRuleEventType)}
                    >
                      {RULE_EVENT_TYPES.map((t) => (
                        <option key={t} value={t}>
                          {t}
                        </option>
                      ))}
                    </Combobox>
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-ev-date">Scheduled Date *</label>
                    <input
                      id="new-ev-date"
                      type="date"
                      className="input"
                      value={newDate}
                      onChange={(e) => setNewDate(e.target.value)}
                      required
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-ev-time">Start Time (UK)</label>
                    <input
                      id="new-ev-time"
                      type="time"
                      className="input"
                      value={newTime}
                      onChange={(e) => setNewTime(e.target.value)}
                    />
                  </div>
                  <div className="form-group full">
                    <label htmlFor="new-ev-notes">Notes</label>
                    <textarea
                      id="new-ev-notes"
                      className="textarea"
                      rows={3}
                      value={newNotes}
                      onChange={(e) => setNewNotes(e.target.value)}
                    />
                  </div>
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn btn-ghost" onClick={() => setShowCreate(false)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary" disabled={creating}>
                  {creating ? 'Creating...' : 'Create Event'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
