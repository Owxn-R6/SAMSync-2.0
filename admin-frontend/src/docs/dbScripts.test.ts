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
});
