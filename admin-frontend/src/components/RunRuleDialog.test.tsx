import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { AutomationRule } from '../types';
import { RunRuleDialog } from './RunRuleDialog';

const noop = () => undefined;
const render = (triggerType: string) => renderToStaticMarkup(
  <RunRuleDialog rule={{ id: 'r1', name: 'Rule', triggerType } as AutomationRule} onClose={noop} onRan={noop} onToast={noop} />
);

describe('RunRuleDialog', () => {
  it('needs a dry run before Run now, and asks for a record only for an event rule', () => {
    const html = render('Event');
    expect(html).toMatch(/disabled=""[^>]*>Run now/);
    expect(html).toContain('For one record');
    expect(render('Schedule')).not.toContain('For one record');
  });
});
