import { NextResponse, type NextRequest } from 'next/server';

/**
 * One deployment, two front doors.
 *
 * bdaey.com is the brand: who Bdaey is, its story, its activities. store.bdaey.com is the store
 * system on its own: what it does and what it costs. They are the same Next app, so the store host
 * is pointed at the `/store` route here rather than built as a second project.
 *
 * Only the store host's root is remapped. Every other path is shared and keeps working on both
 * hosts - the signup form at /join is the same form whichever door you came in through - and the
 * apex, www, the vercel.app preview hosts and localhost fall through to the ordinary routes. That
 * is what keeps a preview usable: the brand page is at `/`, the store page at `/store`, on one host.
 */

const STORE_HOSTS = new Set(['store.bdaey.com', 'store.localhost']);

function isStoreHost(host: string): boolean {
  return STORE_HOSTS.has(host) || host.startsWith('store.');
}

export function middleware(request: NextRequest) {
  const host = (request.headers.get('host') ?? '').toLowerCase().split(':')[0];
  const { pathname } = request.nextUrl;

  if (!isStoreHost(host) || pathname !== '/') {
    return NextResponse.next();
  }

  const url = request.nextUrl.clone();
  url.pathname = '/store';

  return NextResponse.rewrite(url);
}

export const config = {
  // Everything a visitor navigates to. The negative lookahead keeps Next's own build output, the
  // API proxy the signup form posts to, and static files out of the middleware.
  matcher: ['/((?!_next/|api/|favicon.ico|.*\\.[a-zA-Z0-9]+$).*)'],
};
