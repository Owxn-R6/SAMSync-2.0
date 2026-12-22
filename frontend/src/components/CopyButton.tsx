import React from 'react';
import { Copy } from 'lucide-react';
import { useToast } from '../context/ToastContext';

export const CopyButton: React.FC<{ value: string; label: string }> = ({ value, label }) => {
  const { showToast } = useToast();
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(value);
      showToast(`Copied ${value}`);
    } catch {
      showToast('Could not copy. Select the text and copy it by hand.', 'error');
    }
  };
  return (
    <button type="button" className="btn-icon" aria-label={label} title={label} onClick={() => void copy()}>
      <Copy size={14} aria-hidden="true" />
    </button>
  );
};
