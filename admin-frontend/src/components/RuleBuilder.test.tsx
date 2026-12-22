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
    expect(render({ ...rule, conditionsJson: 'not json' })).toContain('Conditions (JSON)');
  });
});
