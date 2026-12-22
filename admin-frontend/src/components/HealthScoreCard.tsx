import React, { useEffect, useState } from "react";
import { adminApi } from "../api/adminApi";

type Settings = Record<string, number>;

interface HealthScoreState {
  available: boolean;
  settings: Settings;
  defaults: Settings;
}

// KEEP IN STEP with backend/SamSyncOrbit.SharedData/HealthScoreSettings.cs (the API checks the ranges)
const FIELDS: { key: string; label: string; group: string }[] = [
  { key: "agedCaseDays", label: "Case counts as ageing after (days)", group: "Thresholds" },
  { key: "spikePercent", label: "Spike: this month vs 90-day average (%)", group: "Thresholds" },
  { key: "spikeMinCases", label: "Spike: at least this many cases", group: "Thresholds" },
  { key: "renewalWindowDays", label: "Renewal due within (days)", group: "Thresholds" },
  { key: "inactiveContactDays", label: "Main contact inactive after (days)", group: "Thresholds" },
  { key: "repeatHotCount", label: "HOT spells in 12 months", group: "Thresholds" },
  { key: "weightHighPriorityCases", label: "Open P1/P2 cases", group: "Points taken off" },
  { key: "weightAgedCases", label: "Ageing cases", group: "Points taken off" },
  { key: "weightCaseSpike", label: "Case spike", group: "Points taken off" },
  { key: "weightRenewalNoNotice", label: "Renewal due, no notice served", group: "Points taken off" },
  { key: "weightInactiveContact", label: "Main contact inactive", group: "Points taken off" },
  { key: "weightCurrentlyHot", label: "Currently HOT", group: "Points taken off" },
  { key: "weightRepeatHot", label: "HOT repeatedly", group: "Points taken off" },
  { key: "amberBelow", label: "Amber below score", group: "Bands" },
  { key: "redBelow", label: "Red below score", group: "Bands" },
];

/** Issue #172: the customer health score's thresholds and weights. Each score starts at 100. */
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
  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header" style={{ marginBottom: 8 }}>
        <h2 className="card-title">Customer health score</h2>
      </div>
      {state && !state.available ? (
        <p>Health score settings need the PostgreSQL database.</p>
      ) : (
        <>
          {["Thresholds", "Points taken off", "Bands"].map((group) => (
            <fieldset key={group} style={{ border: 0, padding: 0, margin: "0 0 8px" }}>
              <legend style={{ fontWeight: 600, marginBottom: 4 }}>{group}</legend>
              <div style={{ display: "grid", gridTemplateColumns: "repeat(auto-fill, minmax(260px, 1fr))", gap: 6 }}>
                {FIELDS.filter((f) => f.group === group).map((f) => (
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
            </fieldset>
          ))}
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
