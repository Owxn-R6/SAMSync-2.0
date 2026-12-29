import React, { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { ArrowLeft, ArrowRight, ExternalLink, Search } from 'lucide-react';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { LatestReleases, ProductReleaseDetail } from '../types';
import { SavedViews } from '../components/SavedViews';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useListState } from '../hooks/useListState';
import { useTableControls } from '../components/useTableControls';
import { TableColumn } from '../utils/tableControls';
import { showThem } from '../utils/drill';
import { formatDate } from '../utils/localDate';

// Product Releases: every vendor product synced from docs.flexera.com release notes (GET /api/vendor-releases/latest),
// and one product's versions with their release notes (GET /api/vendor-releases/products/{slug}).

function useApi<T>(path: string): { data: T | null; failed: boolean } {
  const { role, authStatus } = useRole();
  // Kept with the path it answers, so moving to another product shows "Loading" rather than the last one
  const [result, setResult] = useState<{ path: string; data: T | null; failed: boolean } | null>(null);

  const reconnects = useReconnectCount();
  useEffect(() => {
    if (authStatus === 'loading') return;
    let live = true;
    apiJson<T>(path, role)
      .then((data) => live && setResult({ path, data, failed: false }))
      .catch(() => live && setResult({ path, data: null, failed: true }));
    return () => {
      live = false;
    };
  }, [path, role, authStatus, reconnects]);

  return result?.path === path ? { data: result.data, failed: result.failed } : { data: null, failed: false };
}

const Empty: React.FC<{ text: string }> = ({ text }) => (
  <div className="empty-state" style={{ padding: '16px 12px' }}>
    <p style={{ margin: 0 }}>{text}</p>
  </div>
);

type LatestProduct = LatestReleases['products'][number];

const productColumns: TableColumn<LatestProduct>[] = [
  { key: 'product', label: 'Product', value: (p) => p.productName },
  { key: 'vendor', label: 'Vendor', value: (p) => p.vendor },
  { key: 'version', label: 'Latest version', value: (p) => p.version },
  { key: 'released', label: 'Released', value: (p) => p.releaseDate, type: 'date' },
  { key: 'versions', label: 'Versions', value: (p) => p.versions?.length ?? 1, type: 'number' },
  { key: 'synced', label: 'Synced', value: (p) => p.checkedAt, type: 'date' },
];

