// Checks the "what is this" help (issue #678): the button is named and describes itself, the words are written safely, and the team's fields have it. build.ps1 runs it: node tests/help-tip.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar'), read = (f) => fs.readFileSync(path.join(dir, f), 'utf8');
const page = { E: (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c])), document: { addEventListener() {} }, window: { addEventListener() {} } };
vm.createContext(page);
vm.runInContext(read('shared/help-tip.js'), page);
const html = vm.runInContext("helpTip('a <b>', 'x & \"y\"')", page), id = html.match(/aria-describedby="([^"]+)"/)[1];
assert(html.includes('<button type="button"') && html.includes('aria-expanded="false"') && html.includes('aria-label="What is a &lt;b&gt;?"'), 'a named button, closed to start with');
assert(html.includes(`id="${id}" role="tooltip" hidden>x &amp; &quot;y&quot;</span>`), 'it points at its words, written safely');

const people = read('pages/customer/services-and-people.js');
for (const name of ["'Aligned consultant'", "'Account manager'"]) assert(people.includes(`helpTip(${name},`), `${name} has help`);
assert(people.includes('helpTip(label, help)'), 'and so do the Intelligence and CJT contacts');
assert(read('index.html').indexOf('shared/help-tip.js') > read('index.html').indexOf('shared/helpers.js'), 'loaded after E, which it uses');
console.log('Help tip checks passed');
