import React, { useContext, useMemo } from 'react';
import { usePageContent } from '../context/PageContentContext';
import { SamSyncDataContext } from '../context/SamSyncDataContext';
import { sanitizeHtml } from '../utils/sanitizeHtml';
import { DashboardWidgetGrid } from './charts/DashboardWidgetGrid';
import { parsePageLayout } from './charts/dataQueryEngine';

export const PageOverrideBanner: React.FC<{ routePath: string }> = ({ routePath }) => {
  const { getOverride } = usePageContent();
  const data = useContext(SamSyncDataContext);
  const override = getOverride(routePath);

  const layout = useMemo(() => parsePageLayout(override?.layoutJson), [override?.layoutJson]);
  const bundle = useMemo(
    () => ({
      accounts: data?.accounts ?? [],
      cases: data?.cases ?? [],
      renewals: data?.renewals ?? [],
      projects: data?.projects ?? [],
      tasks: data?.tasks ?? [],
      servers: data?.servers ?? [],
    }),
    [data]
  );

  if (!override) return null;

  const safeHtml = sanitizeHtml(override.customHtml);
  const widgets = layout?.widgets ?? [];
  const hasBanner = Boolean(override.title || override.description || safeHtml);

  const bannerNode = hasBanner ? (
    <div style={{ marginBottom: widgets.length > 0 ? 16 : 0 }}>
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
          <span>(Customised by {override.updatedBy})</span>
        </div>
      )}
      {safeHtml && <div dangerouslySetInnerHTML={{ __html: safeHtml }} />}
    </div>
  ) : null;

  const widgetsNode = widgets.length > 0 ? (
    <div style={{ marginBottom: 16 }}>
      <DashboardWidgetGrid
        widgets={widgets}
        bundle={bundle}
        compact={layout?.density === 'compact'}
      />
    </div>
  ) : null;

  return (
    <div style={{ marginBottom: 16 }}>
      {layout?.placement === 'bottom' ? (
        <>
          {bannerNode}
          {widgetsNode}
        </>
      ) : (
        <>
          {widgetsNode}
          {bannerNode}
        </>
      )}
    </div>
  );
};
