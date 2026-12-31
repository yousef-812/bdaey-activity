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
  // The shared package sits outside this app's node_modules, so React has to be pointed at this
  // app's copy explicitly; otherwise the package's own imports of react resolve to nothing.
  resolve: {
    alias: [
      { find: /^react$/, replacement: fileURLToPath(new URL('./node_modules/react/index.js', import.meta.url)) },
      { find: /^react\/jsx-runtime$/, replacement: fileURLToPath(new URL('./node_modules/react/jsx-runtime.js', import.meta.url)) },
      { find: /^react\/jsx-dev-runtime$/, replacement: fileURLToPath(new URL('./node_modules/react/jsx-dev-runtime.js', import.meta.url)) },
      { find: /^react-dom$/, replacement: fileURLToPath(new URL('./node_modules/react-dom/index.js', import.meta.url)) },
      { find: /^react-dom\/client$/, replacement: fileURLToPath(new URL('./node_modules/react-dom/client.js', import.meta.url)) },
      { find: '@bdaey/store-ui', replacement: fileURLToPath(new URL('../../packages/store-ui/src/index.ts', import.meta.url)) },
    ],
  },});