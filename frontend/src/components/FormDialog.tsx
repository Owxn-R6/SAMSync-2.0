import React from 'react';
import { X } from 'lucide-react';

/** A titled modal. Focus, Escape and the unsaved-text question come from utils/dialogFocus. */
export const FormDialog: React.FC<{ title: string; onClose: () => void; children: React.ReactNode }> = ({ title, onClose, children }) => (
  <div className="overlay-center" data-dismiss onClick={onClose}>
    <div className="modal" role="dialog" aria-modal="true" aria-label={title} onClick={(e) => e.stopPropagation()}>
      <div className="modal-header">
        <h3>{title}</h3>
        <button type="button" className="btn-icon" aria-label="Close" onClick={onClose}>
          <X size={18} />
        </button>
      </div>
      <div className="modal-body">{children}</div>
    </div>
  </div>
);
