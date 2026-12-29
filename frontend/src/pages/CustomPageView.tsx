import React, { useContext, useMemo } from 'react';
import { useParams } from 'react-router-dom';
import { usePageContent } from '../context/PageContentContext';
import { SamSyncDataContext } from '../context/SamSyncDataContext';
import { sanitizeHtml } from '../utils/sanitizeHtml';
import { DashboardWidgetGrid } from '../components/charts/DashboardWidgetGrid';
import { parsePageLayout } from '../components/charts/dataQueryEngine';
import { formatDateTime } from '../utils/localDate';

export const CustomPageView: React.FC = () => {
  const { slug } = useParams<{ slug: string }>();
  const { customPages } = usePageContent();
  const data = useContext(SamSyncDataContext);
  const page = customPages.find((p) => p.slug === slug);

  const layout = useMemo(() => parsePageLayout(page?.layoutJson), [page?.layoutJson]);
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

  if (!page) {
    return (
      <div className="card">
        <div className="card-body">
          <h3>Custom page not found</h3>
          <p>
            No page exists for <code>/custom/{slug}</code>. Create one in the Admin console (Page Studio).
          </p>
        </div>
      </div>
    );
  }

  const safeHtml = sanitizeHtml(page.htmlContent);
  const widgets = layout?.widgets ?? [];

  const htmlNode = safeHtml ? <div dangerouslySetInnerHTML={{ __html: safeHtml }} /> : null;
  const widgetsNode = widgets.length > 0 ? (
    <div style={{ margin: '16px 0' }}>
      <DashboardWidgetGrid
        widgets={widgets}
        bundle={bundle}
        compact={layout?.density === 'compact'}
      />
    </div>
  ) : null;

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>{page.title}</h2>
          <p className="page-desc">
            {page.description} &bull; Last edited {formatDateTime(page.updatedAt)} by {page.updatedBy}
          </p>
        </div>
      </div>

      {layout?.placement === 'bottom' ? (
        <>
          {htmlNode}
          {widgetsNode}
        </>
      ) : (
        <>
          {widgetsNode}
          {htmlNode}
        </>
      )}
    </div>
  );
};
