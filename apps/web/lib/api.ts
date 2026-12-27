import { headers } from 'next/headers';

/**
 * Talking to the API from the server.
 *
 * The tenant is decided by the Host header, so the server has to forward the host it was
 * asked for: without it every tenant's page would be rendered from whichever tenant the API
 * happened to resolve, which is the one bug that would show one shop's catalogue to another.
 *
 * The same host is part of the cache key. Next caches a fetch by its URL, and every tenant
 * asks for the same path, so the URL carries the host as a marker: two shops never share a
 * cache entry, and a page rendered for acme.test can never be served to globex.test.
 */
export function apiBaseUrl(): string {
  return process.env.API_BASE_URL ?? 'http://localhost:8080';
}

/** The host the browser asked for, or localhost when there is none (a build, a test). */
export async function requestHost(): Promise<string> {
  const incoming = await headers();
  const host = incoming.get('host');
  return host && host.length > 0 ? host : 'localhost';
}

/** A URL that is unique per tenant, so the data cache cannot mix two shops up. */
export function tenantUrl(path: string, host: string): string {
  const base = apiBaseUrl().replace(/\/$/, '');
  const separator = path.includes('?') ? '&' : '?';
  return `${base}${path}${separator}__host=${encodeURIComponent(host)}`;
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
      headers: { Host: host, accept: 'application/json' },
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
