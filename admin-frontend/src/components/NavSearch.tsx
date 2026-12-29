import React, { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { searchNav } from './nav';

/** Jumps to any page, tab or settings card by name. Ctrl+K (handled by Layout) focuses it. */
export const NavSearch: React.FC<{ inputRef: React.RefObject<HTMLInputElement | null> }> = ({ inputRef }) => {
  const [query, setQuery] = useState('');
  const navigate = useNavigate();
  const results = searchNav(query);
  const done = () => {
    setQuery('');
    document.getElementById('main-content')?.focus();
  };

  // Enter opens the first match; the arrow keys walk the matches
  const onKeyDown = (e: React.KeyboardEvent<HTMLDivElement>) => {
    const items = [...e.currentTarget.querySelectorAll<HTMLElement>('input, a')];
    const at = items.indexOf(e.target as HTMLElement);
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      items[(at + (e.key === 'ArrowDown' ? 1 : -1) + items.length) % items.length]?.focus();
    } else if (e.key === 'Escape') {
      setQuery('');
      inputRef.current?.focus();
    } else if (e.key === 'Enter' && at === 0 && results[0]) {
      done();
      navigate(results[0].to);
    }
  };

  return (
    <div className="nav-search" role="search" onKeyDown={onKeyDown}>
      <input
        ref={inputRef}
        type="search"
        aria-label="Search pages and settings"
        aria-keyshortcuts="Control+K"
        placeholder="Search (Ctrl+K)"
        value={query}
        onChange={(e) => setQuery(e.target.value)}
      />
      <span className="sr-only" role="status">
        {query.trim() ? `${results.length} result${results.length === 1 ? '' : 's'}` : ''}
      </span>
      {query.trim() && (
        <ul className="nav-results">
          {results.map((r) => (
            <li key={r.to}>
              <Link to={r.to} onClick={done}>
                {r.label}
                {r.page && <small>{r.page}</small>}
              </Link>
            </li>
          ))}
          {!results.length && <li className="nav-no-result">Nothing matches.</li>}
        </ul>
      )}
    </div>
  );
};
