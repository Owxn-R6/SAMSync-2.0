import React from 'react';
import { HealthResponse } from '../../types';
import { DbSchemaInfo } from '../../docs/docsData';

interface TopologyDiagramProps {
  health: HealthResponse | null;
  selectedNodeId: string;
  onSelectNode: (id: string) => void;
}

interface NodePos {
  id: string;
  title: string;
  subtitle: string;
  x: number;
  y: number;
  w: number;
  h: number;
  statusColor?: string;
}

const activateOnKey = (e: React.KeyboardEvent, handler: () => void) => {
  if (e.key === 'Enter' || e.key === ' ') {
    e.preventDefault();
    handler();
  }
};

export const TopologyDiagram: React.FC<TopologyDiagramProps> = ({
  health,
  selectedNodeId,
  onSelectNode,
}) => {
  const adminColor = health?.status === 'Healthy' ? 'var(--green-fg)' : 'var(--amber-fg)';
  const dbColor =
    health?.mode === 'postgres'
      ? health.databaseConnected
        ? 'var(--green-fg)'
        : 'var(--red-fg)'
      : 'var(--info-fg)';
  const autoColor = health?.autoEngineConfigured ? 'var(--green-fg)' : 'var(--amber-fg)';
  const notifyColor = health?.notifyEngineConfigured ? 'var(--green-fg)' : 'var(--muted)';

  const nodes: NodePos[] = [
    // Zone 1: External HTTPS Ingress (x=22)
    { id: 'ca-admin', title: 'ca-admin-dev', subtitle: 'Admin UI + API (:8080)', x: 24, y: 54, w: 196, h: 66, statusColor: adminColor },
    { id: 'ca-samsync-site', title: 'ca-samsync-site', subtitle: 'Sync Web Proxy (:8080)', x: 24, y: 138, w: 196, h: 66, statusColor: health?.samsyncSiteUrl ? 'var(--green-fg)' : 'var(--muted)' },
    { id: 'ca-orbit-site', title: 'ca-orbit-site', subtitle: 'ORBIT Web Proxy (:8080)', x: 24, y: 222, w: 196, h: 66, statusColor: health?.orbitSiteUrl ? 'var(--green-fg)' : 'var(--muted)' },

    // Zone 2: Internal ACA Mesh (x=270)
    { id: 'ca-samsync-api', title: 'ca-samsync-api', subtitle: 'Sync Core API (Internal)', x: 274, y: 138, w: 204, h: 66, statusColor: dbColor },
    { id: 'ca-orbit-api', title: 'ca-orbit-api', subtitle: 'ORBIT Read/Write API (Internal)', x: 274, y: 222, w: 204, h: 66, statusColor: dbColor },
    { id: 'ca-auto-engine', title: 'ca-auto-engine', subtitle: 'Connectors & Test (:8080)', x: 274, y: 54, w: 204, h: 66, statusColor: autoColor },
    { id: 'ca-notify-engine', title: 'ca-notify-engine', subtitle: 'Alerts & Escalations (Internal)', x: 274, y: 306, w: 204, h: 66, statusColor: notifyColor },
    { id: 'job-connector-poller', title: 'job-connector-poller', subtitle: 'Cron */5 * * * * (wakes engine)', x: 274, y: 384, w: 204, h: 52, statusColor: 'var(--info-fg)' },
    { id: 'job-flexera', title: 'job-flexera-*', subtitle: 'Cases */30m, release notes daily', x: 274, y: 448, w: 204, h: 52, statusColor: 'var(--info-fg)' },
    { id: 'ca-pdf-renderer', title: 'ca-pdf-renderer', subtitle: 'Gotenberg HTML to PDF (:3000)', x: 274, y: 512, w: 204, h: 52, statusColor: 'var(--info-fg)' },

    // Zone 3: Shared Data & Secret Vault (x=532)
    { id: 'postgres', title: 'PostgreSQL 16', subtitle: 'shared | samsync | orbit | platform', x: 534, y: 150, w: 200, h: 86, statusColor: dbColor },
    { id: 'secret-vault', title: 'IConnectorSecretStore', subtitle: 'AES-256-GCM / Key Vault (optional)', x: 534, y: 54, w: 200, h: 74, statusColor: 'var(--accent)' },
    { id: 'storage', title: 'Blob Storage', subtitle: 'docs | imports | attachments', x: 534, y: 258, w: 200, h: 62, statusColor: 'var(--info-fg)' },

    // Zone 4: External Platforms (x=780)
    { id: 'external-apis', title: 'External Platforms', subtitle: 'ServiceNow | Snow | Flexera | email', x: 774, y: 54, w: 184, h: 112, statusColor: 'var(--info-fg)' },

    // Monitoring strip across the bottom
    { id: 'log-analytics', title: 'Log Analytics + alerts (log-samsyncorbit-{env})', subtitle: 'Every app and job logs here; metric alerts and a log cap warning from monitoring.bicep', x: 24, y: 586, w: 934, h: 54, statusColor: 'var(--info-fg)' },
  ];

  const renderNode = (n: NodePos) => {
    const selected = selectedNodeId === n.id;
    return (
      <g
        key={n.id}
        className={`diagram-node ${selected ? 'selected' : ''}`}
        role="button"
        tabIndex={0}
        aria-pressed={selected}
        // Named by the words in the box, so the name matches what is on screen (WCAG 2.5.3)
        onClick={() => onSelectNode(n.id)}
        onKeyDown={(e) => activateOnKey(e, () => onSelectNode(n.id))}
      >
        <rect
          x={n.x}
          y={n.y}
          width={n.w}
          height={n.h}
          rx={10}
          fill={selected ? 'var(--surface-raised)' : 'var(--surface)'}
          stroke={selected ? 'var(--accent)' : 'var(--border-strong)'}
          strokeWidth={selected ? 2 : 1.25}
        />
        {n.statusColor && (
          <circle cx={n.x + n.w - 14} cy={n.y + 16} r={4.5} fill={n.statusColor} />
        )}
        <text
          x={n.x + 12}
          y={n.y + 24}
          fill="var(--text)"
          fontSize="12.5"
          fontWeight="600"
        >
          {n.title}
        </text>
        <text
          x={n.x + 12}
          y={n.y + 43}
          fill="var(--text-secondary)"
          fontSize="10.5"
        >
          {n.subtitle}
        </text>
      </g>
    );
  };

  return (
    <div className="diagram-frame">
      <svg
        viewBox="0 0 980 656"
        className="diagram-svg"
        // A group, not an image: an image hides the clickable boxes inside it from screen readers (issue #143)
        role="group"
        aria-label="Platform container architecture and network boundaries diagram"
      >
        <defs>
          <marker id="arrow-muted" markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto">
            <path d="M0,1 L7,4 L0,7 Z" fill="var(--muted)" />
          </marker>
          <marker id="arrow-accent" markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto">
            <path d="M0,1 L7,4 L0,7 Z" fill="var(--accent)" />
          </marker>
          <marker id="arrow-green" markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto">
            <path d="M0,1 L7,4 L0,7 Z" fill="var(--green-fg)" />
          </marker>
        </defs>

        {/* Zone backdrops */}
        <rect x="10" y="16" width="224" height="376" rx="12" fill="var(--surface-alt)" stroke="var(--border)" />
        <text x="24" y="37" fill="var(--info-fg)" fontSize="11" fontWeight="600">
          ZONE 1 · EXTERNAL INGRESS (HTTPS)
        </text>

        <rect x="256" y="16" width="240" height="558" rx="12" fill="var(--surface-alt)" stroke="var(--border)" />
        <text x="270" y="37" fill="var(--accent)" fontSize="11" fontWeight="600">
          ZONE 2 · INTERNAL ACA MESH
        </text>

        <rect x="518" y="16" width="232" height="318" rx="12" fill="var(--surface-alt)" stroke="var(--border)" />
        <text x="532" y="37" fill="var(--green-fg)" fontSize="11" fontWeight="600">
          ZONE 3 · DATA &amp; SECRET VAULT
        </text>

        <rect x="762" y="16" width="208" height="170" rx="12" fill="var(--surface-alt)" stroke="var(--border)" />
        <text x="774" y="37" fill="var(--amber-fg)" fontSize="11" fontWeight="600">
          ZONE 4 · EXTERNAL SAAS
        </text>

        {/* Edges */}
        {/* ca-admin -> ca-auto-engine (X-Internal-Key) */}
        <line x1="220" y1="87" x2="270" y2="87" stroke="var(--accent)" strokeWidth="1.6" markerEnd="url(#arrow-accent)" />
        {/* ca-admin -> ca-notify-engine */}
        <path d="M 220 104 L 246 104 L 246 338 L 270 338" fill="none" stroke="var(--muted)" strokeWidth="1.3" strokeDasharray="4 3" markerEnd="url(#arrow-muted)" />
        {/* ca-admin -> postgres */}
        <path d="M 220 96 L 238 96 L 238 296 L 510 296 L 510 205 L 530 205" fill="none" stroke="var(--muted)" strokeWidth="1.3" markerEnd="url(#arrow-muted)" />
        {/* ca-admin -> secret-vault */}
        <path d="M 220 70 L 250 70 L 250 44 L 520 44 L 520 75 L 530 75" fill="none" stroke="var(--accent)" strokeWidth="1.4" markerEnd="url(#arrow-accent)" />

        {/* site -> api */}
        <line x1="220" y1="171" x2="270" y2="171" stroke="var(--green-fg)" strokeWidth="1.6" markerEnd="url(#arrow-green)" />
        <line x1="220" y1="255" x2="270" y2="255" stroke="var(--green-fg)" strokeWidth="1.6" markerEnd="url(#arrow-green)" />

        {/* api -> postgres */}
        <path d="M 478 171 L 530 185" fill="none" stroke="var(--green-fg)" strokeWidth="1.5" markerEnd="url(#arrow-green)" />
        <path d="M 478 255 L 530 218" fill="none" stroke="var(--green-fg)" strokeWidth="1.5" markerEnd="url(#arrow-green)" />

        {/* auto-engine -> secret-vault, postgres, external */}
        <line x1="478" y1="87" x2="530" y2="87" stroke="var(--accent)" strokeWidth="1.5" markerEnd="url(#arrow-accent)" />
        <path d="M 478 106 L 506 106 L 506 170 L 530 170" fill="none" stroke="var(--green-fg)" strokeWidth="1.5" markerEnd="url(#arrow-green)" />
        <path d="M 478 72 L 500 72 L 500 44 L 758 44 L 758 95 L 770 95" fill="none" stroke="var(--accent)" strokeWidth="1.7" markerEnd="url(#arrow-accent)" />

        {/* poller job -> auto-engine */}
        <path d="M 478 410 L 494 410 L 494 98 L 482 98" fill="none" stroke="var(--info-fg)" strokeWidth="1.4" strokeDasharray="4 3" markerEnd="url(#arrow-muted)" />

        {/* notify -> postgres */}
        <path d="M 478 330 L 522 330 L 522 228 L 530 228" fill="none" stroke="var(--muted)" strokeWidth="1.3" markerEnd="url(#arrow-muted)" />

        {/* flexera jobs -> auto-engine (joins the poller line) */}
        <path d="M 478 474 L 494 474 L 494 410" fill="none" stroke="var(--info-fg)" strokeWidth="1.4" strokeDasharray="4 3" />

        {nodes.map(renderNode)}

        {/* Legend bar */}
        <text x="534" y="370" fill="var(--text-secondary)" fontSize="11" fontWeight="600">
          Boundary Rules (Click any node to inspect)
        </text>
        <text x="534" y="390" fill="var(--muted)" fontSize="10.5">
          • Only ca-auto-engine polls; Flexera jobs send it what they read
        </text>
        <text x="534" y="408" fill="var(--muted)" fontSize="10.5">
          • Only ca-admin writes secrets; engines and cases job read them
        </text>
        <text x="534" y="426" fill="var(--muted)" fontSize="10.5">
          • Sync &amp; ORBIT see no secrets; ORBIT talks only to PostgreSQL
        </text>
        <text x="534" y="444" fill="var(--muted)" fontSize="10.5">
          • job-connector-poller wakes the engine every 5 minutes
        </text>
        <text x="534" y="462" fill="var(--muted)" fontSize="10.5">
          • Nothing is sent to ServiceNow: outbound jobs end as NotSent
        </text>
      </svg>
    </div>
  );
};

