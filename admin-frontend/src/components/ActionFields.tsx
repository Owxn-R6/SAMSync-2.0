import React, { useEffect, useState } from 'react';
import { adminApi } from '../api/adminApi';
import { AdminUser, PlatformConnection } from '../types';
import { Action, CASE_FIELDS } from '../utils/ruleBuilder';
import { Combobox } from './Combobox';
import type { Playbook } from './PlaybooksCard';

interface Props {
  action: Action;
  index: number;
  onChange: (patch: Partial<Action>) => void;
}

let users: Promise<AdminUser[]> | null = null;
// One request per page load, shared by every action that picks a person
const loadUsers = () => (users ??= adminApi.get<AdminUser[]>('/api/users').catch(() => { users = null; return []; }));

let playbooks: Promise<Playbook[]> | null = null;
const loadPlaybooks = () => (playbooks ??= adminApi.get<{ items: Playbook[] }>('/api/playbooks')
  .then((res) => res.items ?? [])
  .catch(() => { playbooks = null; return []; }));

let hooks: Promise<PlatformConnection[]> | null = null;
const loadHooks = () => (hooks ??= adminApi.get<{ connections: PlatformConnection[] }>('/api/connections')
  .then((res) => (res.connections ?? []).filter((c) => c.platformType === 'OutgoingWebhook'))
  .catch(() => { hooks = null; return []; }));

const usePlaybooks = (needed: boolean) => {
  const [list, setList] = useState<Playbook[]>([]);
  useEffect(() => {
    if (!needed) return;
    let live = true;
    void loadPlaybooks().then((found) => live && setList(found));
    return () => { live = false; };
  }, [needed]);
  return list;
};

const useHooks = (needed: boolean) => {
  const [list, setList] = useState<PlatformConnection[]>([]);
  useEffect(() => {
    if (!needed) return;
    let live = true;
    void loadHooks().then((found) => live && setList(found));
    return () => { live = false; };
  }, [needed]);
  return list;
};

const usePeople = (needed: boolean) => {
  const [people, setPeople] = useState<AdminUser[]>([]);
  useEffect(() => {
    if (!needed) return;
    let live = true;
    void loadUsers().then((list) => live && setPeople(list));
    return () => { live = false; };
  }, [needed]);
  return people;
};

const PersonSelect: React.FC<{ id: string; value: string; people: AdminUser[]; onChange: (id: string) => void; children?: React.ReactNode }> = ({ id, value, people, onChange, children }) => (
  <Combobox id={id} required value={value} onChange={(e) => onChange(e.target.value)}>
    {children ?? <option value="">Pick a person...</option>}
    {people.map((u) => <option key={u.id} value={u.id}>{u.fullName}</option>)}
  </Combobox>
);

