import React, { useMemo, useState } from 'react';
import {
  ArrowLeft,
  ArrowRight,
  Cloud,
  Copy,
  Database,
  Server,
  Trash2,
} from 'lucide-react';
import {
  type CrossFilterState,
  formatMetricValue,
  pickSeriesColor,
  type VisualWidgetConfig,
  type WidgetSpan,
} from './chartTypes';
import {
  buildEstateTopology,
  type DataBundle,
  type GlobalSlicers,
  type QueryResult,
  runVisualQuery,
  type TopologyGroupNode,
} from './dataQueryEngine';
import { RecordsButton } from '../DrillThrough';
import { showSuffix } from '../../utils/drill';

interface VisualRendererProps {
  widget: VisualWidgetConfig;
  bundle: DataBundle;
  slicers?: GlobalSlicers;
  crossFilter?: CrossFilterState | null;
  onCrossFilter?: (next: CrossFilterState | null) => void;
  designMode?: boolean;
  selected?: boolean;
  onSelect?: () => void;
  onResize?: (span: WidgetSpan) => void;
  onMove?: (dir: -1 | 1) => void;
  onDuplicate?: () => void;
  onDelete?: () => void;
  canMoveLeft?: boolean;
  canMoveRight?: boolean;
  compact?: boolean;
}

const RAG_COLORS: Record<TopologyGroupNode['rag'], string> = {
  Green: '#16a34a',
  Amber: '#d97706',
  Red: '#dc2626',
  Gray: '#64748b',
};

function truncateLabel(text: string, max = 16): string {
  if (!text) return '';
  return text.length > max ? `${text.slice(0, max - 1)}…` : text;
}

function polarToCartesian(cx: number, cy: number, r: number, angleDeg: number) {
  const rad = ((angleDeg - 90) * Math.PI) / 180;
  return { x: cx + r * Math.cos(rad), y: cy + r * Math.sin(rad) };
}

function describeArc(cx: number, cy: number, r: number, startAngle: number, endAngle: number): string {
  const sweep = Math.min(359.9, Math.max(0.1, endAngle - startAngle));
  const start = polarToCartesian(cx, cy, r, startAngle + sweep);
  const end = polarToCartesian(cx, cy, r, startAngle);
  const largeArc = sweep > 180 ? 1 : 0;
  return `M ${start.x.toFixed(2)} ${start.y.toFixed(2)} A ${r} ${r} 0 ${largeArc} 0 ${end.x.toFixed(2)} ${end.y.toFixed(2)}`;
}

const BarSvg: React.FC<{
  widget: VisualWidgetConfig;
  result: QueryResult;
  activeValue?: string | null;
  onSelectPoint: (label: string, accountIds?: Set<string>) => void;
  onHover: (tip: string | null) => void;
}> = ({ widget, result, activeValue, onSelectPoint, onHover }) => {
  const pts = result.points.slice(0, 12);
  if (pts.length === 0) return <p className="chart-empty">No matching data.</p>;
  const width = 420;
  const height = 210;
  const pad = { top: 18, right: 14, bottom: 42, left: 38 };
  const plotW = width - pad.left - pad.right;
  const plotH = height - pad.top - pad.bottom;
  const maxVal = Math.max(1, ...pts.map((p) => p.value));
  const slotW = plotW / pts.length;
  const barW = Math.max(12, Math.min(44, slotW * 0.64));

  return (
    <svg viewBox={`0 0 ${width} ${height}`} className="chart-svg" role="img" aria-label={widget.title}>
      {[0, 0.5, 1].map((t) => {
        const y = pad.top + plotH - t * plotH;
        return (
          <g key={t}>
            <line x1={pad.left} x2={width - pad.right} y1={y} y2={y} className="chart-gridline" />
            <text x={pad.left - 6} y={y + 3} textAnchor="end" className="chart-axis-text">
              {formatMetricValue(maxVal * t)}
            </text>
          </g>
        );
      })}
      {pts.map((p, i) => {
        const h = Math.max(p.value > 0 ? 3 : 0, (p.value / maxVal) * plotH);
        const x = pad.left + i * slotW + (slotW - barW) / 2;
        const y = pad.top + plotH - h;
        const fill = pickSeriesColor(p.label, i, widget.palette);
        const dimmed = activeValue && activeValue !== p.label;
        return (
          <g
            key={p.label}
            className="chart-interactive"
            style={{ opacity: dimmed ? 0.35 : 1 }}
            onClick={() => onSelectPoint(p.label, p.accountIds)}
            onMouseEnter={() => onHover(`${p.label}: ${formatMetricValue(p.value)}`)}
            onMouseLeave={() => onHover(null)}
          >
            <rect x={x} y={y} width={barW} height={h} rx={4} fill={fill}>
              <title>{`${p.label}: ${formatMetricValue(p.value)}`}</title>
            </rect>
            {widget.showValues !== false && (
              <text x={x + barW / 2} y={Math.max(12, y - 4)} textAnchor="middle" className="chart-val-text">
                {formatMetricValue(p.value)}
              </text>
            )}
            <text x={x + barW / 2} y={height - pad.bottom + 15} textAnchor="middle" className="chart-axis-text">
              {truncateLabel(p.label, pts.length > 6 ? 9 : 13)}
            </text>
          </g>
        );
      })}
    </svg>
  );
};

