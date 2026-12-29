import React, { useState } from 'react';
import { Save, X } from 'lucide-react';
import { CatalogProduct, groupCatalogBySet } from '../../data/accountFieldOptions';
import { productPlatform } from '../../data/productPlatforms';
import { AccountProduct } from '../../types';
import { Combobox } from '../../components/Combobox';

interface Props {
  product: AccountProduct;
  onChange: (product: AccountProduct) => void;
  catalog: CatalogProduct[];
  catalogError: string;
  /** From customerPlatforms(account). */
  platforms: string[];
  /** Names of the products the customer already has. */
  addedNames: string[];
  onSubmit: (e: React.FormEvent) => void;
  onClose: () => void;
}

/** Slide-over drawer to add a product from the catalog to the account. */
export function ProductDrawer({ product: addingProduct, onChange: setAddingProduct, catalog: productCatalog, catalogError, platforms, addedNames, onSubmit, onClose }: Props) {
  const [showAll, setShowAll] = useState(false);
  const onPlatform = (p: CatalogProduct) => {
    const of = productPlatform(p.productSet);
    return of.length === 0 || of.some((x) => platforms.includes(x));
  };
  // No toggle when the platform matches nothing in the catalogue (or everything): the full list shows
  const canFilter =
    productCatalog.some((p) => productPlatform(p.productSet).some((x) => platforms.includes(x))) &&
    !productCatalog.every(onPlatform);
  const offered =
    canFilter && !showAll
      ? productCatalog.filter((p) => onPlatform(p) || p.productName === addingProduct.productName)
      : productCatalog;
  const groups = groupCatalogBySet(
    offered.map((p) => (productPlatform(p.productSet).length ? p : { ...p, productSet: 'Other' })),
  );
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
                  aria-describedby={canFilter ? 'ap-product-filter' : undefined}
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
                  {groups.map(([set, products]) => (
                    <optgroup key={set} label={set} data-count>
                      {products.map((p) => {
                        const added = addedNames.includes(p.productName);
                        return (
                          <option
                            key={p.productName}
                            value={p.productName}
                            disabled={added}
                            data-search={`${set}\n${p.productVendor}`}
                          >
                            {added ? `${p.productName} (Already added)` : p.productName}
                          </option>
                        );
                      })}
                    </optgroup>
                  ))}
                </Combobox>
                {canFilter && (
                  <>
                    <span id="ap-product-filter" style={{ color: 'var(--muted)', fontSize: 12 }}>
                      {showAll ? 'Showing all products.' : `Showing products for ${platforms.join(', ')}.`}
                    </span>
                    <label style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                      <input type="checkbox" checked={showAll} onChange={(e) => setShowAll(e.target.checked)} />
                      Show all products
                    </label>
                  </>
                )}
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
