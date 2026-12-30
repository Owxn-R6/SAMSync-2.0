// The Sync and ORBIT trailer. It's behind your name, under Admin (meBox in menu.js), and the search bar can play it too ("play the trailer").
// It fills the screen and plays with its sound as soon as it's opened. Escape, the cross, Back, or the end of the film all go back to where you were.
// TO CHANGE THE FILM: replace web/trailer.mp4. trailer.test.js says what it has to be, so it plays everywhere and starts straight away.
// CAREFUL: anybody who can reach ORBIT's address can fetch the file, signed in or not, and the code is public. Made-up customers only, and never a health score
const TRAILER = { full: false, from: null, wait: 0 };
const trailerOn = () => document.getElementById('trailer');
function openTrailer() {
  if (trailerOn() || PR.open) return;
  const w = document.createElement('div'), v = document.createElement('video'); Object.assign(TRAILER, { full: false, from: document.activeElement });
  w.id = 'trailer'; w.setAttribute('role', 'dialog'); w.setAttribute('aria-modal', 'true'); w.setAttribute('aria-label', 'The Sync and ORBIT trailer');
  Object.assign(v, { src: '../trailer.mp4', controls: true, playsInline: true, disablePictureInPicture: true, tabIndex: 0 }); v.setAttribute('controlslist', 'nodownload nofullscreen noremoteplayback');
  w.innerHTML = `<p role="alert" hidden>The trailer didn't load. Close it and try again.</p><button class="tr-x" data-trailershut aria-label="Close the trailer">${ic('x')}</button>`; w.prepend(v);
  v.addEventListener('ended', closeTrailer); v.addEventListener('error', () => { if (w.isConnected) w.querySelector('p').hidden = false; });
  for (const [on, what] of [[v, 'play'], [v, 'pause'], [w, 'pointermove']]) on.addEventListener(what, trailerMoved);
  // pr-open, as for slides: the moving light and the live note stop while it plays. inert: nothing behind it can be reached with the keyboard
  document.body.append(w); document.body.classList.add('pr-open'); root.inert = true; v.focus({ preventScroll: true });
  v.play().catch(() => {});   // a browser that won't start it by itself still shows its play button
  if (w.requestFullscreen) w.requestFullscreen().then(() => { if (w.isConnected) TRAILER.full = true; else document.exitFullscreen().catch(() => {}); }).catch(() => {});
}
function closeTrailer() {
  const w = trailerOn(); if (!w) return; const v = w.querySelector('video'); clearTimeout(TRAILER.wait);
  v.pause(); w.remove(); v.removeAttribute('src'); v.load();   // stops the rest of it downloading
  document.body.classList.remove('pr-open'); root.inert = false; TRAILER.full = false; if (document.fullscreenElement && document.exitFullscreen) document.exitFullscreen().catch(() => {});
  const b = TRAILER.from; TRAILER.from = null; if (b && b.isConnected && b !== document.body) b.focus({ preventScroll: true });
  if (!b || document.activeElement !== b) document.querySelector('.mebox summary')?.focus({ preventScroll: true });   // your name's list closed behind it, and nothing inside a closed list can be focused
}
// The cross and the pointer go while it plays, and come back when somebody moves or pauses
function trailerMoved() {
  const w = trailerOn(); if (!w) return; w.classList.remove('still'); clearTimeout(TRAILER.wait);
  TRAILER.wait = setTimeout(() => { if (w.isConnected && !w.querySelector('video').paused) w.classList.add('still'); }, 2200);
}
document.addEventListener('click', (e) => { if (e.target.closest('[data-trailer]')) openTrailer(); else if (e.target.closest('[data-trailershut]')) closeTrailer(); });
// Capture, so while it's open the keyboard is its own: Escape closes it, Space stops and starts it, and the arrows skip five seconds
document.addEventListener('keydown', (e) => {
  const w = trailerOn(); if (!w) return; const v = w.querySelector('video'), k = e.key; e.stopImmediatePropagation();
  if (k === 'Escape') closeTrailer();
  else if (k === ' ' && !e.target.closest?.('button')) { if (v.paused) v.play().catch(() => {}); else v.pause(); }
  else if (k === 'ArrowRight' || k === 'ArrowLeft') { v.currentTime = Math.max(0, Math.min(v.duration || 0, v.currentTime + (k === 'ArrowRight' ? 5 : -5))); trailerMoved(); }
  else return;
  e.preventDefault();
}, true);
// Escape leaves full screen first in most browsers, so that closes it too
document.addEventListener('fullscreenchange', () => { if (!document.fullscreenElement && TRAILER.full) closeTrailer(); });
