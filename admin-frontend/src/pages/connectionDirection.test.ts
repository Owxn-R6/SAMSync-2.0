import { describe, expect, it } from 'vitest';
import { readOnlyByDefault } from './connectionDirection';

describe('readOnlyByDefault', () => {
  it('starts two-way datasets read-only', () => {
    expect(readOnlyByDefault('Bidirectional')).toBe('Inbound');
  });

  it('keeps one-way datasets as they are', () => {
    expect(readOnlyByDefault('Inbound')).toBe('Inbound');
    expect(readOnlyByDefault('Outbound')).toBe('Outbound');
  });

  it('treats a missing direction as read-only', () => {
    expect(readOnlyByDefault(undefined)).toBe('Inbound');
    expect(readOnlyByDefault(null)).toBe('Inbound');
  });
});
