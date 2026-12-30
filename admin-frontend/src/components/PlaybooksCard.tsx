import React, { useEffect, useState } from "react";
import { adminApi } from "../api/adminApi";
import { Combobox } from "./Combobox";
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';

interface PlaybookTask {
  name: string;
  dueDays: number;
  assignTo: string;
}

export interface Playbook {
  id: string;
  name: string;
  tasks: PlaybookTask[];
}

interface State {
  available: boolean;
  items: Playbook[];
}

/** The account's people a task can go to. KEEP IN STEP with Playbook.Roles in backend/SamSyncOrbit.SharedData/Playbooks.cs. */
const PLAYBOOK_ROLES: [string, string][] = [
  ["SamSupport", "SAM Support owner"],
  ["CjtContact", "CJT contact"],
  ["IntelAnalyst", "Intelligence Analyst"],
  ["L3Escalation", "L3 Escalation"],
];

/**
 * Issue #551: named task sets started on an account from its plan tab in Sync, or by an automation rule's "Start a playbook"
 * action. KEEP IN STEP with Playbook.Validate in backend/SamSyncOrbit.SharedData/Playbooks.cs.
 */
export const PlaybooksCard: React.FC = () => {
  const [state, setState] = useState<State | null>(null);
  const [items, setItems] = useState<Playbook[]>([]);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");

  const load = () =>
    adminApi
      .get<State>("/api/playbooks")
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
      await adminApi.put(
        "/api/playbooks",
        items.map((p) => ({ ...p, name: p.name.trim(), tasks: p.tasks.map((k) => ({ ...k, name: k.name.trim() })) }))
      );
      await load();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setSaving(false);
    }
  };

  const change = (id: string, fields: Partial<Playbook>) => setItems(items.map((p) => (p.id === id ? { ...p, ...fields } : p)));
  const changeTask = (p: Playbook, i: number, fields: Partial<PlaybookTask>) =>
    change(p.id, { tasks: p.tasks.map((k, j) => (j === i ? { ...k, ...fields } : k)) });
  const changed = state?.available && JSON.stringify(items) !== JSON.stringify(state.items);
  useUnsavedWarning(!!changed);
  const newTask = (): PlaybookTask => ({ name: "", dueDays: 0, assignTo: "SamSupport" });
  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header" style={{ marginBottom: 8 }}>
        <h2 className="card-title">Playbooks</h2>
      </div>
      <p style={{ margin: "0 0 8px", color: "var(--muted)" }}>
        Task sets someone can start on a customer from its Plan tab in Sync, or an automation rule can start. Each task is due its
        days after the start and goes to that person on the customer, or to its SAM Support owner when there isn't one. A playbook
        can't start again on a customer until its tasks are done.
      </p>
      {state && !state.available ? (
        <p>Playbooks need the PostgreSQL database.</p>
      ) : (
        <>
          {items.map((p) => (
            <fieldset key={p.id} style={{ minWidth: 0, marginBottom: 12 }}>
              <legend>
                <input aria-label="Playbook name" placeholder="Playbook name" value={p.name} maxLength={100} onChange={(e) => change(p.id, { name: e.target.value })} />{" "}
                <button type="button" className="btn" onClick={() => setItems(items.filter((x) => x.id !== p.id))}>
                  Remove playbook
                </button>
              </legend>
              <div className="table-wrap" tabIndex={0} role="region" aria-label="Playbook steps">
                <table>
                  <thead>
                    <tr>
                      <th scope="col">Task</th>
                      <th scope="col">Due (days after start)</th>
                      <th scope="col">Assign to</th>
                      <th scope="col">Actions</th>
                    </tr>
                  </thead>
                  <tbody>
                    {p.tasks.map((k, i) => (
                      <tr key={i}>
                        <td>
                          <input aria-label={`Task ${i + 1} name`} value={k.name} maxLength={200} onChange={(e) => changeTask(p, i, { name: e.target.value })} />
                        </td>
                        <td>
                          <input type="number" aria-label={`Task ${i + 1} due days`} min={0} max={365} value={k.dueDays}
                            onChange={(e) => changeTask(p, i, { dueDays: Math.trunc(Number(e.target.value)) || 0 })} style={{ width: 80 }} />
                        </td>
                        <td>
                          <Combobox aria-label={`Task ${i + 1} assign to`} value={k.assignTo} onChange={(e) => changeTask(p, i, { assignTo: e.target.value })}>
                            {PLAYBOOK_ROLES.map(([value, label]) => (
                              <option key={value} value={value}>
                                {label}
                              </option>
                            ))}
                          </Combobox>
                        </td>
                        <td>
                          <button type="button" className="btn" onClick={() => change(p.id, { tasks: p.tasks.filter((_, j) => j !== i) })}>
                            Remove
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <button type="button" className="btn" onClick={() => change(p.id, { tasks: [...p.tasks, newTask()] })}>
                Add task
              </button>
            </fieldset>
          ))}
          <div style={{ display: "flex", gap: 8 }}>
            <button type="button" className="btn" disabled={!state || saving}
              onClick={() => setItems([...items, { id: crypto.randomUUID(), name: "", tasks: [newTask()] }])}>
              Add playbook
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
