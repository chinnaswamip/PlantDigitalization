import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// The build goes straight into the API's wwwroot, which serves it.
// Relative base so the app works wherever IIS mounts it (for example /PlantDigitalization).
const api = 'http://127.0.0.1:5080';

export default defineConfig({
  plugins: [react()],
  base: './',
  build: {
    outDir: '../src/PlantDigitalization.Api/wwwroot',
    emptyOutDir: true,
    sourcemap: false,
  },
  server: {
    port: 5173,
    proxy: {
      '/api': api,
      '/branding': api,
      '/hubs': { target: api, ws: true },
    },
  },
});
