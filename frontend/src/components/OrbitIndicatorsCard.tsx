import React from 'react';
import { Activity, TrendingDown, TrendingUp, Users } from 'lucide-react';
import { OrbitBand, OrbitCustomerJourneyStageCode, OrbitIndicators } from '../types';
import { orbitDate } from './orbitIndicators';
import { ScoreRing } from './ScoreRing';

// ORBIT's technical health and engagement for one account, on the account screen.
// Everything shown comes from ORBIT (GET /api/accounts/{id}/orbit reads what ORBIT saved). Nothing is scored or coloured here.
// Until ORBIT has something on the customer, the card is one line. Once it has, both fields are on it, and one
// without a score shows "–", marked Not scored; hovering the field says why (2026-12-17).

// The words ORBIT uses for each band. KEEP IN STEP with TBANDS in orbit/web/northstar/teams/sam-technical/team-page.js
// and ENG_WORDS in orbit/web/northstar/teams/every-team/engagement.js
const HEALTH_WORDS: Record<OrbitBand, string> = { green: 'Healthy', amber: 'Need attention', red: 'Critical', unknown: 'Not scored' };
const ENGAGEMENT_WORDS: Record<OrbitBand, string> = { green: 'Engaged', amber: 'Need attention', red: 'Low engagement', unknown: 'Not scored' };
const BADGE: Record<OrbitBand, string> = { green: 'badge-green', amber: 'badge-amber', red: 'badge-red', unknown: 'badge-gray' };
const STAGE_BADGE: Record<OrbitCustomerJourneyStageCode, string> = {
  set: 'badge-gray',
  new: 'badge-blue',
  on: 'badge-green',
  ren: 'badge-amber',
};

const Tile: React.FC<{
  icon: React.ReactNode;
  title: string;
  band: OrbitBand | null;
  score: number | null;
  words: Record<OrbitBand, string>;
  /** Shown on hover while the field shows "–", saying why it isn't scored. */
  unscoredHint: string;
  children?: React.ReactNode;
}> = ({ icon, title, band, score, words, unscoredHint, children }) => {
  const shown = band ? (score ?? '–') : '–';
  const hint = shown === '–' ? unscoredHint : undefined;
  return (
    <div
      className={`orbit-tile${hint ? ' orbit-tile-unscored' : ''}`}
      data-testid={`orbit-${title.toLowerCase().replace(/\s+/g, '-')}`}
      title={hint}
    >
      <div className="orbit-tile-head">
        {icon}
        <span>{title}</span>
      </div>
      <div className="orbit-tile-score">
        <ScoreRing score={band ? score : null} band={band ?? 'unknown'}>
          <strong className={`orbit-score orbit-${band ?? 'unknown'}`} data-scored={band ? 'yes' : 'no'}>
            {shown}
          </strong>
        </ScoreRing>
        <span className={`badge ${BADGE[band ?? 'unknown']}`}>{words[band ?? 'unknown']}</span>
      </div>
      {children && <div className="orbit-tile-note">{children}</div>}
    </div>
  );
};

/** ORBIT's saved daily scores as a line, placed by date on a fixed 0 to 100 scale. Needs two days to show. */
const Sparkline: React.FC<{ points: { date: string; score: number }[] }> = ({ points }) => {
  if (points.length < 2) return null;
  const first = points[0];
  const last = points[points.length - 1];
  const start = Date.parse(first.date);
  const span = Date.parse(last.date) - start || 1;
  const label = `ORBIT score ${first.score} on ${orbitDate(first.date)}, ${last.score} on ${orbitDate(last.date)}`;
  return (
    <svg className="orbit-spark" role="img" aria-label={label} width="120" height="28" viewBox="0 0 120 28">
      <title>{label}</title>
      <polyline
        fill="none"
        stroke="currentColor"
        strokeWidth="1.5"
        points={points.map((p) => `${(1 + (118 * (Date.parse(p.date) - start)) / span).toFixed(1)},${(27 - (26 * p.score) / 100).toFixed(1)}`).join(' ')}
      />
    </svg>
  );
};

export const OrbitIndicatorsCard: React.FC<{ data: OrbitIndicators | null }> = ({ data }) => {
  const stage = data && data.status !== 'unavailable' ? data.customerJourneyStage : undefined;
  const journeyBadge =
    stage !== undefined && data?.status !== 'unavailable' ? (
      <span className="orbit-journey" data-testid="orbit-journey-stage">
        <span className="orbit-journey-label">Customer journey</span>
        <span className={`badge ${stage ? STAGE_BADGE[stage.code] : 'badge-gray'}`}>
          {stage ? stage.label : 'Not available'}
        </span>
      </span>
    ) : null;

  let body: React.ReactNode;
  if (data === null) {
    body = <p className="orbit-empty">Reading ORBIT…</p>;
  } else {
    const h = data.status === 'ok' ? data.technicalHealth : null;
    const e = data.status === 'ok' ? data.engagement : null;
    const notYet =
      data.status === 'unavailable'
        ? "ORBIT's data can't be read here right now."
        : "ORBIT hasn't scored this customer yet.";
    const healthHint = h ? "ORBIT couldn't measure enough to give a score." : notYet;
    const engagementHint = e ? "ORBIT couldn't measure enough to give a score." : notYet;
    // Nothing to show: one line instead of two empty rings. A biggest fix is worth showing even without a score
    if ((h?.score ?? null) === null && (e?.score ?? null) === null && !h?.topFix) {
      return (
        <div className="card orbit-card">
          {stage && (
            <div className="card-header">
              <h3>From ORBIT</h3>
              {journeyBadge}
            </div>
          )}
          <div className="card-body">
            <p className="orbit-empty">{h || e ? "ORBIT couldn't measure enough to give a score." : notYet}</p>
          </div>
        </div>
      );
    }
    const healthDate = h ? orbitDate(h.checkedAt) : null;
    const engDate = e ? orbitDate(e.checkedAt) : null;
    body = (
      <div className="orbit-tiles">
        <Tile icon={<Activity size={14} />} title="Technical health" band={h ? h.band : null} score={h ? h.score : null} words={HEALTH_WORDS} unscoredHint={healthHint}>
          {h && (
            <>
              {h.trend !== null && h.trend !== 0 && (
                <div className="orbit-trend">
                  {h.trend > 0 ? <TrendingUp size={12} /> : <TrendingDown size={12} />} {h.trend > 0 ? '+' : ''}
                  {h.trend} since last week
                </div>
              )}
              <Sparkline points={data.history ?? []} />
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
          )}
        </Tile>
        <Tile icon={<Users size={14} />} title="Engagement" band={e ? e.band : null} score={e ? e.score : null} words={ENGAGEMENT_WORDS} unscoredHint={engagementHint}>
          {engDate && <div className="orbit-date">Read by ORBIT on {engDate}</div>}
        </Tile>
      </div>
    );
  }

  return (
    <div className="card orbit-card">
      <div className="card-header">
        <h3>From ORBIT</h3>
        {journeyBadge}
      </div>
      <div className="card-body">{body}</div>
    </div>
  );
};
