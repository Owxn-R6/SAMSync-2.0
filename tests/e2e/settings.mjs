const url = process.env.E2E_DATABASE_URL ?? 'postgres://postgres:ci-only@localhost:5432/samsync_e2e_demo';
const parts = new URL(url);

export const database = {
  url,
  name: parts.pathname.slice(1),
  // The same database, the way the .NET apps spell it
  dotnet: `Host=${parts.hostname};Port=${parts.port || 5432};Database=${parts.pathname.slice(1)};Username=${parts.username};Password=${decodeURIComponent(parts.password)}`,
};
export const email = 'ci.browser.test@ci.example';
export const passwordFile = new URL('.auth/password', import.meta.url);
export const samsync = 'http://localhost:5173';
export const admin = 'http://localhost:5175';