const HorizontalBarView: React.FC<{
  widget: VisualWidgetConfig;
  result: QueryResult;
  activeValue?: string | null;
  onSelectPoint: (label: string, accountIds?: Set<string>) => void;
}> = ({ widget, result, activeValue, onSelectPoint }) => {
  const pts = result.points.slice(0, 10);
  if (pts.length === 0) return <p className="chart-empty">No matching data.</p>;
  const maxVal = Math.max(1, ...pts.map((p) => p.value));
  return (
    <div className="chart-hbar-list" role="group" aria-label={widget.title}>
      {pts.map((p, i) => {
        const pct = Math.max(p.value > 0 ? 2 : 0, (p.value / maxVal) * 100);
        const fill = pickSeriesColor(p.label, i, widget.palette);
        const dimmed = activeValue && activeValue !== p.label;
        return (
          <button
            key={p.label}
            type="button"
            className="chart-hbar-row"
            style={{ opacity: dimmed ? 0.4 : 1 }}
            onClick={() => onSelectPoint(p.label, p.accountIds)}
            title={`${p.label}: ${formatMetricValue(p.value)}`}
          >
            <span className="chart-hbar-label">{p.label}</span>
            <span className="chart-hbar-track">
              <span className="chart-hbar-fill" style={{ width: `${pct}%`, background: fill }} />
            </span>
            <span className="chart-hbar-value">{formatMetricValue(p.value)}</span>
          </button>
        );
      })}
    </div>
  );
};

