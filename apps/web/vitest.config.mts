import { fileURLToPath } from 'node:url';
import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  // The app imports through `@/`, which TypeScript resolves from tsconfig. Vitest reads that
  // file for types only, so without this a test that imports the way the app does fails to
  // resolve, and the failure looks like a broken component rather than a missing alias.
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
  },  test: {
    environment: 'jsdom',
    include: ['**/*.test.{ts,tsx}'],
    exclude: ['node_modules', '.next'],
    setupFiles: ['test/setup.ts'],
  },
});
