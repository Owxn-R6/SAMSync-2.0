// The Sync video, scene by scene: what is said, and what happens while it is said.
// KEEP IN STEP: docs/tutorials/sync-quick-start.md
import { closingCard, openingCard } from './cards.mjs';
import { story } from './story.mjs';

export default function ({ studio: s, url, signedIn: page }) {
  const goto = (path) => () => page.goto(url + path);
  const say = (words, run) => ({ say: words, do: run });
  const side = (name) => page.locator('aside[aria-label="Sidebar"]').getByRole('link', { name, exact: true });
  const tab = (name) => page.locator('.tab-btn', { hasText: name }).first();
  const main = (words) => page.locator('main').getByText(words).first();
  const button = (name) => page.getByRole('button', { name }).first();
  const link = (name) => page.locator('main').getByRole('link', { name }).first();
  const heading = (name) => page.getByRole('heading', { name }).first();
  const card = (name) => heading(name).locator('xpath=ancestor::*[contains(@class,"card")][1]');
  const dialog = () => page.getByRole('dialog').first();

  // A customer's page, reached the way a person would, before the scene starts
  const customer = (name) => async () => {
    await page.goto(`${url}/accounts`); await s.ready();
    await page.getByRole('link', { name, exact: true }).first().click();
  };
  // The list shows a project's name without its customer's
  const project = async ({ find, name }) => {
    await s.click(page.getByPlaceholder('Search projects'));
    await page.keyboard.press('Control+a');
    await s.type(find);
    await s.click(link(name));
  };
  const server = async (name) => {
    await s.click(page.getByRole('button', { name, exact: true }).or(page.getByRole('link', { name, exact: true })).first());
  };
  const closeServer = () => s.press('Escape');
  const document = async (name) => { await s.click(side('Documents')); await s.click(link(name)); };
  const preview = async () => { await s.click(button('Preview A4')); await s.scroll(600); };

  return [
    {
      id: 'welcome', chapter: 'home', title: 'Welcome', card: openingCard('Sync'),
      beats: [say("Hello, and welcome to Sync. Let's take a look around.")],
    },
    {
      id: 'home', chapter: 'home', title: 'Home and finding things', open: goto('/'),
      beats: [
        say('This is your home page. Sync gathers what needs you, right at the top.', () => s.point(card('My work'))),
        say('Overdue, due today and coming soon, so nothing slips past you.', async () => { await s.point(main(/^Today/)); await s.point(main(/^Soon/)); }),
        say("Switch to Team, and you see everyone's numbers.", async () => { await s.click(button('Team')); await s.point(main('Active projects')); await s.click(button('Mine')); }),
        say('The bell tells you when a case or a task comes your way.', () => s.click(button(/notification/i))),
        say('To find anything, press Ctrl+K and start typing.', async () => { await s.press('Escape'); await s.press('Control+k'); await s.type('Proseware'); }),
        say('Customers, cases, projects and documents, all in one search.', async () => { await s.wait(1.2); await s.press('Escape'); await s.point(side('Customers')); }),
      ],
    },
    {
      id: 'customers', chapter: 'customers', title: 'Customer management', open: goto('/accounts'),
      beats: [
        say("Let's start with a customer. Here they all are, with renewal dates and health.", async () => { await s.point(page.getByRole('columnheader', { name: 'Renewal Date' })); await s.point(page.getByRole('columnheader', { name: 'Health' })); }),
        say('Search or filter, and save the view you use most.', async () => { await s.click(page.getByPlaceholder(/Search customers/)); await s.type(story.main); await s.point(button('Save view')); }),
        say('Open one, and everything we know about them is on one page.', () => s.click(link(story.main))),
        say('At the top is the health of their service, worked out by ORBIT.', () => s.point(main(/Technical health/i))),
        say('Below are their platforms, their contacts and our notes.', async () => { await s.scroll(430); await s.point(heading(/Contacts/)); await s.point(heading(/Notes/)); }),
        say('Calls, meetings and visits are logged, so the whole team can see them.', () => s.point(heading(/Activities/))),
        say('Survey scores show how they feel about us.', () => s.point(heading(/NPS and CSAT/))),
        say('The Products tab shows what they have, and which renewal covers it.', () => s.click(tab('Products'))),
        say('And the Timeline tells their story, in date order.', async () => { await s.click(tab('Timeline')); await s.scroll(300); }),
      ],
    },
    {
      id: 'hot', chapter: 'hot', title: 'HOT customers', open: goto('/hot'),
      beats: [
        say("Sometimes a customer needs extra care. We call them HOT, and they're listed here.", () => s.point(heading('HOT Customers'))),
        say('The most urgent come first, each with the reason and their open cases.', async () => { await s.point(main(story.hotReason)); await s.point(link(story.hotCase)); }),
        say('Open one, and the HOT tab shows how serious it was, and when.', async () => { await s.click(link(story.hot)); await s.click(tab('HOT')); }),
        say('The notes tell the story, and show it coming down from red to amber.', async () => { await s.click(tab('Summary')); await s.scroll(500); await s.point(heading(/Notes/)); }),
        say('A recovery playbook on the Plan tab keeps everyone on the next step.', async () => { await s.click(tab('Plan')); await s.point(heading('Playbooks')); await s.point(main('Recovery')); }),
      ],
    },
    {
      id: 'hot-add', chapter: 'hot', title: 'Marking a customer HOT', open: customer(story.turnsHot),
      beats: [
        say('To mark a customer HOT, open their page and tick this box.', () => s.click(page.getByRole('checkbox', { name: 'Is HOT Customer' }))),
        say('Say why in a sentence, so that everyone understands.', async () => { await s.click(page.locator('#hot-change-text')); await s.type('Health is red and the renewal is close'); }),
        say('Save it, and they join the list straight away.', async () => { await s.click(button('Make HOT')); await s.point(tab('HOT')); }),
      ],
    },
    {
      id: 'cases', chapter: 'cases', title: 'Case management', open: goto('/cases'),
      beats: [
        say('Support work lives in Cases. Tick Mine to see just your own.', () => s.click(page.getByRole('checkbox', { name: 'Mine' }))),
        say("Search by number, customer, or what it's about.", async () => { await s.click(page.getByPlaceholder(/Search cases/)); await s.type(story.problemCase.customer); }),
        say('Open one, and you have the whole story on one page.', () => s.click(link(story.problemCase.number))),
        say('The conversation is all here, from the first call to the latest update.', async () => { await s.scroll(650); await s.point(heading('Notes')); await s.scroll(250); }),
        say('When several customers hit the same thing, we link their cases into a problem.', async () => { await s.scroll(-2500); await s.click(link(/Part of problem/)); }),
        say('The problem keeps the root cause, the workaround and everyone it affects.', async () => { await s.point(main('Root cause')); await s.point(main('Workaround')); await s.point(heading('Affected customers')); }),
      ],
    },
    {
      id: 'projects', chapter: 'projects', title: 'Project management', open: goto('/consultancy'),
      beats: [
        say('Now, projects. Lamna Healthcare is a new customer, being set up.', () => project(story.project)),
        say('It all starts with the statement of work: what they agreed to, and when.', async () => { await s.click(tab('SOW')); await s.point(heading('Who agreed it, and when')); }),
        say('From that, Sync builds the tasks for you, in order.', () => s.click(tab('Tasks'))),
        say('Each one has planned hours, and you note the time it really took.', async () => { await s.point(page.getByRole('columnheader', { name: 'Planned' })); await s.point(page.getByRole('columnheader', { name: 'Time taken' })); }),
        say('If a project looks like running over the time that was planned, Sync warns you.', async () => { await s.click(side('Consultancy')); await project(story.outOfTime); await s.point(main(/May run out of time/)); }),
        say('And if the consultant on a project has left, it asks for a new one.', async () => { await s.click(side('Consultancy')); await project(story.leftProject); await s.point(main(/Needs a new consultant/)); }),
      ],
    },
    {
      id: 'qbr', chapter: 'qbr', title: 'Reviews and renewals', open: async () => { await customer(story.main)(); await s.ready(); await tab('Renewals').click(); },
      beats: [
        say("Next, renewals. Proseware's is coming up, and they've said they're staying.", async () => { await s.scroll(300); await s.point(main('Staying')); }),
        say('Sync shows the date they must decide by, and what happens next.', async () => { await s.point(main(/Must decide by/)); await s.point(main(/Send the three year quote/)); }),
        say('The Plan tab holds our goals for them, each with an owner.', async () => { await s.click(tab('Plan')); await s.point(heading(/Account plan/)); }),
        say('A playbook lays out the steps to get ready for the renewal.', async () => { await s.scroll(250); await s.point(main('Renewal prep')); }),
        say('One click makes the QBR pack, as a PDF, ready to share.', async () => { await s.scroll(-600); await s.click(button('QBR pack (PDF)')); }),
        say("Vendor audits are tracked too. Let's look at one, for Contoso.", async () => { await s.click(side('Customers')); await s.click(link(story.audit)); await s.click(tab('Plan')); }),
        say("Their Oracle audit has every date in one place.", async () => { await s.point(heading(/Vendor audits/)); await s.scroll(600); }),
        say('The calendar puts reviews, renewals and project work side by side.', async () => { await s.click(side('Calendar')); await s.click(button('3 Months')); }),
        say('Turn kinds of event off, to leave just the ones you want.', async () => { await s.click(button('Tasks')); await s.click(button('Consultancy')); }),
        say("And the renewals report shows what's coming, across every customer.", async () => { await s.click(page.locator('button[title="Insights"]')); await s.click(side('Reporting')); }),
        say('Open vendor audits are listed here as well.', async () => { await s.scroll(350); await s.point(main(/Open vendor audits/)); }),
      ],
    },
    {
      id: 'service', chapter: 'service', title: 'Service and service health', open: customer(story.redServer),
      beats: [
        say("Now, our services. Caledonia's page warns that their licence server needs help.", () => s.point(main(/Hosted Server Health Alert/))),
        say('Open the server: a service has stopped, and files are queuing up.', async () => { await s.click(page.getByRole('button', { name: /View server/ }).or(page.getByRole('link', { name: /View server/ })).first()); await s.point(dialog().getByText(/^Alerts/).first()); }),
        say('Thirty days of history shows how hard the server has been working.', async () => { const past = dialog().getByText(/Last 30 days/).first(); await s.point(past); }),
        say('Estate Health shows every server we look after, in one place.', () => s.load(() => page.goto(`${url}/estate-health`))),
        say('Green is fine, amber wants a look, and red needs you now.', async () => { await s.scroll(430); await s.point(heading('Hosted Server Health RAG')); }),
        say('This amber one has a disk filling up, so we can act early.', () => server(story.servers.amber)),
        say("And this one's healthy, with plenty of room.", async () => { await closeServer(); await server(story.servers.healthy); }),
        say('Snow Atlas customers are here too, with how many devices are reporting.', async () => { await closeServer(); await s.click(tab('Snow Atlas Cloud')); await s.scroll(400); }),
      ],
    },
    {
      id: 'documents', chapter: 'documents', title: 'Document generation', open: goto('/documents'),
      beats: [
        say('Finally, documents: health checks, build sheets and statements of work.', () => s.point(heading('All Documents'))),
        say('Choose New Document, and then pick the template you want to use.', async () => {
          await s.click(button('New Document'));
          await s.click(page.locator('#new-doc-template')); await s.click(page.getByRole('option', { name: 'Statement of Work (Statement of Work)' }));
        }),
        say('Then the customer, and the name and project fill themselves in.', async () => {
          await s.click(page.locator('#new-doc-customer')); await s.type(story.sow); await s.click(page.getByRole('option', { name: new RegExp(story.sow) }).first());
        }),
        say('Create it, and fill in the parts that only you know.', async () => { await s.click(button('Create Document')); await s.click(tab('Sign-Off')); }),
        say("Add the work you'll be doing, in plain words, just as you'd say it.", async () => { await s.click(page.locator('main textarea').last()); await s.type('Set up Snow Atlas and connect Entra ID.'); }),
        say('Save it, then preview it, just as it will look on paper.', async () => { await s.click(page.getByRole('button', { name: 'Save', exact: true })); await s.click(button('Preview A4')); }),
        say("When you're happy with it, make the PDF.", async () => { await s.scroll(700); await s.scroll(-2000); await s.click(button('Generate Draft PDF')); }),
        say("Finished documents are kept here too. Let's open a health check.", () => document(story.healthcheck)),
        say('Here it is, just as the customer will read it.', preview),
        say('A build sheet works the same way, so here is one of those.', async () => { await s.scroll(-2000); await document(story.buildsheet); }),
        say('It records how their platform is set up.', preview),
        say('Before a document goes out, a colleague can review it for you.', async () => { await s.scroll(-2000); await s.point(button('Submit latest version for review')); }),
      ],
    },
    {
      id: 'to-orbit', chapter: 'orbit', title: 'Over to ORBIT', open: goto('/'),
      beats: [
        say('If you get stuck, Help has short guides to everyday jobs.', () => s.point(side('Help'))),
        say('ORBIT sits alongside Sync. Switch to it from the logo.', async () => { await s.click(button(/Switch platform/)); await s.point(page.getByRole('menuitem', { name: /ORBIT/i })); }),
        say('It has the same sign-in and the same customers.', () => s.click(page.getByRole('menuitem', { name: /ORBIT/i }))),
      ],
    },
    {
      id: 'goodbye', chapter: 'orbit', title: 'Goodbye', card: closingCard('Sync'),
      beats: [say("That's Sync. Thanks for watching.")],
    },
  ];
}
