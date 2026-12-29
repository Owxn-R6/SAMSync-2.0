import React, { useEffect, useState } from 'react';
import { useListState } from '../hooks/useListState';
import { Link, useNavigate } from 'react-router-dom';
import { FileText, Lock, Plus, Search, X } from 'lucide-react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useOpenFromLink } from '../hooks/useOpenFromLink';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { PublishedTemplateSummary, SamDocument } from '../types';
import { FiltersToggle, SortFilterHead } from '../components/TableControls';
import { useTableControls } from '../components/useTableControls';
import { TableColumn } from '../utils/tableControls';
import { formatDate, localDate } from '../utils/localDate';
import { Combobox } from '../components/Combobox';
import { MineToggle } from '../components/MineToggle';
import { isMyDocument, useMe } from '../data/mine';

const FALLBACK_TEMPLATES: PublishedTemplateSummary[] = [
  {
    id: '73000000-0000-0000-0000-000000000001',
    templateKey: 'classic-snow-healthcheck',
    name: 'Classic Snow Healthcheck',
    documentType: 'Classic Snow Healthcheck',
    targetApp: 'samsync',
    description: 'Annual/periodic Snow License Manager & Inventory healthcheck report.',
    version: 1,
    isDefault: true,
    customFields: [],
  },
  {
    id: '73000000-0000-0000-0000-000000000002',
    templateKey: 'classic-snow-buildsheet',
    name: 'Classic Snow BuildSheet',
    documentType: 'Classic Snow BuildSheet',
    targetApp: 'samsync',
    description: 'New or upgraded Snow SLM, Inventory, SIM, and SUS handover buildsheet.',
    version: 1,
    isDefault: false,
    customFields: [],
  },
  {
    id: '73000000-0000-0000-0000-000000000003',
    templateKey: 'atlas-healthcheck',
    name: 'Atlas Healthcheck',
    documentType: 'Atlas Healthcheck',
    targetApp: 'samsync',
    description: 'Snow Atlas SaaS tenant health and optimisation review.',
    version: 1,
    isDefault: false,
    customFields: [],
  },
  {
    id: '73000000-0000-0000-0000-000000000004',
    templateKey: 'atlas-buildsheet',
    name: 'Atlas Buildsheet',
    documentType: 'Atlas Buildsheet',
    targetApp: 'samsync',
    description: 'Snow Atlas SaaS onboarding, agent deployment, and SIM connector handover.',
    version: 1,
    isDefault: false,
    customFields: [],
  },
  {
    id: '73000000-0000-0000-0000-000000000005',
    templateKey: 'standard-consultancy',
    name: 'Standard Consultancy',
    documentType: 'Standard Consultancy',
    targetApp: 'samsync',
    description: 'General SAM consultancy scope, recommendations, and sign-off pack.',
    version: 1,
    isDefault: false,
    customFields: [],
  },
];

function buildDefaultDocument(params: {
  documentName: string;
  accountId: string;
  accountName: string;
  projectId: string;
  projectName: string;
  consultant: string;
  documentDate: string;
  template?: PublishedTemplateSummary;
}): SamDocument {
  const format = (params.template?.documentType ?? 'Classic Snow Healthcheck') as SamDocument['format'];
  const isAtlas = format.toLowerCase().includes('atlas');
  const isHealthcheck = format.toLowerCase().includes('healthcheck');

  return {
    id: `doc-${Date.now()}`,
    documentName: params.documentName,
    accountId: params.accountId,
    accountName: params.accountName,
    projectId: params.projectId,
    projectName: params.projectName,
    consultant: params.consultant,
    documentDate: params.documentDate,
    status: 'Draft',
    format,
    templateId: params.template?.id ?? null,
    customFieldsJson: '{}',
    frozenSnapshotId: null,
    generatedFileName: `${params.accountName} - ${format} - ${params.documentDate}.pdf`,
    orderReference: '',
    purchaseOrderNumber: '',
    scopeOfWorkName: params.projectName || params.documentName,
    detailsOfWork: '',
    daysInBusinessHours: 2,
    daysOutOfHours: 0,
    totalConsultancyDays: 2,
    overviewInventoriedDevices: 0,
    overviewLicensedDevices: 0,
    overviewRenewalDate: '',
    overviewSupportCases12M: 0,
    sections: {
      includeCoverLogo: true,
      includeSignOff: true,
      includeCustomerOverview: true,
      includeSnowServers: !isAtlas,
      includeSmaccSettings: !isAtlas,
      includeAtlasPlatformSettings: isAtlas,
      includeCurrencyManagement: true,
      includeSimConnectors: true,
      includeUsers: true,
      includeSnowAgents: true,
      includeAdditionalModules: false,
      includeHealthcheckAdvice: isHealthcheck,
      includePlatformUtilisation: isHealthcheck,
    },
    projectTasks: [],
    recommendations: [],
    currencies: [],
    contactImports: [],
    agents: [],
    smaccSettings: {
      portalUrl: '',
      portalAuthMethod: 'SSO',
      adDeviceDiscovery: true,
      adUserDiscovery: true,
      adDiscoveryPeriodDays: 1,
      cloudAppMetering: true,
      complianceCleanupActive: true,
      complianceCleanupMonths: 12,
      deviceQuarantineActive: true,
      deviceQuarantineDays: 90,
      deviceQuarantineDeleteActive: true,
      deviceQuarantineDeleteDays: 180,
      userQuarantineActive: true,
      userQuarantineDays: 90,
      userQuarantineDeleteActive: true,
      userQuarantineDeleteDays: 180,
      quarantineAction: 'Archive',
    },
    atlasSettings: {
      portalAuthMethod: 'SSO',
      externalAccess: 'Disabled',
      saveIncompleteLicenses: false,
      licenseExternalIdUsed: true,
      allowlistFileExtensions: '',
      denylistFileExtensions: '',
      enableAtlassianIntegration: false,
      adDiscoveryPeriodDays: 1,
      deviceQuarantineDays: 90,
      deviceQuarantineDeleteAction: 'Archive',
      deviceQuarantineDeleteActive: true,
      daysBeforeRemovingInactiveDatacentres: 30,
      userQuarantineDays: 90,
      userQuarantineDeleteDays: 180,
      userQuarantineDeleteActive: true,
      historicSoftwareUsageMeteringMonths: 12,
    },
    templateFields: {},
  };
}

