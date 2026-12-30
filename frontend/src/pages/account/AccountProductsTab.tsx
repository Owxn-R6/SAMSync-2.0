import { Plus } from 'lucide-react';
import { SortFilterHead } from '../../components/TableControls';
import type { TableControls } from '../../components/useTableControls';
import { AccountProduct, AccountRenewal } from '../../types';
import { linkedRenewal } from './accountTables';
import { formatDate } from '../../utils/localDate';
import { productTree, SAM_INTELLIGENCE } from '../../data/productPlatforms';

interface Props {
  table: TableControls<AccountProduct>;
  /** All the customer's products, whatever the table's filters show. */
  products: AccountProduct[];
  /** From customerPlatforms(account). */
  platforms: string[];
  renewals: AccountRenewal[];
  canWrite: boolean;
  onNew: () => void;
  onEnd: (product: AccountProduct) => void;
}

/** The account's products and the renewal covering each. */
export function AccountProductsTab({ table, products, platforms, renewals, canWrite, onNew, onEnd }: Props) {
  const row = (p: AccountProduct, className?: string) => {
    const linked = linkedRenewal(renewals, p);
    const alloc = linked?.productAllocations.find((a) => a.productId === p.id);
    return (
      <tr key={p.id} className={className}>
        <td style={{ fontWeight: 600 }}>
          {p.productName}
          {p.source === 'SnowAtlas' && <span style={{ fontSize: 12, fontWeight: 400, color: 'var(--muted)', marginLeft: 6 }}>(Snow Atlas licence)</span>}
          {p.endedAt && <span className="badge badge-red" style={{ marginLeft: 6 }}>Ended {formatDate(p.endedAt)}</span>}
          {canWrite && p.productName === SAM_INTELLIGENCE && !p.endedAt && (
            <button type="button" className="btn" style={{ marginLeft: 8 }} onClick={() => onEnd(p)}>End</button>
          )}
        </td>
        <td>{p.productSet}</td>
        <td>{p.orderReference}</td>
        <td>
          {linked ? (
            <span className={`badge ${linked.expired ? 'badge-red' : 'badge-green'}`}>
              {formatDate(linked.startDate)} &rarr; {formatDate(linked.endDate)} ({linked.expired ? 'Expired' : 'Active'})
            </span>
          ) : (
            <span className="badge badge-gray">Unlinked</span>
          )}
        </td>
        <td>
          {linked
            ? (alloc?.licenseCount ?? linked.licenseCount).toLocaleString()
            : '—'}
        </td>
        <td>
          <span className={`badge ${p.passedPortalTest ? 'badge-green' : 'badge-amber'}`}>
            Portal: {p.passedPortalTest ? 'Yes' : 'No'}
          </span>{' '}
          <span className={`badge ${p.passedAggregationTest ? 'badge-green' : 'badge-red'}`}>
            Agg: {p.passedAggregationTest ? 'Yes' : 'No'}
          </span>
        </td>
      </tr>
    );
  };
  return (
    <div className="card">
      <div className="card-header">
        <h3>Customer Products &amp; Renewal Coverage</h3>
        {canWrite && (
          <button className="btn btn-primary" onClick={onNew}>
            <Plus size={14} /> New Customer Product
          </button>
        )}
      </div>
      <div className="card-body">
        <table className="data-table product-tree">
          <SortFilterHead table={table} />
          {productTree(table.rows, products, platforms).map((section) => (
            <tbody key={section.heading ?? ''}>
              {section.heading && (
                <tr className={section.sub ? 'tree-sub' : undefined}>
                  <th scope="rowgroup" colSpan={table.columns.length}>{section.heading}</th>
                </tr>
              )}
              {section.products.map((p) => row(p, section.heading ? (section.sub ? 'tree-sub-item' : 'tree-item') : undefined))}
            </tbody>
          ))}
        </table>
      </div>
    </div>
  );
}
