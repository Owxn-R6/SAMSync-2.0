import { HelpTip } from './HelpTip';
import React, { useState } from 'react';
import { X } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { AutomationRule } from '../types';
import {
  Action, ACTIONS, blankForm, conditionsOf, EVENTS, filterFields, formFromRule, hasRecord, newCondition, offeredActions, parseJson, parseSample, ROLES,
  RuleForm, Schedule, TEMPLATES, toPayload, WEEKDAYS, WORK_TYPES,
} from '../utils/ruleBuilder';
import { ActionFields, NotifyPerson } from './ActionFields';
import { ConditionGroup } from './ConditionGroup';
import { InboundEndpoint } from './InboundEndpoint';
import { Combobox } from './Combobox';

interface Props {
  /** null for a new rule */
  rule: AutomationRule | null;
  onClose: () => void;
  onSaved: () => void;
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

interface PreviewStep {
  action: string;
  summary: string;
  items: string[];
}

const startingForm = (rule: AutomationRule | null): { form: RuleForm; broken: boolean } => {
  if (!rule) return { form: blankForm(), broken: false };
  try {
    return { form: formFromRule(rule), broken: false };
  } catch {
    // Saved JSON the guided view cannot read: open the advanced view on the raw text
    return { form: { ...formFromRule({ ...rule, conditionsJson: '{}', actionsJson: '[]' }) }, broken: true };
  }
};

export const RuleBuilder: React.FC<Props> = ({ rule, onClose, onSaved, onToast }) => {
  const [initial] = useState(() => startingForm(rule));
  const [form, setForm] = useState<RuleForm>(initial.form);
  // The advanced view holds the raw text until it is applied back to the form
  const [json, setJson] = useState<{ conditions: string; actions: string } | null>(
    initial.broken && rule ? { conditions: rule.conditionsJson, actions: rule.actionsJson } : null
  );
  const [preview, setPreview] = useState<PreviewStep[] | null>(null);
  const [busy, setBusy] = useState(false);
  // The sample as typed; it only reaches the rule while it is a JSON object
  const [sampleText, setSampleText] = useState(() => (initial.form.options.sample ? JSON.stringify(initial.form.options.sample, null, 2) : ''));
  const [sampleBad, setSampleBad] = useState(false);
  // Event rules: a case number or record ID to test run against
  const [tryRecord, setTryRecord] = useState('');

  const isBuiltIn = rule?.isBuiltIn ?? false;
  const isEscalation = isBuiltIn && form.jobKey === 'escalations.check';
  const fields = filterFields(form, isBuiltIn);
  const has = (type: string) => form.actions.some((a) => a.type === type);
  const isApi = form.triggerType === 'Api';
  const isEvent = form.triggerType === 'Event';

  const change = (patch: Partial<RuleForm>) => {
    setForm((f) => ({ ...f, ...patch }));
    setPreview(null);
  };
  const schedule = (patch: Partial<Schedule>) => change({ schedule: { ...form.schedule, ...patch } });
  const option = (key: string, value: unknown) => {
    const options = { ...form.options, [key]: value };
    if (value === '' || value === undefined) delete options[key];
    change({ options });
  };
  const action = (index: number, patch: Partial<Action> | null) => {
    const actions = patch ? form.actions.map((a, i) => (i === index ? { ...a, ...patch } : a)) : form.actions.filter((_, i) => i !== index);
    // Nothing left that works on records: the hidden filter would only block saving
    change(filterFields({ ...form, actions }, isBuiltIn).length ? { actions } : { actions, filter: null });
  };

  const sample = (text: string) => {
    setSampleText(text);
    try {
      option('sample', parseSample(text));
      setSampleBad(false);
    } catch {
      setSampleBad(true);
      setPreview(null);
    }
  };
  const trigger = (triggerType: string) => {
    setSampleText('');
    setSampleBad(false);
    // The kinds of rule share no conditions, and each allows its own actions
    const offered = offeredActions({ ...form, triggerType });
    const actions = form.actions.filter((a) => a.type === 'sync_watermark' || offered.includes(a.type));
    change({ triggerType, triggerEventType: triggerType === 'Event' ? Object.keys(EVENTS)[0] : null, actions, options: {}, filter: null });
  };

  /** The payload from whichever view is open, or null after saying what is wrong with the JSON. */
  const payload = () => {
    if (!json && isApi && sampleBad) {
      onToast('The sample payload must be a JSON object.', 'error');
      return null;
    }
    if (!json) return toPayload(form);
    try {
      parseJson(json.conditions, json.actions);
    } catch (err) {
      onToast(err instanceof Error ? err.message : 'The JSON could not be read.', 'error');
      return null;
    }
    return { ...toPayload(form), conditionsJson: json.conditions, actionsJson: json.actions };
  };

  const toggleAdvanced = () => {
    if (!json) {
      setJson({ conditions: JSON.stringify(conditionsOf(form), null, 2), actions: JSON.stringify(form.actions, null, 2) });
      return;
    }
    try {
      const parsed = parseJson(json.conditions, json.actions);
      change(parsed);
      setSampleText(parsed.options.sample ? JSON.stringify(parsed.options.sample, null, 2) : '');
      setSampleBad(false);
      setJson(null);
    } catch (err) {
      onToast(err instanceof Error ? err.message : 'The JSON could not be read.', 'error');
    }
  };

  const send = async (work: () => Promise<void>, failure: string) => {
    setBusy(true);
    try {
      await work();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : failure, 'error');
    } finally {
      setBusy(false);
    }
  };

