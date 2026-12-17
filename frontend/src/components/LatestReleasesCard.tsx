import React, { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { ArrowRight, ExternalLink } from 'lucide-react';
import { apiJson } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { LatestReleases } from '../types';

// Home: each vendor product's newest version, read from the release notes pages synced with the
// docs.flexera.com "Sync to SAMSync" button (GET /api/vendor-releases/latest).
export const LatestReleasesCard: React.FC = () => {
  const { role, authStatus } = useRole();
  const [data, setData] = useState<LatestReleases | null>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    if (authStatus === 'loading') return;
    let live = true;
    apiJson<LatestReleases>('/vendor-releases/latest', role)
      .then((d) => {
        if (live) {
          setData(d);
          setFailed(false);
        }
      })
      .catch(() => {
        if (live) setFailed(true);
      });
    return () => {
      live = false;
    };
  }, [role, authStatus]);

  const products = data?.products ?? [];

  return (
    <div className="card" data-testid="latest-releases">
      <div className="card-header">
        <h2>Latest product releases</h2>
        <Link className="table-link" to="/releases/capture" style={{ fontSize: 12.5, display: 'inline-flex', alignItems: 'center', gap: 4 }}>
          <span>Sync a release notes page</span>
          <ArrowRight size={14} strokeWidth={1.5} aria-hidden="true" />
        </Link>
      </div>
      <div className="card-body">
        {failed || data?.status === 'unavailable' ? (
          <div className="empty-state" style={{ padding: '16px 12px' }}>
            <p style={{ margin: 0 }}>Release versions aren&apos;t available here yet.</p>
          </div>
        ) : data === null ? (
          <div className="empty-state" style={{ padding: '16px 12px' }}>
            <p style={{ margin: 0 }}>Loading release versions…</p>
          </div>
        ) : products.length === 0 ? (
          <div className="empty-state" style={{ padding: '16px 12px' }}>
            <p style={{ margin: 0 }}>
              No release notes synced yet. Open a product&apos;s release notes on docs.flexera.com and press Sync to SAMSync.
            </p>
          </div>
        ) : (
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Product</th>
                  <th>Latest version</th>
                  <th>Released</th>
                  <th>Synced</th>
                </tr>
              </thead>
              <tbody>
                {products.map((p) => (
                  <tr key={`${p.vendor}|${p.productSlug || p.productName}`}>
                    <td>
                      <Link className="table-link" to={`/releases/${encodeURIComponent(p.productSlug)}`}>
                        {p.productName}
                      </Link>
                      <span className="triage-item-meta" style={{ marginLeft: 6 }}>
                        {p.vendor}
                      </span>
                    </td>
                    <td>
                      <a
                        className="table-link mono-id"
                        href={p.pageUrl}
                        target="_blank"
                        rel="noopener noreferrer"
                        title={`Open ${p.pageTitle} on docs.flexera.com`}
                        style={{ display: 'inline-flex', alignItems: 'center', gap: 4 }}
                      >
                        {p.version}
                        <ExternalLink size={12} strokeWidth={1.5} aria-hidden="true" />
                      </a>
                      {(p.versions?.length ?? 0) > 1 && (
                        <details style={{ marginTop: 4 }}>
                          <summary className="triage-item-meta" style={{ cursor: 'pointer' }}>
                            All {p.versions!.length} versions
                          </summary>
                          <ul style={{ margin: '4px 0 0', paddingLeft: 16 }}>
                            {p.versions!.map((v) => (
                              <li key={v.version} className="mono-id">
                                {v.version} <span className="triage-item-meta">{v.releaseDate}</span>
                              </li>
                            ))}
                          </ul>
                        </details>
                      )}
                    </td>
                    <td className="mono-id">{p.releaseDate}</td>
                    <td className="mono-id">{p.checkedAt.slice(0, 10)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
};
