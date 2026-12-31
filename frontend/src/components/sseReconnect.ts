// Issue #29: keeps a server-sent events stream open. The browser reconnects by itself after a dropped connection,
// but gives up for good when the server answers with an error page (for example a 502 while the API or the
// notification engine is waking from zero). Then this opens a new stream after a growing wait: 2s, 4s, 8s ... 60s.

export const sseBackoffDelay = (attempt: number): number => Math.min(60_000, 2_000 * 2 ** Math.max(0, attempt));

export interface SseConnection {
  close: () => void;
}

export interface SseOptions {
  /** Called with each new EventSource, to add its listeners. */
  attach: (es: EventSource) => void;
  /** Called when the server refuses the stream. EventSource hides the status, so this is where to check for a signed-out session. */
  onRefused?: () => void;
  /** For tests. */
  createEventSource?: (url: string) => EventSource;
  setTimer?: (fn: () => void, ms: number) => ReturnType<typeof setTimeout>;
  clearTimer?: (id: ReturnType<typeof setTimeout>) => void;
}

export const openReconnectingEventSource = (url: string, options: SseOptions): SseConnection => {
  const create = options.createEventSource ?? ((u: string) => new EventSource(u, { withCredentials: true }));
  const setTimer = options.setTimer ?? ((fn, ms) => setTimeout(fn, ms));
  const clearTimer = options.clearTimer ?? ((id) => clearTimeout(id));

  let es: EventSource | null = null;
  let attempt = 0;
  let timer: ReturnType<typeof setTimeout> | null = null;
  let closed = false;

  const connect = () => {
    if (closed) return;
    es = create(url);
    options.attach(es);
    es.onopen = () => {
      attempt = 0;
    };
    es.onerror = () => {
      // CONNECTING means the browser is already retrying by itself
      if (closed || !es || es.readyState !== 2 /* EventSource.CLOSED */) return;
      es.close();
      options.onRefused?.();
      if (closed) return;
      const wait = sseBackoffDelay(attempt);
      attempt += 1;
      timer = setTimer(() => {
        timer = null;
        connect();
      }, wait);
    };
  };

  connect();

  return {
    close: () => {
      closed = true;
      if (timer !== null) clearTimer(timer);
      es?.close();
    },
  };
};
