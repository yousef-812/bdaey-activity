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

  it('forwards the real host to the API', async () => {
    const request = await storeRequest('/api/store/home');
    expect(request.host).toBe('acme.test');
    expect((request.init.headers as Record<string, string>).Host).toBe('acme.test');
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
    expect(tenantUrl('/api/store/products?q=tee', 'acme.test')).toContain('__host=acme.test');
    expect(tenantUrl('/api/store/products?q=tee', 'acme.test')).toContain('q=tee&__host=');
  });
});
