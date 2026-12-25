// Runs before the app (a plain script in <head>) so the saved theme paints first with no flash.
// It lives in its own file because the Content Security Policy allows no inline script.
(function () {
  var theme = 'dark';
  try {
    var saved = localStorage.getItem('samsync_theme_v2');
    if (saved === 'light' || saved === 'dark') theme = saved;
  } catch (_) {}
  document.documentElement.setAttribute('data-theme', theme);
  var meta = document.querySelector('meta[name="theme-color"]');
  if (meta) meta.setAttribute('content', theme === 'light' ? '#f8f9fb' : '#14151a');
  // Apply the preloaded fonts without blocking the first paint (an inline onload would break the CSP)
  var fonts = document.querySelector('link[rel="preload"][as="style"]');
  if (fonts) {
    var sheet = document.createElement('link');
    sheet.rel = 'stylesheet';
    sheet.href = fonts.href;
    document.head.appendChild(sheet);
  }
  try {
    if (typeof fetch === 'function') {
      window.__SAMSYNC_AUTH_PREFETCH__ = fetch('/api/auth/me', { credentials: 'include' }).catch(function () {
        return null;
      });
    }
  } catch (_) {}
})();
