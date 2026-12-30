/** Issue #678: what each key setting is for, in plain English. [name, help]. Change the text when what the setting drives changes. */
export const HELP = {
  pollInterval: ['Polling Interval', 'How often Sync reads this data set, in minutes. 60 is hourly and 1440 is daily.'],
  circuit: ['the circuit breaker', 'After 5 failed reads in a row the circuit opens and Sync stops reading for 30 minutes. Try again, on the connection, lets it try now.'],
  dataSets: ['a data set', 'One kind of record read from a platform, such as cases or contacts. Each has its own schedule and can be switched off on its own.'],
  maxRuns: ['Most runs in an hour', 'A safety limit, whatever starts the rule, so a busy trigger cannot flood people with alerts or changes.'],
  retention: ['Retention', 'How long records are kept before the nightly job anonymises or deletes them. Nothing changes until you switch a period on and save.'],
  aiSpend: ['the daily AI spend limit', 'The most all AI features together may cost in a day, estimated in pounds. When it is reached, AI pauses until tomorrow.'],
  dataMode: ['data mode', 'Demo, the default, shows made-up customers from a separate database to everyone in Sync and ORBIT. Live shows real ones and needs the unlock password. Five wrong tries stop tries for 15 minutes. Forgotten password: a database admin deletes the row in platform.live_lock, and any Admin then sets a new one.'],
} satisfies Record<string, [string, string]>;

export type HelpKey = keyof typeof HELP;
