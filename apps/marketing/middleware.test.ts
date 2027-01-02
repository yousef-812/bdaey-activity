// @vitest-environment node
import { NextRequest } from 'next/server';
import { describe, expect, it } from 'vitest';

import { middleware } from './middleware';

/**
 * The two front doors, as hosts.
 *
 * A rewrite is invisible in a unit test unless the destination is read, so the store cases read the
 * header the middleware set rather than only checking that something came back.
 */
function rewriteTarget(host: string, path: string): string | null {
  const request = new NextRequest(`https://${host}${path}`, { headers: { host } });
  const response = middleware(request);
  return response.headers.get('x-middleware-rewrite');
}

describe('the host rewrite', () => {
  it('sends the store host to the store page', () => {
    expect(rewriteTarget('store.bdaey.com', '/')).toContain('/store');
  });

  it('leaves the brand hosts alone', () => {
    expect(rewriteTarget('bdaey.com', '/')).toBeNull();
    expect(rewriteTarget('www.bdaey.com', '/')).toBeNull();
    expect(rewriteTarget('bdaey-marketing.vercel.app', '/')).toBeNull();
  });

  it('serves the store page on a preview host by its own path', () => {
    expect(rewriteTarget('bdaey-marketing-git-x.vercel.app', '/store')).toBeNull();
  });

  it('does not rewrite a path that is already the store page', () => {
    expect(rewriteTarget('store.bdaey.com', '/store')).toBeNull();
  });

  it('keeps the shared signup form reachable on the store host', () => {
    expect(rewriteTarget('store.bdaey.com', '/join')).toBeNull();
  });
});
