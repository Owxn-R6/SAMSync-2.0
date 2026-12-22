import { DocumentSnapshotSummary } from '../types';

/** " (v1.3)" for the version the next generation would get, or "" before versions have loaded. */
export const nextVersionLabel = (latest: DocumentSnapshotSummary | undefined, major: boolean): string => {
  if (!latest) return ' (v1.0)';
  const m = /^(\d+)\.(\d+)$/.exec(latest.versionLabel ?? '');
  if (!m) return '';
  const [maj, min] = [Number(m[1]), Number(m[2])];
  return major ? ` (v${maj + 1}.0)` : ` (v${maj}.${min + 1})`;
};
