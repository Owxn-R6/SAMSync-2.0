import React from 'react';
import { mayRunOutOfTime } from '../data/projectFlags';
import { ConsultancyProject } from '../types';

const because = { Left: ' (has left)', 'Moved team': ' (has moved team)', '': '' };

/** Issue #782: beside a consultant or CJT who has left or moved team. Their name stays. */
export const LeaverFlag: React.FC<{ project: ConsultancyProject; who: 'consultant' | 'cjt' }> = ({ project, who }) => {
  const needs = who === 'cjt' ? project.cjtNeedsReplacing : project.consultantNeedsReplacing;
  const reason = who === 'cjt' ? project.cjtReplaceReason : project.consultantReplaceReason;
  if (!needs) return null;
  return (
    <span className="badge badge-amber" style={{ marginLeft: 6 }}>
      Needs a new {who === 'cjt' ? 'CJT' : 'consultant'}{because[reason ?? '']}
    </span>
  );
};

/** Issue #781: the same warning as ProjectTimeSummary, short enough for a list */
export const TimeFlag: React.FC<{ project: ConsultancyProject }> = ({ project }) =>
  mayRunOutOfTime(project) ? (
    <span className="badge badge-red" style={{ marginLeft: 6 }}>
      {project.time?.state === 'Over' ? 'Out of time' : 'May run out of time'}
    </span>
  ) : null;

const h = (n: number) => `${+n.toFixed(2)} h`;

/** Issue #781: the project's hours, and a warning in words before they run out. */
export const ProjectTimeSummary: React.FC<{ project: ConsultancyProject }> = ({ project }) => {
  const time = project.time;
  if (!time || (!time.budget && !time.used)) return null;
  const warning =
    time.state === 'Over'
      ? `Out of time: ${h(time.used)} used against ${h(time.budget)} planned.`
      : mayRunOutOfTime(project)
        ? `May run out of time: likely ${h(time.forecast)} against ${h(time.budget)} planned.`
        : '';
  return (
    <section className="card" aria-label="Project time">
      <div className="card-body">
        <div style={{ display: 'flex', gap: 20, flexWrap: 'wrap' }}>
          <span>Planned: <strong>{h(time.budget)}</strong></span>
          <span>Used: <strong>{h(time.used)}</strong></span>
          <span>{time.remaining < 0 ? 'Over by' : 'Left'}: <strong>{h(Math.abs(time.remaining))}</strong></span>
          <span>Likely total: <strong>{h(time.forecast)}</strong></span>
        </div>
        {warning && (
          <div className="alert-error" style={{ margin: '10px 0 0' }}>
            {warning}
          </div>
        )}
      </div>
    </section>
  );
};
