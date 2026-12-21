import React from 'react';
import { Link } from 'react-router-dom';
import { findVendorCase, vendorRefParts } from '../data/caseColumns';
import { SupportCase } from '../types';

/**
 * A case's Vendor Reference, as written (people add notes and a second reference: "Ref 1 / Ref 2"), with each case
 * number in it linked to that vendor case when SAMSync has it; "Not raised" when the field is empty.
 */
export const VendorRef: React.FC<{ supportCase: SupportCase; cases: SupportCase[] }> = ({ supportCase, cases }) => {
  if (supportCase.isVendorCase) return null; // it is the vendor case
  const ref = supportCase.customerReference?.trim() ?? '';
  if (!ref) return <span style={{ color: 'var(--muted)' }}>Not raised</span>;
  return (
    <>
      {vendorRefParts(ref).map((part, i) => {
        const vendorCase = part.isRef ? findVendorCase(cases, part.text) : undefined;
        if (vendorCase) {
          return (
            <Link key={i} to={`/cases/${vendorCase.id}`} className="table-link" onClick={(e) => e.stopPropagation()}>
              {part.text}
            </Link>
          );
        }
        return part.isRef ? (
          <span key={i} title="No vendor case with this reference in SAMSync yet">
            {part.text}
          </span>
        ) : (
          <React.Fragment key={i}>{part.text}</React.Fragment>
        );
      })}
    </>
  );
};
