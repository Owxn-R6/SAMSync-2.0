import React from 'react';
import { Activity, ExternalLink, TrendingDown, TrendingUp, Users } from 'lucide-react';
import { OrbitBand, OrbitIndicators } from '../types';
import { orbitDate } from './orbitIndicators';

// ORBIT's technical health and engagement for one account, on the account screen.
// Everything shown comes from ORBIT (GET /api/accounts/{id}/orbit reads what ORBIT saved). Nothing is scored or coloured here:
// when ORBIT has no reading, the card says so instead of showing a number.

// The words ORBIT uses for each band. KEEP IN STEP with TBANDS in orbit/web/northstar/teams/sam-technical/team-page.js
// and ENG_WORDS in orbit/web/northstar/teams/every-team/engagement.js
const HEALTH_WORDS: Record<OrbitBand, string> = { green: 'Healthy', amber: 'Need attention', red: 'Critical', unknown: 'Not scored' };
const ENGAGEMENT_WORDS: Record<OrbitBand, string> = { green: 'Engaged', amber: 'Need attention', red: 'Low engagement', unknown: 'Not scored' };
const BADGE: Record<OrbitBand, string> = { green: 'badge-green', amber: 'badge-amber', red: 'badge-red', unknown: 'badge-gray' };

const Tile: React.FC<{
  icon: React.ReactNode;
  title: string;
  band: OrbitBand | null;
  score: number | null;
  words: Record<OrbitBand, string>;
  children?: React.ReactNode;
}> = ({ icon, title, band, score, words, children }) => (
  <div className="orbit-tile" data-testid={`orbit-${title.toLowerCase().replace(/\s+/g, '-')}`}>
    <div className="orbit-tile-head">
      {icon}
      <span>{title}</span>
    </div>
    {band ? (
      <div className="orbit-tile-score">
        <strong className={`orbit-score orbit-${band}`}>{score ?? '–'}</strong>
        <span className={`badge ${BADGE[band]}`}>{words[band]}</span>
      </div>
    ) : null}
    <div className="orbit-tile-note">{children}</div>
  </div>
);

export const OrbitIndicatorsCard: React.FC<{ data: OrbitIndicators | null; orbitUrl: string | null }> = ({ data, orbitUrl }) => {
  const open = orbitUrl ? (
    <a className="btn btn-sm" href={orbitUrl} target="_blank" rel="noopener noreferrer" title="Opens this customer in ORBIT, in a new tab">
      <ExternalLink size={13} /> Open in ORBIT
    </a>
  ) : null;

  let body: React.ReactNode;
  if (data === null) {
    body = <p className="orbit-empty">Reading ORBIT…</p>;
  } else if (data.status === 'unavailable') {
    body = <p className="orbit-empty">ORBIT's data can't be read here right now, so nothing is shown.</p>;
  } else if (data.status === 'not-in-orbit') {
    body = (
      <p className="orbit-empty">
        ORBIT hasn't read this customer yet. Technical health appears once ORBIT has read their Snow Atlas.
      </p>
    );
  } else {
    const h = data.technicalHealth;
    const e = data.engagement;
    const healthDate = h ? orbitDate(h.checkedAt) : null;
    const engDate = e ? orbitDate(e.checkedAt) : null;
    body = (
      <div className="orbit-tiles">
        <Tile icon={<Activity size={14} />} title="Technical health" band={h ? h.band : null} score={h ? h.score : null} words={HEALTH_WORDS}>
          {h ? (
            <>
              {h.score === null && <div>ORBIT couldn't measure enough to give a score.</div>}
              {h.trend !== null && h.trend !== 0 && (
                <div className="orbit-trend">
                  {h.trend > 0 ? <TrendingUp size={12} /> : <TrendingDown size={12} />} {h.trend > 0 ? '+' : ''}
                  {h.trend} since last week
                </div>
              )}
              {h.reportingPct !== null && h.target !== null && (
                <div>
                  {Math.floor(h.reportingPct)}% of devices reporting (target {h.target}%)
                </div>
              )}
              {h.capped && <div>Held below green until enough devices report.</div>}
              {h.ownTarget !== null && (
                <div>
                  ORBIT scores this customer against their own {h.ownTarget}% target, so its page may show a different score.
                </div>
              )}
              {h.topFix && <div className="orbit-fix">Biggest fix: {h.topFix}</div>}
              {healthDate && <div className="orbit-date">Read by ORBIT on {healthDate}</div>}
            </>
          ) : (
            <div>No technical health reading in ORBIT yet.</div>
          )}
        </Tile>
        <Tile icon={<Users size={14} />} title="Engagement" band={e ? e.band : null} score={e ? e.score : null} words={ENGAGEMENT_WORDS}>
          {e ? (
            engDate && <div className="orbit-date">Read by ORBIT on {engDate}</div>
          ) : (
            <div>ORBIT doesn't have an engagement score for this customer yet.</div>
          )}
        </Tile>
      </div>
    );
  }

  return (
    <div className="card orbit-card">
      <div className="card-header">
        <h3>From ORBIT</h3>
        {open}
      </div>
      <div className="card-body">{body}</div>
    </div>
  );
};
