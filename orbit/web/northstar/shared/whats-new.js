// What's New: the card under the team doors on the Briefing, so people know what changed since they last signed in.
// TO ANNOUNCE AN UPDATE: add it at the TOP of NEWS in the same change that ships it. Never reuse or reorder ids.
//   id     the date it went live, a two-digit number for that day (01, 02…), then a short name: 2026-12-15-03-switcher.
//          Ids must sort in the order they shipped, because "seen" is simply the newest id somebody has seen
//   title  a few words. text: one or two plain sentences saying what changed and how to use it
// ORBIT's service remembers each person's newest seen id (news.seen in OrbitStore.cs), so New follows them to any computer
const NEWS = [
  { id: '2026-12-23-04-flexera-health', title: 'Every Flexera customer is in Customer health', text: 'SAM Technical\'s Customer health now lists everyone on Snow Atlas, SLM / SPE, Flexera One, IT Visibility or Flexera CCO, whether or not they have a score. Pick a platform at the top to see only those. Connecting a customer in the admin console is enough to put them there.' },
  { id: '2026-12-23-03-full-logos', title: 'Customer logos fill their tile', text: 'No more white square round them. A logo with its own background colour now fills the tile, and one on white has its empty edges trimmed so it\'s bigger. Logos you\'ve already uploaded change by themselves.' },
  { id: '2026-12-23-01-real-only', title: 'Only real customers, and their real projects', text: 'Next to SAMSync, ORBIT no longer shows the sample customer, its cases or made-up health. A customer is "Being set up" only while they have an open consultancy project in SAMSync, and that project shows on their page and on the Projects page. Suggest an idea has gone.' },
  { id: '2026-12-22-05-workshop', title: 'Workshop mode, and a service score for SAM Intelligence', text: 'SAM Intelligence now has one score for each managed customer, showing whether they\'re getting what they pay for, and what to do next. Press Start the workshop on a customer\'s page to run the monthly call full screen: what they\'ve saved, what\'s at risk, what\'s ending soon, then one decision at a time with a name and a date. Everything they decide is saved for the whole team, and customers never see the score. Sample numbers for now, until ORBIT reads licences.' },
  { id: '2026-12-22-04-ask', title: 'Find a customer, or ask anything', text: 'Press / on any page and start typing. ORBIT finds customers and the people there, and answers as you type: try "what should I do first?", "renewing in 60 days", "broken connectors" or "who looks after" and a name. It works everything out on your own screen, from what ORBIT already knows, so nothing you type is sent anywhere.' },
  { id: '2026-12-22-03-clean-pages', title: 'Cleaner pages, one thing at a time', text: 'A customer\'s page now starts with the main problem and their score, with everything else behind four tabs. On What to fix, tick a job to see the score they\'d have. How it got here shows their score over time. Lists start with the few customers who need you most, team pages show one list at a time, and clicking the pill at the top shows what changed this week.' },
  { id: '2026-12-22-02-vendors', title: 'Customers, by vendor', text: 'Customers is now grouped by vendor. Flexera holds Snow Atlas, Flexera One, IT Visibility, Flexera CCO and SLM / SPE, with Xensam and Riverbed Aternity DEX beside it. Click Flexera for everyone on any of its platforms, or go straight to one, and hop between them with the pills at the top.' },
  { id: '2026-12-22-01-new-look', title: 'A whole new look', text: 'ORBIT now sits on one sheet of moving light that takes the colour of your team, or of a customer\'s health. Whatever you click opens up to become the page, and Esc folds it back. Rest on any customer\'s name for a quick look, click a big number to see who makes it up, and watch the pill at the top for saves, Undo and news. Prefer it still? Press the pause button beside Light and Dark.' },
  { id: '2026-12-21-01-lit-tip', title: 'Rings and bars that point at the score', text: 'Every red, amber and green ring and bar now builds to a bright point exactly where the score ends. Red ones slowly breathe, so problems catch your eye first. SAMSync shows ORBIT\'s scores the same way.' },
  { id: '2026-12-18-08-cases-followed', title: 'Cases ORBIT follows to the end', text: 'When SAM Technical raises a case, ORBIT now follows it until it closes, then checks the next reading to see if the problem has really gone. If it hasn\'t, it tells you and you can raise it again. One problem can never have two open cases. For now it only raises practice cases, for the made-up customers. Real ones start once Softcat lets ORBIT write to ServiceNow.' },
  { id: '2026-12-18-07-review-pack', title: 'Turn Present into a review pack', text: 'Press Save review pack while presenting a customer and ORBIT writes it up as a document: where they are now, the plan, and where they could be. Print it or save it as a PDF. Next time, it shows which of the agreed jobs got done.' },
  { id: '2026-12-18-06-other-contacts', title: 'Just the contacts you need', text: 'A customer\'s page now shows their Main and Backup contacts. Everyone else is behind an Others button, with how many there are, so long lists stay out of the way until you want them.' },
  { id: '2026-12-18-05-present-customer', title: 'Present a customer', text: 'Every customer\'s page has a Present button. Three full-screen slides show where they are now, everything to do with Softcat\'s help and the score after each step, and where they could be. The future score comes from their own reading with every fix put right, so it\'s never a guess.' },
  { id: '2026-12-18-04-open-cases', title: 'Open a case in ServiceNow', text: 'On a customer\'s page, click anywhere on a ServiceNow case to open it in ServiceNow, in a new tab. The account and record ID that sat above the cases are gone, so it\'s just the cases.' },
  { id: '2026-12-18-03-power-up', title: 'Customer pages power up, and colours that pop', text: 'Every red, amber and green bar and ring now glows, with its colour flowing from deep to bright. Open a customer and their health bars fill one after another, with a ring round their badge in their health colour: calm green, or pulsing red when they need help. HOT customers glow like embers along the top of their page, and signing in now launches you into Home.' },
  { id: '2026-12-18-02-hot', title: 'HOT customers, and a backup contact', text: 'When SAMSync makes a customer HOT, ORBIT marks them HOT everywhere they\'re listed, in SAMSync\'s red, amber or green, and Customers has a HOT customers door. Hover the mark for since when and why. Each customer now has a main contact (their ServiceNow primary contact) and a backup to try if the main one can\'t be reached.' },
  { id: '2026-12-18-01-cases', title: 'Real cases on every customer', text: 'A customer\'s ServiceNow and Flexera cases now come straight from SAMSync, most urgent first, with who has them and when they were last updated. A ServiceNow case links to the Flexera case it\'s waiting on, and every case opens in SAMSync.' },
  { id: '2026-12-15-14-contacts', title: 'Contacts fill themselves in', text: 'A customer\'s contacts now come straight from SAMSync, with their main contact and anyone from ServiceNow marked. Their aligned consultant comes from their open SAMSync project, and you can still change it in ORBIT.' },
  { id: '2026-12-15-13-your-customers', title: 'Your customers, one click from SAMSync', text: 'Home now lists the customers you look after, worst health first, and Customers has a Your customers door. A customer from SAMSync has an Open in SAMSync button on its page, and SAMSync\'s account page has Open in ORBIT.' },
  { id: '2026-12-15-12-samsync-customers', title: 'Customers arrive from SAMSync', text: 'Every active SAMSync customer now shows in ORBIT on its own, with its ServiceNow ID, account manager, contacts and platforms, and stays up to date every 5 minutes. Admins can see what came across, and what is missing, in Sources under Data check.' },
  { id: '2026-12-15-11-one-customer', title: 'Ready for real customers', text: 'The made-up customers have been cleared out ahead of real ones arriving from SAMSync. One sample customer, Contoso Ltd, stays with something on every page, so you can still look around everything: health, DUJs, engagement, cases, projects and Present.' },
  { id: '2026-12-15-10-smooth', title: 'Smooth on every laptop', text: 'Moving between pages and opening a customer now glide smoothly in Chrome and Edge on any laptop. Pages no longer take a picture of the whole screen to animate, and panels dim what\'s behind them instead of blurring it.' },
  { id: '2026-12-15-09-engagement', title: 'A brand-new Engagement page', text: 'Engagement now opens with the average score and its week, then the renewal radar: every customer by engagement and how soon they renew, with the danger zone lit up top left. Biggest wins shows the work that lifts the most customers a band, each row shows its parts as small bars and its quickest win, and a customer\'s panel has their ring, spider chart and path to Engaged. SAM Technical\'s Present has two Engagement slides at the end.' },
  { id: '2026-12-15-08-snappier', title: 'Moving around ORBIT is snappier', text: 'Clicking through the menu and the team dropdowns no longer stalls: each page now takes a few milliseconds to build instead of up to a third of a second, and the moves between pages are quicker.' },
  { id: '2026-12-15-07-present', title: 'Technical health and Present for SAM Technical', text: 'SAM Technical\'s page now opens with the book\'s average score, its change this week and who moved band. Present plays four full-screen slides for the stand-up: today, most improved, ServiceNow cases and one fix for many customers. Press A to hide names.' },
  { id: '2026-12-15-06-home', title: 'Briefing is now Home', text: 'The first page in the menu, with your greeting and a door into each team, is now called Home. Nothing on it has moved.' },
  { id: '2026-12-15-05-faster', title: 'ORBIT opens faster', text: 'ORBIT now loads in one go and your browser keeps it, so switching from SAMSync or coming back later is quicker.' },
  { id: '2026-12-15-04-switcher', title: 'Jump between ORBIT and SAMSync', text: 'Click the ORBIT logo at the top of the menu to switch to SAMSync, and the SAMSync logo to come back. One sign-in works for both.' },
  { id: '2026-12-15-03-change-password', title: 'Change your password from your name', text: 'Click your name at the bottom of the menu. It changes your password for ORBIT and SAMSync together.' },
  { id: '2026-12-15-02-password-rules', title: 'Stronger passwords', text: 'Passwords now need at least 12 characters, with a capital, a small letter, a number and a special character, and can\'t contain your name or email.' },
  { id: '2026-12-15-01-temporary-password', title: 'Choose your own password in ORBIT', text: 'Been given a temporary password? Sign in to ORBIT with it and you\'ll be asked to choose your own, with no need to visit SAMSync first.' },
];
const newsNew = (n) => n.id > (ME.newsSeen || '');
const newsDate = (n) => new Date(n.id.slice(0, 10) + 'T12:00:00Z').toLocaleDateString('en-GB', { day: 'numeric', month: 'short' });
const newsRow = (n) => `<li class="wn-item ${newsNew(n) ? 'is-new' : ''}"><div class="wn-top">${newsNew(n) ? '<span class="wn-tag">New</span>' : ''}<b>${E(n.title)}</b><time datetime="${n.id.slice(0, 10)}">${newsDate(n)}</time></div><p>${E(n.text)}</p></li>`;

