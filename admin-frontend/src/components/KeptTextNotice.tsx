import React, { useSyncExternalStore } from 'react';
import { draftKeeper } from '../utils/draftKeeper';

/** Shown while text kept from an expired session hasn't all been put back. */
export const KeptTextNotice: React.FC = () => {
  const count = useSyncExternalStore(draftKeeper.subscribe, draftKeeper.count);
  if (count === 0) return null;
  return (
    <div className="banner banner-warn" role="status">
      Some text you hadn't saved was kept. It goes back when you open the form you typed it in.{' '}
      <button type="button" className="btn btn-sm" onClick={() => draftKeeper.clear()}>
        Discard
      </button>
    </div>
  );
};
