import { SupportCase } from '../types';

/**
 * Which of a case's list fields an outside sync writes over (ConnectorUpsertPipeline): ServiceNow owns state and
 * assignee, Flexera owns state only.
 */
export function caseSync(c: Pick<SupportCase, 'caseSource' | 'serviceNowId'>) {
  const serviceNow = c.caseSource === 'ServiceNow' || !!c.serviceNowId;
  return { state: serviceNow || c.caseSource === 'Flexera', assignee: serviceNow };
}
