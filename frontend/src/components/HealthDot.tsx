import React from 'react';
import { AccountHealth } from '../types';
import { HEALTH_DOT, healthSummary } from './accountHealth';

/** ORBIT's health score in a list: a coloured dot, the word and the number, or "Not scored". Hover says where it came from. */
export const HealthDot: React.FC<{ health: AccountHealth }> = ({ health }) => (
  <span className="status-inline" title={healthSummary(health)}>
    <span className={`status-dot ${health.rag ? HEALTH_DOT[health.rag] : 'dot-muted'}`} aria-hidden="true" />
    <span>{health.rag ?? 'Not scored'}</span>
    {health.score !== null && <span className="mono-id">{health.score}</span>}
  </span>
);
