import path from 'node:path';

/** @type {import('next').NextConfig} */
const nextConfig = {
  output: 'standalone',
  // The workspace root, so the standalone output is laid out the same way as the other apps'.
  outputFileTracingRoot: path.resolve(import.meta.dirname, '../..'),
  // The pricing page used to be the apex. Links to /pricing still work and land on the store page,
  // which is where the prices live now.
  async redirects() {
    return [{ source: '/pricing', destination: '/store', permanent: false }];
  },
};

export default nextConfig;
