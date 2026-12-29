import { defineConfig } from 'vitest/config';

// UK dates, as users see them, on every machine (CI's clock is UTC)
process.env.TZ = 'Europe/London';

export default defineConfig({
  test: {
    environment: 'jsdom',
    include: ['src/**/*.test.{ts,tsx}'],
  },
});
