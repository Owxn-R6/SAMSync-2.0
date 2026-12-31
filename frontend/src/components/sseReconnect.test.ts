import { describe, expect, it } from 'vitest';
import { openReconnectingEventSource, sseBackoffDelay } from './sseReconnect';

class FakeEventSource {
  readyState = 0;
  onopen: (() => void) | null = null;
  onerror: (() => void) | null = null;
  closed = false;
  close() {
    this.closed = true;
    this.readyState = 2;
  }
}

const harness = (onRefused?: () => void) => {
  const made: FakeEventSource[] = [];
  const timers: { fn: () => void; ms: number; cleared: boolean }[] = [];
  const conn = openReconnectingEventSource('/api/notifications/stream', {
    attach: () => undefined,
    onRefused,
    createEventSource: () => {
      const es = new FakeEventSource();
      made.push(es);
      return es as unknown as EventSource;
    },
    setTimer: (fn, ms) => {
      timers.push({ fn, ms, cleared: false });
      return (timers.length - 1) as unknown as ReturnType<typeof setTimeout>;
    },
    clearTimer: (id) => {
      timers[id as unknown as number].cleared = true;
    },
  });
  const failHard = (es: FakeEventSource) => {
    es.readyState = 2;
    es.onerror?.();
  };
  return { made, timers, conn, failHard };
};

describe('openReconnectingEventSource', () => {
  it('grows the wait and caps it at a minute', () => {
    expect([0, 1, 2, 3, 10].map(sseBackoffDelay)).toEqual([2000, 4000, 8000, 16000, 60000]);
  });

  it('leaves a dropped connection to the browser, which retries by itself', () => {
    const { made, timers } = harness();
    made[0].readyState = 0; // CONNECTING
    made[0].onerror?.();
    expect(timers).toHaveLength(0);
    expect(made).toHaveLength(1);
  });

  it('opens a new stream with back-off after the server refuses it', () => {
    const { made, timers, failHard } = harness();
    failHard(made[0]);
    expect(timers.map((t) => t.ms)).toEqual([2000]);
    timers[0].fn();
    expect(made).toHaveLength(2);

    failHard(made[1]);
    expect(timers.map((t) => t.ms)).toEqual([2000, 4000]);
  });

  it('starts the wait again once a stream opens', () => {
    const { made, timers, failHard } = harness();
    failHard(made[0]);
    timers[0].fn();
    made[1].onopen?.();
    failHard(made[1]);
    expect(timers.map((t) => t.ms)).toEqual([2000, 2000]);
  });

  it('says when the server refuses the stream, not when the connection drops', () => {
    let refused = 0;
    const { made, failHard } = harness(() => (refused += 1));
    made[0].onerror?.();
    expect(refused).toBe(0);
    failHard(made[0]);
    expect(refused).toBe(1);
  });

  it('stops for good when closed', () => {
    const { made, timers, conn, failHard } = harness();
    failHard(made[0]);
    conn.close();
    expect(timers[0].cleared).toBe(true);
    timers[0].fn();
    expect(made).toHaveLength(1);
  });
});
