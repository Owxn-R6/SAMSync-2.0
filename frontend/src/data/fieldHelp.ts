/** Issue #678: what each key field is for, in plain English. [name, help]. Change the text when what the field drives changes. */
export const HELP = {
  samSupport: ['SAM Support', 'The Sync user who owns this customer. Escalations, automation alerts and the weekly digest go to them, and playbook tasks with nobody else to take them.'],
  analyst: ['Analyst Aligned', 'The Intelligence Analyst for this customer. Their daily digest includes its meetings and renewal follow-ups, and playbook tasks for the analyst go to them.'],
  l3: ['L3 Escalation', 'Who to go to when a case needs third-line help. Playbook tasks for L3 go to them, and their daily digest includes its meetings and renewal follow-ups.'],
  cjtContact: ['CJT Contact', 'The Customer Journey contact for this customer. It is set in ORBIT, and playbook tasks for CJT go to them.'],
  accountManager: ['Account Manager', 'The Softcat account manager. ServiceNow fills it in until someone sets it by hand. A name matching a Sync user puts the customer in their daily digest.'],
  itxm: ['ITXM Specialist', 'The ITXM specialist for this customer. Their daily digest includes its meetings and renewal follow-ups.'],
  managedServiceType: ['Managed Service Type', "Follows the customer's SAM Intelligence product: add or end it on the Products tab. It does not change response limits: SLA Policy does that."],
  slaPolicy: ['SLA Policy', 'How long an open ServiceNow case can go without a response before it is escalated. Only for managed service customers; otherwise the standard limits apply.'],
  renewalDate: ['Renewal Date', "When the current contract ends. The nightly renewal job sets it to the next end date from the customer's renewals, if there are any."],
  dataPrivacy: ['Data Privacy', "Admins only. Legal hold stops the retention schedule and anonymising for this customer. Anonymising removes people's details for good."],
  contractEnd: ['End Date', "When this contract ends. The earliest end date still running becomes the customer's Renewal Date, and drives renewal reminders and the forecast."],
  renewalValue: ['Renewal Value', "What the renewal is worth. The renewal forecast weights it by ORBIT's health band. Only finance roles see it."],
  priority: ['Priority', 'P1 is the most urgent. It sets how long the case can go without a response before it is escalated; HOT customers have their own limits.'],
  raisedVia: ['Raised via', 'Where the case started: Sync, ORBIT, ServiceNow (by the customer or our team) or a vendor.'],
  vendorCase: ['Vendor Case', 'A case raised with a vendor such as Flexera. It is never sent to ServiceNow and is left out of response escalations.'],
  snowState: ['State', 'Where the case is up to. For a case from ServiceNow or Flexera the sync keeps this up to date, so it cannot be changed here.'],
  snowAssignee: ['Assigned User', 'Who is working on the case, and who is told if it escalates. For a ServiceNow case, change it in ServiceNow.'],
  bookedDate: ['Project Booked Date', 'The day the work is booked for. A project still open after this date can be picked up by automation rules.'],
  projectCjt: ['CJT', "The person in our Customer Journey team who manages this project. It isn't the customer's CJT Contact."],
  projectHours: ['Total Time Required (Hours)', 'The estimate for the whole project. The contract hours card on the customer page shows it beside the time logged.'],
  projectStatus: ['Consultancy Status', 'How far the project has got. Set it to Completed when the work is finished and signed off.'],
  taskFields: ['task status, booked date and hours', 'Booked date: the day the task is due. The daily digest lists it on that day; the weekly digest until the status is Completed. Hours: your estimate, compared with time logged.'],
} satisfies Record<string, [string, string]>;

export type HelpKey = keyof typeof HELP;