interface DatabaseSchemaDiagramProps {
  selectedSchema: DbSchemaInfo['schema'];
  onSelectSchema: (schema: DbSchemaInfo['schema']) => void;
}

export const DatabaseSchemaDiagram: React.FC<DatabaseSchemaDiagramProps> = ({
  selectedSchema,
  onSelectSchema,
}) => {
  const schemaCard = (
    schema: DbSchemaInfo['schema'],
    title: string,
    sub: string,
    x: number,
    y: number,
    w: number,
    h: number,
    badgeColor: string
  ) => {
    const selected = selectedSchema === schema;
    return (
      <g
        key={schema}
        className={`diagram-node ${selected ? 'selected' : ''}`}
        role="button"
        tabIndex={0}
        aria-pressed={selected}
        // Named by the words in the box, so the name matches what is on screen (WCAG 2.5.3)
        onClick={() => onSelectSchema(schema)}
        onKeyDown={(e) => activateOnKey(e, () => onSelectSchema(schema))}
      >
        <rect
          x={x}
          y={y}
          width={w}
          height={h}
          rx={10}
          fill={selected ? 'var(--surface-raised)' : 'var(--surface)'}
          stroke={selected ? 'var(--accent)' : badgeColor}
          strokeWidth={selected ? 2.2 : 1.4}
        />
        <text x={x + 14} y={y + 24} fill="var(--text)" fontSize="13.5" fontWeight="600">
          {title}
        </text>
        <text x={x + 14} y={y + 44} fill="var(--text-secondary)" fontSize="11">
          {sub}
        </text>
      </g>
    );
  };

  return (
    <div className="diagram-frame">
      <svg
        viewBox="0 0 880 315"
        className="diagram-svg"
        role="group"
        aria-label="Four-schema PostgreSQL isolation and foreign key boundary diagram"
      >
        <defs>
          <marker id="db-arrow" markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto">
            <path d="M0,1 L7,4 L0,7 Z" fill="var(--green-fg)" />
          </marker>
        </defs>

        {/* Allowed FKs to shared */}
        <path d="M 180 142 L 320 98" fill="none" stroke="var(--green-fg)" strokeWidth="1.6" markerEnd="url(#db-arrow)" />
        <path d="M 700 142 L 560 98" fill="none" stroke="var(--green-fg)" strokeWidth="1.6" markerEnd="url(#db-arrow)" />
        <line x1="440" y1="226" x2="440" y2="112" stroke="var(--green-fg)" strokeWidth="1.6" markerEnd="url(#db-arrow)" />

        {/* Forbidden cross-schema barrier between samsync and orbit */}
        <line
          x1="312"
          y1="178"
          x2="568"
          y2="178"
          stroke="var(--red-fg)"
          strokeWidth="1.6"
          strokeDasharray="6 5"
        />
        <rect x="348" y="164" width="184" height="26" rx="13" fill="var(--red-bg)" stroke="var(--red-fg)" strokeWidth="1" />
        <text x="440" y="181" textAnchor="middle" fill="var(--red-fg)" fontSize="10.5" fontWeight="600">
          NO DIRECT CROSS-SCHEMA FKs
        </text>

        {schemaCard('shared', 'shared.* (32 tables)', 'customers · contacts · cases · renewals · connections', 270, 22, 340, 86, 'var(--green-fg)')}
        {schemaCard('samsync', 'samsync.* (16 tables)', 'documents · consultancy · calendar · problems', 28, 142, 276, 80, 'var(--info-fg)')}
        {schemaCard('orbit', 'orbit.* (6 tables + 2 views)', 'platform_checks · signals · metrics_daily · settings', 576, 142, 276, 80, 'var(--amber-fg)')}
        {schemaCard('platform', 'platform.* (17 tables)', 'connection_secrets · rules · app_events · outbound (not sent)', 250, 230, 380, 72, 'var(--accent)')}
      </svg>
    </div>
  );
};