/** The settings of the in-app record actions (issue #292). */
export const ActionFields: React.FC<Props> = ({ action: a, index: i, onChange }) => {
  const text = (key: string) => String(a[key] ?? '');
  const field = CASE_FIELDS[text('field')];
  const people = usePeople(a.type === 'create_task' || (a.type === 'set_field' && !!field && !field.options));
  const webhooks = useHooks(a.type === 'call_webhook');
  const playbookList = usePlaybooks(a.type === 'start_playbook');

  switch (a.type) {
    case 'create_task':
      return (
        <div className="form-grid">
          <div className="field">
            <label htmlFor={`rb-task-${i}`}>Task title</label>
            <input type="text" id={`rb-task-${i}`} required maxLength={200} value={text('title')} onChange={(e) => onChange({ title: e.target.value })} />
          </div>
          <div className="field">
            <label htmlFor={`rb-assign-${i}`}>Assign to</label>
            <PersonSelect id={`rb-assign-${i}`} value={text('assignTo') || 'owner'} people={people} onChange={(assignTo) => onChange({ assignTo })}>
              <option value="owner">The record&apos;s owner</option>
            </PersonSelect>
          </div>
        </div>
      );
    case 'set_field':
      return (
        <div className="form-grid">
          <div className="field">
            <label htmlFor={`rb-field-${i}`}>Field</label>
            <Combobox id={`rb-field-${i}`} required value={text('field')} onChange={(e) => onChange({ field: e.target.value, value: CASE_FIELDS[e.target.value]?.options?.[0] ?? '' })}>
              <option value="">Pick a field...</option>
              {Object.entries(CASE_FIELDS).map(([key, f]) => <option key={key} value={key}>{f.label}</option>)}
            </Combobox>
          </div>
          {field && (
            <div className="field">
              <label htmlFor={`rb-value-${i}`}>New value</label>
              {field.options ? (
                <Combobox id={`rb-value-${i}`} value={text('value')} onChange={(e) => onChange({ value: e.target.value })}>
                  {field.options.map((o) => <option key={o}>{o}</option>)}
                </Combobox>
              ) : (
                <PersonSelect id={`rb-value-${i}`} value={text('value')} people={people} onChange={(value) => onChange({ value })} />
              )}
            </div>
          )}
        </div>
      );
    case 'call_webhook':
      return (
        <div className="form-grid">
          <div className="field">
            <label htmlFor={`rb-hook-${i}`}>Webhook connection</label>
            <Combobox id={`rb-hook-${i}`} required value={text('connectionId')} onChange={(e) => onChange({ connectionId: e.target.value })}>
              <option value="">{webhooks.length ? 'Pick a connection...' : 'Add an outgoing webhook under Connections first'}</option>
              {webhooks.map((c) => <option key={c.id} value={c.id} disabled={!c.isEnabled}>{c.displayName}{c.isEnabled ? '' : ' (switched off)'}</option>)}
            </Combobox>
          </div>
          <div className="field">
            <label htmlFor={`rb-hookmsg-${i}`}>Message sent with the call</label>
            <input type="text" id={`rb-hookmsg-${i}`} maxLength={2000} value={text('message')} onChange={(e) => onChange({ message: e.target.value })} />
          </div>
        </div>
      );
    case 'servicenow_case':
      return (
        <div className="form-grid">
          {/* Owner decision (#21): the request waits on the not sent list; nothing is sent to ServiceNow */}
          <p style={{ gridColumn: '1 / -1', color: 'var(--muted)' }}>The request goes on the not sent list for the record&apos;s customer. Nothing is sent to ServiceNow.</p>
          <div className="field">
            <label htmlFor={`rb-sn-title-${i}`}>Short description</label>
            <input type="text" id={`rb-sn-title-${i}`} required maxLength={160} value={text('title')} onChange={(e) => onChange({ title: e.target.value })} />
          </div>
          <div className="field">
            <label htmlFor={`rb-sn-priority-${i}`}>Priority</label>
            <Combobox id={`rb-sn-priority-${i}`} value={text('priority')} onChange={(e) => onChange({ priority: e.target.value || undefined })}>
              <option value="">Not set</option>
              {CASE_FIELDS.priority.options!.map((o) => <option key={o}>{o}</option>)}
            </Combobox>
          </div>
          <div className="field" style={{ gridColumn: '1 / -1' }}>
            <label htmlFor={`rb-sn-details-${i}`}>Details</label>
            <textarea id={`rb-sn-details-${i}`} rows={3} maxLength={4000} value={text('message')} onChange={(e) => onChange({ message: e.target.value })} />
          </div>
        </div>
      );
    case 'start_playbook':
      return (
        <div className="field">
          <label htmlFor={`rb-playbook-${i}`}>Playbook</label>
          <Combobox id={`rb-playbook-${i}`} required value={text('playbookId')} onChange={(e) => onChange({ playbookId: e.target.value })}>
            <option value="">{playbookList.length ? 'Pick a playbook...' : 'Add a playbook under Lists & templates first'}</option>
            {playbookList.map((p) => <option key={p.id} value={p.id}>{p.name} ({p.tasks.length} tasks)</option>)}
          </Combobox>
          <p style={{ color: 'var(--muted)', margin: '4px 0 0' }}>Skipped while the same playbook is still open on the customer. If there is no SAM Support owner to take a task, the Leads are told.</p>
        </div>
      );
    case 'add_note':
      return (
        <div className="field">
          <label htmlFor={`rb-note-${i}`}>Note</label>
          <textarea id={`rb-note-${i}`} required rows={3} maxLength={4000} value={text('body')} onChange={(e) => onChange({ body: e.target.value })} />
        </div>
      );
    case 'escalate':
    case 'flag_hot':
      return (
        <div className="field">
          <label htmlFor={`rb-reason-${i}`}>Reason</label>
          <input type="text" id={`rb-reason-${i}`} maxLength={500} value={text('reason')} onChange={(e) => onChange({ reason: e.target.value })} />
        </div>
      );
    default:
      return null;
  }
};

/** People for the notify action's "A person" choice. */
export const NotifyPerson: React.FC<Props> = ({ action: a, index: i, onChange }) => {
  const people = usePeople(true);
  return (
    <div className="field">
      <label htmlFor={`rb-user-${i}`}>Person</label>
      <PersonSelect id={`rb-user-${i}`} value={String(a.userId ?? '')} people={people} onChange={(userId) => onChange({ userId })} />
    </div>
  );
};
