// #469: the app key stays 'samsync' (stored and sent to the API); only the name people read is Sync.
export const appLabel = (app: string) => (app === 'samsync' ? 'Sync' : app);
