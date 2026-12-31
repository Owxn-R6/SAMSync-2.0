import React, { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import {
  AlertTriangle,
  BookOpen,
  Cable,
  CheckCircle2,
  Database,
  ListChecks,
  Lock,
  type LucideIcon,
  Network,
  Search,
  Sparkles,
  Terminal,
  Wrench,
  X,
} from 'lucide-react';
import { CodeBlock } from '../components/docs/CodeBlock';
import {
  ConnectorSyncDiagram,
  DatabaseSchemaDiagram,
  SecurityBoundaryDiagram,
  TopologyDiagram,
} from '../components/docs/PlatformDiagrams';
import {
  APP_LINKS,
  CONNECTOR_TABLE_MAPPINGS,
  CONTAINER_INVENTORY,
  DB_SCHEMAS,
  DEV_VS_ENTERPRISE,
  DOC_SECTIONS,
  FEATURE_ROWS,
  DbSchemaInfo,
  DocSectionId,
  LOCAL_VERIFY_SCRIPT,
  RELEASE_NOTES,
  REPO_MODULES,
  ROLE_ROWS,
  RUNBOOK_COMMANDS,
  TOPOLOGY_NODES,
} from '../docs/docsData';
import DB_SCRIPTS from 'virtual:db-scripts';
import { HealthResponse } from '../types';

interface DocsPageProps {
  health: HealthResponse | null;
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

const SECTION_ICONS: Record<DocSectionId, LucideIcon> = {
  whatsnew: Sparkles,
  features: ListChecks,
  architecture: Network,
  database: Database,
  security: Lock,
  connectors: Cable,
  operations: Terminal,
  maintenance: Wrench,
};

const PLATFORM_FILTERS = [
  'All',
  'ServiceNow',
  'SnowAtlas',
  'SnowSLM',
  'Aternity',
  'FlexeraOne',
  'FlexeraCommunity',
  'CustomRest',
  'MicrosoftGraph',
] as const;

export const DocsPage: React.FC<DocsPageProps> = ({ health, onToast }) => {
  const [activeSection, setActiveSection] = useState<DocSectionId>('architecture');
  const [searchQuery, setSearchQuery] = useState('');
  const [selectedNodeId, setSelectedNodeId] = useState<string>('ca-admin');
  const [selectedSchema, setSelectedSchema] = useState<DbSchemaInfo['schema']>('shared');
  const [platformFilter, setPlatformFilter] = useState<string>('All');

  const trimmedQuery = searchQuery.trim().toLowerCase();

  const matchingSections = useMemo(() => {
    if (!trimmedQuery) return DOC_SECTIONS;
    return DOC_SECTIONS.filter((sec) => {
      const haystack = `${sec.title} ${sec.shortTitle} ${sec.subtitle} ${sec.keywords.join(' ')}`.toLowerCase();
      return haystack.includes(trimmedQuery);
    });
  }, [trimmedQuery]);

  const effectiveSection = useMemo<DocSectionId>(() => {
    if (matchingSections.some((s) => s.id === activeSection)) {
      return activeSection;
    }
    return matchingSections[0]?.id ?? activeSection;
  }, [matchingSections, activeSection]);

  const activeMeta = DOC_SECTIONS.find((s) => s.id === effectiveSection) ?? DOC_SECTIONS[0];
  const selectedNode = TOPOLOGY_NODES[selectedNodeId] ?? TOPOLOGY_NODES['ca-admin'];
  const selectedSchemaInfo = DB_SCHEMAS.find((s) => s.schema === selectedSchema) ?? DB_SCHEMAS[0];

  const filteredMappings = useMemo(() => {
    return CONNECTOR_TABLE_MAPPINGS.filter((row) => {
      const matchesPlatform = platformFilter === 'All' || row.platformType === platformFilter;
      if (!matchesPlatform) return false;
      if (!trimmedQuery) return true;
      const text = `${row.platformType} ${row.datasetKey} ${row.stagingTable} ${row.canonicalTargets} ${row.keyMapping}`.toLowerCase();
      return text.includes(trimmedQuery);
    });
  }, [platformFilter, trimmedQuery]);

  const handleCopied = (msg: string) => onToast(msg, 'info');

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Documentation</h1>
          <p>What's new, features and roles, architecture, database boundaries, security controls, container operations, and code maintenance.</p>
        </div>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, alignItems: 'center' }}>
          <span className={`pill ${health?.mode === 'postgres' ? (health.databaseConnected ? 'pill-green' : 'pill-red') : 'pill-info'}`}>
            {health?.mode === 'postgres' ? (health.databaseConnected ? 'Database connected' : 'DB Disconnected') : 'Local Demo Mode'}
          </span>
          <button
            type="button"
            className="btn btn-sm"
            onClick={() => setActiveSection('operations')}
          >
            <Terminal size={13} />
            <span>Ops Runbook</span>
          </button>
          <button
            type="button"
            className="btn btn-sm"
            onClick={() => setActiveSection('database')}
          >
            <Database size={13} />
            <span>Table Mapping</span>
          </button>
        </div>
      </div>

      <div className="docs-search-bar card">
        <div className="docs-search-input-wrap">
          <Search size={15} className="docs-search-icon" />
          <input
            type="text"
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
            placeholder="Search topics, containers, PostgreSQL tables, SSRF, PowerShell commands, EF Core..."
            aria-label="Search documentation library"
          />
          {searchQuery && (
            <button
              type="button"
              className="btn btn-sm btn-ghost"
              onClick={() => setSearchQuery('')}
              aria-label="Clear documentation search"
            >
              <X size={14} />
            </button>
          )}
        </div>
        {trimmedQuery && (
          <div className="docs-search-summary">
            Showing {matchingSections.length} of {DOC_SECTIONS.length} sections matching <code>{searchQuery.trim()}</code>
          </div>
        )}
      </div>

      <div className="docs-layout">
        <aside className="docs-rail" aria-label="Documentation sections">
          <div className="card" style={{ padding: 10 }}>
            <div className="docs-rail-heading">
              <BookOpen size={14} />
              <span>Library Sections</span>
            </div>
            <div className="docs-rail-list">
              {DOC_SECTIONS.map((sec) => {
                const Icon = SECTION_ICONS[sec.id];
                const isMatch = !trimmedQuery || matchingSections.some((m) => m.id === sec.id);
                const isActive = effectiveSection === sec.id && matchingSections.length > 0;
                return (
                  <button
                    key={sec.id}
                    type="button"
                    disabled={!isMatch}
                    className={`docs-rail-item ${isActive ? 'active' : ''}`}
                    onClick={() => setActiveSection(sec.id)}
                  >
                    <Icon size={15} />
                    <span>{sec.shortTitle}</span>
                  </button>
                );
              })}
            </div>
          </div>
        </aside>

        <main className="docs-content">
          {matchingSections.length === 0 ? (
            <div className="card">
              <h2 className="card-title" style={{ marginBottom: 8 }}>No documentation sections matched</h2>
              <p style={{ color: 'var(--text-secondary)', fontSize: 13.5, marginBottom: 14 }}>
                Try broader terms such as <code>ServiceNow</code>, <code>Key Vault</code>, <code>connector_records</code>, <code>rollback</code>, or <code>EF Core</code>.
              </p>
              <button type="button" className="btn btn-sm btn-primary" onClick={() => setSearchQuery('')}>
                Reset filter
              </button>
            </div>
          ) : (
            <div className="docs-section-stack">
              <div className="card">
                <h2 style={{ margin: '0 0 4px', fontSize: 18, fontWeight: 600 }}>{activeMeta.title}</h2>
                <p style={{ margin: 0, color: 'var(--text-secondary)', fontSize: 13.5 }}>{activeMeta.subtitle}</p>
              </div>

              {effectiveSection === 'whatsnew' && (
                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Changes</h3>
                    </div>
                    <div className="table-wrap" tabIndex={0}>
                      <table>
                        <thead>
                          <tr>
                            <th>Status</th>
                            <th>Change</th>
                            <th>Details</th>
                          </tr>
                        </thead>
                        <tbody>
                          {RELEASE_NOTES.map((row) => (
                            <tr key={row.title}>
                              <td><span className={`pill ${row.status === 'Released' ? 'pill-green' : 'pill-amber'}`}>{row.status}</span></td>
                              <td><strong>{row.title}</strong></td>
                              <td>{row.detail}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </div>
              )}

              {effectiveSection === 'features' && (
                <>
                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Features</h3>
                    </div>
                    <div className="table-wrap" tabIndex={0}>
                      <table>
                        <thead>
                          <tr>
                            <th>Area</th>
                            <th>What it does</th>
                            <th>Who</th>
                          </tr>
                        </thead>
                        <tbody>
                          {FEATURE_ROWS.map((row) => (
                            <tr key={row.area}>
                              <td><strong>{row.area}</strong></td>
                              <td>{row.what}</td>
                              <td>{row.who}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </div>
                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Roles and permissions</h3>
                    </div>
                    <div className="table-wrap" tabIndex={0}>
                      <table>
                        <thead>
                          <tr>
                            <th>Action</th>
                            <th>Roles</th>
                          </tr>
                        </thead>
                        <tbody>
                          {ROLE_ROWS.map((row) => (
                            <tr key={row.action}>
                              <td>{row.action}</td>
                              <td>{row.roles}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </div>
                </>
              )}

              {effectiveSection === 'architecture' && (
                <>
                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Interactive Container &amp; Network Topology</h3>
                      <span className="pill pill-info">Click any node to inspect</span>
                    </div>
                    <TopologyDiagram
                      health={health}
                      selectedNodeId={selectedNodeId}
                      onSelectNode={setSelectedNodeId}
                    />
                    <div className="diagram-inspector">
                      <div className="diagram-inspector-head">
                        <div>
                          <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                            <strong>{selectedNode.name}</strong>
                            <span className="pill pill-info">{selectedNode.group}</span>
                            <span className="pill pill-muted">{selectedNode.ingress}</span>
                          </div>
                          <p style={{ margin: '6px 0 0', color: 'var(--text-secondary)', fontSize: 13 }}>
                            {selectedNode.summary}
                          </p>
                        </div>
                      </div>
                      <div className="diagram-inspector-grid">
                        <div>
                          <div className="inspector-label">Image / Artifact</div>
                          <div className="mono" style={{ fontSize: 12 }}>{selectedNode.image}</div>
                        </div>
                        <div>
                          <div className="inspector-label">Identity / Role</div>
                          <div className="mono" style={{ fontSize: 12 }}>{selectedNode.identity}</div>
                        </div>
                        <div>
                          <div className="inspector-label">Trust &amp; Auth Boundary</div>
                          <div style={{ fontSize: 12.5, color: 'var(--text-secondary)' }}>{selectedNode.authBoundary}</div>
                        </div>
                        <div>
                          <div className="inspector-label">Key Configuration</div>
                          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
                            {selectedNode.keyConfig.map((cfg) => (
                              <span key={cfg} className="pill pill-muted mono">{cfg}</span>
                            ))}
                          </div>
                        </div>
                      </div>
                      <CodeBlock
                        title={`Inspect ${selectedNode.id}`}
                        language="PowerShell 5.1"
                        code={selectedNode.cliCommand}
                        onCopied={handleCopied}
                      />
                    </div>
                  </div>

                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">How the Apps and Jobs Talk</h3>
                    </div>
                    <div className="table-wrap" tabIndex={0}>
                      <table>
                        <thead>
                          <tr>
                            <th>From</th>
                            <th>To</th>
                            <th>How</th>
                          </tr>
                        </thead>
                        <tbody>
                          {APP_LINKS.map((row) => (
                            <tr key={`${row.from}-${row.to}`}>
                              <td><strong>{row.from}</strong></td>
                              <td className="mono" style={{ fontSize: 12 }}>{row.to}</td>
                              <td style={{ color: 'var(--text-secondary)' }}>{row.how}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </div>

                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Container Apps, Jobs &amp; Azure Resources</h3>
                    </div>
                    <div className="table-wrap" tabIndex={0}>
                      <table>
                        <thead>
                          <tr>
                            <th>Service</th>
                            <th>Resource Name</th>
                            <th>Ingress</th>
                            <th>Image Repository</th>
                            <th>Identity</th>
                            <th>Dev</th>
                            <th>Prod</th>
                          </tr>
                        </thead>
                        <tbody>
                          {CONTAINER_INVENTORY.map((row) => (
                            <tr key={row.resourceName}>
                              <td><strong>{row.service}</strong></td>
                              <td className="mono">{row.resourceName}</td>
                              <td>{row.ingress}</td>
                              <td className="mono" style={{ fontSize: 12 }}>{row.imageRepo}</td>
                              <td className="mono" style={{ fontSize: 12 }}>{row.identity}</td>
                              <td><span className="pill pill-green">{row.devScale}</span></td>
                              <td><span className="pill pill-info">{row.enterpriseScale}</span></td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </div>

                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Dev vs. Prod Settings</h3>
                    </div>
                    <div className="table-wrap" tabIndex={0}>
                      <table>
                        <thead>
                          <tr>
                            <th>Capability</th>
                            <th>Dev (`env/dev.bicepparam`)</th>
                            <th>Prod (`env/prod.bicepparam`, not deployed)</th>
                            <th>Notes</th>
                          </tr>
                        </thead>
                        <tbody>
                          {DEV_VS_ENTERPRISE.map((row) => (
                            <tr key={row.capability}>
                              <td><strong>{row.capability}</strong></td>
                              <td>{row.devFree}</td>
                              <td>{row.enterprise}</td>
                              <td style={{ color: 'var(--text-secondary)' }}>{row.notes}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </div>
                </>
              )}

              {effectiveSection === 'database' && (
                <>
                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Four-Schema PostgreSQL Layout (`samsync_orbit_&#123;env&#125;` and `samsync_orbit_demo`)</h3>
                      <span className="pill pill-info">Click a schema box to inspect tables &amp; grants</span>
                      <Link to="/database" className="btn btn-sm">
                        Open the live database explorer
                      </Link>
                    </div>
                    <DatabaseSchemaDiagram
                      selectedSchema={selectedSchema}
                      onSelectSchema={setSelectedSchema}
                    />
                    <div className="diagram-inspector">
                      <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap', marginBottom: 8 }}>
                        <strong className="mono">{selectedSchemaInfo.schema}.*</strong>
                        <span className="pill pill-green">{selectedSchemaInfo.objectCount}</span>
                      </div>
                      <p style={{ margin: '0 0 10px', fontSize: 13, color: 'var(--text-secondary)' }}>
                        {selectedSchemaInfo.ownerPurpose}
                      </p>
                      <div className="diagram-inspector-grid">
                        <div>
                          <div className="inspector-label">Role Grants</div>
                          <div style={{ fontSize: 12.5, color: 'var(--text-secondary)' }}>{selectedSchemaInfo.roleGrants}</div>
                        </div>
                        <div>
                          <div className="inspector-label">Boundary Invariant</div>
                          <div style={{ fontSize: 12.5, color: 'var(--text-secondary)' }}>{selectedSchemaInfo.boundaryRule}</div>
                        </div>
                      </div>
                      <div style={{ marginTop: 10 }}>
                        <div className="inspector-label">Key Tables</div>
                        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
                          {selectedSchemaInfo.keyTables.map((t) => (
                            <span key={t} className="pill pill-muted mono">{t}</span>
                          ))}
                        </div>
                      </div>
                    </div>
                  </div>

                  <div className="doc-callout info">
                    <Database size={16} />
                    <div>
                      <strong>Live and demo:</strong> two databases on one server, both built by the same <code>db/*.sql</code> scripts (<code>apply-db.ps1</code>, then <code>-Demo</code>). The admin console Settings switch (<code>shared.app_settings</code> <code>data_mode</code>) picks which one Sync and ORBIT show. It is demo by default, and live needs a separate unlock password (pending release). Only customer data is split: in demo mode, release notes, products, lookups, document templates, Page Studio, calendar rules and ServiceNow codes are still read from and saved to live. The engines, connectors and jobs only ever use live, and so do the admin console's Connections and Import pages.
                      <br />
                      <strong>Database logins:</strong> every app currently connects with the server admin login, so the role grants below describe the intended split; they take effect once each app has its own login. db/087, db/088 and <code>deploy.ps1 -AppDbLogins</code> are ready for that (<code>docs/runbooks/app-db-logins.md</code>, #37); it is not switched on.
                    </div>
                  </div>

                  <div className="doc-callout warn">
                    <AlertTriangle size={16} />
                    <div>
                      <strong>Non-Negotiable Schema &amp; EF Core Guardrails:</strong>
                      <ul style={{ margin: '6px 0 0', paddingLeft: 18 }}>
                        <li>Zero cross-schema foreign keys between <code>samsync.*</code> and <code>orbit.*</code> — correlate exclusively via <code>shared.accounts</code> / <code>shared.account_identifiers</code>.</li>
                        <li>Never persist live Microsoft Graph email or Teams chat payloads in PostgreSQL (GDPR compliance).</li>
                        <li>Retention (issue #580): the nightly Data Retention rule anonymises or deletes personal data past each switched-on period (Settings, Retention; all off to start with; Preview changes nothing). Anonymising keeps customer, dates, scores, counts and values. Customers under legal hold are skipped. The schedule and how to switch it on: <code>docs/data-retention.md</code>.</li>
                        <li><code>PlatformDbContext</code> uses <code>UseSnakeCaseNamingConvention()</code>: every EF property with digits MUST declare explicit <code>.HasColumnName(...)</code> (<code>L3EscalationUserId</code> -&gt; <code>l3_escalation_user_id</code>, <code>SupportCases12m</code> -&gt; <code>support_cases_12m</code>, <code>PayloadSha256</code> -&gt; <code>payload_sha256</code>).</li>
                      </ul>
                    </div>
                  </div>

                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Connector -&gt; Staging -&gt; Canonical Table Mapping</h3>
                      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
                        {PLATFORM_FILTERS.map((pf) => (
                          <button
                            key={pf}
                            type="button"
                            className={`btn btn-sm ${platformFilter === pf ? 'btn-primary' : ''}`}
                            onClick={() => setPlatformFilter(pf)}
                          >
                            {pf}
                          </button>
                        ))}
                      </div>
                    </div>
                    <div className="table-wrap" tabIndex={0}>
                      <table>
                        <thead>
                          <tr>
                            <th>Connector</th>
                            <th>Dataset</th>
                            <th>Direction</th>
                            <th>Staging</th>
                            <th>Canonical Target(s)</th>
                            <th>Column Mapping &amp; Upsert Key</th>
                          </tr>
                        </thead>
                        <tbody>
                          {filteredMappings.map((row) => (
                            <tr key={`${row.platformType}-${row.datasetKey}`}>
                              <td><strong>{row.platformType}</strong></td>
                              <td className="mono">{row.datasetKey}</td>
                              <td>
                                <span
                                  className={`pill ${
                                    row.direction === 'Bidirectional'
                                      ? 'pill-amber'
                                      : row.direction === 'LiveReadOnly'
                                        ? 'pill-muted'
                                        : 'pill-green'
                                  }`}
                                >
                                  {row.direction}
                                </span>
                              </td>
                              <td className="mono" style={{ fontSize: 12 }}>{row.stagingTable}</td>
                              <td className="mono" style={{ fontSize: 12 }}>{row.canonicalTargets}</td>
                              <td style={{ fontSize: 12 }}>
                                <div>{row.keyMapping}</div>
                                <div className="mono" style={{ color: 'var(--muted)', marginTop: 3 }}>
                                  Key: {row.upsertKey}
                                </div>
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </div>

                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Migration Ledger (`db/*.sql`)</h3>
                    </div>
                    <div className="table-wrap" tabIndex={0}>
                      <table>
                        <thead>
                          <tr>
                            <th>Script / Component</th>
                            <th>Details (from the script's header comment)</th>
                          </tr>
                        </thead>
                        <tbody>
                          {DB_SCRIPTS.map((m) => (
                            <tr key={m.file}>
                              <td className="mono">{m.file}</td>
                              <td style={{ color: 'var(--text-secondary)' }}>{m.summary}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </div>
                </>
              )}

              {effectiveSection === 'security' && (
                <>
                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Authentication, Vault Isolation &amp; SSRF Flow</h3>
                    </div>
                    <SecurityBoundaryDiagram />
                  </div>

                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Trust Boundaries &amp; Credential Protection Matrix</h3>
                    </div>
                    <div className="table-wrap" tabIndex={0}>
                      <table>
                        <thead>
                          <tr>
                            <th>Control</th>
                            <th>Mechanism</th>
                            <th>Enforced Where</th>
                          </tr>
                        </thead>
                        <tbody>
                          <tr>
                            <td><strong>User Session &amp; Cross-App Impersonation</strong></td>
                            <td>HMAC signed cookie with its own key derived from <code>AUTH_SIGNING_KEY</code>; sign-out ends all sessions; single-use <code>shared.impersonation_handoffs</code> nonce</td>
                            <td><code>Admin.Api</code> issues; <code>SamSync.Api</code> &amp; <code>Orbit.Api</code> consume &amp; audit</td>
                          </tr>
                          <tr>
                            <td><strong>Admin console changes</strong></td>
                            <td>Require the <code>X-Requested-With</code> header as well as a same-site cookie</td>
                            <td><code>Admin.Api</code></td>
                          </tr>
                          <tr>
                            <td><strong>Internal Service Mesh Auth</strong></td>
                            <td>Constant-time comparison on <code>X-Internal-Key</code> header (<code>INTERNAL_SERVICE_KEY</code>, shared <code>SamSyncOrbit.Auth</code> middleware)</td>
                            <td>All routes on <code>ca-auto-engine</code> and <code>ca-notify-engine</code> except <code>/health</code></td>
                          </tr>
                          <tr>
                            <td><strong>Dev ($0) Secret Vault</strong></td>
                            <td>AES-256-GCM using 32-byte <code>CONNECTOR_ENCRYPTION_KEY</code>, 12B random nonce, <code>connection_id</code> AAD</td>
                            <td><code>platform.connection_secrets</code>: written by <code>ca-admin</code>; read by <code>ca-auto-engine</code> and <code>ca-notify-engine</code>, which hold the same key. The Flexera cases job holds no key: the engine gives it its sign-in for its own <code>FLEXERA_JOB_KEY</code>. Grants revoke it from the app, BI, notify and PUBLIC roles, but apps still use the admin login (#37)</td>
                          </tr>
                          <tr>
                            <td><strong>Enterprise Secret Vault</strong></td>
                            <td>Azure Key Vault + Managed Identity RBAC (<code>miAdminApi</code> Secrets Officer, <code>miAutoEngine</code> and <code>miNotifyEngine</code> Secrets User)</td>
                            <td>Enabled automatically when <code>KEY_VAULT_URL</code> is present (<code>enableKeyVault</code> is false in every parameter file today)</td>
                          </tr>
                          <tr>
                            <td><strong>Write-Only Browser Contract</strong></td>
                            <td>Client secret / API key / password accepted on write only; API returns <code>hasCredentials</code>, <code>clientIdDisplay</code>, masked <code>secretHint</code></td>
                            <td><code>ConnectionsController</code> &amp; <code>ConnectionsPage</code></td>
                          </tr>
                          <tr>
                            <td><strong>Live Data Lock</strong></td>
                            <td>Demo data unless an Admin unlocks live with a separate password; only a salted hash is kept (<code>platform.live_lock</code>), five wrong tries refuse for 15 minutes, and unlock, lock and refusals are audited. For the build phase only. Pending release</td>
                            <td><code>Admin.Api</code>; real-customer screens answer 423 while locked</td>
                          </tr>
                          <tr>
                            <td><strong>Server Monitor Updates</strong></td>
                            <td>Only releases signed with a key the agent already holds install; signature, hash, size and version are all checked. Sign-ins and connection strings are never pushed or returned. Pending release</td>
                            <td>The monitor agent, <code>Admin.Api</code>, <code>SamSync.Api</code></td>
                          </tr>
                          <tr>
                            <td><strong>Bulk Data</strong></td>
                            <td><code>BulkData</code> policy: Admin only, never API clients. Import and mass update are all or nothing and audited per record</td>
                            <td><code>Admin.Api</code> Import page; <code>SamSync.Api</code> <code>/api/bulk-update</code></td>
                          </tr>
                          <tr>
                            <td><strong>Password Links</strong></td>
                            <td>32 random bytes, only the SHA-256 stored (<code>shared.password_links</code>), single use, 1 hour (reset) or 72 hours (set), rate limited, and built from <code>SAMSYNC_SITE_URL</code>, never the request&apos;s Host header</td>
                            <td><code>SamSync.Api</code> &amp; <code>Admin.Api</code>; sent by <code>ca-notify-engine</code></td>
                          </tr>
                          <tr>
                            <td><strong>Database Explorer</strong></td>
                            <td><code>AdminOnly</code>; read-only transaction with a 10 s timeout, no free-text SQL, secret-looking columns never selected, row previews audited</td>
                            <td><code>Admin.Api</code> <code>/api/database</code></td>
                          </tr>
                          <tr>
                            <td><strong>Outgoing Webhooks</strong></td>
                            <td>The whole address is a secret; HTTPS only, no private addresses, no redirects, 10 s timeout, signed with <code>X-SAMSync-Signature</code></td>
                            <td><code>ca-auto-engine</code> rule actions</td>
                          </tr>
                          <tr>
                            <td><strong>SSRF Protection</strong></td>
                            <td><code>OutboundUrlValidator</code> + pinned <code>ConnectCallback</code> enforces HTTPS, rejects redirects &amp; userinfo, blocks loopback/IMDS/link-local/RFC1918 unless allowlisted</td>
                            <td><code>ca-auto-engine</code> (<code>CONNECTOR_ALLOWED_PRIVATE_HOSTS</code> opt-in only)</td>
                          </tr>
                        </tbody>
                      </table>
                    </div>
                  </div>
                </>
              )}

              {effectiveSection === 'connectors' && (
                <>
                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Inbound Polling, Test &amp; ServiceNow Outbound List</h3>
                    </div>
                    <ConnectorSyncDiagram />
                  </div>

                  <div className="kpi-grid" style={{ marginBottom: 0 }}>
                    <div className="card">
                      <h3 className="card-title" style={{ marginBottom: 8 }}>Test (alive check)</h3>
                      <p style={{ margin: 0, fontSize: 13, color: 'var(--text-secondary)' }}>
                        Admins can validate connections immediately without waiting for the 5-minute scheduler using <strong>Test</strong> per connection, <strong>Test before saving</strong>, or <strong>Test all</strong> across switched-on connections (120s proxy budget). Every run logs HTTP code, latency ms, and scrubbed message to <code>platform.connector_test_logs</code>.
                      </p>
                    </div>
                    <div className="card">
                      <h3 className="card-title" style={{ marginBottom: 8 }}>Rate Limiter &amp; Circuit Breaker</h3>
                      <p style={{ margin: 0, fontSize: 13, color: 'var(--text-secondary)' }}>
                        Per-connection <code>rate_limit_rpm</code> (1..6000) is counted per minute in <code>platform.connector_rate_windows</code>, shared by every engine replica, and <code>Retry-After</code> is honoured. At 5 consecutive failures (at most one per poll run), the circuit transitions to <code>Open</code>, wakes <code>ca-notify-engine</code>, and is tried again after 30 minutes, or when an admin presses <strong>Try again</strong>.
                      </p>
                    </div>
                    <div className="card">
                      <h3 className="card-title" style={{ marginBottom: 8 }}>ServiceNow changes are not sent</h3>
                      <p style={{ margin: 0, fontSize: 13, color: 'var(--text-secondary)' }}>
                        Sync &amp; ORBIT record changes and new cases for ServiceNow, and they are listed under Outbound to ServiceNow (not sent). Sending is switched off in code (#21): the outbound processor marks every job <code>NotSent</code>. Automatic raising (pending release) only adds to that list and is off until an admin switches it on. An automation rule&apos;s ServiceNow case request (pending release) also only goes on that list; a rule&apos;s case changes and notes record no ServiceNow request. The loop guard (correlation ID and origin tag) only applies once sending is switched on.
                      </p>
                    </div>
                  </div>

                  <div className="doc-callout info">
                    <Cable size={16} />
                    <div>
                      <strong>Connections and data sets:</strong> every outside system is set up under Connections in the admin console, shown by category or as one list. Polled platforms have data sets (a new connection can create its defaults; the Data sets tab can show every customer and Poll all now, which runs in the background with live progress, one data set at a time under each connection&apos;s rate limit, leaving out the sets sent in by their own jobs). <code>FlexeraCCO</code> and <code>Xensam</code> are sign-in only for now. <code>Smtp</code>, <code>NotificationWebhook</code>, <code>OutgoingWebhook</code> and <code>AzureOpenAI</code> are only sent to. ORBIT and Sync have no connection forms.
                    </div>
                  </div>

                  <div className="doc-callout info">
                    <CheckCircle2 size={16} />
                    <div>
                      <strong>Unmapped Customers Staging Rule:</strong> Canonical tables (<code>shared.contacts</code>, <code>orbit.platform_checks</code>, <code>orbit.signals</code>, <code>orbit.account_metrics_daily</code>) require non-null <code>account_id</code>. Records whose customer identifier has not been mapped yet stay safely staged in <code>shared.connector_records</code> with <code>account_id = NULL</code> until linked via <code>shared.account_identifiers</code>.
                    </div>
                  </div>
                </>
              )}

              {effectiveSection === 'operations' && (
                <>
                  <div className="doc-callout info">
                    <Terminal size={16} />
                    <div>
                      <strong>Windows PowerShell 5.1 &amp; Secret Hygiene:</strong> All snippets use PowerShell 5.1 syntax (semicolons instead of <code>&amp;&amp;</code>, and <code>RandomNumberGenerator.Create().GetBytes(...)</code> instead of <code>.Fill(...)</code>). Never echo secrets into logs or chat. Step-by-step <a href="https://github.com/Owxn-R6/SAMSync-2.0/tree/main/docs/runbooks" target="_blank" rel="noreferrer">operations runbooks</a> cover outages, rollback, restore and key rotation.
                    </div>
                  </div>
                  {RUNBOOK_COMMANDS.map((item) => (
                    <div className="card" key={item.id}>
                      <div className="card-header" style={{ marginBottom: 8 }}>
                        <div>
                          <div style={{ display: 'flex', alignItems: 'center', gap: 8, marginBottom: 4 }}>
                            <span className="pill pill-info">{item.category}</span>
                            <h3 className="card-title">{item.title}</h3>
                          </div>
                          <p style={{ margin: 0, fontSize: 13, color: 'var(--text-secondary)' }}>{item.description}</p>
                        </div>
                      </div>
                      <CodeBlock
                        title={item.title}
                        language={item.language}
                        code={item.code}
                        onCopied={handleCopied}
                      />
                    </div>
                  ))}
                </>
              )}

              {effectiveSection === 'maintenance' && (
                <>
                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Repository &amp; Solution Structure</h3>
                    </div>
                    <div className="table-wrap" tabIndex={0}>
                      <table>
                        <thead>
                          <tr>
                            <th>Path</th>
                            <th>Stack</th>
                            <th>Responsibility</th>
                          </tr>
                        </thead>
                        <tbody>
                          {REPO_MODULES.map((mod) => (
                            <tr key={mod.path}>
                              <td className="mono">{mod.path}</td>
                              <td><span className="pill pill-muted">{mod.stack}</span></td>
                              <td style={{ color: 'var(--text-secondary)' }}>{mod.responsibility}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </div>

                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">Local Verification Gate (Run Before Every Push)</h3>
                    </div>
                    <CodeBlock
                      title="Full Solution, Frontends & Bicep Verification"
                      language="PowerShell 5.1"
                      code={LOCAL_VERIFY_SCRIPT}
                      onCopied={handleCopied}
                    />
                  </div>

                  <div className="card">
                    <div className="card-header">
                      <h3 className="card-title">How to Add a New Connector Adapter or Dataset</h3>
                    </div>
                    <ol className="docs-ordered-list">
                      <li>Add the platform constant &amp; default dataset fields to <code>ConnectorDatasetCatalog</code> in <code>backend/SamSyncOrbit.Connectors/Catalog/</code>.</li>
                      <li>Extend <code>ck_platform_connections_type</code> in a new idempotent SQL migration.</li>
                      <li>Implement <code>IConnectorAdapter</code> using <code>ConnectorAdapterBase</code> so SSRF validation, secret scrubbing, and OAuth/API-Key resolution come automatically.</li>
                      <li>Register the adapter in <code>ConnectorPlatformServiceCollectionExtensions.AddConnectorPlatform</code> and map canonical upserts in <code>ConnectorUpsertPipeline</code>.</li>
                      <li>Add unit + SSRF + schema boundary tests in <code>SamSyncOrbit.Connectors.Tests</code> and <code>SamSync.Automation.Tests</code>.</li>
                    </ol>
                  </div>

                  <div className="doc-callout danger">
                    <AlertTriangle size={16} />
                    <div>
                      <strong>Verified Engineering Pitfalls to Avoid:</strong>
                      <ul style={{ margin: '6px 0 0', paddingLeft: 18 }}>
                        <li>Never commit or publish from feature branches with <code>:latest</code>; keep CI tagging <code>:sha-&lt;short&gt;</code> on feature branches so <code>main</code> stays isolated.</li>
                        <li>No local Docker on dev workstation: build images solely via GitHub Actions (<code>build-containers.yml</code> &amp; <code>orbit-build.yml</code>).</li>
                        <li>Scheduled ACA Consumption jobs must avoid Docker Hub defaults (use <code>quay.io/curl/curl:8.11.1</code>) to prevent shared-egress <code>429</code> pull failures.</li>
                        <li>Whenever new SQL audit sources or case sources are introduced, update the CHECK constraints in a new <code>db/*.sql</code> script (<code>ck_audit_log_source_app</code>, <code>ck_cases_source</code>).</li>
                      </ul>
                    </div>
                  </div>
                </>
              )}
            </div>
          )}
        </main>
      </div>
    </div>
  );
};
