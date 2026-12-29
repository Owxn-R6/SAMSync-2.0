import { allPlatforms, isOnSpe } from '../data/accountFieldOptions';
import { customerPlatforms } from '../data/productPlatforms';
import { fetchWithFallback, postBlob } from '../api/client';
import type {
  Account,
  EstateHealthResponse,
  EstateSpeEnvironmentSummary,
  HealthStatus,
  MasterServer,
  RoleName,
  ServerImpactedAccount,
} from '../types';

export const SPE_ENVIRONMENTS = ['2', '3', '4', '5'] as const;

export function ragBadgeClass(rag?: HealthStatus | null): string {
  switch (rag) {
    case 'Red':
      return 'badge-red';
    case 'Amber':
      return 'badge-amber';
    case 'Green':
      return 'badge-green';
    default:
      return 'badge-gray';
  }
}

export function formatCheckInAge(iso?: string | null, nowMs = Date.now()): { text: string; state: 'Live' | 'Stale' | 'Offline' | null } {
  if (!iso) return { text: 'No check-in', state: null };
  const parsed = Date.parse(iso);
  if (Number.isNaN(parsed)) return { text: 'No check-in', state: null };
  const ageMin = Math.max(0, Math.floor((nowMs - parsed) / 60_000));
  const label = ageMin < 1 ? 'Just now' : ageMin < 60 ? `${ageMin}m ago` : `${Math.floor(ageMin / 60)}h ago`;
  if (ageMin > 30) return { text: label, state: 'Offline' };
  if (ageMin > 15) return { text: label, state: 'Stale' };
  return { text: label, state: 'Live' };
}

export function worstRag(...rags: (HealthStatus | null | undefined)[]): HealthStatus {
  if (rags.some((r) => r === 'Red')) return 'Red';
  if (rags.some((r) => r === 'Amber')) return 'Amber';
  return 'Green';
}

export function serversForAccount(
  servers: MasterServer[],
  account: Pick<Account, 'id' | 'platform' | 'platformLocation' | 'platforms'>
): MasterServer[] {
  return servers.filter(
    (s) =>
      s.accountId === account.id ||
      (s.impactedAccounts?.some((i) => i.id === account.id) ?? false) ||
      (s.linkedAccountIds?.includes(account.id) ?? false) ||
      (s.hostingType === 'SPE' &&
        Boolean(s.speEnvironment) &&
        isOnSpe(account, s.speEnvironment ?? ''))
  );
}

export type Severity = 'Red' | 'Amber';

export interface ServerAlert {
  severity: Severity;
  /** What is wrong, in plain words. */
  what: string;
  where: string;
  /** The one-line form used in tables and matched to the API's activeIssues. */
  issue: string;
  /** Sync doesn't record when a problem started, so this is the best time the check-in gives us (null if none). */
  at: string | null;
  atLabel: 'Last check-in' | 'Oldest file from' | 'Seen at check-in' | 'Start time not recorded';
}

// KEEP IN STEP: the thresholds and wording below with ServerMonitorRules.cs (Evaluate and DescribeIssues)
export function serviceRag(status: string): HealthStatus {
  const s = status.trim().toLowerCase();
  if (s === 'running') return 'Green';
  return s === 'startpending' || s === 'stoppending' ? 'Amber' : 'Red';
}

export function loadRag(pct: number): HealthStatus {
  return pct >= 95 ? 'Red' : pct >= 85 ? 'Amber' : 'Green';
}

export function diskRag(d: { totalGb: number; freeGb: number }): HealthStatus {
  if (d.totalGb <= 0) return 'Green';
  const freePct = (d.freeGb * 100) / d.totalGb;
  return freePct <= 10 ? 'Red' : freePct <= 15 ? 'Amber' : 'Green';
}

