import React, { useCallback, useEffect, useState } from 'react';
import { adminApi } from '../api/adminApi';

export interface FailingNotification {
  id: string;
  sourceApp: string;
  eventType: string;
  status: 'Pending' | 'DeadLetter';
  attempts: number;
  lastError: string | null;
  createdAt: string;
}

interface OutboxState {
  available: boolean;
  pending: number;
  retrying: number;
  deadLetter: number;
  events: FailingNotification[];
}

/**
 * Issue #28: notifications the engine couldn't deliver. Retrying ones are tried again on their own with back-off;
 * the engine gives up after 5 attempts (dead letter), and an Admin can send those again here.
 */
export const NotificationDeliveryCard: React.FC = () => {
  const [state, setState] = useState<OutboxState | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [error, setError] = useState('');

  const load = useCallback(
    () =>
      adminApi
        .get<OutboxState>('/api/notification-outbox')
        .then(setState)
        .catch((e: Error) => setError(e.message)),
    []
  );
  useEffect(() => {
    void load();
  }, [load]);

  const retry = async (id: string) => {
    setBusyId(id);
    setError('');
    try {
      await adminApi.post(`/api/notification-outbox/${id}/retry`);
      await load();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusyId(null);
    }
  };

  const events = Array.isArray(state?.events) ? state.events : [];

  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header">
        <h2 className="card-title">Notification delivery</h2>
      </div>
      {state?.available === false ? (
        <p style={{ color: 'var(--muted)' }}>Needs the PostgreSQL database.</p>
      ) : (
        <>
          <p style={{ marginTop: 0 }}>
            {state ? `${state.pending} waiting, ${state.retrying} retrying, ${state.deadLetter} given up` : 'Loading…'}
          </p>
          {error && (
            <p role="alert" style={{ color: 'var(--red-fg)' }}>
              {error}
            </p>
          )}
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Created</th>
                  <th>Event</th>
                  <th>Status</th>
                  <th>Attempts</th>
                  <th>Last error</th>
                  <th>Actions</th>
                </tr>
              </thead>
              <tbody>
                {events.length === 0 && (
                  <tr>
                    <td colSpan={6} style={{ color: 'var(--muted)' }}>
                      Every notification has been delivered.
                    </td>
                  </tr>
                )}
                {events.map((e) => (
                  <tr key={e.id}>
                    <td className="mono">{new Date(e.createdAt).toLocaleString()}</td>
                    <td className="mono">{e.eventType}</td>
                    <td>
                      <span className={`pill ${e.status === 'DeadLetter' ? 'pill-red' : 'pill-amber'}`}>
                        {e.status === 'DeadLetter' ? 'Gave up' : 'Retrying'}
                      </span>
                    </td>
                    <td>{e.attempts}</td>
                    <td style={{ fontSize: 12, maxWidth: 360 }}>{e.lastError || '—'}</td>
                    <td>
                      {e.status === 'DeadLetter' && (
                        <button
                          type="button"
                          className="btn btn-sm"
                          disabled={busyId === e.id}
                          aria-label={`Retry ${e.eventType} from ${new Date(e.createdAt).toLocaleString()}`}
                          onClick={() => void retry(e.id)}
                        >
                          {busyId === e.id ? 'Retrying…' : 'Retry'}
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}
    </div>
  );
};
