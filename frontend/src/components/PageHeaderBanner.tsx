import React from 'react';
import { usePageContent } from '../context/PageContentContext';
import { sanitizeHtml } from '../utils/sanitizeHtml';

export const PageOverrideBanner: React.FC<{ routePath: string }> = ({ routePath }) => {
  const { getOverride } = usePageContent();
  const override = getOverride(routePath);
  if (!override) return null;

  const safeHtml = sanitizeHtml(override.customHtml);

  return (
    <div style={{ marginBottom: 16 }}>
      {(override.title || override.description) && (
        <div
          style={{
            fontSize: 12,
            color: 'var(--muted)',
            marginBottom: safeHtml ? 8 : 0,
          }}
        >
          <strong>{override.title}</strong>
          {override.description ? ` — ${override.description}` : ''}{' '}
          <span>(Customized in-browser by {override.updatedBy})</span>
        </div>
      )}
      {safeHtml && <div dangerouslySetInnerHTML={{ __html: safeHtml }} />}
    </div>
  );
};
