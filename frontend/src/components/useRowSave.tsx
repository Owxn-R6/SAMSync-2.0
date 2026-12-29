import React, { useState } from 'react';

/** Saves one inline edit and keeps its failure to show on the row. */
export function useRowSave() {
  const [message, setError] = useState('');
  const save = async (write: () => Promise<unknown>): Promise<boolean> => {
    setError('');
    try {
      await write();
      return true;
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to save.');
      return false;
    }
  };
  const error: React.ReactNode = message && (
    <span role="alert" style={{ display: 'block', color: 'var(--red-fg)', fontSize: 12, marginTop: 4 }}>
      {message}
    </span>
  );
  return { error, setError, save };
}
