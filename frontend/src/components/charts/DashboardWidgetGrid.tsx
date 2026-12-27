import React, { useState } from 'react';
import { X } from 'lucide-react';
import type { CrossFilterState, VisualWidgetConfig, WidgetSpan } from './chartTypes';
import type { DataBundle, GlobalSlicers } from './dataQueryEngine';
import { VisualRenderer } from './VisualRenderer';

interface DashboardWidgetGridProps {
  widgets: VisualWidgetConfig[];
  bundle: DataBundle;
  slicers?: GlobalSlicers;
  compact?: boolean;
  designMode?: boolean;
  selectedId?: string | null;
  onSelect?: (id: string) => void;
  onResize?: (id: string, span: WidgetSpan) => void;
  onMove?: (id: string, dir: -1 | 1) => void;
  onDuplicate?: (id: string) => void;
  onDelete?: (id: string) => void;
  crossFilter?: CrossFilterState | null;
  onCrossFilterChange?: (next: CrossFilterState | null) => void;
  title?: string;
}

export const DashboardWidgetGrid: React.FC<DashboardWidgetGridProps> = ({
  widgets,
  bundle,
  slicers,
  compact = false,
  designMode = false,
  selectedId = null,
  onSelect,
  onResize,
  onMove,
  onDuplicate,
  onDelete,
  crossFilter: controlledCrossFilter,
  onCrossFilterChange,
  title,
}) => {
  const [internalCrossFilter, setInternalCrossFilter] = useState<CrossFilterState | null>(null);
  const crossFilter = controlledCrossFilter !== undefined ? controlledCrossFilter : internalCrossFilter;
  const setCrossFilter = onCrossFilterChange ?? setInternalCrossFilter;

  if (widgets.length === 0) return null;

  return (
    <section className="visual-grid-section" aria-label={title ?? 'Dashboard visuals'}>
      {(title || (crossFilter && !designMode)) && (
        <div className="visual-grid-toolbar">
          {title && <h2 className="visual-grid-heading">{title}</h2>}
          {crossFilter && !designMode && (
            <button
              type="button"
              className="btn btn-sm"
              onClick={() => setCrossFilter(null)}
            >
              Filtered by {crossFilter.label} <X size={12} aria-hidden="true" />
            </button>
          )}
        </div>
      )}
      <div className={`visual-grid ${compact ? 'compact' : ''}`}>
        {widgets.map((w, idx) => (
          <VisualRenderer
            key={w.id}
            widget={w}
            bundle={bundle}
            slicers={slicers}
            crossFilter={crossFilter}
            onCrossFilter={designMode ? undefined : setCrossFilter}
            designMode={designMode}
            selected={designMode && selectedId === w.id}
            onSelect={() => onSelect?.(w.id)}
            onResize={(span) => onResize?.(w.id, span)}
            onMove={(dir) => onMove?.(w.id, dir)}
            onDuplicate={() => onDuplicate?.(w.id)}
            onDelete={() => onDelete?.(w.id)}
            canMoveLeft={idx > 0}
            canMoveRight={idx < widgets.length - 1}
            compact={compact}
          />
        ))}
      </div>
    </section>
  );
};
