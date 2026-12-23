import { describe, expect, it } from 'vitest';
import { mockDocuments } from '../../data/mockData';
import type { DocumentSnapshotSummary } from '../../types';
import { formatBytes, lockedLabel, mergeDraft, newServer, parseCustomFields, upsertById } from './shared';

describe('documentDetail helpers', () => {
  it('reads custom fields as strings and treats bad JSON or non-objects as none', () => {
    expect(parseCustomFields('{"a":1,"b":null,"c":"x"}')).toEqual({ a: '1', b: '', c: 'x' });
    expect(parseCustomFields('not json')).toEqual({});
    expect(parseCustomFields('[1,2]')).toEqual({});
    expect(parseCustomFields(null)).toEqual({});
  });

  it('keeps total consultancy days in step with an edit', () => {
    const doc = mockDocuments[0];
    expect(mergeDraft(doc, { daysInBusinessHours: 4 }).totalConsultancyDays).toBe(4 + doc.daysOutOfHours);
    expect(mergeDraft(doc, { documentName: 'X' })).toMatchObject({ documentName: 'X', totalConsultancyDays: 3 });
  });

  it('replaces by id in place, or appends', () => {
    const list = [{ id: 'a', v: 1 }, { id: 'b', v: 2 }];
    expect(upsertById(list, { id: 'a', v: 9 })).toEqual([{ id: 'a', v: 9 }, { id: 'b', v: 2 }]);
    expect(upsertById(list, { id: 'c', v: 3 })).toHaveLength(3);
  });

  it('formats sizes and the locked version label', () => {
    expect([formatBytes(0), formatBytes(512), formatBytes(2048), formatBytes(3 * 1024 * 1024)]).toEqual([
      '—',
      '512 B',
      '2.0 KB',
      '3.00 MB',
    ]);
    const snaps = [{ id: 's1', versionLabel: '1.2' }] as DocumentSnapshotSummary[];
    expect(lockedLabel(snaps, 's1')).toBe(' v1.2');
    expect(lockedLabel(snaps, 'missing')).toBe('');
  });

  it('starts a new server on the document customer', () => {
    expect(newServer(mockDocuments[0])).toMatchObject({ id: '', accountId: 'acc-001', purpose: 'SLM' });
  });
});