  const testRun = (e: React.MouseEvent<HTMLButtonElement>) => {
    if (!e.currentTarget.form?.reportValidity()) return;
    const body = payload();
    if (!body) return;
    void send(async () => {
      setPreview(null);
      const query = new URLSearchParams();
      if (rule) query.set('ruleId', rule.id);
      if (isEvent && tryRecord.trim()) query.set('record', tryRecord.trim());
      const res = await adminApi.post<{ steps: PreviewStep[] }>(`/api/automation/rules/test-run${query.toString() ? `?${query}` : ''}`, body);
      setPreview(res.steps ?? []);
    }, 'Test run failed.');
  };

  const save = (e: React.FormEvent) => {
    e.preventDefault();
    const body = payload();
    if (!body) return;
    if (!json && !isBuiltIn && !form.actions.length) {
      onToast('Add at least one action under Then.', 'error');
      return;
    }
    void send(async () => {
      if (rule) await adminApi.put(`/api/automation/rules/${rule.id}`, body);
      else await adminApi.post('/api/automation/rules', body);
      onToast(rule ? 'Saved automation rule' : 'Created automation rule');
      onSaved();
    }, 'Save failed.');
  };

  const s = form.schedule;

  return (
    <div className="modal-backdrop">
      <div className="modal modal-wide" role="dialog" aria-modal="true" aria-labelledby="rule-builder-title">
        <div className="modal-header">
          <h2 id="rule-builder-title">{rule ? 'Edit rule' : 'New rule'}</h2>
          <button type="button" className="btn btn-sm" onClick={onClose} aria-label="Close"><X size={14} /></button>
        </div>
        <form onSubmit={save}>
          {!rule && (
            <div className="field" style={{ marginBottom: 12 }}>
              <label htmlFor="rb-template">Start from a template</label>
              <Combobox
                id="rb-template"
                defaultValue=""
                onChange={(e) => {
                  const template = TEMPLATES.find((t) => t.name === e.target.value);
                  if (!template) return;
                  setJson(null);
                  setSampleText('');
                  setSampleBad(false);
                  change({ ...blankForm(), ...template.form, name: template.name });
                }}
              >
                <option value="">Blank rule</option>
                {TEMPLATES.map((t) => <option key={t.name}>{t.name}</option>)}
              </Combobox>
            </div>
          )}
          <div className="form-grid">
            <div className="field">
              <label htmlFor="rb-name">Rule name</label>
              <input type="text" id="rb-name" required maxLength={120} value={form.name} onChange={(e) => change({ name: e.target.value })} />
            </div>
            <div className="field">
              <label htmlFor="rb-app">App</label>
              <Combobox id="rb-app" value={form.targetApp} onChange={(e) => change({ targetApp: e.target.value })}>
                <option value="samsync">Sync</option>
                <option value="orbit">orbit</option>
              </Combobox>
            </div>
            <div className="field" style={{ gridColumn: '1 / -1' }}>
              <label htmlFor="rb-description">Description</label>
              <input type="text" id="rb-description" value={form.description} onChange={(e) => change({ description: e.target.value })} />
            </div>
          </div>

          <div className="modal-section">
            <h3 className="modal-section-title">When</h3>
            {!isBuiltIn && (
              <div className="field" style={{ marginBottom: 10 }}>
                <label htmlFor="rb-trigger">Starts</label>
                <Combobox id="rb-trigger" value={form.triggerType} onChange={(e) => trigger(e.target.value)}>
                  <option value="Schedule">On a schedule</option>
                  <option value="Event">When something happens in the app</option>
                  <option value="Api">When an API call comes in</option>
                  <option value="Manual">Only when someone runs it</option>
                </Combobox>
              </div>
            )}
            {isApi ? (
              <>
                <div className="field" style={{ marginBottom: 10 }}>
                  <label htmlFor="rb-sample">Sample payload (JSON)</label>
                  <textarea id="rb-sample" className="mono" rows={6} value={sampleText} onChange={(e) => sample(e.target.value)} aria-invalid={sampleBad} aria-describedby="rb-sample-help" />
                  <p id="rb-sample-help" style={{ color: 'var(--muted)' }}>
                    {sampleBad ? 'This is not a JSON object yet. ' : ''}
                    Calls must have these fields with the same types. Its fields can be used under If, and in the notification as {'{{payload.name}}'}. Test run uses these values. Use made-up data.
                  </p>
                </div>
                <InboundEndpoint ruleId={rule?.triggerType === 'Api' ? rule.id : null} onToast={onToast} />
              </>
            ) : isEvent ? (
              <div className="field" style={{ marginBottom: 10 }}>
                <label htmlFor="rb-event">Event</label>
                <Combobox id="rb-event" value={form.triggerEventType ?? ''} onChange={(e) => change({ triggerEventType: e.target.value, filter: null })} aria-describedby="rb-event-help">
                  {Object.entries(EVENTS).map(([type, ev]) => <option key={type} value={type}>{ev.label}</option>)}
                </Combobox>
                <p id="rb-event-help" style={{ color: 'var(--muted)' }}>
                  The rule runs once for each matching record. Its fields can be used under If, and in the notification as {'{{customer}}'} or {'{{owner}}'}. A rule never runs again because of its own changes.
                </p>
              </div>
            ) : form.triggerType === 'Manual' ? (
              <p>The rule runs only when someone presses Run now on the Automation page.</p>
            ) : form.triggerType !== 'Schedule' ? (
              <p>Triggered by: {form.triggerType}. This trigger can't be changed here yet.</p>
            ) : (
              <div className="form-grid">
                <div className="field">
                  <label htmlFor="rb-mode">Schedule</label>
                  <Combobox id="rb-mode" value={s.mode} onChange={(e) => schedule({ mode: e.target.value as Schedule['mode'] })}>
                    <option value="daily">Daily</option>
                    <option value="weekly">Weekly</option>
                    <option value="monthly">Monthly</option>
                    <option value="interval">Every few minutes</option>
                    <option value="cron">Advanced (cron)</option>
                  </Combobox>
                </div>
                {s.mode === 'interval' && (
                  <div className="field">
                    <label htmlFor="rb-minutes">Minutes between runs</label>
                    <input id="rb-minutes" type="number" required min={5} max={43200} value={s.minutes} onChange={(e) => schedule({ minutes: Number(e.target.value) })} />
                  </div>
                )}
                {s.mode === 'weekly' && (
                  <div className="field">
                    <label htmlFor="rb-weekday">Day of the week</label>
                    <Combobox id="rb-weekday" value={s.weekday} onChange={(e) => schedule({ weekday: Number(e.target.value) })}>
                      {WEEKDAYS.map((d, i) => <option key={d} value={i}>{d}</option>)}
                    </Combobox>
                  </div>
                )}
                {s.mode === 'monthly' && (
                  <div className="field">
                    <label htmlFor="rb-monthday">Day of the month</label>
                    <input id="rb-monthday" type="number" required min={1} max={28} value={s.monthDay} onChange={(e) => schedule({ monthDay: Number(e.target.value) })} />
                  </div>
                )}
                {(s.mode === 'daily' || s.mode === 'weekly' || s.mode === 'monthly') && (
                  <div className="field">
                    <label htmlFor="rb-time">Time (UK)</label>
                    <input id="rb-time" type="time" required value={s.time} onChange={(e) => schedule({ time: e.target.value })} />
                  </div>
                )}
                {s.mode === 'cron' && (
                  <div className="field">
                    <label htmlFor="rb-cron">Cron: minute hour day month weekday (UK time)</label>
                    <input type="text" id="rb-cron" className="mono" required value={s.cron} onChange={(e) => schedule({ cron: e.target.value })} />
                  </div>
                )}
              </div>
            )}
            <div className="field" style={{ marginTop: 10 }}>
              <div className="label-row"><label htmlFor="rb-max-runs">Most runs in an hour</label><HelpTip field="maxRuns" /></div>
              <input id="rb-max-runs" type="number" required min={1} max={1000} value={form.maxRunsPerHour} aria-describedby="rb-max-runs-hint" onChange={(e) => change({ maxRunsPerHour: Number(e.target.value) })} />
              <small id="rb-max-runs-hint" style={{ color: 'var(--muted)' }}>Runs over this are skipped, and the first skip each hour shows in the rule's history. Run now is not limited.</small>
            </div>
          </div>

          {!json && (
            <>
              <div className="modal-section">
                <h3 className="modal-section-title">If</h3>
                {isEscalation && (
                  <>
                    <p style={{ color: 'var(--muted)' }}>
                      Working hours before a case with no reply from our team (Sync users and the case's assignment group; customer comments don't count) goes to the Leads (Monday to Friday, 9:00 to 17:30, not bank
                      holidays; a working day is 8.5 hours). HOT customers' cases get half.
                    </p>
                    <div className="form-grid" style={{ marginBottom: 10 }}>
                      {([['p1Hours', 'P1 (hours)', 4], ['p2Hours', 'P2 (hours)', 8.5], ['p3Hours', 'P3 (hours)', 25.5], ['p4Hours', 'P4 (hours)', 25.5]] as const).map(([key, label, fallback]) => (
                        <div className="field" key={key}>
                          <label htmlFor={`rb-${key}`}>{label}</label>
                          <input id={`rb-${key}`} type="number" required min={0.25} max={2000} step={0.25} value={Number(form.options[key] ?? fallback)} onChange={(e) => option(key, Number(e.target.value))} />
                        </div>
                      ))}
                    </div>
                    <div className="field" style={{ marginBottom: 10 }}>
                      <label htmlFor="rb-automatedUsers">Automated ServiceNow users, whose comments are not a response (user names, comma separated)</label>
                      <input id="rb-automatedUsers" type="text" value={(Array.isArray(form.options.automatedUsers) ? form.options.automatedUsers : ['system', 'guest']).join(', ')}
                        onChange={(e) => option('automatedUsers', e.target.value.split(',').map((u) => u.trim()))} />
                      <small style={{ color: 'var(--muted)' }}>The ServiceNow connection's own user is always left out.</small>
                    </div>
                  </>
                )}
                {isBuiltIn && form.jobKey === 'digest.weekly' && (
                  <div className="field" style={{ marginBottom: 10 }}>
                    <label htmlFor="rb-renewalDays">List renewals ending within (days)</label>
                    <input id="rb-renewalDays" type="number" required min={1} max={730} value={Number(form.options.renewalDays ?? 90)} onChange={(e) => option('renewalDays', Number(e.target.value))} />
                  </div>
                )}
                {!fields.length ? (
                  <p style={{ color: 'var(--muted)' }}>{isApi ? 'Paste a sample payload to add conditions on its fields.' : "These actions don't work on records, so there is nothing to filter. The rule always runs."}</p>
                ) : form.filter ? (
                  <ConditionGroup group={form.filter} fields={fields} depth={1} onChange={(filter) => change({ filter })} />
                ) : (
                  <button type="button" className="btn btn-sm" onClick={() => change({ filter: { op: 'and', items: [newCondition(fields[0])] } })}>
                    Only for records that match...
                  </button>
                )}
                {form.filter && has('notify') && !isBuiltIn && !isApi && !isEvent && (
                  <p style={{ color: 'var(--muted)' }}>Conditions filter the records the other actions work on. The notification is always sent.</p>
                )}
              </div>

              <div className="modal-section">
                <h3 className="modal-section-title">Then</h3>
                {isBuiltIn ? (
                  <p>This is a built-in rule, so its actions are fixed.</p>
                ) : (
                  <>
                    {form.actions.map((a, i) => (
                      <div key={i} style={{ marginBottom: 10 }}>
                        <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                          <strong>{ACTIONS[a.type]?.label ?? a.type}</strong>
                          <button type="button" className="btn btn-sm" onClick={() => action(i, null)} aria-label={`Remove action: ${ACTIONS[a.type]?.label ?? a.type}`}><X size={13} /></button>
                        </div>
                        {(a.type === 'notify' || a.type === 'send_email') && (
                          <div className="form-grid">
                            <div className="field">
                              <label htmlFor={`rb-title-${i}`}>{a.type === 'send_email' ? 'Subject' : 'Title'}</label>
                              <input type="text" id={`rb-title-${i}`} maxLength={200} value={String(a.title ?? '')} onChange={(e) => action(i, { title: e.target.value })} />
                            </div>
                            <div className="field">
                              <label htmlFor={`rb-audience-${i}`}>Send to</label>
                              <Combobox id={`rb-audience-${i}`} value={String(a.audience ?? 'roles')} onChange={(e) => action(i, { audience: e.target.value })}>
                                <option value="roles">Chosen roles</option>
                                <option value="all">Everyone</option>
                                <option value="user">A person</option>
                                {hasRecord(form) && <option value="owner">The record&apos;s owner</option>}
                              </Combobox>
                            </div>
                            <div className="field" style={{ gridColumn: '1 / -1' }}>
                              <label htmlFor={`rb-message-${i}`}>Message</label>
                              <input type="text" id={`rb-message-${i}`} maxLength={2000} value={String(a.message ?? '')} onChange={(e) => action(i, { message: e.target.value })} />
                            </div>
                            {a.audience === 'user' && <NotifyPerson action={a} index={i} onChange={(patch) => action(i, patch)} />}
                            {(a.audience ?? 'roles') === 'roles' && (
                              <div style={{ gridColumn: '1 / -1', display: 'flex', gap: 12, flexWrap: 'wrap' }} role="group" aria-label="Roles (none ticked means Admin and Lead)">
                                {ROLES.map((role) => {
                                  const roles = Array.isArray(a.roles) ? (a.roles as string[]) : [];
                                  return (
                                    <label key={role}>
                                      <input type="checkbox" checked={roles.includes(role)} onChange={(e) => action(i, { roles: e.target.checked ? [...roles, role] : roles.filter((r) => r !== role) })} /> {role}
                                    </label>
                                  );
                                })}
                              </div>
                            )}
                          </div>
                        )}
                        <ActionFields action={a} index={i} onChange={(patch) => action(i, patch)} />
                      </div>
                    ))}
                    <Combobox aria-label="Add action" value="" onChange={(e) => e.target.value && change({ actions: [...form.actions, { type: e.target.value }] })}>
                      <option value="">Add an action...</option>
                      {offeredActions(form).filter((type) => !has(type)).map((type) => <option key={type} value={type}>{ACTIONS[type].label}</option>)}
                    </Combobox>
                  </>
                )}
                <div className="form-grid" style={{ marginTop: 10 }}>
                  {has('mark_expired_renewals') && (
                    <label>
                      <input type="checkbox" checked={form.options.includeAccountRollup !== false} onChange={(e) => option('includeAccountRollup', e.target.checked)} /> Also update customer next renewal dates
                    </label>
                  )}
                  {has('project_chaser') && (
                    <label>
                      <input type="checkbox" checked={form.options.onlyChargeable !== false} onChange={(e) => option('onlyChargeable', e.target.checked)} /> Only chase chargeable projects for invoicing
                    </label>
                  )}
                  {has('spawn_tasks') && (
                    <div className="field">
                      <label htmlFor="rb-worktype">Create tasks for work type</label>
                      <Combobox id="rb-worktype" value={String(form.options.workType ?? '')} onChange={(e) => option('workType', e.target.value)}>
                        <option value="">Any</option>
                        {WORK_TYPES.map((w) => <option key={w}>{w}</option>)}
                      </Combobox>
                    </div>
                  )}
                </div>
              </div>
            </>
          )}

          <div className="modal-section">
            <button type="button" className="btn btn-sm" onClick={toggleAdvanced}>{json ? 'Back to the guided view' : 'Advanced JSON'}</button>
            {json && (
              <div className="form-grid" style={{ marginTop: 10 }}>
                <div className="field" style={{ gridColumn: '1 / -1' }}>
                  <label htmlFor="rb-conditions">Conditions (JSON)</label>
                  <textarea id="rb-conditions" className="mono" rows={8} value={json.conditions} onChange={(e) => { setJson({ ...json, conditions: e.target.value }); setPreview(null); }} />
                </div>
                <div className="field" style={{ gridColumn: '1 / -1' }}>
                  <label htmlFor="rb-actions">Actions (JSON)</label>
                  <textarea id="rb-actions" className="mono" rows={8} readOnly={isBuiltIn} value={json.actions} onChange={(e) => { setJson({ ...json, actions: e.target.value }); setPreview(null); }} />
                </div>
              </div>
            )}
          </div>

          {preview && (
            <div className="banner banner-info" role="status" style={{ display: 'block' }}>
              <strong>Test run: nothing was changed.</strong>
              {!preview.length && <p>This rule would do nothing.</p>}
              {preview.map((step, i) => (
                <div key={i}>
                  <p>{step.summary}</p>
                  {step.items.length > 0 && <ul>{step.items.map((item, j) => <li key={j}>{item}</li>)}</ul>}
                </div>
              ))}
            </div>
          )}

          <label style={{ display: 'block', marginTop: 10 }}>
            <input type="checkbox" checked={form.isEnabled} onChange={(e) => change({ isEnabled: e.target.checked })} /> Enabled
          </label>
          {isEvent && (
            <div className="field" style={{ marginTop: 10 }}>
              <label htmlFor="rb-try-record">Test run on a record (optional): case number or record ID</label>
              <input type="text" id="rb-try-record" maxLength={100} value={tryRecord} onChange={(e) => { setTryRecord(e.target.value); setPreview(null); }} />
            </div>
          )}
          <div className="modal-footer">
            <button type="button" className="btn" onClick={onClose}>Cancel</button>
            <button type="button" className="btn" onClick={testRun} disabled={busy}>Test run</button>
            <button type="submit" className="btn btn-primary" disabled={busy}>{rule ? 'Save rule' : 'Create rule'}</button>
          </div>
        </form>
      </div>
    </div>
  );
};
