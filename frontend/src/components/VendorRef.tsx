import React from 'react';
import { Link } from 'react-router-dom';
import { findVendorCase } from '../data/caseColumns';
import { SupportCase } from '../types';

/** A case's Vendor Reference: a link to that vendor case when SAMSync has it, "Not raised" when there is none. */
export const VendorRef: React.FC<{ supportCase: SupportCase; cases: SupportCase[] }> = ({ supportCase, cases }) => {
  if (supportCase.isVendorCase) return null; // it is the vendor case
  const ref = supportCase.customerReference ?? '';
  if (!ref) return <span style={{ color: 'var(--muted)' }}>Not raised</span>;
  const vendorCase = findVendorCase(cases, ref);
  return vendorCase ? (
    <Link to={`/cases/${vendorCase.id}`} className="table-link" onClick={(e) => e.stopPropagation()}>
      {ref}
    </Link>
  ) : (
    <span title="No vendor case with this reference in SAMSync yet">{ref}</span>
  );
};
