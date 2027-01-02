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
  async redirects() {
    return [
      // The admin's base is /admin/, so its assets resolve under that path; the bare path is
      // sent to the slash form rather than served a page whose scripts 404.
      { source: '/admin', destination: '/admin/', permanent: false },
    ];
  },
  async rewrites() {
    return [
      // The image host. A shop's pictures are served by the storefront's own image route, which
      // lives at /images/<key>; `images.store.bdaey.com/<key>` is the address product images use,
      // so the path is rewritten rather than duplicated in a second route.
      {
        source: '/:key*',
        has: [{ type: 'host', value: 'images.store.bdaey.com' }],
        destination: '/images/:key*',
      },
      // The shop admin, built into public/admin by scripts/build-admin.mjs. It is a single-page
      // app: a file that exists (the built assets, index.html) is served as itself, and any other
      // path under /admin/ is a client route, so it gets the app's own index.html.
      { source: '/admin/:path*', destination: '/admin/index.html' },
    ];
  },
};

export default nextConfig;