const StackedBarSvg: React.FC<{
  widget: VisualWidgetConfig;
  result: QueryResult;
  activeValue?: string | null;
  onSelectPoint: (label: string, accountIds?: Set<string>) => void;
  onHover: (tip: string | null) => void;
}> = ({ widget, result, activeValue, onSelectPoint, onHover }) => {
  const pts = result.points.slice(0, 10);
  if (pts.length === 0) return <p className="chart-empty">No matching data.</p>;
  const keys = result.seriesKeys.length > 0 ? result.seriesKeys : ['Total'];
  const width = 440;
  const height = 215;
  const pad = { top: 16, right: 14, bottom: 42, left: 38 };
  const plotW = width - pad.left - pad.right;
  const plotH = height - pad.top - pad.bottom;
  const maxVal = Math.max(
    1,
    ...pts.map((p) => (p.series ? keys.reduce((sum, k) => sum + (p.series![k] ?? 0), 0) : p.value))
  );
  const slotW = plotW / pts.length;
  const barW = Math.max(14, Math.min(46, slotW * 0.64));

  return (
    <div>
      <svg viewBox={`0 0 ${width} ${height}`} className="chart-svg" role="img" aria-label={widget.title}>
        {[0, 0.5, 1].map((t) => {
          const y = pad.top + plotH - t * plotH;
          return (
            <g key={t}>
              <line x1={pad.left} x2={width - pad.right} y1={y} y2={y} className="chart-gridline" />
              <text x={pad.left - 6} y={y + 3} textAnchor="end" className="chart-axis-text">
                {formatMetricValue(maxVal * t)}
              </text>
            </g>
          );
        })}
        {pts.map((p, i) => {
          const x = pad.left + i * slotW + (slotW - barW) / 2;
          let accY = pad.top + plotH;
          const dimmed = activeValue && activeValue !== p.label;
          return (
            <g
              key={p.label}
              className="chart-interactive"
              style={{ opacity: dimmed ? 0.35 : 1 }}
              onClick={() => onSelectPoint(p.label, p.accountIds)}
            >
              {keys.map((sk, si) => {
                const v = p.series ? p.series[sk] ?? 0 : si === 0 ? p.value : 0;
                if (v <= 0) return null;
                const h = (v / maxVal) * plotH;
                accY -= h;
                const fill = pickSeriesColor(sk, si, widget.palette);
                return (
                  <rect
                    key={sk}
                    x={x}
                    y={accY}
                    width={barW}
                    height={h}
                    rx={1.5}
                    fill={fill}
                    onMouseEnter={() => onHover(`${p.label} · ${sk}: ${formatMetricValue(v)}`)}
                    onMouseLeave={() => onHover(null)}
                  >
                    <title>{`${p.label} · ${sk}: ${formatMetricValue(v)}`}</title>
                  </rect>
                );
              })}
              <text x={x + barW / 2} y={height - pad.bottom + 15} textAnchor="middle" className="chart-axis-text">
                {truncateLabel(p.label, pts.length > 6 ? 9 : 13)}
              </text>
            </g>
          );
        })}
      </svg>
      {widget.showLegend !== false && keys.length > 1 && (
        <div className="chart-legend">
          {keys.map((sk, si) => (
            <span key={sk} className="chart-legend-item">
              <i style={{ background: pickSeriesColor(sk, si, widget.palette) }} />
              {sk}
            </span>
          ))}
        </div>
      )}
    </div>
  );
};

const DonutSvg: React.FC<{
  widget: VisualWidgetConfig;
  result: QueryResult;
  activeValue?: string | null;
  onSelectPoint: (label: string, accountIds?: Set<string>) => void;
  onHover: (tip: string | null) => void;
}> = ({ widget, result, activeValue, onSelectPoint, onHover }) => {
  const pts = result.points.filter((p) => p.value > 0).slice(0, 8);
  const total = pts.reduce((s, p) => s + p.value, 0);
  if (total <= 0) return <p className="chart-empty">No matching data.</p>;

  const segments = pts.reduce<Array<{ label: string; value: number; start: number; end: number; color: string; accountIds?: Set<string> }>>(
    (acc, p, i) => {
      const start = acc.length > 0 ? acc[acc.length - 1].end : 0;
      const end = start + (p.value / total) * 360;
      acc.push({
        label: p.label,
        value: p.value,
        start,
        end,
        color: pickSeriesColor(p.label, i, widget.palette),
        accountIds: p.accountIds,
      });
      return acc;
    },
    []
  );

  return (
    <div className="chart-donut-wrap">
      <svg viewBox="0 0 180 180" className="chart-donut-svg" role="img" aria-label={widget.title}>
        {segments.map((seg) => {
          const dimmed = activeValue && activeValue !== seg.label;
          return (
            <path
              key={seg.label}
              d={describeArc(90, 90, 66, seg.start, seg.end)}
              fill="none"
              stroke={seg.color}
              strokeWidth={activeValue === seg.label ? 28 : 24}
              className="chart-interactive"
              style={{ opacity: dimmed ? 0.35 : 1 }}
              onClick={() => onSelectPoint(seg.label, seg.accountIds)}
              onMouseEnter={() =>
                onHover(`${seg.label}: ${formatMetricValue(seg.value)} (${Math.round((seg.value / total) * 100)}%)`)
              }
              onMouseLeave={() => onHover(null)}
            >
              <title>{`${seg.label}: ${formatMetricValue(seg.value)}`}</title>
            </path>
          );
        })}
        <text x={90} y={86} textAnchor="middle" className="chart-donut-total">
          {formatMetricValue(total)}
        </text>
        <text x={90} y={104} textAnchor="middle" className="chart-axis-text">
          total
        </text>
      </svg>
      {widget.showLegend !== false && (
        <div className="chart-donut-legend">
          {segments.map((seg) => (
            <button
              key={seg.label}
              type="button"
              className={`chart-donut-legend-row ${activeValue === seg.label ? 'active' : ''}`}
              onClick={() => onSelectPoint(seg.label, seg.accountIds)}
            >
              <i style={{ background: seg.color }} />
              <span className="chart-legend-name">{seg.label}</span>
              <span className="chart-legend-val">
                {formatMetricValue(seg.value)} ({Math.round((seg.value / total) * 100)}%)
              </span>
            </button>
          ))}
        </div>
      )}
    </div>
  );
};

