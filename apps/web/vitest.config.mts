import { fileURLToPath } from 'node:url';
import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  // The app imports through `@/`, which TypeScript resolves from tsconfig. Vitest reads that
  // file for types only, so without this a test that imports the way the app does fails to
  // resolve, and the failure looks like a broken component rather than a missing alias.
  // The shared package sits outside this app, so it is aliased to its source; React and
  // react-dom resolve from the workspace root node_modules and need no alias here.
  resolve: {
    alias: [
      { find: /^@\//, replacement: fileURLToPath(new URL('./', import.meta.url)) },
      { find: /^@bdaey\/store-ui$/,  replacement: fileURLToPath(new URL('../../packages/store-ui/src/index.ts', import.meta.url)) },
    ],
  },  test: {
    environment: 'jsdom',
    include: ['**/*.test.{ts,tsx}'],
    exclude: ['node_modules', '.next'],
    setupFiles: ['test/setup.ts'],
  },
});