export const SecurityBoundaryDiagram: React.FC = () => (
  <div className="diagram-frame">
    <svg
      viewBox="0 0 920 250"
      className="diagram-svg"
      role="img"
      aria-label="Authentication, secret isolation, and SSRF protection security boundaries"
    >
      <defs>
        <marker id="sec-arrow" markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto">
          <path d="M0,1 L7,4 L0,7 Z" fill="var(--accent)" />
        </marker>
      </defs>

      {/* Boxes */}
      <rect x="18" y="34" width="170" height="78" rx="10" fill="var(--surface)" stroke="var(--border-strong)" />
      <text x="32" y="60" fill="var(--text)" fontSize="12.5" fontWeight="600">Browser (Admin Staff)</text>
      <text x="32" y="80" fill="var(--text-secondary)" fontSize="10.5">Signed Cookie (Admin policy)</text>
      <text x="32" y="96" fill="var(--green-fg)" fontSize="10">Write-only secrets contract</text>

      <rect x="234" y="34" width="185" height="78" rx="10" fill="var(--surface)" stroke="var(--accent)" strokeWidth="1.5" />
      <text x="248" y="60" fill="var(--text)" fontSize="12.5" fontWeight="600">ca-admin (Control Plane)</text>
      <text x="248" y="80" fill="var(--text-secondary)" fontSize="10.5">Writes encrypted secrets</text>
      <text x="248" y="96" fill="var(--text-secondary)" fontSize="10">Audits mutations -&gt; shared.audit_log</text>

      <rect x="466" y="34" width="205" height="78" rx="10" fill="var(--surface)" stroke="var(--info-fg)" strokeWidth="1.5" />
      <text x="480" y="60" fill="var(--text)" fontSize="12.5" fontWeight="600">ca-auto-engine (Egress Gate)</text>
      <text x="480" y="80" fill="var(--text-secondary)" fontSize="10.5">Requires X-Internal-Key header</text>
      <text x="480" y="96" fill="var(--info-fg)" fontSize="10">OutboundUrlValidator + DNS pin</text>

      <rect x="716" y="34" width="186" height="78" rx="10" fill="var(--surface)" stroke="var(--amber-fg)" strokeWidth="1.5" />
      <text x="730" y="60" fill="var(--text)" fontSize="12.5" fontWeight="600">External Target APIs</text>
      <text x="730" y="80" fill="var(--text-secondary)" fontSize="10.5">HTTPS only, redirects off</text>
      <text x="730" y="96" fill="var(--red-fg)" fontSize="10">Blocks 169.254.169.254 &amp; RFC1918</text>

      {/* Bottom isolation strip */}
      <rect x="18" y="146" width="430" height="80" rx="10" fill="var(--surface-alt)" stroke="var(--accent)" />
      <text x="34" y="172" fill="var(--text)" fontSize="12.5" fontWeight="600">IConnectorSecretStore Vault Isolation</text>
      <text x="34" y="191" fill="var(--text-secondary)" fontSize="10.5">Dev ($0): AES-256-GCM + 12B random nonce + connection_id AAD</text>
      <text x="34" y="209" fill="var(--text-secondary)" fontSize="10.5">Optional Key Vault (miAdminApi = Officer, engines = User); off today</text>

      <rect x="472" y="146" width="430" height="80" rx="10" fill="var(--surface-alt)" stroke="var(--red-fg)" />
      <text x="488" y="172" fill="var(--red-fg)" fontSize="12.5" fontWeight="600">Least-Privilege App Isolation</text>
      <text x="488" y="191" fill="var(--text-secondary)" fontSize="10.5">Grants revoke secrets from app, BI &amp; PUBLIC roles (apps use admin login, #37)</text>
      <text x="488" y="209" fill="var(--text-secondary)" fontSize="10.5">Browser receives hasCredentials + secretHint (e.g. ••••7a2f) only</text>

      {/* Arrows */}
      <line x1="188" y1="73" x2="230" y2="73" stroke="var(--accent)" strokeWidth="1.6" markerEnd="url(#sec-arrow)" />
      <line x1="419" y1="73" x2="462" y2="73" stroke="var(--accent)" strokeWidth="1.6" markerEnd="url(#sec-arrow)" />
      <line x1="671" y1="73" x2="712" y2="73" stroke="var(--accent)" strokeWidth="1.6" markerEnd="url(#sec-arrow)" />
      <line x1="326" y1="112" x2="326" y2="142" stroke="var(--accent)" strokeWidth="1.4" strokeDasharray="4 3" markerEnd="url(#sec-arrow)" />
    </svg>
  </div>
);

export const ConnectorSyncDiagram: React.FC = () => (
  <div className="diagram-frame">
    <svg
      viewBox="0 0 920 292"
      className="diagram-svg"
      role="img"
      aria-label="Inbound connector polling, Force Test, staging hash deduplication, and the ServiceNow outbound list (nothing is sent)"
    >
      <defs>
        <marker id="sync-arrow" markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto">
          <path d="M0,1 L7,4 L0,7 Z" fill="var(--green-fg)" />
        </marker>
        <marker id="sync-out" markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto">
          <path d="M0,1 L7,4 L0,7 Z" fill="var(--amber-fg)" />
        </marker>
      </defs>

      {/* Track A label */}
      <text x="20" y="26" fill="var(--green-fg)" fontSize="11.5" fontWeight="600">
        TRACK A · SCHEDULED POLLING (*/5m) &amp; ON-DEMAND TEST
      </text>

      <rect x="20" y="38" width="186" height="78" rx="10" fill="var(--surface)" stroke="var(--info-fg)" />
      <text x="32" y="64" fill="var(--text)" fontSize="12" fontWeight="600">1. Trigger &amp; Guard</text>
      <text x="32" y="82" fill="var(--text-secondary)" fontSize="10.5">Cron /poll-due or Test</text>
      <text x="32" y="98" fill="var(--muted)" fontSize="10">RPM limiter + Circuit (&lt;5 fails)</text>

      <rect x="242" y="38" width="204" height="78" rx="10" fill="var(--surface)" stroke="var(--border-strong)" />
      <text x="254" y="64" fill="var(--text)" fontSize="12" fontWeight="600">2. Adapter Fetch</text>
      <text x="254" y="82" fill="var(--text-secondary)" fontSize="10.5">sys_updated_on + sysparm_fields</text>
      <text x="254" y="98" fill="var(--muted)" fontSize="10">Logs -&gt; platform.connector_test_logs</text>

      <rect x="482" y="38" width="200" height="78" rx="10" fill="var(--surface)" stroke="var(--green-fg)" />
      <text x="494" y="64" fill="var(--text)" fontSize="12" fontWeight="600">3. Staging Layer</text>
      <text x="494" y="82" fill="var(--text-secondary)" fontSize="10.5">shared.connector_records</text>
      <text x="494" y="98" fill="var(--green-fg)" fontSize="10">payload_sha256 skip unchanged</text>

      <rect x="716" y="38" width="186" height="78" rx="10" fill="var(--surface)" stroke="var(--accent)" />
      <text x="728" y="64" fill="var(--text)" fontSize="12" fontWeight="600">4. Canonical Upsert</text>
      <text x="728" y="82" fill="var(--text-secondary)" fontSize="10.5">shared.cases / accounts / contacts</text>
      <text x="728" y="98" fill="var(--text-secondary)" fontSize="10">orbit.platform_checks &amp; metrics</text>

      <line x1="206" y1="77" x2="238" y2="77" stroke="var(--green-fg)" strokeWidth="1.6" markerEnd="url(#sync-arrow)" />
      <line x1="446" y1="77" x2="478" y2="77" stroke="var(--green-fg)" strokeWidth="1.6" markerEnd="url(#sync-arrow)" />
      <line x1="682" y1="77" x2="712" y2="77" stroke="var(--green-fg)" strokeWidth="1.6" markerEnd="url(#sync-arrow)" />

      {/* Track B label */}
      <text x="20" y="158" fill="var(--amber-fg)" fontSize="11.5" fontWeight="600">
        TRACK B · SERVICENOW OUTBOUND LIST (NOTHING IS SENT)
      </text>

      <rect x="20" y="172" width="194" height="86" rx="10" fill="var(--surface)" stroke="var(--border-strong)" />
      <text x="32" y="198" fill="var(--text)" fontSize="12" fontWeight="600">1. Sync / ORBIT Enqueue</text>
      <text x="32" y="216" fill="var(--text-secondary)" fontSize="10.5">IOutboundSyncDispatcher</text>
      <text x="32" y="233" fill="var(--muted)" fontSize="10">idempotency_key prevents dupes</text>

      <rect x="250" y="172" width="210" height="86" rx="10" fill="var(--surface)" stroke="var(--amber-fg)" />
      <text x="262" y="198" fill="var(--text)" fontSize="12" fontWeight="600">2. Outbound Job Queue</text>
      <text x="262" y="216" fill="var(--text-secondary)" fontSize="10.5">platform.outbound_sync_jobs</text>
      <text x="262" y="233" fill="var(--muted)" fontSize="10">FOR UPDATE SKIP LOCKED claim</text>

      <rect x="496" y="172" width="204" height="86" rx="10" fill="var(--surface)" stroke="var(--accent)" />
      <text x="508" y="198" fill="var(--text)" fontSize="12" fontWeight="600">3. Not sent (disabled)</text>
      <text x="508" y="216" fill="var(--text-secondary)" fontSize="10.5">Nothing reaches ServiceNow</text>
      <text x="508" y="233" fill="var(--green-fg)" fontSize="10">Listed for admins to see</text>

      <rect x="734" y="172" width="168" height="86" rx="10" fill="var(--surface)" stroke="var(--red-fg)" />
      <text x="746" y="198" fill="var(--red-fg)" fontSize="12" fontWeight="600">4. Failure &amp; Alerting</text>
      <text x="746" y="216" fill="var(--text-secondary)" fontSize="10.5">Retry and DeadLetter</text>
      <text x="746" y="233" fill="var(--text-secondary)" fontSize="10">Circuit &gt;=5 -&gt; ca-notify</text>

      <line x1="214" y1="215" x2="246" y2="215" stroke="var(--amber-fg)" strokeWidth="1.6" markerEnd="url(#sync-out)" />
      <line x1="460" y1="215" x2="492" y2="215" stroke="var(--amber-fg)" strokeWidth="1.6" markerEnd="url(#sync-out)" />
      <line x1="700" y1="215" x2="730" y2="215" stroke="var(--amber-fg)" strokeWidth="1.6" markerEnd="url(#sync-out)" />
    </svg>
  </div>
);
