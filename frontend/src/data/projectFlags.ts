import { ConsultancyProject } from '../types';

export const isOpenProject = (p: ConsultancyProject) => p.status !== 'Completed' && (p.status as string) !== 'Cancelled';
export const needsNewPerson = (p: ConsultancyProject) => !!(p.consultantNeedsReplacing || p.cjtNeedsReplacing);
export const mayRunOutOfTime = (p: ConsultancyProject) => isOpenProject(p) && (p.time?.state === 'AtRisk' || p.time?.state === 'Over');

/** The project without what the server works out, which nobody edits */
export const editableProject = (p: ConsultancyProject): ConsultancyProject => {
  const rest = { ...p };
  delete rest.time;
  delete rest.consultantNeedsReplacing;
  delete rest.consultantReplaceReason;
  delete rest.cjtNeedsReplacing;
  delete rest.cjtReplaceReason;
  return rest;
};
