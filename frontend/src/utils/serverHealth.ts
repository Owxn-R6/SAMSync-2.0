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
  account: Pick<Account, 'id' | 'platform' | 'platformLocation'>
): MasterServer[] {
  return servers.filter(
    (s) =>
      s.accountId === account.id ||
      (s.impactedAccounts?.some((i) => i.id === account.id) ?? false) ||
      (s.linkedAccountIds?.includes(account.id) ?? false) ||
      (s.hostingType === 'SPE' &&
        Boolean(s.speEnvironment) &&
        account.platform?.toUpperCase() === 'SPE' &&
        account.platformLocation === s.speEnvironment)
  );
}

export function describeServerIssues(server: MasterServer, nowMs = Date.now()): string[] {
  if (server.activeIssues && server.activeIssues.length > 0) {
    return server.activeIssues;
  }

  const issues: string[] = [];
  const checkIn = formatCheckInAge(server.lastTelemetryAt, nowMs);
  if (checkIn.state === 'Offline') {
    issues.push(`Monitor offline (${checkIn.text})`);
  } else if (checkIn.state === 'Stale') {
    issues.push(`Monitor check-in stale (${checkIn.text})`);
  }

  for (const svc of server.services ?? []) {
    if (svc.status.toLowerCase() !== 'running') {
      issues.push(`Service ${svc.serviceName}: ${svc.status}`);
    }
  }

  for (const folder of server.folders ?? []) {
    if (folder.status === 'Red' || folder.status === 'Amber') {
      const kind = folder.isErrorFolder ? 'Error' : 'Queue';
      issues.push(`${kind} folder ${folder.path}: ${folder.fileCount} files (${folder.status})`);
    }
  }

  if (server.database) {
    if (!server.database.reachable) {
      issues.push(
        server.database.error
          ? `Database probe unreachable: ${server.database.error}`
          : 'Database probe unreachable'
      );
    } else {
      for (const db of server.database.databases ?? []) {
        if (db.state.toUpperCase() !== 'ONLINE') {
          issues.push(`Database ${db.name}: ${db.state}`);
        }
      }
      if ((server.database.latencyMs ?? 0) >= 1000) {
        issues.push(`Database latency ${server.database.latencyMs} ms`);
      }
    }
  }

  if (server.lastTelemetryAt || server.cpuUsagePercent > 0 || server.ramUsageGb > 0) {
    if (server.cpuUsagePercent >= 85) {
      issues.push(`High CPU usage (${server.cpuUsagePercent}%)`);
    }
    if (server.ramGb > 0 && (server.ramUsageGb / server.ramGb) * 100 >= 85) {
      issues.push(`High RAM usage (${server.ramUsageGb}/${server.ramGb} GB)`);
    }
    for (const d of server.drives ?? []) {
      if (d.totalGb > 0 && (d.freeGb * 100) / d.totalGb <= 15) {
        issues.push(`Low disk space on ${d.driveName} (${d.freeGb} GB / ${d.totalGb} GB free)`);
      }
    }
  }

  if (server.hardwareSpecStatus === 'Red' || server.hardwareSpecStatus === 'Amber') {
    issues.push(`Hardware spec RAG: ${server.hardwareSpecStatus}`);
  }
  if (server.applicationVersionStatus === 'Red' || server.applicationVersionStatus === 'Amber') {
    issues.push(`Application version RAG: ${server.applicationVersionStatus}`);
  }

  return issues;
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

export async function downloadAgentConfig(server: MasterServer, role: RoleName): Promise<void> {
  const fallback = buildAgentConfigBundle(server);
  const res = server.id
    ? await fetchWithFallback(`/servers/${encodeURIComponent(server.id)}/agent-config`, role, fallback)
    : { data: fallback, fromApi: false };

  const safeName = (server.serverName || 'server').replace(/[^a-zA-Z0-9._-]+/g, '-');
  const blob = new Blob([JSON.stringify(res.data, null, 2)], { type: 'application/json' });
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
        if (a.platform === 'SPE' && a.platformLocation === s.speEnvironment) {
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
    if (a.platform === 'SPE' && SPE_ENVIRONMENTS.includes(a.platformLocation as (typeof SPE_ENVIRONMENTS)[number])) {
      envSet.add(a.platformLocation);
    }
  }

  const speEnvironments: EstateSpeEnvironmentSummary[] = [...envSet].sort().map((env) => {
    const envServers = hydratedServers.filter((s) => s.hostingType === 'SPE' && s.speEnvironment === env);
    const impactedMap = new Map<string, ServerImpactedAccount>();
    for (const a of activeAccounts.filter((x) => x.platform === 'SPE' && x.platformLocation === env)) {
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
    .filter((a) => a.platform.toLowerCase() === 'snow atlas')
    .map((a) => ({
      accountId: a.id,
      accountName: a.name,
      platformLocation: a.platformLocation,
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
    .filter((a) => ['slm', 'spe', 'snowslm', 'snow slm', 'slm / spe', 'snow license manager'].includes(a.platform.toLowerCase()))
    .map((a) => {
      const isSpe = a.platform.toLowerCase() === 'spe';
      return {
        accountId: a.id,
        accountName: a.name,
        platform: a.platform,
        platformLocation: a.platformLocation,
        isHotCustomer: a.isHotCustomer,
        samSupportOwner: a.samSupportOwner,
        samSupportOwnerUserId: a.samSupportOwnerUserId ?? '',
        status: 'no-reading' as const,
        isSpeShared: isSpe,
        speEnvironment: isSpe && SPE_ENVIRONMENTS.includes(a.platformLocation as (typeof SPE_ENVIRONMENTS)[number])
          ? a.platformLocation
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
