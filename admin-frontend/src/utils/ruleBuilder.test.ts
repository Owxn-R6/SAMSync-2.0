import { describe, expect, it } from 'vitest';
import { AutomationRule } from '../types';
import { blankForm, describeSchedule, filterFields, formFromRule, fromCron, offeredActions, parseJson, RECORD_ACTIONS, TEMPLATES, toCron, toPayload } from './ruleBuilder';

describe('rule builder', () => {
  it('keeps the hourly run limit, with 60 for a rule saved before it existed', () => {
    const old = { name: 'Old', triggerType: 'Schedule', scheduleIntervalMinutes: 60, conditionsJson: '{}', actionsJson: '[]', isEnabled: true } as AutomationRule;
    expect(formFromRule(old).maxRunsPerHour).toBe(60);
    expect(toPayload(formFromRule({ ...old, maxRunsPerHour: 5 })).maxRunsPerHour).toBe(5);
  });

  it('round trips the schedule presets and keeps anything else as cron', () => {
    for (const cron of ['30 6 * * *', '0 9 * * 1', '15 17 28 * *', '*/5 8-17 * * 1-5', '0 9 1 * 1']) {
      expect(toCron(fromCron(cron, 60))).toBe(cron);
    }
    expect(fromCron('0 9 * * 1', 60).mode).toBe('weekly');
    expect(toCron(fromCron(null, 15))).toBeNull();
  });

  it('only offers condition fields every record action understands', () => {
    const form = { ...blankForm(), actions: [{ type: 'mark_expired_renewals' }, { type: 'spawn_tasks' }, { type: 'notify' }] };
    expect(filterFields(form, false).map((f) => f.key)).toEqual(['customer']);
    expect(filterFields({ ...form, actions: [{ type: 'notify' }] }, false)).toEqual([]);
  });

  it('keeps options and the filter through the saved JSON', () => {
    const payload = toPayload({ ...blankForm(), ...TEMPLATES[1].form, options: { onlyChargeable: false } });
    const back = parseJson(payload.conditionsJson, payload.actionsJson);
    expect(back.options).toEqual({ onlyChargeable: false });
    expect(back.filter).toEqual(TEMPLATES[1].form.filter);
    expect(() => parseJson('[]', '[]')).toThrow();
  });

  it('sends the event only for an event rule and filters on its fields', () => {
    const form = { ...blankForm(), triggerType: 'Event', triggerEventType: 'renewal.due' };
    expect(toPayload(form).triggerEventType).toBe('renewal.due');
    expect(toPayload({ ...form, triggerType: 'Schedule' }).triggerEventType).toBeNull();
    expect(filterFields(form, false).map((f) => f.key)).toContain('daysLeft');
    expect(describeSchedule({ triggerType: 'Event', triggerEventType: 'renewal.due' } as AutomationRule)).toMatch(/renewal is due/);
    expect(describeSchedule({ triggerType: 'Manual' } as AutomationRule)).toBe('Run by hand');
  });

  it('offers record actions only to a rule that starts from an app event', () => {
    const schedule = offeredActions(blankForm());
    const event = offeredActions({ ...blankForm(), triggerType: 'Event' });
    expect(RECORD_ACTIONS.filter((t) => schedule.includes(t))).toEqual([]);
    expect(RECORD_ACTIONS.every((t) => event.includes(t))).toBe(true);
    expect(offeredActions({ ...blankForm(), triggerType: 'Api' })).toEqual(['notify', 'send_email', 'call_webhook']);
    expect(event).not.toContain('mark_expired_renewals');
  });
});

