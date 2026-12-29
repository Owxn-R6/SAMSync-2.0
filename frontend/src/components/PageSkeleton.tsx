import React from 'react';

/** Shown while a lazily loaded page or tab arrives. */
export const PageSkeleton: React.FC = () => (
  <div className="route-skeleton" aria-busy="true" aria-label="Loading page">
    <div className="skeleton-bar skeleton-title" />
    <div className="skeleton-grid">
      <div className="skeleton-card" />
      <div className="skeleton-card" />
      <div className="skeleton-card" />
    </div>
  </div>
);
