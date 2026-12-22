-- "Statement of Work" document type (issue #202): widens the document_templates type check.
-- Apply BEFORE deploying the code that seeds the template, to the live database and the demo one. Safe to run again.
BEGIN;

ALTER TABLE shared.document_templates DROP CONSTRAINT IF EXISTS ck_document_templates_type;
ALTER TABLE shared.document_templates ADD CONSTRAINT ck_document_templates_type CHECK (document_type IN (
    'Classic Snow Healthcheck',
    'Classic Snow BuildSheet',
    'Atlas Healthcheck',
    'Atlas Buildsheet',
    'Standard Consultancy',
    'Statement of Work',
    'ORBIT QBR Pack',
    'Custom'
));

COMMIT;
