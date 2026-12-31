/** @type {import('next').NextConfig} */
const nextConfig = {
  output: 'standalone',
  // The store components live in packages/store-ui so the builder canvas renders the same
  // components the shop does; they are outside this app, which Next needs to be told.
  experimental: { externalDir: true },
};

export default nextConfig;
