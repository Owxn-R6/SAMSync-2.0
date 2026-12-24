import { useEffect, useState } from 'react';
import { apiJson } from '../api/client';
import { diffDocuments, fieldValue, SectionDiff } from '../data/documentDiff';
import { DocumentSnapshotSummary, RoleName } from '../types';
import { Combobox } from './Combobox';

type Field = { path: string; before: string | null; after: string | null };
type Result = { key: string; fields?: Field[]; sections?: SectionDiff[]; error?: string };

const label = (s: DocumentSnapshotSummary) => `v${s.versionLabel ?? s.versionNumber} (${s.status})`;

/** Issue #137: what changed between two generated versions. Read-only. */
export function VersionCompare({
  documentId,
  snapshots,
  role,
}: {
  documentId: string;
  snapshots: DocumentSnapshotSummary[];
  role: RoleName;
}) {
  // Newest first, so this starts as latest against the one before it.
  const [fromId, setFromId] = useState(snapshots[1].id);
  const [toId, setToId] = useState(snapshots[0].id);
  const [loaded, setLoaded] = useState<Result | null>(null);
  // Anything loaded for another pair of versions is out of date.
  const key = `${fromId}:${toId}`;
  const result = loaded?.key === key ? loaded : null;

  useEffect(() => {
    let stale = false;
    apiJson<{ fields: Field[]; fromHtml: string; toHtml: string }>(
      `/documents/${encodeURIComponent(documentId)}/snapshots/${encodeURIComponent(toId)}/changes?from=${encodeURIComponent(fromId)}`,
      role,
    )
      .then((r) => {
        if (!stale) setLoaded({ key: `${fromId}:${toId}`, fields: r.fields, sections: diffDocuments(r.fromHtml, r.toHtml) });
      })
      .catch((err: unknown) => {
        if (!stale) setLoaded({ key: `${fromId}:${toId}`, error: err instanceof Error ? err.message : 'Failed to compare versions.' });
      });
    return () => {
      stale = true;
    };
  }, [documentId, fromId, toId, role]);

  const picker = (id: string, text: string, value: string, onChange: (v: string) => void) => (
    <>
      <label htmlFor={id}>{text}</label>
      <Combobox id={id} value={value} onChange={(e) => onChange(e.target.value)}>
        {snapshots.map((s) => (
          <option key={s.id} value={s.id}>
            {label(s)}
          </option>
        ))}
      </Combobox>
    </>
  );

  return (
    <div className="card">
      <div className="card-header">
        <h3>What changed</h3>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
          {picker('compare-from', 'From', fromId, setFromId)}
          {picker('compare-to', 'To', toId, setToId)}
        </div>
      </div>
      <div className="card-body" aria-live="polite">
        {result?.error && <p role="alert">{result.error}</p>}
        {!result && <p>Comparing...</p>}
        {result?.fields?.length === 0 && result.sections?.length === 0 && <p>No differences in data or text.</p>}
        {result?.fields && result.fields.length > 0 && (
          <>
            <h4>Fields{result.fields.length === 200 ? ' (first 200)' : ''}</h4>
            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Field</th>
                    <th>Before</th>
                    <th>After</th>
                  </tr>
                </thead>
                <tbody>
                  {result.fields.map((f) => (
                    <tr key={f.path}>
                      <td>{f.path.replace(/^(scalars|customFields)\./, '')}</td>
                      <td>{fieldValue(f.before)}</td>
                      <td>{fieldValue(f.after)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </>
        )}
        {result?.sections?.map((s, i) => (
          <section key={i}>
            <h4>
              {s.title} <span className="badge badge-gray">{s.status}</span>
            </h4>
            <ul style={{ listStyle: 'none', padding: 0 }}>
              {s.lines.map((line, n) => (
                <li key={n}>
                  <span className={`badge ${line.type === 'added' ? 'badge-green' : 'badge-amber'}`}>{line.type}</span>{' '}
                  {line.type === 'added' ? <ins>{line.text}</ins> : <del>{line.text}</del>}
                </li>
              ))}
            </ul>
          </section>
        ))}
      </div>
    </div>
  );
}