/** Every open alert on a server, worked out from what its monitor last sent and its RAG fields. */
export function serverAlerts(server: MasterServer, nowMs = Date.now()): ServerAlert[] {
  const alerts: ServerAlert[] = [];
  const seen = server.lastTelemetryAt ?? null;
  const add = (
    severity: Severity,
    what: string,
    where: string,
    issue: string,
    at: string | null = seen,
    atLabel: ServerAlert['atLabel'] = 'Seen at check-in',
  ) => alerts.push({ severity, what, where, issue, at, atLabel: at ? atLabel : 'Start time not recorded' });

  const checkIn = formatCheckInAge(server.lastTelemetryAt, nowMs);
  if (checkIn.state === 'Offline') {
    add('Red', 'The monitor has stopped checking in', 'Monitor', `Monitor offline (${checkIn.text})`, seen, 'Last check-in');
  } else if (checkIn.state === 'Stale') {
    add('Amber', 'The monitor is late checking in', 'Monitor', `Monitor check-in stale (${checkIn.text})`, seen, 'Last check-in');
  }

  for (const svc of server.services ?? []) {
    const rag = serviceRag(svc.status);
    if (rag !== 'Green') {
      add(rag as Severity, `Windows service is ${svc.status}`, svc.serviceName, `Service ${svc.serviceName}: ${svc.status}`);
    }
  }

  for (const folder of server.folders ?? []) {
    if (folder.status !== 'Red' && folder.status !== 'Amber') continue;
    const kind = folder.isErrorFolder ? 'Error' : 'Queue';
    const age = folder.oldestFileAgeMinutes;
    const from = age != null && seen ? new Date(Date.parse(seen) - age * 60_000).toISOString() : null;
    add(
      folder.status,
      `${kind} folder has ${folder.fileCount} files${age != null ? `, the oldest ${age} minutes old` : ''}`,
      folder.path,
      `${kind} folder ${folder.path}: ${folder.fileCount} files (${folder.status})`,
      from ?? seen,
      from ? 'Oldest file from' : 'Seen at check-in',
    );
  }

  const db = server.database;
  if (db) {
    if (!db.reachable) {
      add(
        'Red',
        db.error ? `The database could not be reached: ${db.error}` : 'The database could not be reached',
        'SQL probe',
        db.error ? `Database probe unreachable: ${db.error}` : 'Database probe unreachable',
      );
    } else {
      for (const d of db.databases ?? []) {
        if (d.state.toUpperCase() !== 'ONLINE') add('Red', `Database is ${d.state}`, d.name, `Database ${d.name}: ${d.state}`);
      }
      if ((db.latencyMs ?? 0) >= 1000) {
        add('Amber', `The database is slow to answer (${db.latencyMs} ms)`, 'SQL probe', `Database latency ${db.latencyMs} ms`);
      }
    }
  }

  if (server.lastTelemetryAt || server.cpuUsagePercent > 0 || server.ramUsageGb > 0) {
    const cpu = loadRag(server.cpuUsagePercent);
    if (cpu !== 'Green') {
      add(cpu as Severity, `CPU is at ${server.cpuUsagePercent}%`, 'CPU', `High CPU usage (${server.cpuUsagePercent}%)`);
    }
    const ram = server.ramGb > 0 ? loadRag((server.ramUsageGb / server.ramGb) * 100) : 'Green';
    if (ram !== 'Green') {
      const used = `${server.ramUsageGb}/${server.ramGb} GB`;
      add(ram as Severity, `Memory is nearly full (${used} used)`, 'RAM', `High RAM usage (${used})`);
    }
    for (const d of server.drives ?? []) {
      const rag = diskRag(d);
      if (rag === 'Green') continue;
      add(
        rag as Severity,
        `Disk is nearly full (${d.freeGb} GB of ${d.totalGb} GB free)`,
        d.driveName,
        `Low disk space on ${d.driveName} (${d.freeGb} GB / ${d.totalGb} GB free)`,
      );
    }
  }

  for (const [label, rag, comment] of [
    ['Hardware spec', server.hardwareSpecStatus, server.hardwareSpecComment],
    ['Application version', server.applicationVersionStatus, server.applicationVersionComment],
  ] as const) {
    if (rag === 'Red' || rag === 'Amber') {
      add(rag, comment || `${label} is rated ${rag}`, label, `${label} RAG: ${rag}`, null);
    }
  }

  return alerts;
}

/** Worst first, then newest; alerts with no time go last within their severity. */
export function sortAlerts(alerts: ServerAlert[]): ServerAlert[] {
  const time = (a: ServerAlert) => (a.at ? Date.parse(a.at) || 0 : 0);
  return [...alerts].sort((a, b) => (a.severity === b.severity ? time(b) - time(a) : a.severity === 'Red' ? -1 : 1));
}

export function describeServerIssues(server: MasterServer, nowMs = Date.now()): string[] {
  if (server.activeIssues && server.activeIssues.length > 0) {
    return server.activeIssues;
  }
  return serverAlerts(server, nowMs).map((a) => a.issue);
}

export function worstServerStatus(server: MasterServer, nowMs = Date.now()): HealthStatus {
  const checkIn = formatCheckInAge(server.lastTelemetryAt, nowMs);
  const stalenessRag: HealthStatus | null =
    checkIn.state === 'Offline' ? 'Red' : checkIn.state === 'Stale' ? 'Amber' : null;
  const serviceRag: HealthStatus | null = server.services.some(
    (s) => s.status.toLowerCase() !== 'running'
  )
    ? 'Red'
    : null;
  return worstRag(
    server.monitorRag,
    stalenessRag,
    serviceRag,
    server.hardwareSpecStatus,
    server.applicationVersionStatus
  );
}

