import React, { useEffect, useState } from "react";
import { adminApi } from "../api/adminApi";
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';

interface Policy {
  id: string;
  name: string;
  p1Hours: number;
  p2Hours: number;
  p3Hours: number;
  p4Hours: number;
}

type HourKey = "p1Hours" | "p2Hours" | "p3Hours" | "p4Hours";
const HOURS: { key: HourKey; label: string }[] = [
  { key: "p1Hours", label: "P1" },
  { key: "p2Hours", label: "P2" },
  { key: "p3Hours", label: "P3" },
  { key: "p4Hours", label: "P4" },
];

interface State {
  available: boolean;
  items: Policy[];
  defaults: Record<HourKey, number>;
}

/**
 * Issue #547: named escalation limits a managed service customer's contract can pick on the customer's page in Sync.
 * KEEP IN STEP with SlaPolicy.Validate in backend/SamSyncOrbit.SharedData/ContractSettings.cs (the API checks the ranges).
 */
export const SlaPoliciesCard: React.FC = () => {
  const [state, setState] = useState<State | null>(null);
  const [items, setItems] = useState<Policy[]>([]);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");

  const load = () =>
    adminApi
      .get<State>("/api/sla-policies")
      .then((s) => {
        setState(s);
        setItems(s.items);
      })
      .catch((e: Error) => setError(e.message));

  useEffect(() => {
    void load();
  }, []);

  const save = async () => {
    setSaving(true);
    setError("");
    try {
      await adminApi.put("/api/sla-policies", items.map((p) => ({ ...p, name: p.name.trim() })));
      await load();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setSaving(false);
    }
  };

  const change = (id: string, fields: Partial<Policy>) => setItems(items.map((p) => (p.id === id ? { ...p, ...fields } : p)));
  const changed = state?.available && JSON.stringify(items) !== JSON.stringify(state.items);
  useUnsavedWarning(!!changed);
  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header" style={{ marginBottom: 8 }}>
        <h2 className="card-title">SLA policies</h2>
      </div>
      <p style={{ margin: "0 0 8px", color: "var(--muted)" }}>
        Escalation limits in working hours by case priority. A managed service customer can be given one on its page in Sync;
        every other customer uses the Case Response Escalation rule's limits. HOT customers get half.
      </p>
      {state && !state.available ? (
        <p>SLA policies need the PostgreSQL database.</p>
      ) : (
        <>
          {items.length > 0 && (
            <div className="table-wrap" tabIndex={0} role="region" aria-label="SLA policies">
              <table style={{ marginBottom: 8 }}>
                <thead>
                  <tr>
                    <th scope="col">Name</th>
                    {HOURS.map((h) => (
                      <th key={h.key} scope="col">
                        {h.label} hours
                      </th>
                    ))}
                    <th scope="col">Actions</th>
                  </tr>
                </thead>
                <tbody>
                  {items.map((p) => (
                    <tr key={p.id}>
                      <td>
                        <input aria-label="Policy name" value={p.name} maxLength={100} onChange={(e) => change(p.id, { name: e.target.value })} />
                      </td>
                      {HOURS.map((h) => (
                        <td key={h.key}>
                          <input
                            type="number"
                            aria-label={`${p.name || "Policy"} ${h.label} hours`}
                            min={0.25}
                            step={0.25}
                            value={p[h.key]}
                            onChange={(e) => change(p.id, { [h.key]: Number(e.target.value) || 0 })}
                            style={{ width: 80 }}
                          />
                        </td>
                      ))}
                      <td>
                        <button type="button" className="btn" onClick={() => setItems(items.filter((x) => x.id !== p.id))}>
                          Remove
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          <div style={{ display: "flex", gap: 8 }}>
            <button
              type="button"
              className="btn"
              disabled={!state || saving}
              onClick={() => state && setItems([...items, { id: crypto.randomUUID(), name: "", p1Hours: state.defaults.p1Hours, p2Hours: state.defaults.p2Hours, p3Hours: state.defaults.p3Hours, p4Hours: state.defaults.p4Hours }])}
            >
              Add policy
            </button>
            <button type="button" className="btn btn-primary" disabled={!changed || saving} onClick={() => void save()}>
              Save
            </button>
          </div>
        </>
      )}
      {error && (
        <p role="alert" style={{ color: "var(--red-fg)" }}>
          {error}
        </p>
      )}
    </div>
  );
};
