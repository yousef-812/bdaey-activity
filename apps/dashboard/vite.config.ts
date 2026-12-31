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
});