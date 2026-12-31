import React, { useEffect, useState } from "react";
import { adminApi } from "../api/adminApi";
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';

interface TemplateTask {
  name: string;
  estimatedHours: number;
  dueDays: number;
}

interface Template {
  id: string;
  name: string;
  tasks: TemplateTask[];
}

interface State {
  available: boolean;
  items: Template[];
}

/**
 * Issue #547: task lists for consultancy offerings. Picking one when creating a project in Sync adds its tasks, each booked its
 * due days after the project. KEEP IN STEP with ProjectTemplate.Validate in backend/SamSyncOrbit.SharedData/ContractSettings.cs.
 */
export const ProjectTemplatesCard: React.FC = () => {
  const [state, setState] = useState<State | null>(null);
  const [items, setItems] = useState<Template[]>([]);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");

  const load = () =>
    adminApi
      .get<State>("/api/project-templates")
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
        "/api/project-templates",
        items.map((t) => ({ ...t, name: t.name.trim(), tasks: t.tasks.map((k) => ({ ...k, name: k.name.trim() })) }))
      );
      await load();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setSaving(false);
    }
  };

  const change = (id: string, fields: Partial<Template>) => setItems(items.map((t) => (t.id === id ? { ...t, ...fields } : t)));
  const changeTask = (t: Template, i: number, fields: Partial<TemplateTask>) =>
    change(t.id, { tasks: t.tasks.map((k, j) => (j === i ? { ...k, ...fields } : k)) });
  const changed = state?.available && JSON.stringify(items) !== JSON.stringify(state.items);
  useUnsavedWarning(!!changed);
  const newTask = (): TemplateTask => ({ name: "", estimatedHours: 4, dueDays: 0 });
  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header" style={{ marginBottom: 8 }}>
        <h2 className="card-title">Consultancy project templates</h2>
      </div>
      <p style={{ margin: "0 0 8px", color: "var(--muted)" }}>
        Task lists offered when someone creates a consultancy project in Sync. Each task is booked its due days after the
        project's booked date and assigned to the project's consultant.
      </p>
      {state && !state.available ? (
        <p>Project templates need the PostgreSQL database.</p>
      ) : (
        <>
          {items.map((t) => (
            <fieldset key={t.id} style={{ minWidth: 0, marginBottom: 12 }}>
              <legend>
                <input aria-label="Template name" placeholder="Template name" value={t.name} maxLength={100} onChange={(e) => change(t.id, { name: e.target.value })} />{" "}
                <button type="button" className="btn" onClick={() => setItems(items.filter((x) => x.id !== t.id))}>
                  Remove template
                </button>
              </legend>
              <div className="table-wrap" tabIndex={0} role="region" aria-label="Template tasks">
                <table>
                  <thead>
                    <tr>
                      <th scope="col">Task</th>
                      <th scope="col">Hours</th>
                      <th scope="col">Due (days after booking)</th>
                      <th scope="col">Actions</th>
                    </tr>
                  </thead>
                  <tbody>
                    {t.tasks.map((k, i) => (
                      <tr key={i}>
                        <td>
                          <input aria-label={`Task ${i + 1} name`} value={k.name} maxLength={200} onChange={(e) => changeTask(t, i, { name: e.target.value })} />
                        </td>
                        <td>
                          <input type="number" aria-label={`Task ${i + 1} hours`} min={0} max={1000} value={k.estimatedHours}
                            onChange={(e) => changeTask(t, i, { estimatedHours: Math.trunc(Number(e.target.value)) || 0 })} style={{ width: 80 }} />
                        </td>
                        <td>
                          <input type="number" aria-label={`Task ${i + 1} due days`} min={0} max={730} value={k.dueDays}
                            onChange={(e) => changeTask(t, i, { dueDays: Math.trunc(Number(e.target.value)) || 0 })} style={{ width: 80 }} />
                        </td>
                        <td>
                          <button type="button" className="btn" onClick={() => change(t.id, { tasks: t.tasks.filter((_, j) => j !== i) })}>
                            Remove
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <button type="button" className="btn" onClick={() => change(t.id, { tasks: [...t.tasks, newTask()] })}>
                Add task
              </button>
            </fieldset>
          ))}
          <div style={{ display: "flex", gap: 8 }}>
            <button type="button" className="btn" disabled={!state || saving}
              onClick={() => setItems([...items, { id: crypto.randomUUID(), name: "", tasks: [newTask()] }])}>
              Add template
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
