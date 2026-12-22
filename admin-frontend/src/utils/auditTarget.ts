const LABELS: Record<string, string> = {
  'shared.local_credentials': 'Sign-in',
  'shared.users': 'User',
  'shared.accounts': 'Customer',
  'shared.contacts': 'Contact',
  'shared.cases': 'Case',
  'shared.api_clients': 'API client',
  'samsync.documents': 'Document',
};

export const auditTarget = (i: { entitySchema: string; entityTable: string }) => {
  const raw = `${i.entitySchema}.${i.entityTable}`;
  return LABELS[raw] ?? raw;
};
