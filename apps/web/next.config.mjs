import path from 'node:path';

/** @type {import('next').NextConfig} */
const nextConfig = {
  output: 'standalone',
  // The workspace root, so the standalone output carries the shared package with it.
  outputFileTracingRoot: path.resolve(import.meta.dirname, '../..'),
  // The store components live in packages/store-ui so the builder canvas renders the same
  // components the shop does; they are outside this app, which Next needs to be told.
  experimental: { externalDir: true },
  // Turbopack resolves from its own alias table, not from tsconfig paths, so the shared package
  // is named here too. The path is relative to this app: ../../packages/store-ui in the repo
  // and /packages/store-ui in the image, where the Dockerfile copies it beside the app.
  turbopack: {
    resolveAlias: {
      '@bdaey/store-ui': '../../packages/store-ui/src/index.ts',
    },
  },
};

export default nextConfig;
