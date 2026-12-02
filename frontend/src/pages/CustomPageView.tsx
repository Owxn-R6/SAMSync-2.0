import React from 'react';
import { Link, useParams } from 'react-router-dom';
import { usePageContent } from '../context/PageContentContext';
import { sanitizeHtml } from '../utils/sanitizeHtml';

export const CustomPageView: React.FC = () => {
  const { slug } = useParams<{ slug: string }>();
  const { customPages } = usePageContent();
  const page = customPages.find((p) => p.slug === slug);

  if (!page) {
    return (
      <div className="card">
        <div className="card-body">
          <h3>Custom page not found</h3>
          <p>
            No page exists for <code>/custom/{slug}</code>. Create one in{' '}
            <Link to="/studio">Page Studio</Link>.
          </p>
        </div>
      </div>
    );
  }

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>{page.title}</h2>
          <p className="page-desc">
            {page.description} &bull; Last edited {page.updatedAt} by {page.updatedBy}
          </p>
        </div>
      </div>

      <div dangerouslySetInnerHTML={{ __html: sanitizeHtml(page.htmlContent) }} />
    </div>
  );
};
