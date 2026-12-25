import React from 'react';
import { ChevronRight } from 'lucide-react';
import { Link } from 'react-router-dom';
import { PlatformConnection } from '../types';
import { PlatformDef, tally, Tally, VendorDef, VENDORS } from './vendors';

// The big buttons on the Connections page. The look follows ORBIT's team doors (orbit/web/northstar/styles/07-briefing.css)

export type LoadState = 'loading' | 'failed' | 'ready';

const Summary: React.FC<{ count: Tally; state: LoadState }> = ({ count, state }) => {
  if (state === 'loading') return <>Loading…</>;
  if (state === 'failed') return <>Couldn&apos;t load its connections</>;
  if (count.total === 0) return <>No connections yet</>;
  if (count.attention > 0) {
    return (
      <>
        <strong>{count.attention}</strong> of {count.total} {count.total === 1 ? 'connection' : 'connections'}{' '}
        {count.attention === 1 ? 'needs' : 'need'} attention
      </>
    );
  }
  return (
    <>
      <strong>{count.total}</strong> {count.total === 1 ? 'connection' : 'connections'}, nothing needs attention
    </>
  );
};

const Door: React.FC<{ to: string; name: string; colour: string; main?: boolean; note?: string; children: React.ReactNode }> = ({
  to,
  name,
  colour,
  main,
  note,
  children,
}) => (
  <Link to={to} className={`vendor-door ${main ? 'main' : ''}`} style={{ '--vendor': colour } as React.CSSProperties}>
    <span className="vendor-dot" aria-hidden="true" />
    <span className="vendor-door-text">
      <b>{name}</b>
      {note && <em>{note}</em>}
      <small>{children}</small>
    </span>
    <ChevronRight size={17} className="vendor-chevron" aria-hidden="true" />
  </Link>
);

export const VendorDoors: React.FC<{ connections: PlatformConnection[]; state: LoadState }> = ({ connections, state }) => (
  <nav className="vendor-doors" aria-label="Vendors">
    {VENDORS.map((v, i) => (
      <Door
        key={v.slug}
        to={`/connections/${v.slug}`}
        name={v.name}
        colour={v.colour}
        main={i === 0}
        note={i === 0 ? 'Atlas, SLM / SPE, CCO, One and ITV' : undefined}
      >
        <Summary count={tally(connections, v.platforms)} state={state} />
      </Door>
    ))}
  </nav>
);

export const PlatformDoors: React.FC<{ vendor: VendorDef; connections: PlatformConnection[]; state: LoadState }> = ({
  vendor,
  connections,
  state,
}) => (
  <nav className="vendor-doors" aria-label={`${vendor.name} platforms`}>
    {vendor.platforms.map((p) => (
      <Door key={p.slug} to={`/connections/${vendor.slug}/${p.slug}`} name={p.name} colour={vendor.colour} note={p.about}>
        <Summary count={tally(connections, [p])} state={state} />
      </Door>
    ))}
  </nav>
);

export const Trail: React.FC<{ vendor: VendorDef; platform: PlatformDef | null }> = ({ vendor, platform }) => (
  <nav className="vendor-trail" aria-label="You are here">
    <Link to="/connections">Connections</Link>
    <ChevronRight size={13} aria-hidden="true" />
    {platform && vendor.platforms.length > 1 ? (
      <>
        <Link to={`/connections/${vendor.slug}`}>{vendor.name}</Link>
        <ChevronRight size={13} aria-hidden="true" />
        <span aria-current="page">{platform.name}</span>
      </>
    ) : (
      <span aria-current="page">{vendor.name}</span>
    )}
  </nav>
);
