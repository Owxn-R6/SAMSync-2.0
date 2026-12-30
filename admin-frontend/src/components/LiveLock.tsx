import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { adminApi } from '../api/adminApi';
import { dataModeChanged } from '../hooks/useDataMode';

export const LockedNotice: React.FC = () => (
  <div className="card" role="status">
    <h2 className="card-title">Live data is locked</h2>
    <p>
      <Link to="/settings#data-mode">Unlock it in Settings</Link> to use this.
    </p>
  </div>
);

export const UnlockedBar: React.FC = () => {
  const [error, setError] = useState('');
  const lock = async () => {
    setError('');
    try {
      await adminApi.put('/api/data-mode', { mode: 'demo' });
      dataModeChanged();
    } catch (e) {
      setError((e as Error).message);
    }
  };
  return (
    <div className="banner banner-warn" role="status">
      Live data is unlocked for everyone.{' '}
      <button type="button" className="btn btn-sm" onClick={() => void lock()}>
        Lock now
      </button>
      {error && <span role="alert"> {error}</span>}
    </div>
  );
};
