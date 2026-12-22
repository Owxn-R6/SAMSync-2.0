import { defineConfig } from 'vitest/config';
import { dbScripts } from './db-scripts-plugin';

export default defineConfig({
  plugins: [dbScripts()],
  test: {
    environment: 'jsdom',
    include: ['src/**/*.test.{ts,tsx}'],
  },
});
