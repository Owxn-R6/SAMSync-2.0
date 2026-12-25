// Checks what gets the BETA mark (shared/beta.js). build.ps1 runs it: node tests/beta.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');
const web = path.join(__dirname, '..', 'web', 'northstar'), page = { document: { body: {}, createTreeWalker: () => ({ nextNode: () => false }) }, NodeFilter: { SHOW_TEXT: 4 }, MutationObserver: class { observe() {} } };
vm.createContext(page); vm.runInContext(fs.readFileSync(path.join(web, 'shared', 'beta.js'), 'utf8'), page);
const beta = (s) => vm.runInContext('isBeta', page)(s);
for (const s of ['Engagement', ' Engagement ', 'Engagement pack', 'Engagement score', 'Engagement score →', 'Snow Atlas engagement', 'Engagement today']) assert(beta(s), `"${s}" is marked`);
for (const s of ['Technical health', 'Engaged', 'BETA', '', 'Renewal radar', 'We talked about engagement and what comes next for them']) assert(!beta(s), `"${s}" isn't`);
const index = fs.readFileSync(path.join(web, 'index.html'), 'utf8'); assert(index.includes('styles/30-beta.css') && index.indexOf('shared/beta.js') < index.indexOf('start.js"'), 'both files are on the page');
console.log('BETA checks passed');
