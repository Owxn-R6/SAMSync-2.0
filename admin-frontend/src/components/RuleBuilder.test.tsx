import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { AutomationRule } from '../types';
import { RuleBuilder } from './RuleBuilder';

const noop = () => undefined;
const render = (rule: AutomationRule | null) => renderToStaticMarkup(<RuleBuilder rule={rule} onClose={noop} onSaved={noop} onToast={noop} />);

describe('RuleBuilder', () => {
  it('starts a new rule switched off, with templates and no JSON', () => {
    const html = render(null);
    expect(html).toContain('Start from a template');
    expect(html).not.toContain('Conditions (JSON)');
    expect(html).not.toContain('checked=""');
  });

  it('keeps a built-in rule\'s actions fixed and opens broken JSON in the advanced view', () => {
    const rule = {
      id: 'r1', name: 'Escalation', jobKey: 'escalations.check', isBuiltIn: true, targetApp: 'samsync', triggerType: 'Schedule',
      scheduleIntervalMinutes: 1440, conditionsJson: '{}', actionsJson: '[]',
    } as AutomationRule;
    expect(render(rule)).toContain('actions are fixed');
    // Issue #150: the response limits in working hours, with the defaults until set
    const html = render({ ...rule, conditionsJson: '{"p1Hours":2,"automatedUsers":["svc.flow"]}' });
    expect(html).toContain('id="rb-p1Hours" type="number" required="" min="0.25" max="2000" step="0.25" value="2"');
    expect(html).toContain('id="rb-p2Hours" type="number" required="" min="0.25" max="2000" step="0.25" value="8.5"');
    expect(html).toContain('value="svc.flow"');
    expect(render({ ...rule, conditionsJson: 'not json' })).toContain('Conditions (JSON)');
  });

  it('offers payload fields and only notifications for an API call rule', () => {
    const rule = {
      id: 'r2', name: 'Orders', jobKey: 'custom.rule', isBuiltIn: false, targetApp: 'samsync', triggerType: 'Api',
      scheduleIntervalMinutes: 60, conditionsJson: '{"sample":{"order":{"seats":1}},"filter":{"op":"and","items":[{"field":"payload.order.seats","operator":"gt","value":1}]}}',
      actionsJson: '[]',
    } as AutomationRule;
    const html = render(rule);
    expect(html).toContain('/hooks/automation/r2');
    expect(html).toContain('payload.order.seats');
    expect(html).toContain('Send a notification');
    expect(html).toContain('Call an outgoing webhook');
    expect(html).not.toContain('Mark past-due renewals');
  });

  it('offers the event\'s fields and no all-records actions for an event rule', () => {
    const rule = {
      id: 'r3', name: 'Critical cases', jobKey: 'custom.rule', isBuiltIn: false, targetApp: 'samsync', triggerType: 'Event',
      triggerEventType: 'case.created', scheduleIntervalMinutes: 60,
      conditionsJson: '{"filter":{"op":"and","items":[{"field":"priority","operator":"eq","value":"1 - Critical"}]}}', actionsJson: '[]',
    } as AutomationRule;
    const html = render(rule);
    expect(html).toContain('A case is created');
    expect(html).toContain('Case number');
    expect(html).toContain('Test run on a record');
    expect(html).toContain('Send a notification');
    expect(html).not.toContain('Mark past-due renewals');
  });

  it('shows the settings of record actions on an app event rule', () => {
    const rule = {
      id: 'r3', name: 'Escalate P1s', jobKey: 'custom.rule', isBuiltIn: false, targetApp: 'samsync', triggerType: 'Event',
      scheduleIntervalMinutes: 60, conditionsJson: '{}',
      actionsJson: '[{"type":"set_field","field":"priority","value":"P1"},{"type":"add_note","body":"Raised by a rule"},{"type":"notify","audience":"owner"}]',
    } as AutomationRule;
    const html = render(rule);
    expect(html).toContain('Set a case field');
    expect(html).toContain('Raised by a rule');
    expect(html).toContain('The record&#x27;s owner');
    // #292: offered to an event rule; it only ever goes on the not sent list (#21)
    expect(html).toContain('>Raise or update a ServiceNow case (not sent)</option>');
    expect(render({ ...rule, actionsJson: '[{"type":"servicenow_case","title":"Look"}]' })).toContain('Nothing is sent to ServiceNow');
  });
});
