import React from 'react';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { isClosedState } from '../data/caseColumns';
import { caseSync } from '../data/caseSync';
import { SupportCase } from '../types';
import { Combobox } from './Combobox';
import { PersonPicker } from './PersonPicker';
import { useRowSave } from './useRowSave';

const STATES = ['Open', 'Awaiting Customer', 'Resolved', 'Closed'];

/** A case's state in the Cases list, saved as soon as it is picked. Plain text when an outside sync owns it. */
export const CaseStateCell: React.FC<{ supportCase: SupportCase; canWrite: boolean }> = ({ supportCase: c, canWrite }) => {
  const { updateCase } = useSamSyncData();
  const { error, save } = useRowSave();
  if (!canWrite || caseSync(c).state) return <>{c.state}</>;

  return (
    <>
      <Combobox
        aria-label={`State of ${c.caseNumber}`}
        className="select"
        value={c.state}
        onChange={(e) => {
          const state = e.target.value as SupportCase['state'];
          void save(() => updateCase({ ...c, state, isActive: !isClosedState(state) }));
        }}
      >
        {!STATES.includes(c.state) && <option value={c.state}>{c.state}</option>}
        {STATES.map((s) => (
          <option key={s} value={s}>{s}</option>
        ))}
      </Combobox>
      {error}
    </>
  );
};

export const CaseAssigneeCell: React.FC<{ supportCase: SupportCase; canWrite: boolean }> = ({ supportCase: c, canWrite }) => {
  const { updateCase } = useSamSyncData();
  const { error, save } = useRowSave();
  if (!canWrite || caseSync(c).assignee) return <>{c.assignedUser}</>;

  return (
    <>
      <PersonPicker kind="cases"
        ariaLabel={`Assigned to for ${c.caseNumber}`}
        userId={c.assignedUserId}
        name={c.assignedUser}
        onChange={(assignedUserId, assignedUser) =>
          void save(() => updateCase({ ...c, assignedUserId: assignedUserId || null, assignedUser }))
        }
      />
      {error}
    </>
  );
};
