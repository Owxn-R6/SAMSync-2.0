// Light, dark or matching Windows

/* ============================================================ theme (the only personal setting) */
const mq = matchMedia('(prefers-color-scheme: dark)');
let themePref = localStorage.getItem('orbit-ns-theme') || 'system';
// Puts the choice on the page as data-theme="light" or "dark". The colours for each are at the top of styles/01-base.css
function applyTheme() { document.documentElement.dataset.theme = themePref === 'system' ? (mq.matches ? 'dark' : 'light') : themePref; }
mq.addEventListener('change', applyTheme); applyTheme();
