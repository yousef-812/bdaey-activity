import { describe, expect, it, vi, beforeEach } from 'vitest';
import { storeRequest, tenantUrl } from './api';

const hostHeader = { value: 'acme.test' };

vi.mock('next/headers', () => ({
  headers: async () => ({ get: () => hostHeader.value }),
}));

describe('storefront requests', () => {
  beforeEach(() => {
    hostHeader.value = 'acme.test';
  });

  it('names the tenant in the header the API trusts, not in Host', async () => {
    // Node's fetch drops a Host header, which is why this went in a header of its own.
    const request = await storeRequest('/api/store/home');
    const headers = request.init.headers as Record<string, string>;

    expect(request.host).toBe('acme.test');
    expect(headers['x-bdaey-tenant-host']).toBe('acme.test');
    expect(headers['x-bdaey-internal']).toBeTruthy();
    expect(headers.Host).toBeUndefined();
  });

  it('gives every host its own cache entry', async () => {
    const acme = await storeRequest('/api/store/home');
    hostHeader.value = 'globex.test';
    const globex = await storeRequest('/api/store/home');

    expect(acme.url).not.toBe(globex.url);
    expect(acme.init.next?.tags).toEqual(['store:acme.test']);
    expect(globex.init.next?.tags).toEqual(['store:globex.test']);
  });

  it('keeps a query string and still marks the host', () => {
    expect(tenantUrl('/api/store/products?q=tee', 'acme.test')).toContain('__cache=acme.test');
    expect(tenantUrl('/api/store/products?q=tee', 'acme.test')).toContain('q=tee&__cache=');
  });
});