// The card: the three latest, with New on any they haven't seen. "Got it" or "See all updates" marks them all seen
// still: redrawn in place, so it doesn't slide in again
function newsCard(still) {
  if (!NEWS.length) return '';
  const fresh = NEWS.filter(newsNew).length;
  return `<section class="whatsnew ${still ? '' : 'reveal'}" style="--i:${2 + seen().length}" aria-labelledby="wnh">
    <div class="wn-head"><h2 id="wnh">What's new${fresh ? ` <span class="wn-count">${fresh} new</span>` : ''}</h2>
      <div class="wn-acts">${NEWS.length > 3 ? '<button class="btn sm q" data-news="all">See all updates</button>' : ''}${fresh ? '<button class="btn sm" data-news="seen">Got it</button>' : ''}</div></div>
    <ul class="wn-list">${NEWS.slice(0, 3).map(newsRow).join('')}</ul></section>`;
}
// Marks everything seen: straight away on this page, then saved for next time. If saving fails it just shows as New again next visit
function newsSeen() {
  if (!NEWS.length || !NEWS.some(newsNew)) return;
  ME.newsSeen = NEWS[0].id;
  api({ op: 'news.seen', seen: NEWS[0].id });
}
const newsRedraw = () => { const c = document.querySelector('.whatsnew'); if (c) c.outerHTML = newsCard(true); };
document.addEventListener('click', (e) => {
  const b = e.target.closest('[data-news]'); if (!b) return;
  if (b.dataset.news === 'all') {
    // The full list shows New as it was before opening it, then they're all seen
    pBox(`<div class="card-h"><h3 id="pmh">What's new in ORBIT</h3></div><ul class="wn-list wn-all">${NEWS.map(newsRow).join('')}</ul><div class="pfoot"><span class="grow"></span><button class="btn sm" data-pp="close">Close</button></div>`);
  }
  newsSeen(); newsRedraw();
});
