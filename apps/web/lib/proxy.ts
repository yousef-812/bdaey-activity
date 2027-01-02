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

export async function forwardToApi(request: Request, segments: string[]): Promise<Response> {
  // The host the browser asked for. `headers()` reports the request this route handler is
  // serving, so it is the shop's host and not the API's.
  const incoming = await headers();
  const host = incoming.get('host') ?? 'localhost';

  const search = new URL(request.url).search;
  const path = segments.map(encodeURIComponent).join('/');
  const target = `${API_BASE}/${path}${search}`;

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
