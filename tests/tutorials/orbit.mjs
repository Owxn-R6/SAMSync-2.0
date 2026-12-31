// The ORBIT video, scene by scene: what is said, and what happens while it is said.
// KEEP IN STEP: docs/tutorials/orbit-quick-start.md
import { closingCard, openingCard } from './cards.mjs';
import { story } from './story.mjs';

export default function ({ studio: s, url, signedIn: page }) {
  const goto = (hash) => () => page.goto(`${url}#/${hash}`);
  const say = (words, run) => ({ say: words, do: run });
  const side = () => page.locator('.side');
  const menu = (title) => side().locator(`button[title="${title}"]`);
  const sub = (name) => side().locator('.subnav button', { hasText: name });
  const text = (words) => page.locator('.page').getByText(words).first();
  const button = (name) => page.getByRole('button', { name }).first();
  const tab = (name) => page.getByRole('tab', { name });
  const box = () => page.locator('.page input, .page textarea').first();

  return [
    {
      id: 'welcome', chapter: 'home', title: 'Welcome', card: openingCard('ORBIT'),
      beats: [say("Hello, and welcome to Orbit. This is where we see how healthy each customer's service is.")],
    },
    {
      id: 'home', chapter: 'home', title: 'Home and My day', open: goto('home'),
      beats: [
        say("You're already signed in, from Sync. Home is just the time, and a search box.", () => s.point(box())),
        say('Ask it anything, like which customers are hot.', async () => { await s.click(box()); await s.type('Which customers are HOT?'); }),
        say('My day puts your most urgent job first.', async () => { await s.press('Escape'); await s.click(menu('My day')); }),
        say("Then today's calls, and what has changed since yesterday.", async () => { await s.point(text(/Session, today/)); await s.scroll(300); }),
      ],
    },
    {
      id: 'customer', chapter: 'customer', title: 'A customer and their health score', open: goto('customers'),
      beats: [
        say('Customers lists yours, and the hot ones have a page of their own.', async () => { await s.point(menu('Customers')); await s.click(button(/^Everyone/)); }),
        say("Let's open Tailwind Traders. Twenty one out of a hundred, so they need our help.", () => s.click(text(story.struggling))),
        say('What to fix lists the jobs, with the biggest gain first.', () => s.point(text('What to fix'))),
        say("Tick a job, and you'll see what it's worth to the score.", async () => { await s.click(page.locator('.page').getByRole('checkbox').first()); await s.point(text('With our help')); }),
        say('You can raise a case straight from here, and the team picks it up.', () => s.point(button('Raise case'))),
        say("Over time shows how they've changed.", () => s.click(tab('Over time'))),
        say('Every team shows what each team knows about them.', async () => { await s.click(tab('Every team')); await s.scroll(300); }),
        say('And People tells you who to talk to.', async () => { await s.scroll(-600); await s.click(tab('People')); }),
      ],
    },
    {
      id: 'implementations', chapter: 'implementations', title: 'Consultancy implementations', open: goto('team/tech/todo'),
      beats: [
        say('Consultancy implementations lists the open projects from Sync, closest to finishing first.', () => s.click(sub('Consultancy implementations'))),
        say("Each one shows who's on it, how far it has got, and what comes next.", () => s.point(page.locator('.irow', { hasText: story.implementation }))),
        say('Problems are written right beside them, like a consultant who has left.', () => s.point(text('Needs a new consultant: has left'))),
        say('Or a project that may run out of time.', () => s.point(text(/May run out of time/))),
      ],
    },
    {
      id: 'present', chapter: 'present', title: 'Review pack and Present', open: goto('home'),
      beats: [
        say('To show a customer where they stand, search Present to, and their name.', async () => { await s.press('Control+k'); await s.type(`Present to ${story.presentTo}`); await s.press('Enter'); }),
        say('These slides are made for them. No scores, just what matters.', () => s.point(text('Where you are today'))),
        say("What you'll do together,", () => s.click(button('Next'))),
        say('and where that gets them.', () => s.click(button('Next'))),
        say("Save the review pack, and there's a record of what you showed.", () => s.click(button('Save review pack'))),
      ],
    },
    {
      id: 'monday', chapter: 'monday', title: 'Monday meeting', open: goto('home'),
      beats: [
        say('For Mondays, Orbit builds the team meeting for you.', () => s.click(sub('Monday meeting'))),
        say('Start the meeting, and step through the slides.', () => s.click(button('Start the meeting'))),
        say("Who needs help, what's overdue, and what went well.", async () => { await s.click(button('Next')); await s.wait(0.6); await s.click(button('Next')); }),
        say("Jobs you agree stay with their owner, until they're ticked off.", async () => { await s.press('Escape'); await s.point(text('Jobs from the meeting')); }),
      ],
    },
    {
      id: 'help', chapter: 'help', title: 'Help, and back to Sync', open: goto('home'),
      beats: [
        say('Help explains how Orbit works, and how the scores are made up.', async () => { await s.click(menu('Help')); await s.click(button('How scores work')); }),
        say("And What's new tells you what has changed.", () => s.click(button("What's new"))),
        say('When you want Sync again, just use the logo.', async () => { await s.click(page.locator('.side summary.logo')); await s.point(page.getByRole('menuitem', { name: /Sync/ })); }),
        say("Click, and you're back, still signed in.", () => s.click(page.getByRole('menuitem', { name: /Sync/ }))),
      ],
    },
    {
      id: 'goodbye', chapter: 'help', title: 'Goodbye', card: closingCard('ORBIT'),
      beats: [say("That's Orbit. If you're stuck, open Help, or ask your team lead. Thanks for watching.")],
    },
  ];
}
