import { useEffect, useId, useRef, useState } from 'react';
import { ArrowDown, ArrowUp, ArrowUpDown, Columns3, GripVertical, ListFilter } from 'lucide-react';
import { emptyColumns } from '../utils/tableControls';
import type { TableControls } from './useTableControls';

interface HeadProps<T> {
  table: TableControls<T>;
  /** Extra empty heading cells after the columns, e.g. for an actions column. */
  trailingCells?: number;
}

// It opens from the button's left edge, which on a phone is often too far right for it to fit
function keepOnScreen(popover: HTMLDivElement | null) {
  const over = popover ? popover.getBoundingClientRect().right - (document.documentElement.clientWidth - 24) : 0;
  if (popover && over > 0) popover.style.left = `${-over}px`;
}

/** Lets users show, hide, reorder, and reset columns for an opted-in table view. */
export function ColumnChooser<T>({ table }: { table: TableControls<T> }) {
  const [open, setOpen] = useState(false);
  const [dragKey, setDragKey] = useState<string | null>(null);
  const [overKey, setOverKey] = useState<string | null>(null);
  const dragKeyRef = useRef<string | null>(null);
  const popoverId = useId();
  const wrapRef = useRef<HTMLDivElement>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    if (!open) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setOpen(false);
        triggerRef.current?.focus();
      }
    };
    const onPointerDown = (e: MouseEvent) => {
      if (wrapRef.current && !wrapRef.current.contains(e.target as Node)) {
        setOpen(false);
      }
    };
    document.addEventListener('keydown', onKeyDown);
    document.addEventListener('mousedown', onPointerDown);
    return () => {
      document.removeEventListener('keydown', onKeyDown);
      document.removeEventListener('mousedown', onPointerDown);
    };
  }, [open]);

  const visibleCount = table.columns.length;

  return (
    <div className="col-chooser" ref={wrapRef}>
      <button
        ref={triggerRef}
        type="button"
        className="btn"
        aria-expanded={open}
        aria-haspopup="dialog"
        aria-controls={open ? popoverId : undefined}
        onClick={() => setOpen((o) => !o)}
      >
        <Columns3 size={14} aria-hidden="true" /> Columns
      </button>
      {open && (
        <div id={popoverId} ref={keepOnScreen} className="col-chooser-popover" role="dialog" aria-label="Customize columns">
          <div className="col-chooser-header">
            <span className="col-chooser-title">Columns</span>
            <button type="button" className="btn btn-ghost btn-sm" onClick={table.resetColumns}>
              Reset defaults
            </button>
          </div>
          <ul className="col-chooser-list" aria-label="Table columns">
            {table.allColumns.map((col, idx) => {
              const visible = !table.hiddenColumns.has(col.key);
              const isLastVisible = visible && visibleCount <= 1;
              return (
                <li
                  key={col.key}
                  className={`col-chooser-item${dragKey === col.key ? ' is-dragging' : ''}${overKey === col.key ? ' is-drag-over' : ''}`}
                  draggable
                  data-column-key={col.key}
                  onDragStart={(e) => {
                    dragKeyRef.current = col.key;
                    setDragKey(col.key);
                    e.dataTransfer?.setData('text/plain', col.key);
                    if (e.dataTransfer) e.dataTransfer.effectAllowed = 'move';
                  }}
                  onDragOver={(e) => {
                    e.preventDefault();
                    if (e.dataTransfer) e.dataTransfer.dropEffect = 'move';
                    if (overKey !== col.key) setOverKey(col.key);
                  }}
                  onDragLeave={() => {
                    if (overKey === col.key) setOverKey(null);
                  }}
                  onDrop={(e) => {
                    e.preventDefault();
                    const sourceKey = dragKeyRef.current || dragKey || e.dataTransfer?.getData('text/plain');
                    if (sourceKey && sourceKey !== col.key) table.moveColumn(sourceKey, idx);
                    dragKeyRef.current = null;
                    setDragKey(null);
                    setOverKey(null);
                  }}
                  onDragEnd={() => {
                    dragKeyRef.current = null;
                    setDragKey(null);
                    setOverKey(null);
                  }}
                >
                  <GripVertical size={14} className="col-chooser-grip" aria-hidden="true" />
                  <label className="col-chooser-label">
                    <input
                      type="checkbox"
                      checked={visible}
                      disabled={isLastVisible}
                      onChange={() => table.toggleColumn(col.key)}
                    />
                    <span>{col.label}</span>
                  </label>
                  <div className="col-chooser-moves">
                    <button
                      type="button"
                      className="btn-icon col-move-btn"
                      aria-label={`Move ${col.label} up`}
                      title={`Move ${col.label} up`}
                      disabled={idx === 0}
                      onClick={() => table.moveColumn(col.key, idx - 1)}
                    >
                      <ArrowUp size={13} aria-hidden="true" />
                    </button>
                    <button
                      type="button"
                      className="btn-icon col-move-btn"
                      aria-label={`Move ${col.label} down`}
                      title={`Move ${col.label} down`}
                      disabled={idx === table.allColumns.length - 1}
                      onClick={() => table.moveColumn(col.key, idx + 1)}
                    >
                      <ArrowDown size={13} aria-hidden="true" />
                    </button>
                  </div>
                </li>
              );
            })}
          </ul>
        </div>
      )}
    </div>
  );
}

