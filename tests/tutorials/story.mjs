// Who plays which part in the videos (the six stories are in docs/demo-guide.md). Change a customer here and the scenes
// follow; the words that name one are in the scene files (search for the name).
export const story = {
  // The customer the tour looks round, and whose renewal and documents are shown: healthy, near renewal
  main: 'Proseware University',
  // HOT and being recovered: the reason and case the HOT page shows
  hot: 'Blue Yonder Airlines',
  hotReason: /Inventory gaps after the data centre move/,
  hotCase: 'CSDEMO00061',
  // Gets marked HOT on screen, so must not be HOT already
  turnsHot: 'Tailwind Traders',
  // A case with a conversation, that is part of a problem
  problemCase: { number: 'CSDEMO00011', customer: 'Contoso' },
  // Projects as the list names them, each with what to type to find it
  project: { find: 'Lamna', name: 'Snow Atlas onboarding' },
  outOfTime: { find: 'Alpine', name: 'Licence manager rebuild' },
  leftProject: { find: 'Northwind', name: 'Azure implementation' },
  audit: 'Contoso Pharma',
  // The customer with the red server, and the servers on Estate Health
  redServer: 'Caledonia Health Group',
  servers: { amber: 'DEMO-SLM-02', healthy: 'DEMO-SLM-03' },
  // Gets a new statement of work on screen
  sow: 'Proseware',
  // Finished documents
  healthcheck: 'Proseware University annual healthcheck',
  buildsheet: 'Fabrikam Water Services build sheet',
  // ORBIT (its video is on hold): a customer with a low score, one to present to, and a row in the implementations list
  struggling: 'Tailwind Traders',
  presentTo: 'Contoso Pharma',
  implementation: 'Proseware University',
};
