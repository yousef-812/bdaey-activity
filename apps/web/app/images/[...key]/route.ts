import { forwardToApi } from '@/lib/proxy';

/**
 * Product images, on the shop's own host.
 *
 * The API serves the bytes (`GET /images/{key}`), because the storefront's markup addresses
 * them as `/images/...` on the shop's host: the image needs no tenant lookup, but it does
 * need the internal token now that the API refuses anything without one. So it is forwarded
 * like any other API call.
 *
 * A missing image is the API's 404 and is passed through as one, so a broken image stays a
 * broken image instead of becoming a page error.
 */
export const dynamic = 'force-dynamic';
export const runtime = 'nodejs';

type Context = { params: Promise<{ key: string[] }> };

export async function GET(request: Request, context: Context): Promise<Response> {
  const { key } = await context.params;
  return forwardToApi(request, ['images', ...key]);
}

export async function HEAD(request: Request, context: Context): Promise<Response> {
  const { key } = await context.params;
  return forwardToApi(request, ['images', ...key]);
}
