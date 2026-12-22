import { describe, expect, it } from 'vitest';
import { DocumentSnapshotSummary } from '../types';
import { nextVersionLabel } from './documentVersions';

const snap = (versionLabel?: string) => ({ id: 's', versionNumber: 3, versionLabel }) as DocumentSnapshotSummary;

describe('nextVersionLabel', () => {
  it('starts at 1.0 and steps minor or major from the latest version', () => {
    expect(nextVersionLabel(undefined, false)).toBe(' (v1.0)');
    expect(nextVersionLabel(snap('1.2'), false)).toBe(' (v1.3)');
    expect(nextVersionLabel(snap('1.2'), true)).toBe(' (v2.0)');
  });

  it('shows nothing when the latest version has no label yet', () => {
    expect(nextVersionLabel(snap(undefined), false)).toBe('');
  });
});
