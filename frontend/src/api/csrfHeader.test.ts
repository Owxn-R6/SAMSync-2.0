import { describe, expect, it } from 'vitest';

// SAMSync.Api refuses a POST, PUT, PATCH or DELETE without X-Requested-With: SamSync (issue #15).
// This guards against a new raw fetch() call that forgets it.
const sources = import.meta.glob(['../**/*.ts', '../**/*.tsx', '!../**/*.test.ts', '!../**/*.test.tsx'], {
  query: '?raw',
  import: 'default',
  eager: true,
}) as Record<string, string>;

describe('CSRF header', () => {
  it('finds the source files', () => {
    expect(Object.keys(sources).length).toBeGreaterThan(20);
  });

  it('is sent by every file that makes a mutating fetch() call', () => {
    const offenders = Object.entries(sources)
      .filter(([, text]) => /fetch\(/.test(text) && /method:\s*'(POST|PUT|PATCH|DELETE)'/.test(text))
      .filter(([, text]) => !text.includes('CSRF_HEADER'))
      .map(([file]) => file);
    expect(offenders).toEqual([]);
  });
});
