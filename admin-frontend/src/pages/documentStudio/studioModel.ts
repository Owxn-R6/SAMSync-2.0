import { DocumentBlock, DocumentBlockType, PageSettings } from '../../types';

export type StudioTab = 'templates' | 'sections' | 'themes' | 'history' | 'clauses';

export const MAX_ASSET_BYTES = 2 * 1024 * 1024; // 2,097,152 bytes

export const DOCUMENT_TYPES = [
  'Classic Snow Healthcheck',
  'Classic Snow BuildSheet',
  'Atlas Healthcheck',
  'Atlas Buildsheet',
  'Standard Consultancy',
  'Statement of Work',
  'ORBIT QBR Pack',
  'Custom',
];

export const TARGET_APPS = ['samsync', 'orbit', 'shared'];

export const SECTION_VARIANTS = ['Shared', 'Healthcheck', 'BuildSheet', 'Consultancy', 'Orbit'];

export const BLOCK_PALETTE: { type: DocumentBlockType; label: string; badge?: string }[] = [
  { type: 'CoverPage', label: 'Cover Page' },
  { type: 'AutoToc', label: 'Auto TOC' },
  { type: 'HeadingNarrative', label: 'Heading & Narrative' },
  { type: 'KeyValueTable', label: 'Key-Value Table' },
  { type: 'RepeatingTable', label: 'Repeating Table' },
  { type: 'KpiGrid', label: 'KPI Grid' },
  { type: 'RecommendationsList', label: 'Recommendations' },
  { type: 'SignOffBlock', label: 'Sign-Off Block' },
  { type: 'PageBreak', label: 'Page Break' },
  { type: 'Divider', label: 'Divider' },
  { type: 'CustomHtml', label: 'Custom HTML', badge: 'Sanitized' },
];

export function makeId(prefix = 'blk'): string {
  return `${prefix}-${Math.random().toString(36).slice(2, 10)}`;
}

export function defaultPageSettings(): PageSettings {
  return {
    size: 'A4',
    orientation: 'portrait',
    marginTopMm: 16,
    marginRightMm: 12,
    marginBottomMm: 18,
    marginLeftMm: 12,
    showHeaderLogo: true,
    showFooter: true,
    showPageNumbers: true,
  };
}

export function createDefaultBlock(type: DocumentBlockType): DocumentBlock {
  const id = makeId('blk');
  switch (type) {
    case 'CoverPage':
      return {
        id,
        type,
        title: '{{document_title}}',
        subtitle: '{{Customer_Name}}',
        logoAssetKey: 'softcat-logo',
        backgroundAssetKey: 'softcat-cover-bg',
        metadataPairs: [
          { label: 'Author', valueTemplate: '{{consultant_name}}' },
          { label: 'Date', valueTemplate: '{{document_date}}' },
          { label: 'Status', valueTemplate: '{{document_status}}' },
          { label: 'Sensitivity', valueTemplate: '{{document_sensitivity}}' },
        ],
      };
    case 'AutoToc':
      return { id, type, title: 'Table of Contents' };
    case 'HeadingNarrative':
      return {
        id,
        type,
        title: 'Section Heading',
        subtitle: '{{Customer_Name}}',
        bodyTemplate: 'Enter narrative text or insert {{variables}} below.',
      };
    case 'KeyValueTable':
      return {
        id,
        type,
        title: 'Configuration Summary',
        primaryHeaderLabel: 'Setting',
        valueHeaderLabel: 'Value',
        rows: [{ label: 'Platform Type', valueTemplate: '{{Platform_Type}}' }],
      };
    case 'RepeatingTable':
      return {
        id,
        type,
        title: 'Repeating Table',
        collectionPath: 'Rows_CustomerOverview_Products',
        emptyMessage: 'No records available.',
        columns: [
          { header: 'Component', field: 'ProductName' },
          { header: 'State', field: 'Product_State' },
        ],
      };
    case 'KpiGrid':
      return {
        id,
        type,
        title: 'Key Metrics',
        items: [
          { label: 'Contracted Devices', valueTemplate: '{{Device_Count}}' },
          { label: 'Inventoried Devices', valueTemplate: '{{Inventoried_Devices}}' },
        ],
      };
    case 'RecommendationsList':
      return {
        id,
        type,
        title: 'Recommendations & Advice',
        includeSeverities: ['High', 'Medium', 'Low'],
        emptyMessage: 'No outstanding recommendations.',
      };
    case 'SignOffBlock':
      return {
        id,
        type,
        title: 'Project Sign-Off',
        showSignatureLine: true,
        consultantNameTemplate: '{{Document_ConsultantName}}',
        consultantDateTemplate: '{{Document_ConsultantDate}}',
        consultantSignatureTemplate: '{{Document_ConsultantSignature}}',
        projectedDaysTemplate: '{{Document_DaysProjected}}',
        actualDatesTemplate: '{{Document_DatesActual}}',
        commentsTemplate: '{{Document_ProjectComments}}',
      };
    case 'CustomHtml':
      return {
        id,
        type,
        title: 'Custom HTML Callout',
        htmlContent: '<p><strong>Note for {{Customer_Name}}:</strong> Custom sanitized HTML block.</p>',
      };
    case 'PageBreak':
    case 'Divider':
    default:
      return { id, type };
  }
}

export function triggerBlobDownload(blob: Blob, filename: string) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = filename;
  document.body.appendChild(a);
  a.click();
  a.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 1000);
}

export function formatBytes(bytes: number | null | undefined): string {
  if (!bytes || bytes <= 0) return '0 B';
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

/** Returns why a picked file can't be uploaded as a brand asset, or null when it can. */
export function assetFileError(file: File): string | null {
  const lowerName = file.name.toLowerCase();
  if (
    lowerName.endsWith('.svg') ||
    lowerName.endsWith('.svgz') ||
    file.type.toLowerCase().includes('svg')
  ) {
    return 'SVG images are disallowed for XSS safety. Upload PNG, JPEG, or WEBP only.';
  }
  if (!['image/png', 'image/jpeg', 'image/webp'].includes(file.type.toLowerCase()) &&
      !/\.(png|jpe?g|webp)$/i.test(lowerName)) {
    return 'Unsupported format. Only PNG, JPEG, and WEBP raster images are allowed.';
  }
  if (file.size > MAX_ASSET_BYTES) {
    return `File exceeds 2 MB limit (${formatBytes(file.size)} > 2.00 MB).`;
  }
  return null;
}
