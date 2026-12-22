import React from 'react';

export const LoadErrorBanner: React.FC<{ kind: 'load' | 'refresh'; onRetry: () => void }> = ({ kind, onRetry }) => (
  <div className="alert-error" role="alert">
    {kind === 'load'
      ? "Couldn't load live data. Some or all records are missing."
      : "Couldn't refresh live data. What you see may be out of date."}{' '}
    <button type="button" className="btn btn-sm" onClick={onRetry}>
      Retry
    </button>
  </div>
);
