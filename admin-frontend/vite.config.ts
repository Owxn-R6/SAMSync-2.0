import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import { existsSync, readFileSync } from 'node:fs';
import { dbScripts } from './db-scripts-plugin.ts';

// vite preview (and so the browser smoke tests) sends the enforced policy, so a violation fails CI. Not the dev server: its hot reload needs inline script.
// The policy is Sync's (Admin.Api sends the same one, SecurityHeadersTests checks). The image build copies only this folder and never previews.
const policyFile = new URL('../frontend/security-headers.conf', import.meta.url);
const csp = existsSync(policyFile) ? /Content-Security-Policy "([^"]+)"/.exec(readFileSync(policyFile, 'utf8'))![1] : '';

export default defineConfig({
  plugins: [react(), dbScripts()],
  build: {
    rolldownOptions: {
      output: {
        codeSplitting: {
          groups: [
            { name: 'vendor-react', test: /node_modules[\\/](react|react-dom|scheduler)[\\/]/ },
            { name: 'vendor-router', test: /node_modules[\\/](react-router|react-router-dom)[\\/]/ },
          ],
        },
      },
    },
  },
  preview: csp ? { headers: { 'Content-Security-Policy': csp } } : {},
  server: {
    port: 5175,
    proxy: {
      '/api/': {
        target: 'http://localhost:5055',
        changeOrigin: true,
      },
    },
  },
});
