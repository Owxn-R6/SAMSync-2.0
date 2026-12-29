import React, { useEffect, useState } from "react";
import { adminApi } from "../api/adminApi";
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';

type Settings = Record<string, number>;

interface HealthScoreState {
  available: boolean;
  settings: Settings;
  defaults: Settings;
}

// KEEP IN STEP with backend/SamSyncOrbit.SharedData/HealthScoreSettings.cs (the API checks the ranges)
const FIELDS: { key: string; label: string }[] = [
  { key: "agedCaseDays", label: "Case counts as ageing after (days)" },
  { key: "spikePercent", label: "Spike: this month vs 90-day average (%)" },
  { key: "spikeMinCases", label: "Spike: at least this many cases" },
  { key: "renewalWindowDays", label: "Renewal due within (days)" },
  { key: "inactiveContactDays", label: "Main contact inactive after (days)" },
  { key: "championQuietDays", label: "Champion or decision maker inactive after (days)" },
  { key: "repeatHotCount", label: "HOT spells in 12 months" },
  { key: "noContactDays", label: "No contact logged for (days)" },
  { key: "scoreDropPoints", label: "ORBIT score down on last week (points)" },
  // Issue #682: the "Licence and Device Anomaly Alerts" rule
  { key: "anomalyHistoryDays", label: "Unusual change: compare with the last (days)" },
  { key: "anomalyMinReadings", label: "Unusual change: fewest earlier readings" },
  { key: "anomalyChangePercent", label: "Unusual change: at least this far from usual (%)" },
  { key: "anomalyMinChange", label: "Unusual change: at least this many devices or licences" },
  { key: "anomalyFreshDays", label: "Unusual change: ignore readings older than (days)" },
  // Issue #549: how much of a renewal's value the forecast counts, by ORBIT's band for the customer
  { key: "renewalWeightGreen", label: "Renewal forecast: ORBIT Green customers (%)" },
  { key: "renewalWeightAmber", label: "Renewal forecast: ORBIT Amber customers (%)" },
  { key: "renewalWeightRed", label: "Renewal forecast: ORBIT Red customers (%)" },
  { key: "renewalWeightUnknown", label: "Renewal forecast: not banded by ORBIT yet (%)" },
];

/** Issue #172: when each customer warning sign shows in SAMSync. There's no score here: the health score is ORBIT's. */
export const HealthScoreCard: React.FC = () => {
  const [state, setState] = useState<HealthScoreState | null>(null);
  const [values, setValues] = useState<Settings>({});
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");

  const load = () =>
    adminApi
      .get<HealthScoreState>("/api/health-score")
      .then((s) => {
        setState(s);
        setValues(s.settings);
      })
      .catch((e: Error) => setError(e.message));

  useEffect(() => {
    void load();
  }, []);

  const save = async (next: Settings) => {
    setSaving(true);
    setError("");
    try {
      await adminApi.put("/api/health-score", next);
      await load();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setSaving(false);
    }
  };

  const changed = state?.available && FIELDS.some((f) => values[f.key] !== state.settings[f.key]);
  useUnsavedWarning(!!changed);
  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header" style={{ marginBottom: 8 }}>
        <h2 className="card-title">Customer warning signs</h2>
      </div>
      <p style={{ margin: "0 0 8px", color: "var(--muted)" }}>
        When Sync shows a warning sign beside a customer's health, and how much of a renewal's value the renewal forecast counts for
        each of ORBIT's bands. The health score itself comes from ORBIT.
      </p>
      {state && !state.available ? (
        <p>Warning sign settings need the PostgreSQL database.</p>
      ) : (
        <>
          <div style={{ display: "grid", gridTemplateColumns: "repeat(auto-fill, minmax(260px, 1fr))", gap: 6, margin: "0 0 8px" }}>
            {FIELDS.map((f) => (
              <label key={f.key} style={{ display: "flex", gap: 8, alignItems: "center", justifyContent: "space-between" }}>
                <span>
                  {f.label}
                  {state && values[f.key] !== state.defaults[f.key] && (
                    <span style={{ color: "var(--muted)", fontSize: 12 }}> (default {state.defaults[f.key]})</span>
                  )}
                </span>
                <input
                  type="number"
                  min={0}
                  value={values[f.key] ?? ""}
                  onChange={(e) => setValues({ ...values, [f.key]: Number(e.target.value) || 0 })}
                  style={{ width: 80 }}
                  disabled={!state}
                />
              </label>
            ))}
          </div>
          <div style={{ display: "flex", gap: 8 }}>
            <button type="button" className="btn btn-primary" disabled={!changed || saving} onClick={() => void save(values)}>
              Save
            </button>
            <button type="button" className="btn" disabled={!state || saving} onClick={() => state && void save(state.defaults)}>
              Reset to defaults
            </button>
          </div>
        </>
      )}
      {error && (
        <p role="alert" style={{ color: "var(--danger, #b91c1c)" }}>
          {error}
        </p>
      )}
    </div>
  );
};
