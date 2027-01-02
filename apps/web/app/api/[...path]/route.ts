import { forwardToApi } from '@/lib/proxy';

/**
 * Every browser call to `/api/...` on a shop's host.
 *
 * The storefront, the checkout and the shop admin all talk to `/api/...` on the same origin,
 * which is what keeps the session cookie first-party and lets the API's Origin check see the
 * host the browser actually asked for. This handler is what makes that path work when the
 * front end and the API are on different machines: it forwards to the API with the internal
 * token and the tenant host attached.
 *
 * Nothing is cached here: every call is the API's answer to this request.
 */
export const dynamic = 'force-dynamic';
export const runtime = 'nodejs';

type Context = { params: Promise<{ path: string[] }> };

async function handle(request: Request, context: Context): Promise<Response> {
  const { path } = await context.params;
  return forwardToApi(request, path);
}

export const GET = handle;
export const HEAD = handle;
export const POST = handle;
export const PUT = handle;
export const PATCH = handle;
export const DELETE = handle;
export const OPTIONS = handle;
