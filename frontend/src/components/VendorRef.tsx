import React from 'react';
import { Link } from 'react-router-dom';
import { findVendorCase, linkedCases, vendorRefParts } from '../data/caseColumns';
import { SupportCase } from '../types';

const CaseLink: React.FC<{ to: SupportCase; title?: string }> = ({ to, title }) => (
  <Link to={`/cases/${to.id}`} className="table-link" title={title} onClick={(e) => e.stopPropagation()}>
    {to.caseNumber}
  </Link>
);

/**
 * A case's Vendor Reference, as written (people add notes and a second reference: "Ref 1 / Ref 2"), with each case
 * number in it linked to that vendor case when SAMSync has it; "Not raised" when the field is empty. Vendor cases linked
 * by hand follow it. On a vendor case (issue #484): the customer cases it is linked to.
 */
export const VendorRef: React.FC<{ supportCase: SupportCase; cases: SupportCase[] }> = ({ supportCase, cases }) => {
  const links = linkedCases(supportCase, cases);
  if (supportCase.isVendorCase) {
    return (
      <>
        {links.map(({ linked }, i) => (
          <React.Fragment key={linked.id}>
            {i > 0 && ', '}
            <CaseLink to={linked} title={`Customer case${linked.accountName ? ` for ${linked.accountName}` : ''}`} />
          </React.Fragment>
        ))}
      </>
    );
  }
  const ref = supportCase.customerReference?.trim() ?? '';
  const parts = vendorRefParts(ref);
  // Linked by hand and not already in the reference
  const extra = links.filter(({ linked }) => !parts.some((p) => p.isRef && p.text === linked.caseNumber));
  if (!ref && extra.length === 0) return <span style={{ color: 'var(--muted)' }}>Not raised</span>;
  return (
    <>
      {parts.map((part, i) => {
        const vendorCase = part.isRef ? findVendorCase(cases, part.text) : undefined;
        if (vendorCase) return <CaseLink key={i} to={vendorCase} />;
        return part.isRef ? (
          <span key={i} title="No vendor case with this reference in Sync yet">
            {part.text}
          </span>
        ) : (
          <React.Fragment key={i}>{part.text}</React.Fragment>
        );
      })}
      {extra.map(({ linked }, i) => (
        <React.Fragment key={linked.id}>
          {ref || i > 0 ? ', ' : ''}
          <CaseLink to={linked} title="Vendor case linked by hand" />
        </React.Fragment>
      ))}
    </>
  );
};
