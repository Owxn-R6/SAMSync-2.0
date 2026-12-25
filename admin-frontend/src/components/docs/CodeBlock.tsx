import React, { useState } from 'react';
import { Check, Copy } from 'lucide-react';

interface CodeBlockProps {
  title?: string;
  language?: string;
  code: string;
  onCopied?: (msg: string) => void;
}

export const CodeBlock: React.FC<CodeBlockProps> = ({
  title,
  language = 'PowerShell 5.1',
  code,
  onCopied,
}) => {
  const [copied, setCopied] = useState(false);

  const handleCopy = async () => {
    try {
      if (navigator.clipboard && navigator.clipboard.writeText) {
        await navigator.clipboard.writeText(code);
      } else {
        const el = document.createElement('textarea');
        el.value = code;
        el.setAttribute('readonly', '');
        el.style.position = 'fixed';
        el.style.opacity = '0';
        document.body.appendChild(el);
        el.select();
        document.execCommand('copy');
        document.body.removeChild(el);
      }
      setCopied(true);
      onCopied?.('Copied command to clipboard.');
      window.setTimeout(() => setCopied(false), 1800);
    } catch {
      onCopied?.('Clipboard access blocked by browser.');
    }
  };

  return (
    <div className="code-block">
      <div className="code-block-header">
        <div className="code-block-meta">
          {title && <span className="code-block-title">{title}</span>}
          <span className="pill pill-muted">{language}</span>
        </div>
        <button
          type="button"
          className="btn btn-sm"
          onClick={() => void handleCopy()}
          aria-label={title ? `Copy ${title}` : 'Copy code snippet'}
        >
          {copied ? <Check size={13} /> : <Copy size={13} />}
          <span>{copied ? 'Copied' : 'Copy'}</span>
        </button>
      </div>
      <pre className="code-block-pre mono" tabIndex={0}>
        <code>{code}</code>
      </pre>
    </div>
  );
};
