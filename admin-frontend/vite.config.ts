import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import { existsSync, readFileSync } from 'node:fs';
import { dbScripts } from './db-scripts-plugin';

// vite preview (and so the browser smoke tests) sends the enforced policy, so a violation fails CI. Not the dev server: its hot reload needs inline script.
// The policy is Sync's (Admin.Api sends the same one, SecurityHeadersTests checks). The image build copies only this folder and never previews.
const policyFile = new URL('../frontend/security-headers.conf', import.meta.url);
const csp = existsSync(policyFile) ? /Content-Security-Policy "([^"]+)"/.exec(readFileSync(policyFile, 'utf8'))![1] : '';

export default defineConfig({
  plugins: [react(), dbScripts()],
  build: {
    rollupOptions: {
      output: {
        manualChunks(id) {
          if (
            id.includes('node_modules/react/') ||
            id.includes('node_modules/react-dom/') ||
            id.includes('node_modules/scheduler/')
          ) {
            return 'vendor-react';
          }
          if (
            id.includes('node_modules/react-router/') ||
            id.includes('node_modules/react-router-dom/')
          ) {
            return 'vendor-router';
          }
          return undefined;
        },
      },
    },
  },
  preview: csp ? { headers: { 'Content-Security-Policy': csp } } : {},
  server: {
    port: 5175,
    proxy: {
      '/api': {
        target: 'http://localhost:5055',
        changeOrigin: true,
      },
    },
  },
});
