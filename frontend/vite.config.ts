import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import { readFileSync } from 'node:fs';

// vite preview (and so the browser smoke tests) sends the enforced policy, so a violation fails CI. Not the dev server: its hot reload needs inline script
const csp = /Content-Security-Policy "([^"]+)"/.exec(readFileSync(new URL('./security-headers.conf', import.meta.url), 'utf8'))![1];

export default defineConfig({
  plugins: [react()],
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
  preview: { headers: { 'Content-Security-Policy': csp } },
  server: {
    port: 5173,
    proxy: {
      '/api/': {
        target: 'http://localhost:5000',
        changeOrigin: true,
      },
    },
  },
});
