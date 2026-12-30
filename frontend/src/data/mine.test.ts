import { describe, expect, it } from 'vitest';
import { Account, ConsultancyProject, ConsultancyTask, SupportCase } from '../types';
import { defaultHomeScope, isMyAccount, isMyCase, isMyProject, isMyTask } from './mine';

const me = { id: 'u1', name: 'Sam Taylor' };
const aCase = (assignedUser: string, assignedUserId?: string) => ({ assignedUser, assignedUserId }) as SupportCase;

describe('mine', () => {
  it('matches a linked case by user id, not by name', () => {
    expect(isMyCase(me, aCase('Renamed Person', 'u1'))).toBe(true);
    expect(isMyCase(me, aCase('Sam Taylor', 'u2'))).toBe(false);
  });

  it('falls back to the full name, ignoring case and spaces', () => {
    expect(isMyCase(me, aCase('  sam TAYLOR '))).toBe(true);
    expect(isMyCase({ name: 'Sam Taylor' }, aCase('Sam Taylor', 'u2'))).toBe(true);
    expect(isMyTask(me, { assignedTo: 'Sam Taylor' } as ConsultancyTask)).toBe(true);
    expect(isMyProject(me, { consultant: 'Sam Taylor' } as ConsultancyProject)).toBe(true);
    expect(isMyProject(me, { consultant: 'Jo Bloggs', cjt: 'Sam Taylor' } as ConsultancyProject)).toBe(true);
    expect(isMyProject(me, { consultant: 'Sam Taylor', consultantUserId: 'u2' } as ConsultancyProject)).toBe(false);
    expect(isMyTask(me, { assignedTo: 'Renamed', assignedUserId: 'u1' } as ConsultancyTask)).toBe(true);
    for (const field of ['samSupportOwner', 'intelligenceAnalyst', 'accountManager', 'itxmSpecialist', 'l3Escalation'])
      expect(isMyAccount(me, { [field]: 'Sam Taylor' } as unknown as Account)).toBe(true);
  });

  it('matches nothing for another person or an empty name', () => {
    expect(isMyCase(me, aCase('Sam'))).toBe(false);
    expect(isMyAccount(me, { samSupportOwner: '' } as Account)).toBe(false);
    expect(isMyTask({ name: '' }, { assignedTo: '' } as ConsultancyTask)).toBe(false);
  });

  it('defaults Home to Mine for the people who own work', () => {
    expect((['Support', 'Consultant', 'CJT'] as const).map(defaultHomeScope)).toEqual(['mine', 'mine', 'mine']);
    expect((['Admin', 'Lead', 'ReadOnly'] as const).map(defaultHomeScope)).toEqual(['team', 'team', 'team']);
  });
});
