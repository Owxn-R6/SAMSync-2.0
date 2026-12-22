// KEEP IN STEP with backend/SamSync.Api/Services/NoteAttachmentRules.cs.
export const MAX_ATTACHMENT_BYTES = 5 * 1024 * 1024;

const TYPES: Record<string, string> = {
  png: 'image/png',
  jpg: 'image/jpeg',
  jpeg: 'image/jpeg',
  gif: 'image/gif',
  webp: 'image/webp',
  pdf: 'application/pdf',
  doc: 'application/msword',
  docx: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
  xls: 'application/vnd.ms-excel',
  xlsx: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
  ppt: 'application/vnd.ms-powerpoint',
  pptx: 'application/vnd.openxmlformats-officedocument.presentationml.presentation',
  csv: 'text/csv',
  txt: 'text/plain',
  log: 'text/plain',
};

export const ATTACHMENT_ACCEPT = Object.keys(TYPES).map((ext) => `.${ext}`).join(',');

/** The type to send for a file, going by its name, or undefined if it can't be attached. */
export function attachmentType(fileName: string): string | undefined {
  if (fileName.length > 255 || fileName.startsWith('.') || /[/\\<>:"|?*\p{Cc}\p{Cf}]/u.test(fileName)) return undefined;
  const ext = fileName.slice(fileName.lastIndexOf('.') + 1).toLowerCase();
  return fileName.includes('.') && Object.keys(TYPES).includes(ext) ? TYPES[ext] : undefined;
}

/** The browser labels a data: URL by what the PC knows about the file, so relabel it to match. */
export function toAttachmentUrl(contentType: string, dataUrl: string): string {
  return `data:${contentType};base64,${dataUrl.slice(dataUrl.indexOf(',') + 1)}`;
}

export function isSafeAttachmentUrl(url: string): boolean {
  return Object.values(TYPES).some((type) => url.startsWith(`data:${type};`) || url.startsWith(`data:${type},`));
}
