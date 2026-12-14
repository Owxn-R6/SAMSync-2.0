// Talking to the ORBIT window: minimise, full screen and quit
// Running inside the ORBIT desktop app? (WebView2 gives the page a channel to the window.)
const IN_APP = !!(window.chrome && window.chrome.webview);
if (IN_APP) { document.documentElement.classList.add('in-app'); document.body.insertAdjacentHTML('beforeend', '<div class="dragbar"></div>'); }
// Asks the window to do something: min, max, close, fs (full screen on or off), fs-on, fs-off. Orbit.cs does it. In an ordinary browser it does nothing
const win = (cmd) => IN_APP && window.chrome.webview.postMessage(cmd);
// Full screen: the app tells us when it changes; we remember it and ask for it again next launch
if (IN_APP) {
  window.chrome.webview.addEventListener('message', (e) => {
    if (e.data !== 'fs:1' && e.data !== 'fs:0') return;
    const on = e.data === 'fs:1';
    document.documentElement.classList.toggle('fs', on);
    localStorage.setItem('orbit-fs', on ? '1' : '0');
    document.querySelectorAll('[data-win="fs"]').forEach((b) => { b.innerHTML = ic(on ? 'fsout' : 'fs'); b.title = on ? 'Leave full screen (Esc)' : 'Full screen (F11)'; });
  });
  if (localStorage.getItem('orbit-fs') === '1') setTimeout(() => win('fs-on'), 0);
}
const isFS = () => document.documentElement.classList.contains('fs');
