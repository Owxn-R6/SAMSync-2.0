import React, { useCallback, useEffect, useState } from "react";
import { apiJson } from "../api/client";
import { useReconnectCount } from "../api/connection";
import { useRole } from "../auth/RoleContext";
import { useToast } from "../context/ToastContext";
import { Combobox } from "./Combobox";
import { formatDate } from '../utils/localDate';

// Issue #552: GET /api/contract-hours/{accountId}
export interface ContractHoursData {
  canEnter: boolean;
  canManage: boolean;
  contract: {
    hoursPerPeriod: number;
    periodMonths: number;
    periodStart: string;
  } | null;
  balance: {
    periodStart: string;
    periodEnd: string;
    hours: number;
    used: number;
    remaining: number;
    remainingPercent: number;
  } | null;
  burndown: { date: string; remaining: number }[];
  entries: {
    id: string;
    date: string;
    hours: number;
    note?: string | null;
    userName?: string | null;
    projectId?: string | null;
    projectName?: string | null;
    taskId?: string | null;
    taskName?: string | null;
    canEdit: boolean;
  }[];
  projects: {
    id: string;
    name: string;
    estimatedHours: number;
    loggedHours: number;
  }[];
  tasks: { id: string; name: string; projectId?: string | null }[];
}

const today = () => new Date().toISOString().slice(0, 10);
const emptyEntry = () => ({
  id: "",
  date: today(),
  hours: "",
  projectId: "",
  taskId: "",
  note: "",
});
const day = (iso: string) => Date.parse(`${iso}T00:00:00Z`);
const lastDay = (end: string) =>
  new Date(day(end) - 86400000).toISOString().slice(0, 10);

/** What's left over the period (solid) against an even burn to zero by its end (dashed). */
function BurnDown({ data }: { data: ContractHoursData }) {
  const b = data.balance!;
  const [w, h, pad] = [480, 140, 6];
  const start = day(b.periodStart);
  const span = Math.max(day(b.periodEnd) - start, 1);
  const top = Math.max(b.hours, ...data.burndown.map((p) => p.remaining));
  const bottom = Math.min(0, ...data.burndown.map((p) => p.remaining));
  const x = (iso: string) => pad + ((day(iso) - start) / span) * (w - 2 * pad);
  const y = (v: number) =>
    pad + ((top - v) / Math.max(top - bottom, 1)) * (h - 2 * pad);
  // Steps: the balance holds until the next day with time on it
  const points = data.burndown.flatMap((p, i) =>
    i === 0
      ? [[x(p.date), y(p.remaining)]]
      : [
          [x(p.date), y(data.burndown[i - 1].remaining)],
          [x(p.date), y(p.remaining)],
        ],
  );
  return (
    <svg
      viewBox={`0 0 ${w} ${h}`}
      style={{ width: "100%", maxWidth: w, height: "auto", display: "block" }}
      role="img"
      aria-label={`Burn-down: ${b.remaining} of ${b.hours} hours left, period ends ${formatDate(lastDay(b.periodEnd))}`}
    >
      <line x1={pad} x2={w - pad} y1={y(0)} y2={y(0)} stroke="var(--border)" />
      <line
        x1={x(b.periodStart)}
        y1={y(b.hours)}
        x2={w - pad}
        y2={y(0)}
        stroke="var(--muted)"
        strokeDasharray="4 4"
      />
      <polyline
        points={points.map((p) => p.join(",")).join(" ")}
        fill="none"
        stroke="var(--accent-secondary)"
        strokeWidth={2}
      />
    </svg>
  );
}

/**
 * Issue #552: the account's contracted hours for this period, the time spent against them and a burn-down. The roles that edit
 * consultancy tasks enter their own time; Admin and Lead set the contract and change anyone's. The API checks all of it.
 */