export function isServerAlerting(server: MasterServer, nowMs = Date.now()): boolean {
  return describeServerIssues(server, nowMs).length > 0 || worstServerStatus(server, nowMs) !== 'Green';
}

export function buildAgentConfigBundle(server: MasterServer, origin = window.location.origin) {
  const isSpe = server.hostingType === 'SPE';
  const defaultServices =
    server.services.length > 0
      ? server.services.map((s) => s.serviceName)
      : server.purpose === 'SLM'
        ? ['SnowLicenseManagerWeb', 'SnowLicenseManagerUpdateService', 'SnowLicenseManagerEventWarehouse']
        : server.purpose === 'Snow Inventory Server'
          ? ['SnowInventoryServer5']
          : server.purpose === 'Snow DB'
            ? ['MSSQLSERVER']
            : server.purpose === 'Snow Gateway'
              ? ['SnowGateway']
              : server.purpose === 'SIM'
                ? ['SnowIntegrationManager']
                : ['SnowExtender'];

  const defaultFolders =
    server.folders && server.folders.length > 0
      ? server.folders.map((f) => ({ path: f.path, isErrorFolder: f.isErrorFolder }))
      : server.purpose === 'SLM'
        ? [
            { path: 'C:\\Program Files\\Snow Software\\Snow License Manager\\Services\\DataUpdate\\Incoming', isErrorFolder: false },
            { path: 'C:\\Program Files\\Snow Software\\Snow License Manager\\Services\\DataUpdate\\Error', isErrorFolder: true },
          ]
        : server.purpose === 'Snow Inventory Server'
          ? [
              { path: 'C:\\ProgramData\\SnowSoftware\\Inventory\\Server\\Incoming', isErrorFolder: false },
              { path: 'C:\\ProgramData\\SnowSoftware\\Inventory\\Server\\Error', isErrorFolder: true },
            ]
          : [];

  return {
    schemaVersion: 1,
    monitor: {
      syncBaseUrl: origin,
      serverId: server.id || null,
      accountId: isSpe || !server.accountId ? null : server.accountId,
      serverName: server.serverName,
      purpose: server.purpose,
      hostingType: isSpe ? 'SPE' : 'Dedicated',
      speEnvironment: isSpe ? server.speEnvironment ?? null : null,
      intervalSeconds: 300,
      services: defaultServices,
      folders: defaultFolders,
      database: null,
    },
  };
}

export async function agentConfigJson(server: MasterServer, role: RoleName): Promise<string> {
  const fallback = buildAgentConfigBundle(server);
  const res = server.id
    ? await fetchWithFallback(`/servers/${encodeURIComponent(server.id)}/agent-config`, role, fallback)
    : { data: fallback, fromApi: false };
  return JSON.stringify(res.data, null, 2);
}

export async function downloadAgentConfig(server: MasterServer, role: RoleName): Promise<void> {
  const json = await agentConfigJson(server, role);
  const safeName = (server.serverName || 'server').replace(/[^a-zA-Z0-9._-]+/g, '-');
  const blob = new Blob([json], { type: 'application/json' });
  const url = URL.createObjectURL(blob);
  try {
    const a = document.createElement('a');
    a.href = url;
    a.download = `${safeName}-sync-monitor.json`;
    document.body.appendChild(a);
    a.click();
    a.remove();
  } finally {
    URL.revokeObjectURL(url);
  }
}

/** A new sign-in for this server's monitor, downloaded inside its setup file. There is no local fallback: only Sync can make one. */
export async function downloadMonitorSetup(serverId: string, serverName: string, role: RoleName): Promise<void> {
  const { blob, filename } = await postBlob(`/servers/${encodeURIComponent(serverId)}/monitor-setup`, role, {});
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = filename || `sync-monitor-${serverName.replace(/[^a-zA-Z0-9._-]+/g, '-')}.json`;
  document.body.appendChild(a);
  a.click();
  a.remove();
  URL.revokeObjectURL(url);
}

