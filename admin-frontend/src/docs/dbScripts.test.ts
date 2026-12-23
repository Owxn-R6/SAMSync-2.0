import { describe, expect, it } from 'vitest';
import scripts from 'virtual:db-scripts';

describe('db scripts', () => {
  it('are all named NNN_name.sql', () => {
    expect(scripts.length).toBeGreaterThan(0);
    expect(scripts.map((s) => s.file).filter((f) => !/^db\/\d{3}_\w+\.sql$/.test(f))).toEqual([]);
  });

  it('each have a number of their own', () => {
    const numbers = scripts.map((s) => s.file.slice(3, 6));
    expect(numbers.filter((n, i) => numbers.indexOf(n) !== i)).toEqual([]);
  });

  it('each start with a comment saying what they do', () => {
    expect(scripts.filter((s) => !s.summary).map((s) => s.file)).toEqual([]);
  });

  it('call it Sync, not SAMSync, except in a file name or a saved value', () => {
    expect(scripts.flatMap((s) => s.summary.match(/.{0,30}SAMSync(?!_|\.Api| \|).{0,30}/g) ?? [])).toEqual([]);
    expect(scripts.some((s) => /\bSync's\b/.test(s.summary))).toBe(true);
  });
});
