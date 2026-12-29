// Issue #703: after a deploy an open tab asks for chunks that have gone. Reload once to pick up the new version.
const KEY = 'sync_chunk_reload_at';

export function reloadOnChunkError(reload: () => void = () => window.location.reload()): () => void {
  const onError = () => {
    try {
      // Failing again straight after a reload means reloading doesn't help: leave the error screen
      if (Date.now() - Number(window.sessionStorage.getItem(KEY)) < 60_000) return;
      window.sessionStorage.setItem(KEY, String(Date.now()));
    } catch {
      return; // with nowhere to note the reload, it could loop
    }
    reload();
  };
  window.addEventListener('vite:preloadError', onError);
  return () => window.removeEventListener('vite:preloadError', onError);
}
