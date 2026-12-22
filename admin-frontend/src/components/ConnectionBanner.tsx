import React from 'react';
import { checkConnection } from '../api/connection';

export const ConnectionBanner: React.FC = () => (
  <div className="banner banner-error" role="alert">
    Can't reach the Admin Console API. What you've typed is still here; this checks again every few seconds.{' '}
    <button type="button" className="btn btn-sm" onClick={() => void checkConnection()}>
      Retry
    </button>
  </div>
);
