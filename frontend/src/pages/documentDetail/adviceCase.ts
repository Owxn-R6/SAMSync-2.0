import type { DocumentRecommendation } from '../../types';

/** Issue #434: ServiceNow case requests from health check advice. Kept as not sent, the same way as ORBIT's. */

// KEEP IN STEP: Priorities in orbit/src/Orbit.Core/CaseRaising.cs, which the API checks against
export const PRIORITIES = ['1 - Critical', '2 - High', '3 - Moderate', '4 - Low'] as const;

export interface AdviceCaseStatus {
  recommendationId: string;
  status: string;
  raisedBy: string;
  raisedAt: string;
}

export interface AdviceCases {
  customer: string;
  serviceNowAccount: string;
  items: AdviceCaseStatus[];
}

export interface AdviceCaseDraft {
  shortDescription: string;
  details: string;
  priority: string;
  category: string;
  subcategory: string;
}

// Advice items saved by the API have uuids; a new one has a made-up id until the document is saved
export const isSaved = (rec: DocumentRecommendation) => /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(rec.id);

export function draftFor(rec: DocumentRecommendation, documentName: string): AdviceCaseDraft {
  const subject = (rec.title?.trim() || rec.comment.trim().split('\n')[0]).slice(0, 160);
  return {
    shortDescription: subject,
    details: `Hello,\n\nFollowing your health check (${documentName}), we recommend:\n\n${rec.comment.trim()}\n\nWe'll be in touch to plan this with you.`.slice(0, 4000),
    priority: rec.severity === 'PRIORITY IMPROVEMENTS REQUIRED' ? '3 - Moderate' : '4 - Low',
    category: 'Product guidance',
    subcategory: 'Health check follow-up',
  };
}

export const statusLabel = (status: string) =>
  status === 'NotSent' ? 'Case drafted · not sent' : status === 'Succeeded' ? 'Case raised' : `Case ${status.toLowerCase()}`;
