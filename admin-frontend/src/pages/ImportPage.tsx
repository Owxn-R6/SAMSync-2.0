import { useCallback, useEffect, useState } from 'react';
import { adminApi, ApiError } from '../api/adminApi';
import { describeChanges, ImportType, Mapping, mappingForHeaders, RowResult, unmappedColumns } from '../utils/importRows';
import { Combobox } from '../components/Combobox';
import { confirmDialog } from '../utils/confirmDialog';

interface Batch {
  id: string;
  recordType: string;
  fileName: string;
  createdCount: number;
  updatedCount: number;
  skippedCount: number;
  appliedAt: string;
  undoneAt: string | null;
  appliedBy: string | null;
}

interface ImportInfo {
  maxFileBytes: number;
  maxRows: number;
  types: ImportType[];
  mappings: Record<string, Record<string, Mapping>>;
  batches: Batch[];
}

interface Preview {
  headers: string[];
  mapping: Mapping;
  mappingError?: string;
  counts?: { create: number; update: number; skip: number; error: number };
  rows?: RowResult[];
  /** Issue #488: values the import adds to a dropdown list, as "List: value". */
  newListValues?: string[];
}

// Issue #403: bulk import of customers, contacts, consultancy projects and tasks, renewals and account products. The API decides everything; this
// page sends the file and the column mapping, and shows the dry run before anything is written.
export function ImportPage({ onToast }: { onToast: (msg: string, kind?: 'info' | 'error') => void }) {
  const [info, setInfo] = useState<ImportInfo | null>(null);
  const [recordType, setRecordType] = useState('customers');
  const [file, setFile] = useState<File | null>(null);
  const [preview, setPreview] = useState<Preview | null>(null);
  const [mapping, setMapping] = useState<Mapping>({});
  const [mappingName, setMappingName] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState('');

  const fail = useCallback((err: unknown) => setMessage(err instanceof ApiError ? err.message : 'Something went wrong.'), []);
  const load = useCallback(() => adminApi.get<ImportInfo>('/api/bulk-import').then(setInfo, fail), [fail]);
  useEffect(() => {
    void load();
  }, [load]);

  const type = info?.types.find((t) => t.key === recordType);
  const saved = info?.mappings[recordType] ?? {};

  const send = async (path: string, withMapping: Mapping | null) => {
    const form = new FormData();
    form.append('file', file!);
    form.append('recordType', recordType);
    if (withMapping) form.append('mapping', JSON.stringify(withMapping));
    return adminApi.postFormData<Preview & { batchId?: string }>(path, form);
  };

  const check = async (withMapping: Mapping | null) => {
    if (!file) return;
    if (info && file.size > info.maxFileBytes) {
      setMessage(`The file must be ${info.maxFileBytes / 1_000_000} MB or smaller.`);
      return;
    }
    setBusy(true);
    setMessage('');
    try {
      const res = await send('/api/bulk-import/preview', withMapping);
      setPreview(res);
      setMapping(res.mapping ?? {});
    } catch (err) {
      setPreview(null);
      fail(err);
    } finally {
      setBusy(false);
    }
  };

  const apply = async () => {
    const counts = preview?.counts;
    if (!counts || !(await confirmDialog({ title: 'Import into the live data?', message: `Create ${counts.create} and update ${counts.update} ${type?.label.toLowerCase()}.`, confirmLabel: 'Import' }))) return;
    setBusy(true);
    try {
      await send('/api/bulk-import/apply', mapping);
      const added = preview?.newListValues ?? [];
      onToast(`Imported: ${counts.create} created, ${counts.update} updated.${added.length ? ` Added to the dropdown lists: ${added.join(', ')}.` : ''}`);
      setPreview(null);
      setFile(null);
      await load();
    } catch (err) {
      fail(err);
    } finally {
      setBusy(false);
    }
  };

  const undo = async (batch: Batch) => {
    if (!(await confirmDialog({ title: `Undo the import of ${batch.fileName}?`, message: 'Records it created are archived and changed fields go back.', confirmLabel: 'Undo import' }))) return;
    try {
      await adminApi.post(`/api/bulk-import/batches/${batch.id}/undo`);
      onToast('Import undone.');
      await load();
    } catch (err) {
      fail(err);
    }
  };

  const saveMapping = async () => {
    try {
      const res = await adminApi.put<{ mappings: ImportInfo['mappings'] }>('/api/bulk-import/mappings', { recordType, name: mappingName.trim(), mapping });
      setInfo((i) => (i ? { ...i, mappings: res.mappings } : i));
      onToast('Mapping saved.');
    } catch (err) {
      fail(err);
    }
  };

  const pickSaved = (name: string) => {
    if (!preview || !saved[name]) return;
    setMappingName(name);
    void check(mappingForHeaders(saved[name], preview.headers));
  };

  const unmapped = preview ? unmappedColumns(preview.headers, mapping) : [];
  const mapped = JSON.stringify(mapping) !== JSON.stringify(preview?.mapping ?? {});
  const canApply = !!preview?.counts && preview.counts.error === 0 && preview.counts.create + preview.counts.update > 0 && !mapped && !busy;

  return (
    <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1fr)', gap: 16 }}>
      <div className="page-header" style={{ marginBottom: 0 }}>
        <div>
          <h1>Import</h1>
          <p>
              CSV or Excel (.xlsx), up to {info ? `${info.maxFileBytes / 1_000_000} MB and ${info.maxRows.toLocaleString()} rows` : '...'}. Writes to
              the live data. Rows are matched to existing records (customers by ServiceNow ID, then exact name); a blank cell leaves
              the field as it is. Nothing is written until you confirm the import.
          </p>
        </div>
      </div>

      <div className="card">
        <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', alignItems: 'end', padding: 16 }}>
          <label>
            Records
            <Combobox
              value={recordType}
              onChange={(e) => {
                setRecordType(e.target.value);
                setPreview(null);
              }}
            >
              {info?.types.map((t) => (
                <option key={t.key} value={t.key}>{t.label}</option>
              ))}
            </Combobox>
          </label>
          <label>
            File
            <input
              type="file"
              style={{ maxWidth: '100%' }}
              accept=".csv,.xlsx"
              onChange={(e) => {
                setFile(e.target.files?.[0] ?? null);
                setPreview(null);
              }}
            />
          </label>
          <button type="button" className="btn btn-primary" disabled={!file || busy} onClick={() => void check(null)}>
            {busy ? 'Checking...' : 'Check file'}
          </button>
        </div>
        {message && (
          <div className="banner banner-error" role="alert" style={{ margin: '0 16px 16px' }}>
            {message}
          </div>
        )}
      </div>

      {preview && type && (
        <div className="card">
          <div className="card-header">
            <h2 className="card-title">Columns</h2>
            <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
              {Object.keys(saved).length > 0 && (
                <Combobox aria-label="Saved mapping" value="" onChange={(e) => pickSaved(e.target.value)}>
                  <option value="">Use a saved mapping...</option>
                  {Object.keys(saved).map((name) => (
                    <option key={name} value={name}>{name}</option>
                  ))}
                </Combobox>
              )}
              <input aria-label="Mapping name" placeholder="Mapping name" value={mappingName} maxLength={100} onChange={(e) => setMappingName(e.target.value)} />
              <button type="button" className="btn btn-sm" disabled={!mappingName.trim() || Object.keys(mapping).length === 0} onClick={() => void saveMapping()}>
                Save mapping
              </button>
              <button type="button" className="btn btn-sm" disabled={busy} onClick={() => void check(mapping)}>
                Check again
              </button>
            </div>
          </div>
          {preview.mappingError && (
            <div className="banner banner-error" role="alert" style={{ margin: '0 16px 16px' }}>
              {preview.mappingError}
            </div>
          )}
          <p style={{ fontSize: 12, color: 'var(--muted)', margin: '0 16px 8px' }} role="status">
            {unmapped.length === 0
              ? 'Every column is imported.'
              : `Not imported (${unmapped.length} of ${preview.headers.length} columns): ${unmapped.join(', ')}. Pick a field for any you want to keep.`}{' '}
            Fields were suggested by column name; check them before you import. People must already be Sync users, and list values
            must already be on their list.
          </p>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Column in the file</th>
                  <th>Field</th>
                </tr>
              </thead>
              <tbody>
                {preview.headers.map((header) => (
                  <tr key={header}>
                    <td style={mapping[header] ? undefined : { color: 'var(--muted)' }}>{header}</td>
                    <td>
                      <Combobox
                        aria-label={`Field for ${header}`}
                        value={mapping[header] ?? ''}
                        onChange={(e) => {
                          const next = { ...mapping };
                          if (e.target.value) next[header] = e.target.value;
                          else delete next[header];
                          setMapping(next);
                        }}
                      >
                        <option value="">(not imported)</option>
                        {type.fields.map((f) => (
                          <option key={f.key} value={f.key}>{f.label}</option>
                        ))}
                      </Combobox>
                      {type.fields.filter((f) => f.key === mapping[header] && f.help).map((f) => (
                        <p key={f.key} style={{ fontSize: 12, color: 'var(--muted)', margin: '4px 0 0' }}>{f.help}</p>
                      ))}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {preview?.rows && preview.counts && type && (
        <div className="card">
          <div className="card-header">
            <div>
              <h2 className="card-title">Dry run</h2>
              <p style={{ fontSize: 12, color: 'var(--muted)', margin: 0 }} role="status">
                {preview.counts.create} to create, {preview.counts.update} to update, {preview.counts.skip} unchanged, {preview.counts.error} with errors.
                {preview.counts.error > 0 && ' Fix the rows with errors in the file and check it again.'}
                {mapped && ' The mapping changed: check again before importing.'}
              </p>
              {!!preview.newListValues?.length && (
                <p style={{ fontSize: 12, margin: '4px 0 0' }}>New dropdown list values, added when you import: {preview.newListValues.join(', ')}</p>
              )}
            </div>
            <button type="button" className="btn btn-primary" disabled={!canApply} onClick={() => void apply()}>
              Import
            </button>
          </div>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Row</th>
                  <th>Record</th>
                  <th>Result</th>
                  <th>Details</th>
                </tr>
              </thead>
              <tbody>
                {preview.rows.map((r) => (
                  <tr key={r.row}>
                    <td>{r.row}</td>
                    <td>{r.key}</td>
                    <td>{r.action}</td>
                    <td style={r.errors.length ? { color: 'var(--red-fg)' } : undefined}>
                      {r.errors.length ? r.errors.join(' ') : describeChanges(r.changes, type.fields)}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      <div className="card">
        <div className="card-header">
          <h2 className="card-title">Recent imports</h2>
        </div>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>When</th>
                <th>By</th>
                <th>Records</th>
                <th>File</th>
                <th>Created / updated / unchanged</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody>
              {info?.batches.length === 0 && (
                <tr>
                  <td colSpan={6} style={{ color: 'var(--muted)' }}>No imports yet.</td>
                </tr>
              )}
              {info?.batches.map((b) => (
                <tr key={b.id}>
                  <td>{new Date(b.appliedAt).toLocaleString()}</td>
                  <td>{b.appliedBy ?? ''}</td>
                  <td>{info.types.find((t) => t.key === b.recordType)?.label ?? b.recordType}</td>
                  <td>{b.fileName}</td>
                  <td>{b.createdCount} / {b.updatedCount} / {b.skippedCount}</td>
                  <td>
                    {b.undoneAt ? (
                      `Undone ${new Date(b.undoneAt).toLocaleString()}`
                    ) : (
                      <button type="button" className="btn btn-sm" onClick={() => void undo(b)}>
                        Undo
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
}
