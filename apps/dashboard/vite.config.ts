import { fileURLToPath } from 'node:url';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

/**
 * The dashboard is served by the same edge as the API, under /admin/, so a fetch to /api is
 * same origin: the session cookie travels without CORS and without SameSite=None, and the API's
 * Origin check sees the host the browser actually asked for.
 */
export default defineConfig({
  base: '/admin/',
  plugins: [react()],
  // The canvas renders the shop's own components, which live in the shared package.
  // React and react-dom resolve from the workspace root node_modules, so they need no alias here;
  // only the shared package is aliased, because it sits outside this app.
  resolve: {
    alias: [
      { find: /^@bdaey\/store-ui$/,  replacement: fileURLToPath(new URL('../../packages/store-ui/src/index.ts', import.meta.url)) },
    ],
  },});

