import { defineConfig } from 'vitest/config';
import { dbScripts } from './db-scripts-plugin.ts';

// UK dates, as users see them, on every machine (CI's clock is UTC)
process.env.TZ = 'Europe/London';

export default defineConfig({
  plugins: [dbScripts()],
  test: {
    environment: 'jsdom',
    include: ['src/**/*.test.{ts,tsx}'],
  },
});
