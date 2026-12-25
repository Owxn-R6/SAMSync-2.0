import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import { readFileSync } from 'node:fs';

// vite preview (and so the browser smoke tests) sends the enforced policy, so a violation fails CI. Not the dev server: its hot reload needs inline script
const csp = /Content-Security-Policy "([^"]+)"/.exec(readFileSync(new URL('./security-headers.conf', import.meta.url), 'utf8'))![1];

export default defineConfig({
  plugins: [react()],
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
  preview: { headers: { 'Content-Security-Policy': csp } },
  server: {
    port: 5173,
    proxy: {
      '/api': {
        target: 'http://localhost:5000',
        changeOrigin: true,
      },
    },
  },
});
