import { headers } from 'next/headers';

/**
 * Talking to the API from the server.
 *
 * The tenant is decided by the Host header, so the host the browser asked for has to reach
 * the API: without it every tenant's page would be rendered from whichever tenant the API
 * happened to resolve, which is the one bug that would show one shop's catalogue to another.
 *
 * It cannot travel in `Host`. Node's fetch drops a Host header set in the request init, so
 * the API saw its own service name, resolved no tenant, and every shop rendered as
 * unavailable. It travels instead in `X-Bdaey-Tenant-Host`, alongside the shared secret in
 * `X-Bdaey-Internal` that makes the API willing to trust it; both are stripped by the edge,
 * so a browser cannot set either. See InternalTenantHeader on the API side.
 *
 * The URL also carries the host, as `__cache`, and that is only ever a cache key: Next caches
 * a fetch by its URL, so two shops asking for the same path must not share an entry. It is
 * named for what it is — the API never reads it, and a value in it cannot select a tenant.
 */
export function apiBaseUrl(): string {
  return process.env.API_BASE_URL ?? 'http://localhost:8080';
}

/** The host the browser asked for, or localhost when there is none (a build, a test). */
export async function requestHost(): Promise<string> {
  const incoming = await headers();
  // `x-forwarded-host` first, for the same reason as the proxy: on Vercel `host` is the
  // deployment's own address, not the host the visitor typed.
  const forwarded = incoming.get('x-forwarded-host')?.split(',')[0]?.trim();
  if (forwarded && forwarded.length > 0) {
    return forwarded;
  }

  const host = incoming.get('host');
  return host && host.length > 0 ? host : 'localhost';
}

/** A URL that is unique per tenant, so the data cache cannot mix two shops up. */
export function tenantUrl(path: string, host: string): string {
  const base = apiBaseUrl().replace(/\/$/, '');
  const separator = path.includes('?') ? '&' : '?';
  return `${base}${path}${separator}__cache=${encodeURIComponent(host)}`;
}

/** The token the API trusts for the tenant header; the API holds the same value. */
function internalToken(): string {
  return process.env.BDAEY_INTERNAL_TOKEN ?? 'bdaey-development-internal-token-not-a-secret';
}

export type StoreFetch = {
  host: string;
  url: string;
  init: RequestInit;
};

/**
 * What a storefront read looks like on the wire: the real host forwarded, and a cache entry
 * that belongs to that host alone.
 */
export async function storeRequest(path: string, revalidateSeconds = 60): Promise<StoreFetch> {
  const host = await requestHost();
  return {
    host,
    url: tenantUrl(path, host),
    init: {
      headers: {
        accept: 'application/json',
        'x-bdaey-tenant-host': host,
        'x-bdaey-internal': internalToken(),
      },
      next: { revalidate: revalidateSeconds, tags: [`store:${host}`] },
    } as RequestInit,
  };
}

/** A storefront read, as data. Returns null when the shop answers with an error. */
export async function fetchStore<T>(path: string, revalidateSeconds = 60): Promise<T | null> {
  const request = await storeRequest(path, revalidateSeconds);
  const response = await fetch(request.url, request.init);
  if (!response.ok) {
    return null;
  }

  return (await response.json()) as T;
}
