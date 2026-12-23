import React from 'react';
import { Plus } from 'lucide-react';
import type { DocumentCurrency, SamDocument } from '../../types';
import { ragBadge } from './shared';

interface Props {
  draft: SamDocument;
  canEdit: boolean;
  setEditingCurrency: (currency: DocumentCurrency) => void;
}

/** Currencies; editing happens in CurrencyDrawer. */
export const CurrencyTab: React.FC<Props> = ({ draft, canEdit, setEditingCurrency }) => (
  <div className="card">
    <div className="card-header">
      <h3>Currency Management ({draft.currencies.length})</h3>
      {canEdit && (
        <button
          className="btn btn-primary"
          onClick={() =>
            setEditingCurrency({
              id: `cur-${Date.now()}`,
              currencyName: '',
              description: '',
              currencyRate: 1,
              isBaseCurrency: false,
              healthcheckState: 'Green',
              comment: '',
            })
          }
        >
          <Plus size={14} /> New Currency
        </button>
      )}
    </div>
    <div className="card-body">
      <table className="data-table">
        <thead>
          <tr>
            <th>Currency</th>
            <th>Description</th>
            <th>Rate</th>
            <th>Base</th>
            <th>HC State</th>
            <th>Comment</th>
          </tr>
        </thead>
        <tbody>
          {draft.currencies.map((c) => (
            <tr
              key={c.id}
              className="clickable"
              onClick={() => canEdit && setEditingCurrency({ ...c })}
            >
              <td style={{ fontWeight: 600 }}>
                {canEdit ? <button type="button" className="table-link">{c.currencyName}</button> : c.currencyName}
              </td>
              <td>{c.description}</td>
              <td>{c.currencyRate}</td>
              <td>{c.isBaseCurrency ? 'Yes' : 'No'}</td>
              <td>
                <span className={`badge ${ragBadge(c.healthcheckState)}`}>
                  {c.healthcheckState}
                </span>
              </td>
              <td>{c.comment}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  </div>
);
