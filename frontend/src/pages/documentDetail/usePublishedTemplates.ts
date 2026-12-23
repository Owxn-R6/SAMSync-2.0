import { useEffect, useState } from 'react';
import { fetchWithFallback } from '../../api/client';
import type { PublishedTemplateSummary, RoleName } from '../../types';

/** Published document templates; stays empty if the API is unreachable. */
export function usePublishedTemplates(role: RoleName) {
  const [templates, setTemplates] = useState<PublishedTemplateSummary[]>([]);
  useEffect(() => {
    let cancelled = false;
    void fetchWithFallback<PublishedTemplateSummary[]>('/documents/templates', role, []).then(
      (res) => {
        if (cancelled) return;
        if (Array.isArray(res.data)) {
          setTemplates(res.data);
        }
      }
    );
    return () => {
      cancelled = true;
    };
  }, [role]);
  return templates;
}
