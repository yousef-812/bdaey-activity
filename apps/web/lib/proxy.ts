/**
 * The one way the browser reaches the API.
 *
 * The API is not browser-facing: it refuses any request that does not carry the shared
 * internal token, and it resolves the tenant from the header this module sets rather than
 * from Host. So every browser call goes through a route handler here, on the shop's own
 * host, and this is where the token and the tenant host are added.
 *
 * What this preserves:
 * - The session cookie. The API sets `__Host-bdaey_session` and the browser must store it
 *   for the shop's host, so Set-Cookie is passed back untouched.
 * - The Origin the browser sent. It is forwarded as-is, and the API checks it against the
 *   tenant's own domains from the database. Rewriting it here would make that check
 *   meaningless.
 * - The request body and the status code, so a 400 from the API is a 400 in the browser.
 *
 * What it must never do: let a client set the two internal headers. They are set here,
 * after every incoming header has been dropped, so a browser that sends its own
 * `x-bdaey-internal` or `x-bdaey-tenant-host` has them ignored.
 */

import { headers } from 'next/headers';

const API_BASE = (process.env.API_BASE_URL ?? 'http://localhost:8080').replace(/\/$/, '');

const INTERNAL_TOKEN =
  process.env.BDAEY_INTERNAL_TOKEN ?? 'bdaey-development-internal-token-not-a-secret';

/** Request headers that carry meaning for the API. Everything else is dropped. */
const FORWARDED_REQUEST_HEADERS = [
  'accept',
  'accept-language',
  'content-type',
  'cookie',
  'origin',
  'referer',
  'user-agent',
  'x-csrf-token',
];

/**
 * Headers that describe the upstream connection rather than the response. `fetch` has
 * already decoded the body, so passing content-encoding on would claim an encoding the
 * bytes no longer have.
 */
const DROPPED_RESPONSE_HEADERS = new Set([
  'connection',
  'content-encoding',
  'content-length',
  'keep-alive',
  'transfer-encoding',
]);

export async function forwardToApi(
  request: Request,
  segments: string[],
  prefix = '/api',
): Promise<Response> {
  // The host the browser asked for. `x-forwarded-host` first: on Vercel `host` is the
  // deployment's own address, which equals a shop's vercel.app name and therefore hid this
  // bug on that host while a shop on a custom domain rendered as unavailable.
  const incoming = await headers();
  const forwarded = incoming.get('x-forwarded-host')?.split(',')[0]?.trim();
  const host = forwarded && forwarded.length > 0 ? forwarded : incoming.get('host') ?? 'localhost';

  const search = new URL(request.url).search;
  const path = segments.map(encodeURIComponent).join('/');
  // The prefix the route handler was mounted under: Next consumes it to route here, so it has
  // to be put back. Without it the API is asked for /store/profile instead of
  // /api/store/profile, and the gate answers 401 for a path it does not exempt. Images are the
  // one exception - the API serves them at /images, not /api/images - so that caller passes its
  // own prefix.
  const target = `${API_BASE}${prefix}/${path}${search}`;

  const outbound = new Headers();
  for (const name of FORWARDED_REQUEST_HEADERS) {
    const value = request.headers.get(name);
    if (value !== null && value.length > 0) {
      outbound.set(name, value);
    }
  }

  // Set after the copy, so a client-supplied value can never survive.
  outbound.set('x-bdaey-internal', INTERNAL_TOKEN);
  outbound.set('x-bdaey-tenant-host', host);

  const init: RequestInit = {
    method: request.method,
    headers: outbound,
    redirect: 'manual',
    cache: 'no-store',
  };

  if (request.method !== 'GET' && request.method !== 'HEAD') {
    init.body = await request.arrayBuffer();
  }

  const upstream = await fetch(target, init);

  const responseHeaders = new Headers();
  upstream.headers.forEach((value, name) => {
    if (!DROPPED_RESPONSE_HEADERS.has(name.toLowerCase()) && name.toLowerCase() !== 'set-cookie') {
      responseHeaders.set(name, value);
    }
  });

  // Every cookie, not just the first: the API sets the session cookie and may clear one.
  for (const cookie of upstream.headers.getSetCookie()) {
    responseHeaders.append('set-cookie', cookie);
  }

  return new Response(upstream.body, {
    status: upstream.status,
    statusText: upstream.statusText,
    headers: responseHeaders,
  });
}
