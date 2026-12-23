import { useCallback, useEffect, useState } from 'react';
import { apiJson } from '../../api/client';
import { useOnChange } from '../../components/useOnChange';
import type { DocumentSnapshotSummary, RoleName } from '../../types';

/** The document's generated PDF versions, newest first as the API returns them. */
export function useDocumentSnapshots(id: string | undefined, role: RoleName) {
  const [snapshots, setSnapshots] = useState<DocumentSnapshotSummary[]>([]);
  const [snapshotsLoading, setSnapshotsLoading] = useState(Boolean(id));

  const fetchSnapshots = useCallback(() => {
    if (!id) return Promise.resolve();
    return apiJson<DocumentSnapshotSummary[]>(`/documents/${encodeURIComponent(id)}/snapshots`, role)
      .then((list) => setSnapshots(Array.isArray(list) ? list : []))
      .catch(() => {
        // Snapshots endpoint may be unavailable in pure offline mode without backend
      })
      .finally(() => setSnapshotsLoading(false));
  }, [id, role]);
  const loadSnapshots = () => {
    setSnapshotsLoading(Boolean(id));
    return fetchSnapshots();
  };
  useOnChange(fetchSnapshots, () => setSnapshotsLoading(Boolean(id)));

  useEffect(() => {
    void fetchSnapshots();
  }, [fetchSnapshots]);

  return { snapshots, snapshotsLoading, loadSnapshots };
}