const documentColumns: TableColumn<SamDocument>[] = [
  { key: 'name', label: 'Document Name', value: (d) => d.documentName },
  { key: 'date', label: 'Document Date', value: (d) => d.documentDate, type: 'date' },
  { key: 'customer', label: 'Customer', value: (d) => d.accountName },
  { key: 'project', label: 'Project', value: (d) => d.projectName },
  { key: 'consultant', label: 'Consultant', value: (d) => d.consultant },
  { key: 'format', label: 'Format', value: (d) => d.format },
  { key: 'status', label: 'Status', value: (d) => (d.frozenSnapshotId ? `${d.status} Frozen` : d.status) },
];

export const DocumentsPage: React.FC = () => {
  const navigate = useNavigate();
  const { role, can, user } = useRole();
  const { showToast } = useToast();
  const { documents, accounts, projects, addDocument } = useSamSyncData();

  const [search, setSearch] = useListState('documents.search', '');
  const [statusFilter, setStatusFilter] = useListState<'All' | 'Draft' | 'Final'>('documents.statusFilter', 'All');
  const [mineOnly, setMineOnly] = useListState('documents.mineOnly', false);
  const me = useMe();
  const [templates, setTemplates] = useState<PublishedTemplateSummary[]>(FALLBACK_TEMPLATES);
  const [showCreateModal, setShowCreateModal] = useState(false);
  const [creating, setCreating] = useState(false);

  const [formAccountId, setFormAccountId] = useState('');
  const [formProjectId, setFormProjectId] = useState('');
  const [formTemplateId, setFormTemplateId] = useState('');
  const [formDocumentName, setFormDocumentName] = useState('');
  const [formConsultant, setFormConsultant] = useState('');
  const [formDate, setFormDate] = useState(() => localDate());

  useEffect(() => {
    let cancelled = false;
    void fetchWithFallback<PublishedTemplateSummary[]>('/documents/templates', role, FALLBACK_TEMPLATES).then(
      (res) => {
        if (cancelled) return;
        if (Array.isArray(res.data) && res.data.length > 0) {
          setTemplates(res.data);
        }
      }
    );
    return () => {
      cancelled = true;
    };
  }, [role]);

  const canWrite = can('documents:write');
  const hasFilters = search.trim() !== '' || statusFilter !== 'All' || mineOnly;
  const clearFilters = () => {
    setSearch('');
    setStatusFilter('All');
    setMineOnly(false);
  };

  const filtered = documents.filter((doc) => {
    const matchesText =
      doc.documentName.toLowerCase().includes(search.toLowerCase()) ||
      doc.accountName.toLowerCase().includes(search.toLowerCase()) ||
      doc.consultant.toLowerCase().includes(search.toLowerCase());
    const matchesStatus = statusFilter === 'All' || doc.status === statusFilter;
    return matchesText && matchesStatus && (!mineOnly || isMyDocument(me, doc));
  });

  const table = useTableControls(filtered, documentColumns, { key: 'date', direction: 'desc' }, 'documents', { viewKey: 'documents', userKey: user?.id ?? role });

  const documentCell = (key: string, doc: SamDocument): React.ReactNode => {
    switch (key) {
      case 'name':
        return (
          <td key={key}>
            <Link to={`/documents/${doc.id}`} className="table-link">
              {doc.documentName}
            </Link>
          </td>
        );
      case 'date':
        return <td key={key}>{formatDate(doc.documentDate)}</td>;
      case 'customer':
        return <td key={key}>{doc.accountName}</td>;
      case 'project':
        return <td key={key}>{doc.projectName}</td>;
      case 'consultant':
        return <td key={key}>{doc.consultant}</td>;
      case 'format':
        return <td key={key}>{doc.format}</td>;
      case 'status':
        return (
          <td key={key}>
            <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
              <span className={`badge ${doc.status === 'Final' ? 'badge-green' : 'badge-amber'}`}>
                {doc.status}
              </span>
              {doc.frozenSnapshotId && (
                <span className="badge badge-blue" title="Frozen at Final immutable snapshot">
                  <Lock size={11} style={{ marginRight: 3 }} aria-hidden="true" /> Frozen
                </span>
              )}
            </div>
          </td>
        );
      default:
        return <td key={key} />;
    }
  };

  const openCreateModal = (forAccountId = '') => {
    const defaultAccount = accounts.find((a) => a.id === forAccountId) ?? accounts[0];
    const matchingProjects = projects.filter((p) => p.accountId === defaultAccount?.id);
    const defaultTemplate = templates.find((t) => t.isDefault) ?? templates[0];
    setFormAccountId(defaultAccount?.id ?? '');
    setFormProjectId(matchingProjects[0]?.id ?? '');
    setFormTemplateId(defaultTemplate?.id ?? '');
    setFormConsultant(user?.fullName ?? '');
    setFormDate(localDate());
    setFormDocumentName(
      defaultAccount && defaultTemplate ? `${defaultAccount.name} — ${defaultTemplate.name}` : ''
    );
    setShowCreateModal(true);
  };

  // /documents?new=1&account=ID opens the form for that customer, once they've loaded
  useOpenFromLink(
    (link) => canWrite && (link.accountId ? accounts.some((a) => a.id === link.accountId) : accounts.length > 0),
    (link) => openCreateModal(link.accountId)
  );

  const accountProjects = projects.filter((p) => !formAccountId || p.accountId === formAccountId);

  const handleAccountChange = (nextAccountId: string) => {
    setFormAccountId(nextAccountId);
    const matching = projects.filter((p) => p.accountId === nextAccountId);
    setFormProjectId(matching[0]?.id ?? '');
    const acc = accounts.find((a) => a.id === nextAccountId);
    const tpl = templates.find((t) => t.id === formTemplateId);
    if (acc && tpl) {
      setFormDocumentName(`${acc.name} — ${tpl.name}`);
    }
  };

  const handleTemplateChange = (nextTemplateId: string) => {
    setFormTemplateId(nextTemplateId);
    const acc = accounts.find((a) => a.id === formAccountId);
    const tpl = templates.find((t) => t.id === nextTemplateId);
    if (acc && tpl) {
      setFormDocumentName(`${acc.name} — ${tpl.name}`);
    }
  };

  const handleCreateSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!canWrite || creating) return;
    const acc = accounts.find((a) => a.id === formAccountId);
    if (!acc || !formDocumentName.trim()) return;

    const proj = projects.find((p) => p.id === formProjectId);
    const tpl = templates.find((t) => t.id === formTemplateId);

    setCreating(true);
    try {
      const newDoc = buildDefaultDocument({
        documentName: formDocumentName.trim(),
        accountId: acc.id,
        accountName: acc.name,
        projectId: proj?.id ?? '',
        projectName: proj?.projectName ?? '',
        consultant: formConsultant.trim() || user?.fullName || '',
        documentDate: formDate || localDate(),
        template: tpl,
      });
      const created = await addDocument(newDoc);
      setShowCreateModal(false);
      showToast(`Created document "${created.documentName}"`);
      navigate(`/documents/${encodeURIComponent(created.id)}`);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to create document.', 'error');
    } finally {
      setCreating(false);
    }
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>All Documents</h1>
          <p className="page-desc">
            Select a Healthcheck, Buildsheet, or Consultancy document to configure modules, preview A4 output, and export immutable PDF snapshots.
          </p>
        </div>
        {canWrite && (
          <button type="button" className="btn btn-primary" onClick={() => openCreateModal()}>
            <Plus size={15} aria-hidden="true" /> New Document
          </button>
        )}
      </div>

      <div className="card">
        <div className="card-body">
          <div className="toolbar">
            <div className="toolbar-left">
              <div className="search-box">
                <Search size={16} strokeWidth={1.5} aria-hidden="true" />
                <input
                  className="input"
                  aria-label="Search documents by title, customer, or consultant"
                  placeholder="Search documents"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>
              <Combobox
                className="select"
                aria-label="Filter documents by status"
                value={statusFilter}
                onChange={(e) => setStatusFilter(e.target.value as 'All' | 'Draft' | 'Final')}
              >
                <option value="All">Status: All</option>
                <option value="Draft">Draft</option>
                <option value="Final">Final</option>
              </Combobox>
              <FiltersToggle table={table} />
              <MineToggle id="my-documents" label="My documents" checked={mineOnly} onChange={setMineOnly} />
              {hasFilters && (
                <button
                  type="button"
                  className="btn"
                  onClick={clearFilters}
                >
                  Clear filters
                </button>
              )}
            </div>
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
              Showing {table.rows.length} of {documents.length} documents
            </span>
          </div>

          {filtered.length === 0 ? (
            <div className="empty-state">
              <FileText size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
              <p>{documents.length === 0 ? 'No documents yet.' : 'No documents match your current filter.'}</p>
              {hasFilters && (
                <button
                  type="button"
                  className="btn"
                  onClick={clearFilters}
                >
                  Clear filters
                </button>
              )}
            </div>
          ) : (
            <div className="table-wrap">
              <table className="data-table">
                <SortFilterHead table={table} />
                <tbody>
                  {table.rows.map((doc) => (
                    <tr key={doc.id}>
                      {table.columns.map((c) => documentCell(c.key, doc))}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      </div>

      {showCreateModal && (
        <div className="overlay overlay-center" data-dismiss onClick={() => setShowCreateModal(false)}>
          <div
            className="modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="create-document-modal-title"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="modal-header">
              <h3 id="create-document-modal-title">Create New Document</h3>
              <button
                type="button"
                className="btn-icon"
                aria-label="Close modal"
                onClick={() => setShowCreateModal(false)}
              >
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleCreateSubmit}>
              <div className="modal-body">
                <div className="form-grid">
                  <div className="form-group">
                    <label htmlFor="new-doc-customer">Customer *</label>
                    <Combobox
                      id="new-doc-customer"
                      className="select"
                      required
                      value={formAccountId}
                      onChange={(e) => handleAccountChange(e.target.value)}
                    >
                      {accounts.map((acc) => (
                        <option key={acc.id} value={acc.id}>
                          {acc.name}
                        </option>
                      ))}
                    </Combobox>
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-doc-project">Project</label>
                    <Combobox
                      id="new-doc-project"
                      className="select"
                      value={formProjectId}
                      onChange={(e) => setFormProjectId(e.target.value)}
                    >
                      <option value="">No linked project</option>
                      {accountProjects.map((proj) => (
                        <option key={proj.id} value={proj.id}>
                          {proj.projectName}
                        </option>
                      ))}
                    </Combobox>
                  </div>
                  <div className="form-group full">
                    <label htmlFor="new-doc-template">Published Template *</label>
                    <Combobox
                      id="new-doc-template"
                      className="select"
                      required
                      value={formTemplateId}
                      onChange={(e) => handleTemplateChange(e.target.value)}
                    >
                      {templates.map((tpl) => (
                        <option key={tpl.id} value={tpl.id}>
                          {tpl.name} ({tpl.documentType})
                        </option>
                      ))}
                    </Combobox>
                  </div>
                  <div className="form-group full">
                    <label htmlFor="new-doc-name">Document Name *</label>
                    <input
                      id="new-doc-name"
                      className="input"
                      required
                      placeholder="e.g. Northbridge SLM Healthcheck — Q4 2026"
                      value={formDocumentName}
                      onChange={(e) => setFormDocumentName(e.target.value)}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-doc-consultant">Consultant</label>
                    <input
                      id="new-doc-consultant"
                      className="input"
                      value={formConsultant}
                      onChange={(e) => setFormConsultant(e.target.value)}
                    />
                  </div>
                  <div className="form-group">
                    <label htmlFor="new-doc-date">Document Date</label>
                    <input
                      id="new-doc-date"
                      className="input"
                      type="date"
                      value={formDate}
                      onChange={(e) => setFormDate(e.target.value)}
                    />
                  </div>
                </div>
              </div>
              <div className="modal-footer">
                <button
                  type="button"
                  className="btn"
                  onClick={() => setShowCreateModal(false)}
                >
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary" disabled={creating}>
                  {creating ? 'Creating...' : 'Create Document'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