export const ContractHoursCard: React.FC<{ accountId: string }> = ({
  accountId,
}) => {
  const { role } = useRole();
  const { showToast } = useToast();
  const [data, setData] = useState<ContractHoursData | null>(null);
  const [error, setError] = useState("");
  const [saving, setSaving] = useState(false);
  const [entry, setEntry] = useState(emptyEntry);
  const [contract, setContract] = useState<{
    hours: string;
    months: string;
    start: string;
  } | null>(null);

  const base = `/contract-hours/${encodeURIComponent(accountId)}`;
  const load = useCallback(
    () =>
      apiJson<ContractHoursData>(base, role)
        .then(setData)
        .catch(() => setError("Couldn't load the contract hours.")),
    [base, role],
  );
  const reconnects = useReconnectCount();
  useEffect(() => {
    void load();
  }, [load, reconnects]);

  const send = async (
    path: string,
    method: "POST" | "PUT" | "DELETE",
    body: object | undefined,
    done: string,
  ) => {
    if (saving) return false;
    setSaving(true);
    setError("");
    try {
      setData(
        await apiJson<ContractHoursData>(`${base}${path}`, role, {
          method,
          body,
        }),
      );
      showToast(done);
      return true;
    } catch (err) {
      setError(err instanceof Error ? err.message : "That didn\u2019t save.");
      return false;
    } finally {
      setSaving(false);
    }
  };

  const saveEntry = async (e: React.FormEvent) => {
    e.preventDefault();
    const body = {
      date: entry.date,
      hours: Number(entry.hours),
      note: entry.note,
      projectId: entry.projectId || null,
      taskId: entry.taskId || null,
    };
    const ok = entry.id
      ? await send(`/entries/${entry.id}`, "PUT", body, "Time updated")
      : await send("/entries", "POST", body, "Time added");
    if (ok) setEntry(emptyEntry());
  };

  const saveContract = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!contract) return;
    const body = {
      hoursPerPeriod: Number(contract.hours),
      periodMonths: Number(contract.months),
      periodStart: contract.start,
    };
    if (await send("/contract", "PUT", body, "Contract hours saved"))
      setContract(null);
  };

  const b = data?.balance;
  const tasks =
    data?.tasks.filter(
      (t) => !entry.projectId || t.projectId === entry.projectId,
    ) ?? [];
  const periods: Record<number, string> = {
    1: "Monthly",
    3: "Quarterly",
    6: "Every 6 months",
    12: "Yearly",
  };

  return (
    <div className="card">
      <div className="card-header">
        <h3>Contract hours</h3>
        {data?.canManage && !contract && (
          <button
            type="button"
            className="btn btn-ghost btn-sm"
            onClick={() =>
              setContract({
                hours: String(data.contract?.hoursPerPeriod ?? ""),
                months: String(data.contract?.periodMonths ?? 12),
                start: data.contract?.periodStart ?? today(),
              })
            }
          >
            {data.contract ? "Change contract" : "Set contract hours"}
          </button>
        )}
      </div>
      <div className="card-body" style={{ display: "grid", gap: 12 }}>
        {error && (
          <div className="alert-error" role="alert">
            {error}
          </div>
        )}

        {contract && (
          <form
            onSubmit={(e) => void saveContract(e)}
            style={{
              display: "flex",
              gap: 8,
              alignItems: "flex-end",
              flexWrap: "wrap",
            }}
          >
            <div className="form-group" style={{ margin: 0 }}>
              <label htmlFor="contract-hours">Hours per period</label>
              <input
                id="contract-hours"
                className="input"
                type="number"
                min="0.25"
                step="0.25"
                required
                value={contract.hours}
                onChange={(e) =>
                  setContract({ ...contract, hours: e.target.value })
                }
              />
            </div>
            <div className="form-group" style={{ margin: 0 }}>
              <label htmlFor="contract-period">Period</label>
              <Combobox
                id="contract-period"
                className="select"
                value={contract.months}
                onChange={(e) =>
                  setContract({ ...contract, months: e.target.value })
                }
              >
                {Object.entries(periods).map(([m, label]) => (
                  <option key={m} value={m}>
                    {label}
                  </option>
                ))}
              </Combobox>
            </div>
            <div className="form-group" style={{ margin: 0 }}>
              <label htmlFor="contract-start">First period starts</label>
              <input
                id="contract-start"
                className="input"
                type="date"
                required
                value={contract.start}
                onChange={(e) =>
                  setContract({ ...contract, start: e.target.value })
                }
              />
            </div>
            <button type="submit" className="btn btn-primary" disabled={saving}>
              Save
            </button>
            {data?.contract && (
              <button
                type="button"
                className="btn btn-ghost"
                disabled={saving}
                onClick={() =>
                  void send(
                    "/contract",
                    "DELETE",
                    undefined,
                    "Contract hours removed",
                  ).then((ok) => ok && setContract(null))
                }
              >
                Remove contract
              </button>
            )}
            <button
              type="button"
              className="btn btn-ghost"
              onClick={() => setContract(null)}
            >
              Cancel
            </button>
          </form>
        )}

        {data && !b && (
          <span style={{ color: "var(--muted)" }}>
            No contracted hours set for this customer. Time entered still shows
            below.
          </span>
        )}
        {b && (
          <div>
            <div
              style={{
                display: "flex",
                justifyContent: "space-between",
                gap: 8,
                flexWrap: "wrap",
              }}
            >
              <strong>
                {b.remaining} of {b.hours} hours left
              </strong>
              <span
                className={`badge ${b.remaining <= 0 ? "badge-red" : b.remainingPercent < 20 ? "badge-amber" : "badge-green"}`}
              >
                {b.remainingPercent}% left
              </span>
            </div>
            <div style={{ fontSize: 12.5, color: "var(--muted)" }}>
              {b.used} used,{" "}
              {periods[data.contract!.periodMonths].toLowerCase()} period{" "}
              {formatDate(b.periodStart)} to {formatDate(lastDay(b.periodEnd))}. Unused hours
              don&rsquo;t carry over.
            </div>
            <BurnDown data={data} />
          </div>
        )}

        {data?.canEnter && (
          <form
            onSubmit={(e) => void saveEntry(e)}
            style={{
              display: "flex",
              gap: 8,
              alignItems: "flex-end",
              flexWrap: "wrap",
            }}
          >
            <div className="form-group" style={{ margin: 0 }}>
              <label htmlFor="time-date">Date</label>
              <input
                id="time-date"
                className="input"
                type="date"
                required
                max={today()}
                value={entry.date}
                onChange={(e) => setEntry({ ...entry, date: e.target.value })}
              />
            </div>
            <div className="form-group" style={{ margin: 0, width: 90 }}>
              <label htmlFor="time-hours">Hours</label>
              <input
                id="time-hours"
                className="input"
                type="number"
                min="0.25"
                max="24"
                step="0.25"
                required
                value={entry.hours}
                onChange={(e) => setEntry({ ...entry, hours: e.target.value })}
              />
            </div>
            <div className="form-group" style={{ margin: 0 }}>
              <label htmlFor="time-project">Project (optional)</label>
              <Combobox
                id="time-project"
                className="select"
                value={entry.projectId}
                onChange={(e) =>
                  setEntry({ ...entry, projectId: e.target.value, taskId: "" })
                }
              >
                <option value="">None</option>
                {data.projects.map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.name}
                  </option>
                ))}
              </Combobox>
            </div>
            <div className="form-group" style={{ margin: 0 }}>
              <label htmlFor="time-task">Task (optional)</label>
              <Combobox
                id="time-task"
                className="select"
                value={entry.taskId}
                onChange={(e) => setEntry({ ...entry, taskId: e.target.value })}
              >
                <option value="">None</option>
                {tasks.map((t) => (
                  <option key={t.id} value={t.id}>
                    {t.name}
                  </option>
                ))}
              </Combobox>
            </div>
            <div
              className="form-group"
              style={{ margin: 0, flex: 1, minWidth: 160 }}
            >
              <label htmlFor="time-note">Note</label>
              <input
                id="time-note"
                className="input"
                maxLength={1000}
                value={entry.note}
                onChange={(e) => setEntry({ ...entry, note: e.target.value })}
              />
            </div>
            <button type="submit" className="btn btn-primary" disabled={saving}>
              {entry.id ? "Save time" : "Add time"}
            </button>
            {entry.id && (
              <button
                type="button"
                className="btn btn-ghost"
                onClick={() => setEntry(emptyEntry())}
              >
                Cancel
              </button>
            )}
          </form>
        )}

        {data && data.entries.length > 0 && (
          <table className="data-table">
            <thead>
              <tr>
                <th>Date</th>
                <th>Who</th>
                <th>Hours</th>
                <th>For</th>
                <th>Note</th>
                <th>
                  <span className="sr-only">Actions</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {data.entries.map((t) => (
                <tr key={t.id}>
                  <td>{formatDate(t.date)}</td>
                  <td>{t.userName ?? "Unknown"}</td>
                  <td>{t.hours}</td>
                  <td>
                    {[t.projectName, t.taskName].filter(Boolean).join(": ")}
                  </td>
                  <td>{t.note}</td>
                  <td style={{ whiteSpace: "nowrap" }}>
                    {t.canEdit && (
                      <>
                        <button
                          type="button"
                          className="btn btn-ghost btn-sm"
                          aria-label={`Edit ${t.hours} hours on ${formatDate(t.date)}`}
                          onClick={() =>
                            setEntry({
                              id: t.id,
                              date: t.date,
                              hours: String(t.hours),
                              projectId: t.projectId ?? "",
                              taskId: t.taskId ?? "",
                              note: t.note ?? "",
                            })
                          }
                        >
                          Edit
                        </button>
                        {/* CJT never delete (owner rule); the API refuses it too */}
                        {role !== "CJT" && (
                          <button
                            type="button"
                            className="btn btn-ghost btn-sm"
                            style={{ marginLeft: 4 }}
                            disabled={saving}
                            aria-label={`Remove ${t.hours} hours on ${formatDate(t.date)}`}
                            onClick={() =>
                              void send(
                                `/entries/${t.id}`,
                                "DELETE",
                                undefined,
                                "Time removed",
                              )
                            }
                          >
                            Remove
                          </button>
                        )}
                      </>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}

        {data &&
          data.projects.some(
            (p) => p.loggedHours > 0 || p.estimatedHours > 0,
          ) && (
            <div style={{ fontSize: 12.5, color: "var(--muted)" }}>
              {data.projects
                .filter((p) => p.loggedHours > 0 || p.estimatedHours > 0)
                .map(
                  (p) =>
                    `${p.name}: ${p.loggedHours} of ${p.estimatedHours} estimated hours logged`,
                )
                .join(" \u2022 ")}
            </div>
          )}
      </div>
    </div>
  );
};
