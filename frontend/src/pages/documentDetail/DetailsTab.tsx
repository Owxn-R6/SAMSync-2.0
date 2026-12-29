import React from 'react';
import { TemplateQuestionsCard } from '../../components/TemplateQuestionsCard';
import { PersonPicker } from '../../components/PersonPicker';
import type { DocumentSections, PublishedTemplateSummary, SamDocument } from '../../types';
import { MODULE_TOGGLES, parseCustomFields, type DocTabProps } from './shared';
import { Combobox } from '../../components/Combobox';

interface Props extends DocTabProps {
  templates: PublishedTemplateSummary[];
  /** A SOW becomes Final only through Generate Final PDF or approval, which check nothing is blank. */
  isSow?: boolean;
}

/** Document details, the template's questions and custom fields, and the module switches. */
export const DetailsTab: React.FC<Props> = ({ draft, canEdit, patch, templates, isSow = false }) => {
  const selectedTemplate = templates.find((t) => t.id === draft.templateId);
  const questions = selectedTemplate?.customFields.filter((f) => f.answer) ?? [];
  const plainFields = selectedTemplate?.customFields.filter((f) => !f.answer) ?? [];
  const customFieldsMap = parseCustomFields(draft.customFieldsJson);

  const toggleModule = (key: keyof DocumentSections) => {
    if (!canEdit) return;
    patch({
      sections: {
        ...draft.sections,
        [key]: !draft.sections[key],
      },
    });
  };

  return (
    <div>
      <div className="card">
        <div className="card-header">
          <h3>Document Details</h3>
        </div>
        <div className="card-body">
          <div className="form-grid">
            <div className="form-group">
              <label htmlFor="doc-document-status">Document Status</label>
              <Combobox id="doc-document-status"
                className="select"
                disabled={!canEdit}
                value={draft.status}
                onChange={(e) => {
                  const next = e.target.value as SamDocument['status'];
                  if (isSow && next === 'Final') return;
                  patch({ status: next });
                }}
              >
                <option value="Draft">Draft</option>
                <option value="Final" disabled={isSow}>Final</option>
              </Combobox>
            </div>
            <div className="form-group">
              <label htmlFor="doc-customer">Customer</label>
              <input id="doc-customer" className="input" disabled value={draft.accountName} />
            </div>
            <div className="form-group">
              <label htmlFor="doc-document-name">Document Name</label>
              <input id="doc-document-name"
                className="input"
                disabled={!canEdit}
                value={draft.documentName}
                onChange={(e) => patch({ documentName: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="doc-consultant">Consultant</label>
              <PersonPicker kind="projects" id="doc-consultant"
                disabled={!canEdit}
                userId={draft.consultantUserId}
                name={draft.consultant}
                onChange={(consultantUserId, consultant) => patch({ consultantUserId, consultant })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="doc-document-date">Document Date</label>
              <input id="doc-document-date"
                className="input"
                type="date"
                disabled={!canEdit}
                value={draft.documentDate}
                onChange={(e) => patch({ documentDate: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="doc-project">Project</label>
              <input id="doc-project" className="input" disabled value={draft.projectName} />
            </div>
            <div className="form-group">
              <label htmlFor="doc-published-template">Published Template</label>
              <Combobox id="doc-published-template"
                className="select"
                aria-label="Published Template"
                disabled={!canEdit}
                value={draft.templateId ?? ''}
                onChange={(e) => {
                  const nextId = e.target.value || null;
                  const tpl = templates.find((t) => t.id === nextId);
                  patch({
                    templateId: nextId,
                    ...(tpl ? { format: tpl.documentType as SamDocument['format'] } : {}),
                  });
                }}
              >
                <option value="">Auto-match by Document Type</option>
                {templates.map((tpl) => (
                  <option key={tpl.id} value={tpl.id}>
                    {tpl.name} (v{tpl.version})
                  </option>
                ))}
              </Combobox>
            </div>
            <div className="form-group">
              <label htmlFor="doc-document-type">Document Type</label>
              <Combobox id="doc-document-type"
                className="select"
                disabled={!canEdit}
                value={draft.format}
                onChange={(e) => patch({ format: e.target.value as SamDocument['format'] })}
              >
                <option value="Classic Snow BuildSheet">Classic Snow BuildSheet</option>
                <option value="Classic Snow Healthcheck">Classic Snow Healthcheck</option>
                <option value="Atlas Buildsheet">Atlas Buildsheet</option>
                <option value="Atlas Healthcheck">Atlas Healthcheck</option>
                <option value="Standard Consultancy">Standard Consultancy</option>
                <option value="Statement of Work">Statement of Work</option>
                <option value="ORBIT QBR Pack">ORBIT QBR Pack</option>
                <option value="Custom">Custom</option>
              </Combobox>
            </div>
            <div className="form-group full">
              <label htmlFor="doc-generated-document-filename">Generated Document Filename</label>
              <input id="doc-generated-document-filename"
                className="input"
                disabled={!canEdit}
                value={draft.generatedFileName}
                onChange={(e) => patch({ generatedFileName: e.target.value })}
              />
            </div>
          </div>
        </div>
      </div>

      {questions.length > 0 && (
        <TemplateQuestionsCard
          questions={questions}
          values={draft.answers}
          disabled={!canEdit}
          onChange={(answers) => patch({ answers })}
        />
      )}

      {selectedTemplate && plainFields.length > 0 && (
        <div className="card">
          <div className="card-header">
            <h3>Template Custom Fields ({selectedTemplate.name})</h3>
          </div>
          <div className="card-body">
            <div className="form-grid">
              {plainFields.map((cf) => (
                <div key={cf.key} className="form-group">
                  <label htmlFor={`doc-cf-${cf.key}`}>
                    {cf.label || cf.key}
                    {cf.required ? ' *' : ''}
                  </label>
                  {cf.options && cf.options.length > 0 ? (
                    <Combobox
                      id={`doc-cf-${cf.key}`}
                      className="select"
                      disabled={!canEdit}
                      value={customFieldsMap[cf.key] ?? cf.defaultValue ?? ''}
                      onChange={(e) => {
                        const updatedMap = { ...customFieldsMap, [cf.key]: e.target.value };
                        patch({ customFieldsJson: JSON.stringify(updatedMap) });
                      }}
                    >
                      <option value="">Select...</option>
                      {cf.options.map((opt) => (
                        <option key={opt} value={opt}>
                          {opt}
                        </option>
                      ))}
                    </Combobox>
                  ) : (
                    <input
                      id={`doc-cf-${cf.key}`}
                      className="input"
                      disabled={!canEdit}
                      value={customFieldsMap[cf.key] ?? cf.defaultValue ?? ''}
                      onChange={(e) => {
                        const updatedMap = { ...customFieldsMap, [cf.key]: e.target.value };
                        patch({ customFieldsJson: JSON.stringify(updatedMap) });
                      }}
                    />
                  )}
                </div>
              ))}
            </div>
          </div>
        </div>
      )}

      <div className="card">
        <div className="card-header">
          <h3>Document Modules (Dynamically Controls Visible Tabs Above)</h3>
        </div>
        <div className="card-body">
          <div className="toggle-grid">
            {MODULE_TOGGLES.map((m) => (
              <label key={m.key} className="toggle-item">
                <span style={{ fontWeight: 600, fontSize: 13 }}>{m.label}</span>
                <input
                  type="checkbox"
                  disabled={!canEdit}
                  checked={draft.sections[m.key]}
                  onChange={() => toggleModule(m.key)}
                />
              </label>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
};
