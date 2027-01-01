// @vitest-environment jsdom
import { cleanup, render, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { LeavingBar, LeavingBody } from './LeavingScreen';
import { useLeaving } from './useLeaving';

/**
 * The leaving screen over the API it talks to. The two things worth holding it to: the download
 * is a link to the shop's own export rather than something the screen assembles, and asking to
 * leave shows the request the server recorded - not a message the screen invented.
 */

const noop = () => {};

function Harness() {
  const leaving = useLeaving({ active: true, onUnauthorized: noop });
  return (
    <div className="builder">
      <header className="builder-bar">
        <LeavingBar l={leaving} />
      </header>
      <LeavingBody l={leaving} />
    </div>
  );
}

function jsonResponse(body: unknown, status = 200) {
  return Promise.resolve({
    ok: status >= 200 && status < 300,
    status,
    statusText: '',
    json: () => Promise.resolve(body),
  } as Response);
}

type Call = { url: string; init?: RequestInit };

describe('the leaving screen', () => {
  beforeEach(() => {
    vi.unstubAllGlobals();
  });

  afterEach(() => {
    cleanup();
  });

  it('offers the shop its own data as a file', async () => {
    vi.stubGlobal('fetch', vi.fn(() => jsonResponse({ request: null })));

    const { container } = render(<Harness />);

    await waitFor(() => expect(container.querySelector('a[download]')).not.toBeNull());
    const link = container.querySelector('a[download]') as HTMLAnchorElement;
    expect(link.getAttribute('href')).toBe('/api/account/export');
  });

  it('shows the request the server recorded, and says nothing was deleted', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
      calls.push({ url, init });

      if (init?.method === 'POST') {
        return jsonResponse({
          request: {
            id: '99999999-9999-9999-9999-999999999999',
            status: 'pending',
            reason: 'بنقفل المحل',
            createdAt: '2027-01-01T10:00:00Z',
          },
        });
      }

      return jsonResponse({ request: null });
    }));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelector('a[download]')).not.toBeNull());

    (Array.from(container.querySelectorAll('.builder-bar button')) as HTMLButtonElement[])
      .find((button) => button.textContent?.includes('أطلب حذف المحل'))
      ?.click();

    await waitFor(() => expect(container.querySelector('.leaving-ask')).not.toBeNull());

    const textarea = container.querySelector('.leaving-ask textarea') as HTMLTextAreaElement;
    const setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')?.set;
    setter?.call(textarea, 'بنقفل المحل');
    textarea.dispatchEvent(new Event('input', { bubbles: true }));

    (container.querySelector('.leaving-ask button') as HTMLButtonElement).click();

    await waitFor(() => expect(container.querySelector('.leaving-pending')).not.toBeNull());
    const posted = calls.find((call) => call.init?.method === 'POST');
    expect(posted?.url).toBe('/api/account/deletion-request');
    expect(JSON.parse(String(posted?.init?.body))).toEqual({ reason: 'بنقفل المحل' });
    expect(container.textContent).toContain('مش بنحذف حاجة لوحدنا');
  });

  it('shows a request that was already there when the screen opened', async () => {
    vi.stubGlobal('fetch', vi.fn(() => jsonResponse({
      request: {
        id: '99999999-9999-9999-9999-999999999999',
        status: 'pending',
        reason: null,
        createdAt: '2027-01-01T10:00:00Z',
      },
    })));

    const { container } = render(<Harness />);

    await waitFor(() => expect(container.querySelector('.leaving-pending')).not.toBeNull());
    expect(container.textContent).toContain('طلبك مسجل');
  });
});