const LineOrAreaSvg: React.FC<{
  widget: VisualWidgetConfig;
  result: QueryResult;
  filled: boolean;
  onSelectPoint: (label: string, accountIds?: Set<string>) => void;
  onHover: (tip: string | null) => void;
}> = ({ widget, result, filled, onSelectPoint, onHover }) => {
  const pts = result.points.slice(0, 14);
  if (pts.length === 0) return <p className="chart-empty">No matching data.</p>;
  const width = 440;
  const height = 210;
  const pad = { top: 20, right: 18, bottom: 40, left: 38 };
  const plotW = width - pad.left - pad.right;
  const plotH = height - pad.top - pad.bottom;
  const maxVal = Math.max(1, ...pts.map((p) => p.value));
  const stroke = pickSeriesColor('primary', 0, widget.palette);
  const gradId = `chart-grad-${widget.id.replace(/[^a-zA-Z0-9_-]/g, '')}`;

  const coords = pts.map((p, i) => ({
    x: pad.left + (pts.length === 1 ? plotW / 2 : (i / (pts.length - 1)) * plotW),
    y: pad.top + plotH - (p.value / maxVal) * plotH,
    p,
  }));
  const linePath = coords.map((c, i) => `${i === 0 ? 'M' : 'L'} ${c.x.toFixed(1)} ${c.y.toFixed(1)}`).join(' ');
  const areaPath =
    coords.length > 0
      ? `${linePath} L ${coords[coords.length - 1].x.toFixed(1)} ${(pad.top + plotH).toFixed(1)} L ${coords[0].x.toFixed(1)} ${(pad.top + plotH).toFixed(1)} Z`
      : '';

  return (
    <svg viewBox={`0 0 ${width} ${height}`} className="chart-svg" role="img" aria-label={widget.title}>
      {filled && (
        <defs>
          <linearGradient id={gradId} x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stopColor={stroke} stopOpacity="0.28" />
            <stop offset="100%" stopColor={stroke} stopOpacity="0.02" />
          </linearGradient>
        </defs>
      )}
      {[0, 0.5, 1].map((t) => {
        const y = pad.top + plotH - t * plotH;
        return (
          <g key={t}>
            <line x1={pad.left} x2={width - pad.right} y1={y} y2={y} className="chart-gridline" />
            <text x={pad.left - 6} y={y + 3} textAnchor="end" className="chart-axis-text">
              {formatMetricValue(maxVal * t)}
            </text>
          </g>
        );
      })}
      {filled && areaPath && <path d={areaPath} fill={`url(#${gradId})`} />}
      <path d={linePath} fill="none" stroke={stroke} strokeWidth={2.5} strokeLinejoin="round" strokeLinecap="round" />
      {coords.map(({ x, y, p }) => (
        <g
          key={p.label}
          className="chart-interactive"
          onClick={() => onSelectPoint(p.label, p.accountIds)}
          onMouseEnter={() => onHover(`${p.label}: ${formatMetricValue(p.value)}`)}
          onMouseLeave={() => onHover(null)}
        >
          <circle cx={x} cy={y} r={4.5} fill="var(--surface)" stroke={stroke} strokeWidth={2} />
          {widget.showValues !== false && pts.length <= 8 && (
            <text x={x} y={Math.max(12, y - 8)} textAnchor="middle" className="chart-val-text">
              {formatMetricValue(p.value)}
            </text>
          )}
          <text x={x} y={height - pad.bottom + 15} textAnchor="middle" className="chart-axis-text">
            {truncateLabel(p.label, pts.length > 7 ? 8 : 12)}
          </text>
        </g>
      ))}
    </svg>
  );
};

