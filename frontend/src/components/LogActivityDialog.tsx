import React from 'react';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { AccountActivity } from '../types';
import { ActivitiesCard } from './ActivitiesCard';
import { FormDialog } from './FormDialog';

interface Props {
  accountId: string;
  link?: Pick<AccountActivity, 'caseId' | 'consultancyProjectId'>;
  onClose: () => void;
}

/** Issue #663: the customer page's activity form, opened from a case, a project or Ctrl K. */
export const LogActivityDialog: React.FC<Props> = ({ accountId, link, onClose }) => {
  const { accounts } = useSamSyncData();
  const customer = accounts.find((a) => a.id === accountId)?.name;
  return (
    <FormDialog title={customer ? `Log activity: ${customer}` : 'Log activity'} onClose={onClose}>
      <ActivitiesCard accountId={accountId} link={link} canWrite onDone={onClose} />
    </FormDialog>
  );
};
