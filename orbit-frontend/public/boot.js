// Runs before the page is drawn: if the launch sequence is going to play, cover the dashboard straight away,
// so it doesn't flash up first. app.js makes the same decision and takes over from here.
(function () {
  try {
    var calm = window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (!calm && !sessionStorage.getItem('orbit.launched') && localStorage.getItem('orbit.launch') !== 'off') {
      document.documentElement.className += ' launching';
    }
  } catch (e) { /* storage blocked: no launch cover, just the dashboard */ }
  // 10 Dec 2026: hide the old page until newlayout.js has drawn the new one (it removes nl-boot), so it doesn't flash up first.
  // If anything goes wrong, show whatever is there after 20 seconds rather than leave a blank page.
  document.documentElement.className += ' nl-boot';
  setTimeout(function () { document.documentElement.classList.remove('nl-boot'); }, 20000);
})();