const GaugeSvg: React.FC<{ widget: VisualWidgetConfig; result: QueryResult }> = ({ widget, result }) => {
  const target = widget.targetValue && widget.targetValue > 0 ? widget.targetValue : 100;
  const pct = Math.max(0, Math.min(100, (result.scalarValue / target) * 100));
  const color = pct >= 80 ? '#16a34a' : pct >= 55 ? '#d97706' : '#dc2626';
  const start = -90;
  const end = start + (pct / 100) * 180;

  return (
    <div className="chart-gauge-wrap">
      <svg viewBox="0 0 220 130" className="chart-gauge-svg" role="img" aria-label={widget.title}>
        <path d={describeArc(110, 110, 80, -90, 90)} fill="none" stroke="var(--surface-raised)" strokeWidth={18} strokeLinecap="round" />
        {pct > 0 && (
          <path d={describeArc(110, 110, 80, start, end)} fill="none" stroke={color} strokeWidth={18} strokeLinecap="round" />
        )}
        <text x={110} y={96} textAnchor="middle" className="chart-gauge-value">
          {formatMetricValue(result.scalarValue, result.scalarSuffix)}
        </text>
        <text x={110} y={116} textAnchor="middle" className="chart-axis-text">
          target {formatMetricValue(target, result.scalarSuffix)}
        </text>
      </svg>
    </div>
  );
};

const TopologyDiagram: React.FC<{ bundle: DataBundle }> = ({ bundle }) => {
  const topo = useMemo(() => buildEstateTopology(bundle), [bundle]);
  const renderNode = (node: TopologyGroupNode, Icon: React.ComponentType<{ size?: number | string }>) => (
    <div key={node.id} className="topo-node" style={{ borderTopColor: RAG_COLORS[node.rag] }}>
      <div className="topo-node-head">
        <span className="topo-node-title">
          <Icon size={14} /> {node.label}
        </span>
        <span
          className="topo-rag-dot"
          style={{ background: RAG_COLORS[node.rag] }}
          title={`Status: ${node.rag}`}
          aria-label={`Status ${node.rag}`}
        />
      </div>
      <div className="topo-node-meta">{node.detail}</div>
      {node.items.length > 0 && (
        <div className="topo-node-chips">
          {node.items.map((name) => (
            <span key={name} className="topo-chip">
              {truncateLabel(name, 18)}
            </span>
          ))}
        </div>
      )}
    </div>
  );

  return (
    <div className="topo-diagram" role="region" aria-label="Estate architecture topology">
      <div className="topo-tier">
        <div className="topo-tier-label">Cloud Platforms</div>
        <div className="topo-tier-nodes">{renderNode(topo.cloud, Cloud)}</div>
      </div>
      <div className="topo-connector" aria-hidden="true">
        <span />
      </div>
      <div className="topo-tier">
        <div className="topo-tier-label">Shared SPE &amp; SLM API</div>
        <div className="topo-tier-nodes">
          {renderNode(topo.slmSummary, Database)}
          {topo.spe.map((envNode) => renderNode(envNode, Server))}
        </div>
      </div>
      <div className="topo-connector" aria-hidden="true">
        <span />
      </div>
      <div className="topo-tier">
        <div className="topo-tier-label">Dedicated Hosting</div>
        <div className="topo-tier-nodes">{renderNode(topo.dedicated, Server)}</div>
      </div>
    </div>
  );
};

