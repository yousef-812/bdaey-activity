/**
 * The shop admin, built into the storefront.
 *
 * The dashboard is a Vite SPA built with `base: '/admin/'`, and in the compose stack nginx
 * serves it beside the API on the shop's own host, so its calls to /api are same origin and
 * carry the session cookie without CORS. The deployment has no nginx: the storefront is the
 * thing that answers on the shop's host, and it already proxies /api to the API with the
 * internal token. So the admin is built here and copied into `public/admin`, which puts it on
 * the same host and behind the same proxy as everything else the shop serves.
 *
 * It is a build step, not a committed directory: `dist/` is ignored by git, and a stale copy of
 * the admin inside the storefront's public folder would be worse than none.
 */
import { spawnSync } from 'node:child_process';
import { cpSync, existsSync, rmSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const appDir = resolve(here, '..');
const repoRoot = resolve(appDir, '..', '..');
const dashboardDir = join(repoRoot, 'apps', 'dashboard');
const dist = join(dashboardDir, 'dist');
const target = join(appDir, 'public', 'admin');

const build = spawnSync('npm', ['run', 'build'], {
  cwd: dashboardDir,
  stdio: 'inherit',
  env: process.env,
});

if (build.status !== 0) {
  console.error('the dashboard build failed; the storefront will not be built with a stale admin');
  process.exit(build.status ?? 1);
}

if (!existsSync(join(dist, 'index.html'))) {
  console.error(`the dashboard build produced no index.html at ${dist}`);
  process.exit(1);
}

rmSync(target, { recursive: true, force: true });
cpSync(dist, target, { recursive: true });
console.log(`admin built into ${target}`);