export const ProductReleasesPage: React.FC = () => {
  const { data, failed } = useApi<LatestReleases>('/vendor-releases/latest');
  const products = data?.products ?? [];

  const [search, setSearch] = useListState('releases.search', '');
  const needle = search.trim().toLowerCase();
  const filtered = products.filter((p) => `${p.productName} ${p.vendor}`.toLowerCase().includes(needle));
  const table = useTableControls(filtered, productColumns, null, 'releases');

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Product Releases</h1>
          <p className="page-desc">Every product synced from vendor release notes. Open a product to see all its versions and what changed in each.</p>
        </div>
        <Link className="btn" to="/releases/capture">
          Sync a release notes page
        </Link>
      </div>
      <div className="card">
        <div className="card-body">
          {failed || data?.status === 'unavailable' ? (
            <Empty text="Release versions aren't available here yet." />
          ) : data === null ? (
            <Empty text="Loading products…" />
          ) : products.length === 0 ? (
            <Empty text="No release notes synced yet. Open a product's release notes on docs.flexera.com and press Send to Sync." />
          ) : (
            <>
              <div className="toolbar">
                <div className="toolbar-left">
                  <div className="search-box">
                    <Search size={16} strokeWidth={1.5} aria-hidden="true" />
                    <input
                      className="input"
                      aria-label="Search products by name or vendor"
                      placeholder="Search products"
                      value={search}
                      onChange={(e) => setSearch(e.target.value)}
                    />
                  </div>
                  <FiltersToggle table={table} />
                  <SavedViews
                    page="releases"
                    current={{ search, columns: table.filters, sort: table.sort }}
                    onApply={(v) => {
                      setSearch(v.search);
                      table.restore(v.columns, v.sort);
                    }}
                  />
                  {needle !== '' && (
                    <button type="button" className="btn" onClick={() => setSearch('')}>
                      Clear filters
                    </button>
                  )}
                </div>
                <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
                  Showing {table.rows.length} of {products.length} products
                </span>
              </div>
              {filtered.length === 0 ? (
                <div className="empty-state">
                  <p>No products match your search.</p>
                  <button type="button" className="btn" onClick={() => setSearch('')}>
                    Clear filters
                  </button>
                </div>
              ) : (
                <div className="table-wrap">
                  <table className="data-table">
                    <SortFilterHead table={table} />
                    <tbody>
                      {table.rows.map((p) => (
                        <tr key={`${p.vendor}|${p.productSlug}`}>
                          <td>
                            <Link className="table-link" to={`/releases/${encodeURIComponent(p.productSlug)}`} style={{ display: 'inline-flex', alignItems: 'center', gap: 4 }}>
                              {p.productName}
                              <ArrowRight size={14} strokeWidth={1.5} aria-hidden="true" />
                            </Link>
                          </td>
                          <td>{p.vendor}</td>
                          <td className="mono-id">{p.version}</td>
                          <td className="mono-id">{formatDate(p.releaseDate)}</td>
                          <td>
                            <Link className="table-link" to={`/releases/${encodeURIComponent(p.productSlug)}`} aria-label={showThem(p.versions?.length ?? 1, `versions of ${p.productName}`)}>
                              {p.versions?.length ?? 1}
                            </Link>
                          </td>
                          <td className="mono-id">{formatDate(p.checkedAt)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </>
          )}
        </div>
      </div>
    </div>
  );
};

export const ProductReleaseDetailPage: React.FC = () => {
  const { slug = '' } = useParams();
  const { data, failed } = useApi<ProductReleaseDetail>(`/vendor-releases/products/${encodeURIComponent(slug)}`);

  return (
    <div>
      <Link className="table-link" to="/releases" style={{ display: 'inline-flex', alignItems: 'center', gap: 4, marginBottom: 12 }}>
        <ArrowLeft size={14} strokeWidth={1.5} aria-hidden="true" />
        <span>All products</span>
      </Link>
      <div className="page-header">
        <div>
          <h1>{data?.productName ?? 'Product releases'}</h1>
          {data && (
            <p className="page-desc">
              {data.vendor} &bull; {data.versions.length} version{data.versions.length === 1 ? '' : 's'}
            </p>
          )}
        </div>
      </div>
      {failed ? (
        <Empty text="This product has no synced release notes." />
      ) : data === null ? (
        <Empty text="Loading versions…" />
      ) : (
        data.versions.map((v, i) => (
          <details key={v.version} className="card" open={i === 0} style={{ marginBottom: 12 }}>
            <summary className="card-header" style={{ cursor: 'pointer' }}>
              <h2 className="mono-id" style={{ margin: 0 }}>{v.version}</h2>
              <span className="triage-item-meta">Released {formatDate(v.releaseDate)}</span>
            </summary>
            <div className="card-body">
              {v.notes ? (
                <div style={{ whiteSpace: 'pre-wrap', lineHeight: 1.5 }}>{v.notes}</div>
              ) : (
                <p className="triage-item-meta" style={{ margin: 0 }}>No notes were found under this version.</p>
              )}
              <a
                className="table-link"
                href={v.pageUrl}
                target="_blank"
                rel="noopener noreferrer"
                style={{ display: 'inline-flex', alignItems: 'center', gap: 4, marginTop: 12 }}
              >
                <span>Open {v.pageTitle} on docs.flexera.com</span>
                <ExternalLink size={12} strokeWidth={1.5} aria-hidden="true" />
              </a>
            </div>
          </details>
        ))
      )}
    </div>
  );
};