export function buildFallbackEstateHealth(servers: MasterServer[], accounts: Account[]): EstateHealthResponse {
  const activeAccounts = accounts.filter((a) => !a.isRetired);
  const hydratedServers = servers.map((s) => {
    const impactedMap = new Map<string, ServerImpactedAccount>();
    if (s.accountId) {
      const primary = activeAccounts.find((a) => a.id === s.accountId);
      if (primary) {
        impactedMap.set(primary.id, { id: primary.id, name: primary.name, isHotCustomer: primary.isHotCustomer });
      }
    }
    for (const imp of s.impactedAccounts ?? []) {
      impactedMap.set(imp.id, imp);
    }
    if (s.hostingType === 'SPE' && s.speEnvironment) {
      for (const a of activeAccounts) {
        if (isOnSpe(a, s.speEnvironment)) {
          impactedMap.set(a.id, { id: a.id, name: a.name, isHotCustomer: a.isHotCustomer });
        }
      }
    }
    return {
      ...s,
      hostingType: s.hostingType ?? 'Dedicated',
      impactedAccounts: [...impactedMap.values()].sort((a, b) => a.name.localeCompare(b.name)),
      activeIssues: describeServerIssues(s),
    };
  });

  const envSet = new Set<string>();
  for (const s of hydratedServers) {
    if (s.hostingType === 'SPE' && s.speEnvironment) envSet.add(s.speEnvironment);
  }
  for (const a of activeAccounts) {
    for (const p of allPlatforms(a)) {
      if (p.platform === 'SPE' && SPE_ENVIRONMENTS.includes(p.location as (typeof SPE_ENVIRONMENTS)[number])) envSet.add(p.location);
    }
  }

  const speEnvironments: EstateSpeEnvironmentSummary[] = [...envSet].sort().map((env) => {
    const envServers = hydratedServers.filter((s) => s.hostingType === 'SPE' && s.speEnvironment === env);
    const impactedMap = new Map<string, ServerImpactedAccount>();
    for (const a of activeAccounts.filter((x) => isOnSpe(x, env))) {
      impactedMap.set(a.id, { id: a.id, name: a.name, isHotCustomer: a.isHotCustomer });
    }
    for (const s of envServers) {
      for (const imp of s.impactedAccounts ?? []) impactedMap.set(imp.id, imp);
    }
    return {
      speEnvironment: env,
      worstRag: worstRag(...envServers.map((s) => worstServerStatus(s))),
      serverCount: envServers.length,
      customerCount: impactedMap.size,
      activeIssueCount: envServers.reduce((sum, s) => sum + (s.activeIssues?.length ?? 0), 0),
      servers: envServers.map((s) => s.serverName),
      impactedAccounts: [...impactedMap.values()].sort((a, b) => a.name.localeCompare(b.name)),
    };
  });

  const snowAtlasTenants = activeAccounts
    .filter((a) => customerPlatforms(a).includes('Snow Atlas'))
    .map((a) => ({
      accountId: a.id,
      accountName: a.name,
      platformLocation: allPlatforms(a).find((p) => p.platform === 'Snow Atlas')?.location ?? '',
      isHotCustomer: a.isHotCustomer,
      samSupportOwner: a.samSupportOwner,
      samSupportOwnerUserId: a.samSupportOwnerUserId ?? '',
      status: 'no-reading' as const,
      extenders: [],
      connectorCount: 0,
      failingConnectorCount: 0,
      connectorAlerts: [],
      readProblems: [],
      needsAttention: true,
      attentionReasons: ['No reading yet'],
    }));

  const snowSlmTenants = activeAccounts
    .flatMap((a) => {
      // The first SLM or SPE platform the customer has, which needn't be the main one
      const slm = allPlatforms(a).find((p) => ['slm', 'spe', 'snowslm', 'snow slm', 'slm / spe', 'snow license manager'].includes(p.platform.toLowerCase()));
      return slm ? [{ a, slm }] : [];
    })
    .map(({ a, slm }) => {
      const isSpe = slm.platform.toLowerCase() === 'spe';
      return {
        accountId: a.id,
        accountName: a.name,
        platform: slm.platform,
        platformLocation: slm.location,
        isHotCustomer: a.isHotCustomer,
        samSupportOwner: a.samSupportOwner,
        samSupportOwnerUserId: a.samSupportOwnerUserId ?? '',
        status: 'no-reading' as const,
        isSpeShared: isSpe,
        speEnvironment: isSpe && SPE_ENVIRONMENTS.includes(slm.location as (typeof SPE_ENVIRONMENTS)[number])
          ? slm.location
          : null,
        agentVersionsCount: 0,
        agentsSampled: false,
        readProblems: [],
        needsAttention: true,
        attentionReasons: ['No reading yet'],
      };
    });

  return {
    generatedAt: new Date().toISOString(),
    servers: hydratedServers,
    speEnvironments,
    snowAtlasTenants,
    snowSlmTenants,
  };
}