export const VisualRenderer: React.FC<VisualRendererProps> = ({
  widget,
  bundle,
  slicers,
  crossFilter,
  onCrossFilter,
  designMode = false,
  selected = false,
  onSelect,
  onResize,
  onMove,
  onDuplicate,
  onDelete,
  canMoveLeft = false,
  canMoveRight = false,
  compact = false,
}) => {
  const [hoverTip, setHoverTip] = useState<string | null>(null);
  const result = useMemo(
    () => runVisualQuery(widget, bundle, slicers, crossFilter),
    [widget, bundle, slicers, crossFilter]
  );

  const activeValue =
    crossFilter && crossFilter.dataset === widget.dataset && crossFilter.field === (widget.groupBy ?? '')
      ? crossFilter.value
      : null;

  // The segment picked in this chart, to list what's in it (#677)
  const picked = activeValue ? result.points.find((p) => p.label === activeValue) : undefined;

  const handleSelectPoint = (label: string, accountIds?: Set<string>) => {
    if (!onCrossFilter || designMode || !widget.groupBy) return;
    if (activeValue === label) {
      onCrossFilter(null);
      return;
    }
    onCrossFilter({
      dataset: widget.dataset,
      field: widget.groupBy,
      value: label,
      label: `${widget.title}: ${label}`,
      accountIds,
    });
  };

  return (
    <div
      className={`card visual-card ${compact ? 'visual-compact' : ''} ${designMode ? 'visual-design-mode' : ''} ${selected ? 'visual-selected' : ''}`}
      style={{ gridColumn: `span ${widget.span || 6}` }}
      onClick={designMode ? onSelect : undefined}
      data-testid={`visual-widget-${widget.id}`}
    >
      <div className="visual-card-header">
        <div>
          <h3 className="visual-title">{widget.title}</h3>
          {(widget.subtitle || hoverTip) && (
            <p className="visual-subtitle">{hoverTip ?? widget.subtitle}</p>
          )}
        </div>
        <div className="visual-header-actions" onClick={(e) => e.stopPropagation()}>
          {activeValue && (
            <button
              type="button"
              className="btn btn-sm"
              onClick={() => onCrossFilter?.(null)}
            >
              Clear: {activeValue}
            </button>
          )}
          {!designMode && picked?.records && picked.records.length > 0 && (
            <RecordsButton what={`records in ${widget.title}: ${picked.label}`} count={picked.records.length} label={`Show ${picked.records.length} — records in ${widget.title}: ${picked.label}`} records={() => picked.records!} className="btn btn-sm">
              Show {picked.records.length}
            </RecordsButton>
          )}
          {designMode && (
            <>
              <div className="visual-span-group" role="group" aria-label="Widget width">
                {([4, 6, 8, 12] as WidgetSpan[]).map((sp) => (
                  <button
                    key={sp}
                    type="button"
                    className={`btn btn-sm ${widget.span === sp ? 'btn-primary' : ''}`}
                    title={`Span ${sp} of 12 columns`}
                    onClick={() => onResize?.(sp)}
                  >
                    {sp === 4 ? '1/3' : sp === 6 ? '1/2' : sp === 8 ? '2/3' : 'Full'}
                  </button>
                ))}
              </div>
              <button type="button" className="btn btn-sm" disabled={!canMoveLeft} title="Move earlier" aria-label="Move widget earlier" onClick={() => onMove?.(-1)}>
                <ArrowLeft size={13} aria-hidden="true" />
              </button>
              <button type="button" className="btn btn-sm" disabled={!canMoveRight} title="Move later" aria-label="Move widget later" onClick={() => onMove?.(1)}>
                <ArrowRight size={13} aria-hidden="true" />
              </button>
              <button type="button" className="btn btn-sm" title="Duplicate" aria-label="Duplicate widget" onClick={() => onDuplicate?.()}>
                <Copy size={13} aria-hidden="true" />
              </button>
              <button type="button" className="btn btn-sm" title="Remove" aria-label="Remove widget" onClick={() => onDelete?.()}>
                <Trash2 size={13} aria-hidden="true" />
              </button>
            </>
          )}
        </div>
      </div>

      <div className="visual-card-body">
        {widget.visualType === 'kpi' && (
          <div className="visual-kpi">
            <div className="visual-kpi-num">{formatMetricValue(result.scalarValue, result.scalarSuffix)}</div>
            <div className="visual-kpi-meta">
              {!designMode && result.records && result.records.length > 0 ? (
                <RecordsButton what={`records in ${widget.title}`} count={result.records.length} records={() => result.records!} label={`${result.totalRows.toLocaleString('en-GB')} record${result.totalRows === 1 ? '' : 's'} in ${widget.title}${showSuffix(result.records.length)}`}>
                  {result.totalRows.toLocaleString('en-GB')} record{result.totalRows === 1 ? '' : 's'}
                </RecordsButton>
              ) : (
                <>{result.totalRows.toLocaleString('en-GB')} record{result.totalRows === 1 ? '' : 's'}</>
              )}
            </div>
          </div>
        )}
        {widget.visualType === 'bar' && (
          <BarSvg
            widget={widget}
            result={result}
            activeValue={activeValue}
            onSelectPoint={handleSelectPoint}
            onHover={setHoverTip}
          />
        )}
        {widget.visualType === 'horizontal-bar' && (
          <HorizontalBarView
            widget={widget}
            result={result}
            activeValue={activeValue}
            onSelectPoint={handleSelectPoint}
          />
        )}
        {widget.visualType === 'stacked-bar' && (
          <StackedBarSvg
            widget={widget}
            result={result}
            activeValue={activeValue}
            onSelectPoint={handleSelectPoint}
            onHover={setHoverTip}
          />
        )}
        {widget.visualType === 'donut' && (
          <DonutSvg
            widget={widget}
            result={result}
            activeValue={activeValue}
            onSelectPoint={handleSelectPoint}
            onHover={setHoverTip}
          />
        )}
        {(widget.visualType === 'line' || widget.visualType === 'area') && (
          <LineOrAreaSvg
            widget={widget}
            result={result}
            filled={widget.visualType === 'area'}
            onSelectPoint={handleSelectPoint}
            onHover={setHoverTip}
          />
        )}
        {widget.visualType === 'gauge' && <GaugeSvg widget={widget} result={result} />}
        {widget.visualType === 'topology' && <TopologyDiagram bundle={bundle} />}
        {widget.visualType === 'table' && (
          <div className="table-wrap">
            <table className="data-table visual-table">
              <thead>
                <tr>
                  {result.tableColumns.map((col) => (
                    <th key={col} scope="col">{col}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {result.tableRows.length === 0 ? (
                  <tr>
                    <td colSpan={result.tableColumns.length} className="chart-empty">No matching data.</td>
                  </tr>
                ) : (
                  result.tableRows.map((row, idx) => {
                    const keyLabel = String(row[result.tableColumns[0]] ?? idx);
                    return (
                      <tr
                        key={`${keyLabel}-${idx}`}
                        className={onCrossFilter ? 'clickable' : undefined}
                        onClick={() => handleSelectPoint(keyLabel)}
                      >
                        {result.tableColumns.map((col, ci) => (
                          <td key={col}>
                            {ci === 2
                              ? `${row[col]}%`
                              : typeof row[col] === 'number'
                                ? formatMetricValue(row[col])
                                : String(row[col] ?? '')}
                          </td>
                        ))}
                      </tr>
                    );
                  })
                )}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
};
