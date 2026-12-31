// The ORBIT video, scene by scene: what is said, and what happens while it is said.
// KEEP IN STEP: docs/tutorials/orbit-quick-start.md
import { closingCard, openingCard } from './cards.mjs';
import { story } from './story.mjs';

export default function ({ studio: s, url, signedIn: page }) {
  // From a blank page: ORBIT ignores a change of address while its search box is open
  const goto = (hash) => async () => { await page.goto('about:blank'); await page.goto(`${url}#/${hash}`); };
  const say = (words, run) => ({ say: words, do: run });
  const side = () => page.locator('.side');
  const menu = (title) => side().locator(`button[title="${title}"]`);
  const sub = (name) => side().locator('.subnav button', { hasText: name });
  const text = (words) => page.locator('.page').getByText(words).first();
  const button = (name) => page.getByRole('button', { name }).first();
  const tab = (name) => page.getByRole('tab', { name });
  const customer = (name) => async () => { await goto('customers')(); await s.ready(); await button(/^Everyone/).click(); await text(name).click(); };
  const box = () => page.locator('.page input, .page textarea').first();

  return [
    {
      id: 'welcome', chapter: 'home', title: 'Welcome', card: openingCard('ORBIT'),
      beats: [say("Hello, and welcome to ORBIT. Let's take a look around.")],
    },
    {
      id: 'home', chapter: 'home', title: 'Home and My day', open: goto('home'),
      beats: [
        say('You sign in once, for Sync and ORBIT. Home is just the time and a search box.', () => s.point(box())),
        say('Type a question, such as which customers are HOT.', async () => { await s.click(box()); await s.type('Which customers are HOT?'); }),
        say('It can find a customer, answer a question, or start a job for you.', () => s.wait(0.5)),
        say('My day is where to begin. It puts your most urgent job first.', async () => { await s.press('Escape'); await s.click(menu('My day')); }),
        say('Under it are your cases, unusual changes and news, in one short list.', () => s.point(text(/^Start with/))),
        say('Open any line, and you go straight to that customer.', () => s.point(text('Margies Travel'))),
      ],
    },
    {
      id: 'customers', chapter: 'health', title: 'Customers and their health', open: goto('customers'),
      beats: [
        say('Customers shows everyone, each with a health score out of a hundred.', async () => { await s.point(menu('Customers')); await s.click(button(/^Everyone/)); }),
        say('The HOT ones come first, so nobody can miss them.', () => s.point(button(/HOT/))),
        say('You can search by name, or filter by the platform they use.', () => s.point(page.locator('.page input').first())),
        say("Let's open Tailwind Traders. At twenty one, they need our help.", () => s.click(text(story.struggling))),
        say('Technical health shows the score today, and where it could be with our help.', async () => { await s.point(text('Now')); await s.point(text('With our help')); }),
        say('Why this score? explains exactly how it was worked out.', () => s.click(button(/Why this score/))),
        say('Each check shows whether it is met, and how many points it earns.', () => s.point(page.getByText('Inventory coverage'))),
      ],
    },
    {
      id: 'advice', chapter: 'health', title: 'What ORBIT advises', open: customer(story.struggling),
      beats: [
        say('What to fix lists the jobs, with the biggest gain first.', () => s.point(text('What to fix'))),
        say("Tick a job, and you can see what it's worth to the score.", async () => { await s.click(page.locator('.page').getByRole('checkbox').first()); await s.point(text('With our help')); }),
        say('Raise case writes the case for you, ready for the team to check.', () => s.point(button('Raise case'))),
        say("Below, you see what's stopping them, such as a project on hold.", () => s.point(text("What's stopping them"))),
        say('Over time shows where the score is heading, with our help and without.', () => s.click(tab('Over time'))),
        say('Every team shows what each team knows about this customer.', () => s.click(tab('Every team'))),
        say('People tells you who to talk to, on our side and theirs.', () => s.click(tab('People'))),
        say('Meeting brief gathers what you need before a call, on one page.', () => s.click(button('Meeting brief'))),
        say('And Open in Sync takes you to their full record.', async () => { await s.press('Escape'); await s.point(page.locator('.page').getByRole('link', { name: /Open in Sync/ }).or(button(/Open in Sync/))); }),
        say('Health pack makes a report on their health, ready to share.', () => s.point(button('Health pack'))),
      ],
    },
    {
      id: 'technical', chapter: 'teams', title: 'SAM Technical', open: goto('home'),
      beats: [
        say("Each team has its own pages. This is SAM Technical's view of every customer.", () => s.click(sub('Technical health'))),
        say('The top shows devices, extenders, connectors and agents, all in one glance.', async () => { await s.point(text('Devices checking in')); await s.point(text('Agents up to date')); }),
        say('Underneath, the customers who need help most are first.', () => s.scroll(300)),
        say('You can filter by platform, or switch from cards to a table.', async () => { await s.point(button('Table')); await s.click(button('Table')); }),
        say('Open any customer from here to see their jobs.', () => s.point(text('Tailwind Traders'))),
        say('Consultancy implementations follows the open projects from Sync.', () => s.click(sub('Consultancy implementations'))),
        say("Each one shows who's on it, how far it has got, and what comes next.", () => s.point(page.locator('.irow', { hasText: story.implementation }))),
        say('Problems are written beside them, like a consultant who has left.', () => s.point(text('Needs a new consultant: has left'))),
        say('Or a project that may run out of time.', () => s.point(text(/May run out of time/))),
      ],
    },
    {
      id: 'journey', chapter: 'journey', title: 'Customer Journey and other teams', open: goto('team/cjt/cj'),
      beats: [
        say("Customer Journey shows where everyone is, from being set up to renewing.", async () => { await s.point(text('First 90 days')); await s.point(text('Renewing')); }),
        say("Today's calls sit at the top, marked good to call, or prepare first.", () => s.point(text('Prepare first'))),
        say('Each card says when the next call is, and who has it now.', () => s.point(text('Fabrikam Bank'))),
        say('Pick one person, and you see only their customers.', () => s.point(button(/Taylor/))),
        say('QBR dates shows when each customer is due a review.', () => s.click(button('QBR dates'))),
        say('Renewals puts the closest ones first, so there are no surprises.', () => s.click(sub('Renewals'))),
        say('The chart shows when each customer has to decide.', () => s.point(text('When each customer has to decide'))),
        say('Delivery has the licence positions due before each renewal.', () => s.load(goto('team/deliv/pos'))),
        say('Each row shows the days left, and whether devices are checking in.', () => s.point(text('Adatum Borough Council'))),
        say("Intelligence has the service score: are they getting what they pay for?", () => s.load(goto('team/intel/svc'))),
        say("It stays empty until ORBIT reads licences, then it fills in by itself.", () => s.point(text(/read licences yet/))),
      ],
    },
    {
      id: 'monday', chapter: 'monday', title: 'Monday meeting', open: goto('home'),
      beats: [
        say('For Mondays, ORBIT builds the team meeting for you.', () => s.click(sub('Monday meeting'))),
        say('It counts who needs help, what is booked, and which projects are open.', async () => { await s.point(text('need help')); await s.point(text('booked this week')); }),
        say('Start the meeting, and step through the slides.', () => s.click(button('Start the meeting'))),
        say('The slides come straight from Sync and ORBIT, so nobody has to make them.', () => s.click(button('Next'))),
        say('Talk through each one, then move on.', () => s.click(button('Next'))),
        say('Anyone can ask for help, and it goes on the first slides.', async () => { await s.press('Escape'); await s.point(button('Ask for help')); }),
        say("Jobs you agree stay with their owner until they're ticked off.", () => s.point(text('Jobs from the meeting'))),
      ],
    },
    {
      id: 'present', chapter: 'present', title: 'Present and review packs', open: goto('home'),
      beats: [
        say('To show a customer where they stand, press Ctrl+K.', () => s.press('Control+k')),
        say('Then type Present to, and their name.', async () => { await s.type(`Present to ${story.presentTo}`); await s.press('Enter'); }),
        say('These slides are made for the customer. There are no scores, just what matters.', () => s.point(page.getByText('Where you are today').last())),
        say("Next comes what you'll do together.", () => s.click(button('Next'))),
        say('And then where that gets them.', () => s.click(button('Next'))),
        say("Save the review pack, and there's a record of what you showed.", () => s.click(button('Save review pack'))),
        say('You can print it, save it as a PDF, or send it on.', () => s.scroll(500)),
      ],
    },
    {
      id: 'help', chapter: 'help', title: 'Help, and back to Sync', open: goto('home'),
      beats: [
        say('Help explains how ORBIT works, and how the scores are made up.', async () => { await s.click(menu('Help')); await s.click(button('How scores work')); }),
        say('Five checks make up the score, adding up to a hundred.', () => s.point(text('How the score is made up'))),
        say('How ORBIT works is a short tour of the whole thing.', () => s.click(button('How ORBIT works'))),
        say("If you're stuck after that, ask your team lead.", () => s.scroll(300)),
        say('When you want Sync again, just use the logo.', async () => { await s.click(page.locator('.side summary.logo')); await s.point(page.getByRole('menuitem', { name: /Sync/ })); }),
        say("Click, and you're back, still signed in.", () => s.click(page.getByRole('menuitem', { name: /Sync/ }))),
      ],
    },
    {
      id: 'goodbye', chapter: 'help', title: 'Goodbye', card: closingCard('ORBIT'),
      beats: [say("That's ORBIT. Thanks for watching.")],
    },
  ];
}
