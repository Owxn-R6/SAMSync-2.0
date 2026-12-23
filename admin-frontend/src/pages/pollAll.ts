import { useCallback, useEffect, useRef, useState } from 'react';
import { adminApi } from '../api/adminApi';

// Issue #451: "Poll all now" runs in the background on the server; this follows its progress.
const URL = '/api/connections/datasets/poll-all';
const EVERY_MS = 3000;

export interface PollRunItem {
  datasetId: string;
  datasetKey: string | null;
  status: 'queued' | 'running' | 'succeeded' | 'failed' | 'skipped';
  polledCount: number;
  message: string | null;
}

export interface PollRun {
  id: string;
  status: 'queued' | 'running' | 'finished' | 'failed';
  triggeredBy: string;
  errorMessage: string | null;
  requested: number;
  done: number;
  succeeded: number;
  failed: number;
  skipped: number;
  results: PollRunItem[];
}

export const isActive = (run: PollRun | null | undefined) => run?.status === 'queued' || run?.status === 'running';

export const summaryOf = (run: PollRun) =>
  `Poll all: ${run.succeeded} of ${run.requested} succeeded, ${run.failed} failed, ${run.skipped} skipped.`;

/** The latest run, read when the page opens (so a run started earlier is picked up) and every few seconds while it is going. */
export function usePollAllRun(enabled: boolean, onFinished: (run: PollRun) => void) {
  const [run, setRun] = useState<PollRun | null>(null);
  const finished = useRef(onFinished);
  useEffect(() => {
    finished.current = onFinished;
  });

  useEffect(() => {
    if (!enabled) return;
    adminApi.get<{ run: PollRun | null }>(URL).then((res) => setRun(res.run), () => undefined);
  }, [enabled]);

  const following = enabled && isActive(run);
  useEffect(() => {
    if (!following) return;
    const timer = window.setTimeout(() => {
      adminApi.get<{ run: PollRun | null }>(URL).then(
        (res) => {
          setRun(res.run);
          if (res.run && !isActive(res.run)) finished.current(res.run);
        },
        // Try again on the next tick: a blip shouldn't stop the progress
        () => setRun((r) => (r ? { ...r } : r))
      );
    }, EVERY_MS);
    return () => window.clearTimeout(timer);
  }, [following, run]);

  const start = useCallback(async (datasetIds: string[]) => {
    const res = await adminApi.post<{ alreadyRunning: boolean; run: PollRun }>(URL, { datasetIds });
    setRun(res.run);
    if (!isActive(res.run)) finished.current(res.run);
    return res;
  }, []);

  return { run, start, active: isActive(run) };
}
