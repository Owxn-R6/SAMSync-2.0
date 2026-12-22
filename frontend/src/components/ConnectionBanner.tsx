import React from 'react';
import { checkConnection } from '../api/connection';

export const ConnectionBanner: React.FC = () => (
  <div className="alert-error" role="alert">
    Can't reach SAMSync. What you've typed is still here; this checks again every few seconds.{' '}
    <button type="button" className="btn btn-sm" onClick={() => void checkConnection()}>
      Retry
    </button>
  </div>
);
