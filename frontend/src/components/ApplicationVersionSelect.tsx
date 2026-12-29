import React, { useEffect, useState } from 'react';
import { apiJson } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { LatestProductRelease, LatestReleases } from '../types';
import { Combobox } from './Combobox';
import { formatDate } from '../utils/localDate';

/**
 * Application version picker for documents: every version of every product on the Product Releases page, grouped by
 * product. A value that isn't a synced version (typed before, or not synced yet) stays as an option. With no synced
 * releases it is a plain text box, so a version can still be entered.
 */
export const ApplicationVersionSelect: React.FC<{
  id?: string;
  value: string;
  disabled?: boolean;
  onChange: (value: string) => void;
}> = ({ id, value, disabled, onChange }) => {
  const { role, authStatus } = useRole();
  const [products, setProducts] = useState<LatestProductRelease[] | null>(null);

  useEffect(() => {
    if (authStatus === 'loading') return;
    let live = true;
    apiJson<LatestReleases>('/vendor-releases/latest', role)
      .then((d) => live && setProducts(d.products ?? []))
      .catch(() => live && setProducts([]));
    return () => {
      live = false;
    };
  }, [role, authStatus]);

  if (!products || products.length === 0) {
    return <input id={id} className="input" disabled={disabled} value={value} onChange={(e) => onChange(e.target.value)} />;
  }

  const known = products.some((p) => (p.versions ?? [{ version: p.version }]).some((v) => v.version === value));
  return (
    <Combobox id={id} className="select" disabled={disabled} value={value} onChange={(e) => onChange(e.target.value)}>
      <option value="">Not set</option>
      {value && !known && <option value={value}>{value} (not in Product Releases)</option>}
      {products.map((p) => (
        <optgroup key={`${p.vendor}|${p.productSlug}`} label={p.productName}>
          {(p.versions ?? [{ version: p.version, releaseDate: p.releaseDate }]).map((v) => (
            <option key={v.version} value={v.version}>
              {v.version} ({formatDate(v.releaseDate)})
            </option>
          ))}
        </optgroup>
      ))}
    </Combobox>
  );
};