/** Shows or hides a list's per-column filter row, and renders the Columns chooser for opted-in views. */
export function FiltersToggle<T>({ table }: { table: TableControls<T> }) {
  return (
    <>
      <button type="button" className="btn" aria-expanded={table.showFilters} onClick={table.toggleFilters}>
        <ListFilter size={14} aria-hidden="true" /> Filters
      </button>
      {table.viewKey && <ColumnChooser table={table} />}
    </>
  );
}

/** The table's <thead>: sortable headings plus a row of filter boxes. */
export function SortFilterHead<T>({ table, trailingCells = 0 }: HeadProps<T>) {
  const id = useId();
  const empty = table.listKey ? emptyColumns(table.rows, table.columns) : [];
  // Each page renders its own cells, so empty columns are hidden by position, in the head and body alike
  const hideColumn = (i: number) => `[data-cols="${id}"]>tr>:nth-child(${i + 1}),[data-cols="${id}"]~tbody>tr>:nth-child(${i + 1}){display:none}`;
  const hideCss = table.columns
    .map((c, i) => {
      if (empty.includes(c.key)) return hideColumn(i);
      const narrow = table.listKey && c.lowPriority && !table.filters[c.key];
      return narrow ? `@media (min-width:961px) and (max-width:1599px){${hideColumn(i)}}` : '';
    })
    .join('');
  return (
    <thead data-cols={id}>
      <tr>
        {table.columns.map((c, i) => {
          const css = i === 0 && hideCss ? <style>{hideCss}</style> : null;
          const active = table.sort?.key === c.key ? table.sort.direction : null;
          if (c.sortable === false) return <th key={c.key} scope="col">{css}{c.label}</th>;
          return (
            <th key={c.key} scope="col" aria-sort={active === 'asc' ? 'ascending' : active === 'desc' ? 'descending' : 'none'}>
              {css}
              <button
                type="button"
                className="th-sort"
                onClick={() => table.toggleSort(c.key)}
                title={`Sort by ${c.label}`}
              >
                {c.label}
                {active === 'asc' ? (
                  <ArrowUp size={12} aria-hidden="true" />
                ) : active === 'desc' ? (
                  <ArrowDown size={12} aria-hidden="true" />
                ) : (
                  <ArrowUpDown size={12} aria-hidden="true" style={{ opacity: 0.35 }} />
                )}
              </button>
            </th>
          );
        })}
        {Array.from({ length: trailingCells }, (_, i) => (
          <th key={`trail-${i}`} />
        ))}
      </tr>
      {table.showFilters && <tr className="th-filter-row">
        {table.columns.map((c) => (
          <th key={c.key}>
            {c.filterable === false ? null : (
              <input
                className="input th-filter"
                aria-label={`Filter by ${c.label}`}
                placeholder="Filter"
                value={table.filters[c.key] ?? ''}
                onChange={(e) => table.setFilter(c.key, e.target.value)}
                onClick={(e) => e.stopPropagation()}
              />
            )}
          </th>
        ))}
        {Array.from({ length: trailingCells }, (_, i) => (
          <th key={`trail-f-${i}`} />
        ))}
      </tr>}
      {table.isFiltered && table.rows.length === 0 && table.total > 0 && (
        <tr>
          <th colSpan={table.columns.length + trailingCells} style={{ fontWeight: 400 }}>
            No rows match the column filters.{' '}
            <button type="button" className="btn btn-sm" onClick={() => table.restore({}, table.sort)}>
              Clear column filters
            </button>
          </th>
        </tr>
      )}
    </thead>
  );
}
