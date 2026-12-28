import React from 'react';
import { Save, X } from 'lucide-react';
import { CatalogProduct, groupCatalogBySet } from '../../data/accountFieldOptions';
import { AccountProduct } from '../../types';
import { Combobox } from '../../components/Combobox';

interface Props {
  product: AccountProduct;
  onChange: (product: AccountProduct) => void;
  catalog: CatalogProduct[];
  catalogError: string;
  onSubmit: (e: React.FormEvent) => void;
  onClose: () => void;
}

/** Slide-over drawer to add a product from the catalog to the account. */
export function ProductDrawer({ product: addingProduct, onChange: setAddingProduct, catalog: productCatalog, catalogError, onSubmit, onClose }: Props) {
  return (
    <div className="overlay" data-dismiss onClick={onClose}>
      <div className="drawer" onClick={(e) => e.stopPropagation()}>
        <div className="drawer-header">
          <h3>Add Customer Product</h3>
          <button className="btn-icon" aria-label="Close" onClick={onClose}>
            <X size={18} />
          </button>
        </div>
        <form onSubmit={onSubmit} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
          <div className="drawer-body">
            <div className="form-grid">
              <div className="form-group full">
                <label htmlFor="ap-product-name">Product Name *</label>
                <Combobox
                  id="ap-product-name"
                  className="select"
                  required
                  value={addingProduct.productName}
                  onChange={(e) => {
                    const match = productCatalog.find((p) => p.productName === e.target.value);
                    setAddingProduct({
                      ...addingProduct,
                      productName: e.target.value,
                      productSet: match?.productSet ?? '',
                      productVendor: match?.productVendor ?? '',
                    });
                  }}
                >
                  <option value="">
                    {productCatalog.length === 0 && !catalogError ? 'Loading products…' : 'Select a product'}
                  </option>
                  {groupCatalogBySet(productCatalog).map(([set, products]) => (
                    <optgroup key={set} label={set}>
                      {products.map((p) => (
                        <option key={p.productName} value={p.productName}>
                          {p.productName}
                        </option>
                      ))}
                    </optgroup>
                  ))}
                </Combobox>
                {catalogError && <span role="alert" style={{ color: 'var(--red-fg)', fontSize: 12 }}>{catalogError}</span>}
              </div>
              <div className="form-group">
                <label htmlFor="ap-product-set">Product Set</label>
                <input
                  id="ap-product-set"
                  className="input"
                  readOnly
                  disabled
                  placeholder="Set by the product"
                  value={addingProduct.productSet}
                />
              </div>
              <div className="form-group">
                <label htmlFor="acc-order-reference">Order Reference</label>
                <input id="acc-order-reference"
                  className="input"
                  value={addingProduct.orderReference}
                  onChange={(e) =>
                    setAddingProduct({ ...addingProduct, orderReference: e.target.value })
                  }
                />
              </div>
            </div>
          </div>
          <div className="modal-footer">
            <button type="button" className="btn" onClick={onClose}>
              Cancel
            </button>
            <button type="submit" className="btn btn-primary">
              <Save size={14} /> Add Product
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
