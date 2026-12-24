import React from 'react';
import { X } from 'lucide-react';
import type { DocumentCurrency, HealthStatus } from '../../types';
import { upsertById, type DocTabProps } from './shared';
import { Combobox } from '../../components/Combobox';

interface Props extends DocTabProps {
  editingCurrency: DocumentCurrency;
  setEditingCurrency: (currency: DocumentCurrency | null) => void;
}

/** Adds or edits a currency in the draft. */
export const CurrencyDrawer: React.FC<Props> = ({ draft, canEdit, patch, editingCurrency, setEditingCurrency }) => {
  const handleSaveCurrency = (e: React.FormEvent) => {
    e.preventDefault();
    if (!canEdit) return;
    patch({ currencies: upsertById(draft.currencies, editingCurrency) });
    setEditingCurrency(null);
  };

  return (
    <div className="overlay" data-dismiss onClick={() => setEditingCurrency(null)}>
      <div className="drawer" onClick={(e) => e.stopPropagation()}>
        <div className="drawer-header">
          <h3>Currency Management</h3>
          <button className="btn-icon" aria-label="Close" onClick={() => setEditingCurrency(null)}>
            <X size={18} />
          </button>
        </div>
        <form onSubmit={handleSaveCurrency} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
          <div className="drawer-body">
            <div className="form-grid">
              <div className="form-group">
                <label htmlFor="doc-currency-name">Currency Name *</label>
                <input id="doc-currency-name"
                  className="input"
                  required
                  value={editingCurrency.currencyName}
                  onChange={(e) =>
                    setEditingCurrency({ ...editingCurrency, currencyName: e.target.value })
                  }
                />
              </div>
              <div className="form-group">
                <label htmlFor="doc-rate">Rate</label>
                <input id="doc-rate"
                  className="input"
                  type="number"
                  step="0.01"
                  value={editingCurrency.currencyRate}
                  onChange={(e) =>
                    setEditingCurrency({
                      ...editingCurrency,
                      currencyRate: Number(e.target.value),
                    })
                  }
                />
              </div>
              <div className="form-group full">
                <label htmlFor="doc-description">Description</label>
                <input id="doc-description"
                  className="input"
                  value={editingCurrency.description}
                  onChange={(e) =>
                    setEditingCurrency({ ...editingCurrency, description: e.target.value })
                  }
                />
              </div>
              <div className="form-group">
                <label htmlFor="doc-hc-state">HC State</label>
                <Combobox id="doc-hc-state"
                  className="select"
                  value={editingCurrency.healthcheckState}
                  onChange={(e) =>
                    setEditingCurrency({
                      ...editingCurrency,
                      healthcheckState: e.target.value as HealthStatus,
                    })
                  }
                >
                  <option value="Green">Green</option>
                  <option value="Amber">Amber</option>
                  <option value="Red">Red</option>
                </Combobox>
              </div>
              <div className="form-group full">
                <label htmlFor="doc-hc-comment">HC Comment</label>
                <textarea id="doc-hc-comment"
                  className="textarea"
                  rows={3}
                  value={editingCurrency.comment}
                  onChange={(e) =>
                    setEditingCurrency({ ...editingCurrency, comment: e.target.value })
                  }
                />
              </div>
            </div>
          </div>
          <div className="modal-footer">
            <button type="button" className="btn" onClick={() => setEditingCurrency(null)}>
              Cancel
            </button>
            <button type="submit" className="btn btn-primary">
              Save Currency
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};
