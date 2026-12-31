import React, { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { HELP_CHEAT_SHEETS } from '../data/helpCheatSheets';

const HelpVideo: React.FC<{ id: string; title: string; about: string }> = ({ id, title, about }) => {
  // No video where none has been uploaded, such as a developer's own machine
  const [there, setThere] = useState(true);
  if (!there) return null;
  return (
    <section className="card" aria-labelledby={id} style={{ marginBottom: 16 }}>
      <div className="card-header">
        <h2 id={id}>{title}</h2>
      </div>
      <div className="card-body">
        <p className="page-desc">{about} Every customer in it is made up.</p>
        <video
          controls
          preload="metadata"
          src={`/api/help/media/${id}.mp4`}
          aria-labelledby={id}
          onError={() => setThere(false)}
          style={{ display: 'block', width: '100%', maxWidth: 960, aspectRatio: '16 / 9', margin: '12px auto 0', borderRadius: 8, background: '#000' }}
        />
      </div>
    </section>
  );
};

export const HelpPage: React.FC = () => {
  const [query, setQuery] = useState('');

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return HELP_CHEAT_SHEETS;
    return HELP_CHEAT_SHEETS.filter(
      (sheet) =>
        sheet.title.toLowerCase().includes(q) ||
        sheet.summary.toLowerCase().includes(q) ||
        sheet.keywords.some((kw) => kw.toLowerCase().includes(q)) ||
        sheet.steps.some((step) => step.toLowerCase().includes(q))
    );
  }, [query]);

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Help &amp; Cheat Sheets</h1>
          <p className="page-desc">
            Practical quick-reference guides for everyday Sync workflows, shortcuts, and Softcat SAM terminology.
          </p>
        </div>
      </div>

      <HelpVideo id="sync-quick-start" title="Sync quick start video" about="A five minute tour of Sync." />
      <HelpVideo id="orbit-quick-start" title="ORBIT quick start video" about="A four minute tour of ORBIT." />

      <div className="toolbar">
        <div className="toolbar-left">
          <label htmlFor="help-filter" className="sr-only">
            Filter cheat sheets
          </label>
          <input
            id="help-filter"
            type="search"
            className="input"
            placeholder="Filter workflows, terms, or shortcuts..."
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            style={{ minWidth: 280 }}
          />
          {query && (
            <button type="button" className="btn btn-ghost btn-sm" onClick={() => setQuery('')}>
              Clear
            </button>
          )}
        </div>
        <span className="badge badge-gray" aria-live="polite">
          {filtered.length} of {HELP_CHEAT_SHEETS.length}
        </span>
      </div>

      {filtered.length === 0 ? (
        <div className="card">
          <div className="empty-state">
            <p>No cheat sheets match &ldquo;{query.trim()}&rdquo;.</p>
            <button type="button" className="btn btn-ghost btn-sm" onClick={() => setQuery('')}>
              Show all cheat sheets
            </button>
          </div>
        </div>
      ) : (
        <div className="detail-grid">
          {filtered.map((sheet) => (
            <article
              key={sheet.id}
              className="card"
              style={{ marginBottom: 0, display: 'flex', flexDirection: 'column' }}
            >
              <div className="card-header">
                <h2>{sheet.title}</h2>
              </div>
              <div
                className="card-body"
                style={{ flex: 1, display: 'flex', flexDirection: 'column', gap: 12 }}
              >
                <p className="page-desc">{sheet.summary}</p>
                <ul
                  style={{
                    margin: 0,
                    paddingLeft: 18,
                    display: 'flex',
                    flexDirection: 'column',
                    gap: 6,
                    fontSize: 13.5,
                    lineHeight: 1.5,
                  }}
                >
                  {sheet.steps.map((step, idx) => (
                    <li key={idx}>{step}</li>
                  ))}
                </ul>
                {sheet.links.length > 0 && (
                  <div
                    style={{
                      marginTop: 'auto',
                      paddingTop: 4,
                      display: 'flex',
                      flexWrap: 'wrap',
                      gap: 8,
                    }}
                  >
                    {sheet.links.map((link) => (
                      <Link key={link.to} to={link.to} className="btn btn-ghost btn-sm">
                        {link.label}
                      </Link>
                    ))}
                  </div>
                )}
              </div>
            </article>
          ))}
        </div>
      )}
    </div>
  );
};
