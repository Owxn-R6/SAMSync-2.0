import { expect, it } from 'vitest';
import { auditTarget } from './auditTarget';

it('labels known tables and keeps unknown ones raw', () => {
  expect(auditTarget({ entitySchema: 'shared', entityTable: 'local_credentials' })).toBe('Sign-in');
  expect(auditTarget({ entitySchema: 'orbit', entityTable: 'signals' })).toBe('orbit.signals');
});
